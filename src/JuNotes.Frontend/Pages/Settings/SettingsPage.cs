using Base.Service;
using Base.Ui;

namespace JuNotes.Frontend.Pages.Settings
{
    /// <summary>
    /// The settings of the app (the foot of the menu, the way back of every settings page): the areas the person may open, on every width. The base leaves this page to the app; without it a phone has no way to an area.
    /// </summary>
    [Budget(Calls = 1, Trips = 1)]
    [Page("/settings", Permissions.Session)]
    internal sealed class SettingsPage : Page
    {
        public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

        public override void Define(PageBody page) => page.Title("settings.title").Add(new SettingsLayout(null));
    }
}
