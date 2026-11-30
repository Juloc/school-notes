using Base.Accounts;
using Base.Core;
using Base.Web;
using Base.Web.Auth;
using JuNotes.Backend.Ai;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Api
{
    public sealed record AiHubRequest(string? Code, string? Url, string? Key, bool? Switch, int? PersonLimit);

    // The AI through the hub (PLAN-1.0 E): the administrator's page and the usage each person can see. Whoever changes the address, the key or the switch is asked for a fresh code
    // of the second factor (the key opens a door to something that costs), the key is never returned, and the usage is only numbers.
    internal static class AiHubApi
    {
        public static void MapAiHubApi(this IEndpointRouteBuilder app)
        {
            var admin = app.MapGroup(WebApi.Prefix + "/admin/ai-hub").RequireRole("admin");

            admin.MapGet("", async (HttpContext ctx, AiHubSettings settings, AiSettingsStore ai, AiUsageStore usage, DeviceStore devices, TimeProvider time) =>
            {
                var ct = ctx.RequestAborted;
                var day = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
                var used = (await usage.PeopleAsync(day, null, ct)).ToDictionary(item => item.Person);
                var people = (await devices.CountsAsync(ct)).Select(person => new
                {
                    id = person.Id,
                    name = person.Name,
                    today = used.TryGetValue(person.Id, out var u) ? u.Today : 0,
                    month = used.TryGetValue(person.Id, out u) ? u.Month : 0,
                }).ToList();
                return Results.Ok(new { hub = await settings.ViewAsync(ct), personLimit = await ai.PersonLimitAsync(ct), people });
            });

            // What the hub counts for this app, to hold against the own numbers; as the hub gives it.
            // The text is capped at 300 characters here too: what the hub says is shown as it is and must never be a large page.
            admin.MapGet("/usage", async (HttpContext ctx, AiHubSettings settings, HubRunner hub) =>
            {
                if (await settings.ActiveAsync(ctx.RequestAborted) is not { KeyUnreadable: false } access || await hub.UsageAsync(access, ctx.RequestAborted) is not { } usage)
                {
                    return Results.Ok(new { text = (string?)null });
                }

                var text = usage.GetRawText();
                return Results.Ok(new { text = text.Length > 300 ? text[..300] : text });
            });

            admin.MapPut("", async (AiHubRequest body, HttpContext ctx, AiHubSettings settings, AiSettingsStore ai, FreshSecondFactor factor, AuditStore audit) =>
            {
                if (body.PersonLimit is { } limit && limit is < 1 or > AiSettingsStore.MaxPersonLimit)
                {
                    return Error.Invalid("ai.person_limit", "The limit per person must be from 1 to 200.").ToHttp();
                }

                var needsCode = body.Url is not null || body.Key is { Length: > 0 } || body.Switch is not null;
                if (needsCode && await factor.CheckAsync(ctx, body.Code) is { } refused)
                {
                    return refused.ToHttp();
                }

                if (await settings.SaveAsync(body.Url, body.Key, body.Switch, ctx.RequestAborted) is { } code)
                {
                    return Error.Invalid(code, "The address of the hub must be a web address (https://...).").ToHttp();
                }

                if (body.PersonLimit is { } personLimit)
                {
                    await ai.SetPersonLimitAsync(personLimit, ctx.RequestAborted);
                }

                var changed = new[] { body.Url is not null ? "address" : null, body.Key is { Length: > 0 } ? "key" : null, body.Switch is { } on ? (on ? "switched on" : "switched off") : null, body.PersonLimit is not null ? "limit per person" : null }.OfType<string>();
                await audit.AddAsync(ctx.Person().UserName, "ai.hub_changed", ctx.ClientIp(), string.Join(", ", changed), ctx.RequestAborted);
                return Results.NoContent();
            });

            admin.MapPost("/key/remove", async (SecondFactorRequest body, HttpContext ctx, AiHubSettings settings, FreshSecondFactor factor, AuditStore audit) =>
            {
                if (await factor.CheckAsync(ctx, body.Code) is { } refused)
                {
                    return refused.ToHttp();
                }

                await settings.ClearKeyAsync(ctx.RequestAborted);
                await audit.AddAsync(ctx.Person().UserName, "ai.hub_key_removed", ctx.ClientIp(), null, ctx.RequestAborted);
                return Results.NoContent();
            });
        }

        // What one person has used today and this month, and her limit (PLAN-1.0 E, "sichtbare Nutzung").
        public static void MapAiUsageForPerson(this RouteGroupBuilder api)
        {
            api.MapGet("/me/ai/usage", async (HttpContext ctx, AiUsageStore usage, AiSettingsStore ai, TimeProvider time) =>
            {
                var day = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
                var found = await usage.PeopleAsync(day, ctx.Person().UserId, ctx.RequestAborted);
                var mine = found.Count > 0 ? found[0] : null;
                return Results.Ok(new { today = mine?.Today ?? 0, month = mine?.Month ?? 0, limit = await ai.PersonLimitAsync(ctx.RequestAborted) });
            });
        }
    }
}
