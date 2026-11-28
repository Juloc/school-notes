using Base.Core;
using Base.Web;
using Microsoft.AspNetCore.Routing;

namespace JuNotes.Frontend.Admin
{
    // The one check before the base deletes a person (ARCHITECTURE 10.3, PLAN-1.0 A5): while she has notes, files or devices here, the answer is 409 person.has_notes and the
    // base is not asked. It looks at the endpoint the router chose, not at the spelling of the path, so "/API/People/<id>/" meets it as well. It runs after the guard of the
    // base, so only an administrator gets this far (anybody else has had 401 or 403 and learns nothing about the person). Until the base has a hook (BeforeDeletePerson,
    // on its list), this is the place; PersonDeleteTests read every way of the base that removes a row of users and check that this one is the only one.
    public sealed class PersonDeleteGuard(RequestDelegate next)
    {
        public const string Pattern = "/api/people/{id:guid}";

        public async Task InvokeAsync(HttpContext context, PersonNotes notes)
        {
            if (IsDeletePerson(context) && context.Request.RouteValues["id"] is string text && Guid.TryParse(text, out var person) && await notes.HasAnyAsync(person, context.RequestAborted))
            {
                await Error.Conflict("person.has_notes", "This person still has notebooks, files or devices here. Block her instead, or delete her notes for good under Verwaltung, Geräte, first.").ToHttp().ExecuteAsync(context);
                return;
            }

            await next(context);
        }

        public static bool IsDeletePerson(HttpContext context) =>
            HttpMethods.IsDelete(context.Request.Method) && context.GetEndpoint() is RouteEndpoint endpoint && string.Equals(endpoint.RoutePattern.RawText, Pattern, StringComparison.OrdinalIgnoreCase);
    }
}
