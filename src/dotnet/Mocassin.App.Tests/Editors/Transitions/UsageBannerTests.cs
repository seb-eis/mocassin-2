// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the usage-banner correction: a standalone "Show usages" action must make the dependents banner visible
/// without first attempting a blocked delete.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class UsageBannerTests
{
    [Fact]
    public async Task StandaloneShowUsagesMakesTheBannerVisible()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = new StateChangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.StateChanges, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var change = entry.Project.StateChanges.Single(candidate => candidate.Name == "O -> vacancy");
                    Assert.True(editor.RequestSelection(change.Id.Value));
                    Assert.False(editor.HasBlockedDelete);

                    editor.ShowUsagesCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    Assert.True(editor.HasSelectedUsages);
                    Assert.True(editor.IsUsageBannerVisible);
                    var dependents = view.GetVisualDescendants().OfType<ItemsControl>()
                        .SingleOrDefault(control => AutomationProperties.GetName(control)
                            == "Blocked-delete dependents");
                    Assert.NotNull(dependents);
                    Assert.True(dependents!.IsEffectivelyVisible);
                }
                finally
                {
                    window.Close();
                }
            });
    }
}
