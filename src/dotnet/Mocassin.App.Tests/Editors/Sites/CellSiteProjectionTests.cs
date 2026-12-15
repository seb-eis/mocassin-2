// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Sites;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Tests.Editors.Sites;

/// <summary>
/// Pins the 2D P1 site projection control: realized point positions, plane and site updates, orbit emphasis, and
/// the projection help text refresh.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CellSiteProjectionTests
{
    [Fact]
    public Task TheProjectionRendersPointsAndRefreshesOnPlaneAndSiteChanges() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new SitesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new StructurePreviewService(),
                    new StructureValidator());
                var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
                Assert.True(editor.RequestSelection(site.Id.Value));
                var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
                var control = new CellSiteProjectionControl { DataContext = detail };
                var window = new Window { Width = 300, Height = 300, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var dots = control.Children.OfType<Ellipse>().ToArray();
                    Assert.Equal(detail.ProjectionPoints.Count, dots.Length);
                    var coordinates = dots
                        .Select(dot => (Canvas.GetLeft(dot), Canvas.GetTop(dot)))
                        .ToArray();
                    Assert.True(
                        coordinates.Distinct().Count() > 1,
                        "All projection dots are positioned at the same upper-left point.");
                    for (var index = 0; index < dots.Length; index++)
                    {
                        Assert.InRange(Canvas.GetLeft(dots[index]), 0d, 300d - dots[index].Width);
                        Assert.InRange(Canvas.GetTop(dots[index]), 0d, 300d - dots[index].Height);
                    }

                    var firstOrbit = detail.ProjectionPoints
                        .Where(static point => point.IsSelectedOrbit)
                        .Select(static point => point.P)
                        .ToArray();
                    Assert.NotEmpty(firstOrbit);
                    var firstHelp = AutomationProperties.GetHelpText(control);
                    Assert.Contains("plane a–b", firstHelp, StringComparison.Ordinal);
                    Assert.Contains($"{detail.ProjectionPoints.Count} point(s)", firstHelp, StringComparison.Ordinal);

                    var beforePlane = detail.ProjectionPoints
                        .Select(point => (point.X, point.Y))
                        .ToArray();
                    detail.SelectedPlane = "a–c";
                    HeadlessSession.Pump(window);
                    var afterPlane = detail.ProjectionPoints
                        .Select(point => (point.X, point.Y))
                        .ToArray();
                    Assert.NotEqual(beforePlane, afterPlane);
                    Assert.Contains("plane a–c", AutomationProperties.GetHelpText(control), StringComparison.Ordinal);

                    var pointCountBefore = detail.ProjectionPoints.Count;
                    detail.ProjectionPoints.Add(new SiteProjectionPointViewModel(999, 24d, 24d, IsSelectedOrbit: true));
                    HeadlessSession.Pump(window);
                    Assert.Contains(
                        $"{pointCountBefore + 1} point(s)",
                        AutomationProperties.GetHelpText(control),
                        StringComparison.Ordinal);
                    Assert.Equal(pointCountBefore + 1, control.Children.Count);
                    detail.ProjectionPoints.RemoveAt(pointCountBefore);
                    HeadlessSession.Pump(window);
                    Assert.Contains(
                        $"{pointCountBefore} point(s)",
                        AutomationProperties.GetHelpText(control),
                        StringComparison.Ordinal);

                    CellSiteDetailViewModel? otherDetail = null;
                    foreach (var candidate in entry.Project.Structure.Sites)
                    {
                        if (candidate.Id == site.Id)
                        {
                            continue;
                        }

                        Assert.True(editor.RequestSelection(candidate.Id.Value));
                        var candidateDetail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
                        var orbit = candidateDetail.ProjectionPoints
                            .Where(static point => point.IsSelectedOrbit)
                            .Select(static point => point.P)
                            .ToArray();
                        if (!orbit.SequenceEqual(firstOrbit))
                        {
                            otherDetail = candidateDetail;
                            break;
                        }
                    }

                    Assert.NotNull(otherDetail);
                    control.DataContext = otherDetail;
                    HeadlessSession.Pump(window);
                    var otherDots = control.Children.OfType<Ellipse>().ToArray();
                    Assert.Equal(otherDetail!.ProjectionPoints.Count, otherDots.Length);
                    var otherOrbit = otherDetail.ProjectionPoints
                        .Where(static point => point.IsSelectedOrbit)
                        .Select(static point => point.P)
                        .ToArray();
                    Assert.NotEqual(firstOrbit, otherOrbit);
                    var selectedWidths = otherDots
                        .Where((_, index) => otherDetail.ProjectionPoints[index].IsSelectedOrbit)
                        .Select(dot => dot.Width)
                        .Distinct()
                        .ToArray();
                    var otherWidths = otherDots
                        .Where((_, index) => !otherDetail.ProjectionPoints[index].IsSelectedOrbit)
                        .Select(dot => dot.Width)
                        .Distinct()
                        .ToArray();
                    Assert.Equal([10d], selectedWidths);
                    Assert.Equal([6d], otherWidths);
                    Assert.Contains(
                        $"{otherDetail.ProjectionPoints.Count} point(s)",
                        AutomationProperties.GetHelpText(control),
                        StringComparison.Ordinal);
                    Assert.Contains(
                        $"{otherOrbit.Length} selected-orbit point(s)",
                        AutomationProperties.GetHelpText(control),
                        StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ANewSiteWithAnUnavailableCandidatePreviewKeepsNoSelectedOrbit() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new SitesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new StructurePreviewService(),
                    new StructureValidator());
                editor.AddCommand.Execute(null);
                var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
                detail.Name = string.Empty;

                Assert.True(detail.IsNew);
                Assert.NotEmpty(detail.ProjectionPoints);
                Assert.DoesNotContain(detail.ProjectionPoints, static point => point.IsSelectedOrbit);
            });
}
