using Base.Core;
using Base.Web;
using JuNotes.Backend.Library;
using JuNotes.Frontend.Admin;

namespace JuNotes.Frontend.Service.Tools
{
    /// <summary>
    /// What every read tool of the notes has in common (TOOL-01, CLAUDE.md rule 6): the answer <c>ai_off</c> when the person switched their AI off, and the shape a notebook takes when its inside must not be handed to an AI.
    /// Whose a notebook is stays the one rule of <see cref="JuNotes.Frontend.Service.Library.LibraryAccess"/>; nothing here reads a row of its own.
    /// </summary>
    internal static class ToolRules
    {
        public const int PageLimit = 100;

        /// <summary><c>ai_off</c> when the person's AI is off (the same code the hub calls answer), else null.</summary>
        public static async ValueTask<Error?> OffAsync(AiSwitch ai, Guid person, CancellationToken ct) => await ai.IsOnAsync(person, ct) ? null : AiCodes.OffError();

        public static int Limit(int? asked, int standard, int most) => Math.Clamp(asked ?? standard, 1, most);

        /// <summary>The id of a cursor made by <see cref="Cursor.Encode(Guid)"/>; null with no cursor; an error when it is not one of ours.</summary>
        public static Error? ReadCursor(string? cursor, out Guid? after)
        {
            after = null;
            if (string.IsNullOrEmpty(cursor))
            {
                return null;
            }

            if (!Cursor.TryDecode(cursor, out var id))
            {
                return Error.Invalid("bad_cursor", "That is not a cursor of this tool: pass the next value of the previous page, or leave it out.");
            }

            after = id;
            return null;
        }
    }

    /// <summary>The words of a notebook that a tool may always say: its id and title, and why nothing more (children_data: marked as holding data about children; locked: locked on the iPad).</summary>
    public sealed record NotebookStub(Guid Id, string Title, bool ChildrenData = false, bool Locked = false);
}
