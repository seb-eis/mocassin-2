// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Consoles;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Templates;
using Mocassin.Packages.Projects.Validation;

namespace Mocassin.App.Tests.Views;

/// <summary>
/// Pins the Validation console shared Message/Path column balance and header-to-row alignment at two widths.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ProblemsLayoutTests
{
    [Theory]
    [InlineData(1280, 800)]
    [InlineData(900, 600)]
    public Task HeaderAndRowCellsShareTheColumnPolicyAtBothWidths(double width, double height) =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Width = width;
                window.Height = height;
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var session = CreateDiagnosticSession();
                    shell.Workspace.Add(new ProjectWorkspaceEntry(session));
                    var problems = shell.Console.Channels.OfType<ProblemsChannelViewModel>().Single();
                    shell.Console.ActiveChannel = problems;
                    HeadlessSession.Pump(window);
                    HeadlessSession.Pump(window);

                    var view = window.GetVisualDescendants().OfType<ProblemsView>().Single();
                    var headerCells = view.Header.Children.OfType<TextBlock>()
                        .OrderBy(Grid.GetColumn)
                        .ToArray();
                    var list = view.EntriesList;
                    var row = list.GetVisualDescendants().OfType<ListBoxItem>().First();
                    var rowGrid = row.GetVisualDescendants().OfType<Grid>()
                        .First(grid => grid.ColumnDefinitions.Count == 5);
                    var rowCells = rowGrid.Children.OfType<TextBlock>()
                        .OrderBy(Grid.GetColumn)
                        .ToArray();
                    Assert.Equal(5, headerCells.Length);
                    Assert.Equal(5, rowCells.Length);
                    Assert.Equal(5, view.Header.ColumnDefinitions.Count);
                    Assert.Equal(5, rowGrid.ColumnDefinitions.Count);

                    for (var index = 0; index < 5; index++)
                    {
                        Assert.Equal(
                            view.Header.ColumnDefinitions[index].Width,
                            rowGrid.ColumnDefinitions[index].Width);
                        var headerLeft = Translate(headerCells[index], new Point(0, 0), window).X;
                        var rowLeft = Translate(rowCells[index], new Point(0, 0), window).X;
                        Assert.InRange(Math.Abs(headerLeft - rowLeft), 0d, 1d);
                        Assert.InRange(
                            Math.Abs(headerCells[index].Bounds.Width - rowCells[index].Bounds.Width),
                            0d,
                            1d);
                    }

                    Assert.InRange(
                        Math.Abs(headerCells[2].Bounds.Width - headerCells[3].Bounds.Width),
                        0d,
                        1d);
                    Assert.InRange(
                        Math.Abs(rowCells[2].Bounds.Width - rowCells[3].Bounds.Width),
                        0d,
                        1d);
                    if (width >= 1280)
                    {
                        Assert.True(
                            rowCells[3].Bounds.Width > 150d,
                            $"The path column is still too narrow ({rowCells[3].Bounds.Width:F1}).");
                    }

                    var listRight = Translate(
                        list,
                        new Point(list.Bounds.Width, 0),
                        window).X;
                    var gutter = Application.Current!.Resources.TryGetResource(
                        "Mocassin.ScrollGutterRight",
                        null,
                        out var gutterValue) && gutterValue is Thickness thickness
                        ? thickness.Right
                        : 20d;
                    var rowRight = Translate(
                        rowGrid,
                        new Point(rowGrid.Bounds.Width, 0),
                        window).X;
                    Assert.True(
                        rowRight <= listRight - gutter + 2d,
                        $"Row content ({rowRight:F1}) reaches under the scrollbar (list right {listRight:F1}).");
                }
                finally
                {
                    window.Close();
                }
            });

    private static Point Translate(Avalonia.Visual visual, Point point, Avalonia.Visual relativeTo) =>
        visual.TranslatePoint(point, relativeTo)
        ?? throw new InvalidOperationException("The control is not attached to the window.");

    private static ProjectSession CreateDiagnosticSession()
    {
        var time = new ManualTimeProvider();
        var project = ProjectTemplateFactory.CreateProject(
            ProjectTemplateKind.Blank,
            "Diagnostics",
            time.GetUtcNow());
        var diagnostics = ImmutableArray.Create(
            new Diagnostic(
                "PROJ001",
                DiagnosticSeverity.Error,
                "Loaded project error with a long message that exercises the flexible message column.",
                new ModelPath("project", project.Metadata.ProjectId, "metadata.name")));
        return ProjectSession.CreateFromLoad(
            new ProjectLoadResult(project, diagnostics),
            "/tmp/problems-layout-diagnostics.mocprj",
            null,
            isReadOnly: false,
            lockPath: null,
            new ProjectValidationPipeline(),
            time);
    }
}
