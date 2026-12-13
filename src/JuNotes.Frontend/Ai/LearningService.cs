using Base.Web;
using JuNotes.Backend.Ai;
using JuNotes.Backend.School;

namespace JuNotes.Frontend.Ai
{
    // The AI cannot be used for this call; the status and the German text are what the iPad app has always been told (the door maps them one to one).
    public sealed class AiRefusedException(string message, int statusCode) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }

    // The learning helper of the iPad door. The only way to the AI is the base's HubAi (AI-01): the switch of the person, her daily limit, the cap, the count and the hub's errors
    // are its. What stays here is what only this app knows: the profile, the prompt, the shape of the answer.
    public sealed class LearningService(HubAi ai, AiProfileStore profiles, SchoolOptions school)
    {
        private readonly InFlight<object> _running = new();

        // Without a person (the ownerless shared token) there is nobody whose limit could count: the AI is not available.
        // An identical request of one person that is still running is the same request (the second waits for the first).
        public Task<object> RunAsync(string task, AiRequest request, Guid? person, CancellationToken ct)
        {
            LearningTasks.Validate(task, request);
            return person is { } who
                ? _running.JoinAsync(Key(who, task, request), token => RunOnceAsync(task, request, who, token), ct)
                : throw new AiRefusedException(NotSetUp, 503);
        }

        internal const string NotSetUp = "Die KI ist auf dem Server noch nicht eingerichtet.";

        private static string Key(Guid person, string task, AiRequest request) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(person.ToString("N") + "|" + task + "|" + System.Text.Json.JsonSerializer.Serialize(request))));

        private async Task<object> RunOnceAsync(string task, AiRequest request, Guid person, CancellationToken ct)
        {
            var profile = await profiles.GetAsync(task, ct) ?? throw new AiRequestException($"Unknown task '{task}'.");
            if (!profile.Enabled)
            {
                throw new AiRefusedException($"„{profile.Name}“ ist im Moment ausgeschaltet.", 403);
            }

            var answer = await ai.AskAsync(person, "notes." + task, LearningTasks.System(profile, task, request), LearningTasks.Input(task, request), ct, maxTokens: 4000);
            if (answer.Ok)
            {
                return LearningTasks.Normalize(task, LearningTasks.ReadAnswer(answer.Value));
            }

            var error = answer.Error!;
            switch (error.Code)
            {
                case AiCodes.Limit:
                    throw new AiRefusedException(await ai.UsedTodayAsync(person, ct) >= await ai.LimitAsync(person, ct)
                        ? $"Dein Tageslimit für die KI ({await ai.LimitAsync(person, ct)} Anfragen) ist erreicht. Morgen geht es weiter."
                        : "Das Tageslimit für die KI ist erreicht. Morgen geht es weiter.", 429);
                case AiCodes.UsedUp:
                    var again = error.Fields is { } fields && fields.TryGetValue("resetsAt", out var at) && DateTimeOffset.TryParse(at, null, System.Globalization.DateTimeStyles.AssumeUniversal, out var when)
                        ? $" Es geht wieder ab {TimeZoneInfo.ConvertTime(when, school.Zone):dd.MM. HH:mm} Uhr." : " Es geht später wieder.";
                    throw new AiRefusedException("Das Kontingent der KI ist im Moment aufgebraucht." + again, 429);
                case AiCodes.Failed:
                    throw new AiFailedException("The AI did not give a usable answer.");
                default:
                    // ai_off, ai_unavailable: no hub, the switch is off or the hub is not ready
                    throw new AiRefusedException(NotSetUp, 503);
            }
        }
    }
}
