using Base.Ui;
using JuNotes.Frontend.Service.Library;

namespace JuNotes.Frontend.Pages.Library
{
    /// <summary>
    /// The document view of a notebook over the whole window (the outline and the page pictures beside it, on a phone the outline as a sheet from below). Close leads to the notebook at the page it was opened at.
    /// A whiteboard, a locked and an empty notebook have no such view and lead to the notebook. Own or shared now; any other is a 404.
    /// </summary>
    [Page("/notebooks/{id:guid}/full", Perm.Read)]
    [Budget(Calls = 1, Trips = 3, Kb = 100)]   // an Execute service reaches the database through the app's readers (PERF-02)
    internal sealed class NotebookFullPage(ReadNotebook read) : Page
    {
        private NotebookView? _view;

        public override async ValueTask Load(PageContext c)
        {
            var id = c.RouteGuid("id") ?? Guid.Empty;
            var asked = c.QueryInt("page");
            var result = await c.Run(read, new NotebookQuery(id, null, asked));
            if (!result.Ok) { c.Fail(result.Error!); return; }
            _view = result.Value;
            if (_view.Reading is not { } reading)
            {
                c.Redirect("/notebooks/" + id.ToString("D"));
            }
            else if (asked is null && reading.Current > 1)
            {
                c.Redirect(NotebookLinks.Full(id, reading.Current, _view.Total));
            }
        }

        public override void Define(PageBody page)
        {
            if (_view is not { Reading: { } reading } view)
            {
                return;
            }

            page.TitleOf(view.Card.Title).Back(NotebookLinks.View(view.Card.Id, reading.Current, view.Total));
            page.Add(new NotebookDocument(view, reading, true));
        }
    }
}
