// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Dialogs;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Parameterization;
using Mocassin.App.Views.Editors.Matrix;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins workspace accessibility: control names, text/status not colour-only, table one-tab-stop path to actions and
/// detail, keyboard-complete section selector/matrix/filters, rebase focus/escape/enter/restore, no generic tooltips,
/// and narrow containment.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceAccessibilityTests
{
    [Fact]
    public Task EveryInteractiveControlHasNameAndStateIsTextNotColourOnly() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var fixture = await BuildShellWithWorkspaceAsync();
                await using var host = fixture.Disposable;
                var window = fixture.Window;
                var workspace = fixture.Workspace;
                var detail = fixture.Detail;
                try
                {
                    var documentView = window.GetVisualDescendants().OfType<ModelEditorDocumentView>().Single();
                    foreach (var section in detail.Sections.ToArray())
                    {
                        detail.SelectSection(section.Kind);
                        HeadlessSession.Pump(window);
                        var controls = documentView.GetVisualDescendants()
                            .OfType<Control>()
                            .Where(control => control.IsEffectivelyVisible &&
                                control is Button or CheckBox or ComboBox or TextBox or ListBox)
                            .ToArray();
                        Assert.NotEmpty(controls);
                        Assert.All(controls, control =>
                        {
                            var name = AutomationProperties.GetName(control);
                            Assert.False(string.IsNullOrWhiteSpace(name),
                                $"Control {control.GetType().Name} in {section.Label} has no accessible name.");
                        });
                    }

                    detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
                    HeadlessSession.Pump(window);
                    Assert.Equal("Current", workspace.Table.Rows[0].Cells[1].Text);
                    Assert.NotEqual(default, workspace.Table.Rows[0].Cells[1].Tone);
                    Assert.Contains(detail.SiteEnergies.Table.Columns, column => column.Header == "Explicit");
                    Assert.Contains("Explicit", detail.SiteEnergies.Table.Columns.Single(column => column.Header == "Explicit").Header, StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task TemplateTableIsOneTabStopWithHomeTabPathToActionsAndDetail() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                using var workspace = ParameterizationTestSupport.Create(entry);
                await ParameterizationTestSupport.CompileAsync(workspace);
                var template = Assert.Single(entry.Project.Parameterizations);
                workspace.RequestSelection(template.Id.Value);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.ParameterizationWorkspaceEditor, workspace);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1100, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var surface = view.Table;
                    Assert.All(surface.Rows.GetVisualDescendants().OfType<ListBoxItem>(), item => Assert.False(item.IsTabStop));
                    surface.Rows.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(surface.Rows.IsKeyboardFocusWithin);
                    window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                    HeadlessSession.Pump(window);
                    Assert.Contains(window.FocusManager?.GetFocusedElement(), view.ActionButtons);

                    var reachedDetail = false;
                    for (var attempt = 0; attempt <= view.ActionButtons.Count + 3; attempt++)
                    {
                        var focused = window.FocusManager?.GetFocusedElement() as Control;
                        if (focused is not null && (ReferenceEquals(focused, view.Detail) ||
                            focused.GetVisualAncestors().Contains(view.Detail)))
                        {
                            reachedDetail = true;
                            break;
                        }

                        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
                        HeadlessSession.Pump(window);
                    }

                    Assert.True(reachedDetail, "The action row did not lead to the detail pane.");
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SectionSelectorMatricesAndFiltersAreKeyboardComplete() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                using var workspace = ParameterizationTestSupport.Create(entry);
                await ParameterizationTestSupport.CompileAsync(workspace);
                var template = Assert.Single(entry.Project.Parameterizations);
                var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
                var view = new ParameterizationTemplateDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var sections = view.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "sections");
                    Assert.True(sections.Focusable);
                    sections.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(ParameterizationSectionKind.StablePairs, detail.SelectedSectionKind);

                    detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
                    HeadlessSession.Pump(window);
                    var matrix = view.GetVisualDescendants().OfType<MatrixControl>().Single();
                    Assert.True(matrix.Focusable);
                    var before = detail.SiteEnergies.Matrix.Matrix.ActiveCell;
                    matrix.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    Assert.NotEqual(before, detail.SiteEnergies.Matrix.Matrix.ActiveCell);
                    Assert.NotEqual(before.Column, detail.SiteEnergies.Matrix.Matrix.ActiveCell.Column);

                    var siteFilter = view.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Site-name filter");
                    var stabilityFilter = view.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => AutomationProperties.GetName(combo) == "Site stability filter");
                    Assert.True(siteFilter.Focusable);
                    Assert.True(stabilityFilter.Focusable);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task RebaseDialogFocusEscapeEnterAndFocusRestore() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var temp = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var previous = window.GetVisualDescendants().OfType<Button>()
                        .First(button => button.Focusable && button.IsEffectivelyVisible);
                    previous.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(previous.IsFocused);
                    var request = CreateCancelRequest();
                    var dialogs = host.Services.GetRequiredService<IDialogService>();

                    var pending = dialogs.ShowRebaseAsync(request);
                    HeadlessSession.Pump(window);
                    var cancel = window.GetVisualDescendants().OfType<Button>().Single(button => button.IsCancel);
                    Assert.Same(cancel, window.FocusManager?.GetFocusedElement());
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);

                    Assert.Null(await pending);
                    Assert.Same(previous, window.FocusManager?.GetFocusedElement());
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task NoGenericTooltipsAreAttachedToWorkspaceControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                using var workspace = ParameterizationTestSupport.Create(entry);
                await ParameterizationTestSupport.CompileAsync(workspace);
                var template = Assert.Single(entry.Project.Parameterizations);
                var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
                var view = new ParameterizationTemplateDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    foreach (var section in detail.Sections.ToArray())
                    {
                        detail.SelectSection(section.Kind);
                        HeadlessSession.Pump(window);
                        var controls = view.GetVisualDescendants()
                            .OfType<Control>()
                            .Where(control => control is Button or CheckBox or ComboBox or ListBox or TextBox or GridSplitter);
                        Assert.All(controls, control => Assert.Null(ToolTip.GetTip(control)));
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task NarrowWidthsKeepFiltersCardsAndDialogContained() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                using var workspace = ParameterizationTestSupport.Create(entry);
                await ParameterizationTestSupport.CompileAsync(workspace);
                var template = Assert.Single(entry.Project.Parameterizations);
                var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
                var view = new ParameterizationTemplateDetailView { DataContext = detail };
                var window = new Window { Width = 510, Height = 760, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                        .Single(candidate => candidate.Name == "detailScroll");
                    Assert.Contains("scroll-gutter-right", scroll.Classes);
                    Assert.InRange(scroll.Bounds.Width, 1d, 510d);
                    Assert.True(scroll.Viewport.Width > 0d);
                    var scrollableContent = view.GetVisualDescendants().OfType<Border>()
                        .Any(border => border.IsEffectivelyVisible && border.Bounds.Width > 0d);
                    Assert.True(scrollableContent);

                    var request = CreateCancelRequest();
                    var dialog = new RebaseDialogViewModel(request);
                    var dialogView = new RebaseDialogView { DataContext = dialog };
                    var dialogWindow = new Window { Width = 510, Height = 700, Content = dialogView };
                    dialogWindow.Show();
                    HeadlessSession.Pump(dialogWindow);
                    try
                    {
                        var dialogScroll = dialogView.GetVisualDescendants().OfType<ScrollViewer>().First(scroll => scroll.IsEffectivelyVisible);
                        Assert.InRange(dialogScroll.Bounds.Width, 1d, 510d);
                        Assert.True(dialogView.GetVisualDescendants().OfType<Button>().Single(button => button.IsCancel).IsEffectivelyVisible);
                    }
                    finally
                    {
                        dialogWindow.Close();
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    private static RebaseDialogRequest CreateCancelRequest()
    {
        var template = new ParameterizationTemplate(
            ParameterizationId.New(),
            "Accessibility template",
            new string('a', 64),
            DateTimeOffset.UnixEpoch,
            siteEnergies:
            [
                new SiteEnergyValue(
                    CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06")),
                    ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f01")),
                    new EnergyEv(0.1)),
            ]);
        var diff = new ParameterizationDiff(
            template.ModelSignature,
            new string('b', 64),
            [],
            [],
            [],
            []);
        return new RebaseDialogRequest(
            template.Name,
            template.ModelSignature,
            new string('b', 64),
            diff,
            options => new ParameterizationRebaseResult(
                template with { ModelSignature = new string('b', 64) },
                new ParameterizationRebaseReport(options.Strategy, diff, 0, 0, 0, 0, 0),
                [
                    new Diagnostic(
                        ParameterizationDiagnosticCodes.RebaseReport,
                        DiagnosticSeverity.Info,
                        "Rebase report.",
                        new ModelPath("parameterization", template.Id.Value, "modelSignature")),
                ]),
            CanConfirm: true);
    }

    private static async Task<ShellWorkspaceFixture> BuildShellWithWorkspaceAsync()
    {
        var temp = new TempWorkspace();
        var host = AppHost.Build(new AppStartupOptions { DataDirectory = temp.Path });
        var window = host.Services.GetRequiredService<ShellWindow>();
        window.Show();
        HeadlessSession.Pump(window);
        var shell = Assert.IsType<ShellViewModel>(window.DataContext);
        var entry = await ProjectFixtures.LoadCeriaAsync();
        shell.Workspace.Add(entry);
        HeadlessSession.Pump(window);
        Assert.True(await shell.Navigation.NavigateToAsync(
            new ModelPath(ModelEditorDomains.Parameterization, Guid.Empty),
            NavigationIntent.Activate));
        var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
        var workspace = Assert.IsType<ParameterizationWorkspaceEditorViewModel>(document.Editor);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        workspace.RequestSelection(template.Id.Value);
        HeadlessSession.Pump(window);
        var detail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspace.Detail);
        return new ShellWorkspaceFixture(
            new DisposableHost(host, temp, window),
            window,
            shell,
            workspace,
            detail);
    }

    private sealed record ShellWorkspaceFixture(
        IAsyncDisposable Disposable,
        ShellWindow Window,
        ShellViewModel Shell,
        ParameterizationWorkspaceEditorViewModel Workspace,
        ParameterizationTemplateDetailViewModel Detail);

    private sealed class DisposableHost : IAsyncDisposable
    {
        private readonly object host;
        private readonly TempWorkspace temp;
        private readonly ShellWindow window;

        public DisposableHost(object host, TempWorkspace temp, ShellWindow window)
        {
            this.host = host;
            this.temp = temp;
            this.window = window;
        }

        public ValueTask DisposeAsync()
        {
            window.Close();
            if (host is IDisposable disposable)
            {
                disposable.Dispose();
            }

            temp.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
