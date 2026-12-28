// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Symmetry;
using Mocassin.Packages.Projects;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Tests.Editors.Sites;

/// <summary>
/// Pins the site table and P1 preview: candidate overlap refusal (m-14), preview-index equality, no operation
/// label, deterministic projection, dependency-aware deletion (D-2), stability warnings, and read-only.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CellSiteEditorTests
{
    [Fact]
    public async Task TheTableAndP1PreviewMatchTheEngineData()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        var preview = new StructurePreviewService().TryCreatePreview(entry.Project.Structure, 1, 1, 1, out _)!;
        var index = entry.Project.Structure.Sites.IndexOf(site);
        var orbit = preview.Orbits[index];

        Assert.True(detail.ShowP1Preview);
        Assert.Equal(orbit.Positions.Length, detail.OrbitSize);
        Assert.Equal(orbit.Multiplicity, detail.Multiplicity);
        Assert.Equal(orbit.Positions.Length, detail.OrbitRows.Count);
        for (var member = 0; member < orbit.Positions.Length; member++)
        {
            var row = detail.OrbitRows[member];
            var p = orbit.PositionIndices[member];
            Assert.Equal(p, row.P);
            Assert.Equal(preview.PositionList[p].OrbitMemberIndex, row.OrbitMemberIndex);
        }

        Assert.Equal(preview.PositionList.Length, detail.WholeStructureRows.Count);
        for (var p = 0; p < preview.PositionList.Length; p++)
        {
            Assert.Equal(p, detail.WholeStructureRows[p].P);
        }

        Assert.DoesNotContain(
            typeof(SiteOrbitRowViewModel).GetProperties(),
            property => property.Name.Contains("Operation", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(SiteWholeStructureRowViewModel).GetProperties(),
            property => property.Name.Contains("Operation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TheEmbeddedPreviewIsDeterministicAndFollowsTheOrientation()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var first = CreateEditor(entry);
        using var second = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
        first.RequestSelection(site.Id.Value);
        second.RequestSelection(site.Id.Value);
        var firstDetail = Assert.IsType<CellSiteDetailViewModel>(first.Detail);
        var secondDetail = Assert.IsType<CellSiteDetailViewModel>(second.Detail);

        Assert.NotNull(firstDetail.EmbeddedViewer.Result);
        Assert.NotNull(secondDetail.EmbeddedViewer.Result);
        Assert.Equal(
            firstDetail.EmbeddedViewer.Result!.Statistics.Atoms,
            secondDetail.EmbeddedViewer.Result!.Statistics.Atoms);
        Assert.True(firstDetail.EmbeddedViewer.Result.Statistics.Atoms > 0);
        firstDetail.EmbeddedViewer.SelectedOrientation = "a–c";
        secondDetail.EmbeddedViewer.SelectedOrientation = "a–c";
        Assert.Equal(
            firstDetail.EmbeddedViewer.Camera.Position,
            secondDetail.EmbeddedViewer.Camera.Position);
        Assert.True(firstDetail.EmbeddedViewer.HasScene);
    }

    [Fact]
    public async Task DuplicateCreatesACopyAsOneUndoEntryAndFlagsTheOverlapUntilMoved()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var p1 = new SpaceGroupRef(1, AxisSetting.None, OriginChoice.None);
        var cell = new Mocassin.Core.Model.CellParameters(
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.AngleDegrees(90d),
            new Mocassin.Core.Units.AngleDegrees(90d),
            new Mocassin.Core.Units.AngleDegrees(90d));
        var set = entry.Project.Model.ParticleSets[0];
        var source = new CellSite(
            CellSiteId.New(),
            "S0",
            new Mocassin.Core.Geometry.Fractional3(0.1, 0.2, 0.3),
            set.Id,
            SiteStability.Stable);
        var structure = entry.Project.Structure with
        {
            SpaceGroup = p1,
            Cell = cell,
            Sites = [source],
            DummyPositions = [],
        };
        var model = new Mocassin.Core.Model.ModelDefinition
        {
            Particles = entry.Project.Model.Particles,
            ParticleSets = entry.Project.Model.ParticleSets,
            Structure = structure,
        };
        var session = ProjectSession.CreateStandalone(entry.Project with { Model = model }, "duplicate-site.mocprj");
        using var editor = CreateEditor(session);
        Assert.True(editor.RequestSelection(source.Id.Value));
        var undoDepth = session.Document.UndoStack.Length;

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(2, session.Project.Structure.Sites.Length);
        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
        var copy = session.Project.Structure.Sites.Single(site => site.Id != source.Id);
        Assert.Equal("S0 copy", copy.Name);
        Assert.Equal(source.Fractional, copy.Fractional);
        Assert.Equal(source.Stability, copy.Stability);
        Assert.Equal(source.ParticleSetId, copy.ParticleSetId);
        Assert.Equal(copy.Id.Value, editor.Table.SelectedRow?.ObjectId);
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        Assert.True(detail.HasOverlap);
        Assert.Contains("STR007", detail.DiagnosticsText, StringComparison.Ordinal);
        Assert.False(detail.CanApply);

        detail.FieldA = "0.6";
        Assert.False(detail.HasOverlap);
        Assert.True(detail.CanApply);
        Assert.Equal(source.Fractional, session.Project.Find(source.Id)!.Fractional);
    }

    [Fact]
    public async Task AnOverlappingCandidateIsShownAndRefused()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var transitionSite = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O transition");
        Assert.True(editor.RequestSelection(transitionSite.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        var original = entry.Session.Project.Structure.Sites.Length;

        detail.FieldA = "0.25";
        detail.FieldB = "0.25";
        detail.FieldC = "0.25";

        Assert.True(detail.HasOverlap);
        Assert.True(detail.HasCandidateErrors);
        Assert.False(detail.CanApply);
        Assert.Contains("STR007", detail.DiagnosticsText, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Equal(original, entry.Session.Project.Structure.Sites.Length);
    }

    [Fact]
    public async Task TheProductionDebouncedFormRefusesAnOverlapBeforeThePreviewRuns()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clock = new ManualTimeProvider();
        using var editor = new SitesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new StructurePreviewService(),
            new StructureValidator(),
            clock,
            new InlineUiDispatcher());
        var transitionSite = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O transition");
        Assert.True(editor.RequestSelection(transitionSite.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        var originalSites = entry.Session.Project.Structure.Sites.Length;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.FieldA = "0.25";
        detail.FieldB = "0.25";
        detail.FieldC = "0.25";

        // The 250 ms preview has not run: Apply must not stay enabled from a stale preview.
        Assert.False(detail.CanApply);
        Assert.False(detail.ApplyCommand.CanExecute(null));

        // The production commit path validates synchronously even when a caller forces it before the debounce.
        var result = detail.Commit();
        Assert.Equal(EditApplyOutcome.Rejected, result.Outcome);
        Assert.True(detail.HasOverlap);
        Assert.True(detail.HasCandidateErrors);
        Assert.Contains("STR007", detail.DiagnosticsText, StringComparison.Ordinal);
        Assert.Equal(originalSites, entry.Session.Project.Structure.Sites.Length);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        var committed = entry.Session.Project.Find(transitionSite.Id);
        Assert.NotNull(committed);
        Assert.Equal(transitionSite.Fractional, committed.Fractional);

        clock.Advance(TimeSpan.FromMilliseconds(250));
        Assert.True(detail.HasOverlap);
        Assert.False(detail.CanApply);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task DisposingTheSitesEditorCancelsThePendingPreview()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var clock = new ManualTimeProvider();
        var dispatcher = new RecordingUiDispatcher();
        var editor = new SitesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new StructurePreviewService(),
            new StructureValidator(),
            clock,
            dispatcher);
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        var posts = dispatcher.InvokeCount;

        detail.FieldA = "0.11";
        editor.Dispose();
        clock.Advance(TimeSpan.FromMilliseconds(250));

        Assert.Equal(posts, dispatcher.InvokeCount);
    }

    [Fact]
    public async Task TheSiteTableEnablesMultiSelectAndBulkDeleteIsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var p1 = new SpaceGroupRef(1, AxisSetting.None, OriginChoice.None);
        var cell = new Mocassin.Core.Model.CellParameters(
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.AngleDegrees(90d),
            new Mocassin.Core.Units.AngleDegrees(90d),
            new Mocassin.Core.Units.AngleDegrees(90d));
        var set = entry.Project.Model.ParticleSets[0];
        var sites = new[] { ("S0", 0.1d), ("S1", 0.2d), ("S2", 0.3d) }
            .Select(item => new CellSite(
                CellSiteId.New(),
                item.Item1,
                new Mocassin.Core.Geometry.Fractional3(item.Item2, 0.13, 0.27),
                set.Id,
                SiteStability.Stable))
            .ToImmutableArray();
        var structure = entry.Project.Structure with
        {
            SpaceGroup = p1,
            Cell = cell,
            Sites = sites,
            DummyPositions = [],
        };
        var model = new Mocassin.Core.Model.ModelDefinition
        {
            Particles = entry.Project.Model.Particles,
            ParticleSets = entry.Project.Model.ParticleSets,
            Structure = structure,
        };
        var project = entry.Project with { Model = model };
        var session = ProjectSession.CreateStandalone(project, "multi-select-sites.mocprj");
        using var editor = CreateEditor(session);

        Assert.True(editor.Table.IsMultiSelectEnabled);
        Assert.Equal(3, editor.Table.TotalCount);
        editor.Table.UpdateSelection(editor.Table.Rows.Take(2));
        Assert.Equal(2, editor.Table.SelectedRows.Count);
        Assert.True(editor.RemoveCommand.CanExecute(null));
        var undoDepth = session.Document.UndoStack.Length;

        editor.RemoveCommand.Execute(null);

        Assert.Single(session.Project.Structure.Sites);
        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task AddAndRemoveASiteAreUndoable()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var original = entry.Session.Project.Structure.Sites.Length;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        Assert.True(detail.IsNew);
        detail.Name = "Interstitial";
        detail.FieldA = "0.123";
        detail.FieldB = "0.234";
        detail.FieldC = "0.345";
        detail.ParticleSetPicker.Selected = detail.ParticleSetPicker.FilteredOptions[0];
        Assert.True(detail.CanApply);
        detail.ApplyCommand.Execute(null);

        Assert.Equal(original + 1, entry.Session.Project.Structure.Sites.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.NotNull(editor.Table.SelectedRow);
        Assert.Equal("Interstitial", entry.Session.Project.Structure.Sites
            .Single(site => site.Id.Value == editor.Table.SelectedRow!.ObjectId).Name);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(original, entry.Session.Project.Structure.Sites.Length);
    }

    [Fact]
    public async Task OneThousandSitesVirtualizeAndTheLastRowIsSelectable()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var p1 = new SpaceGroupRef(1, AxisSetting.None, OriginChoice.None);
        var cell = new Mocassin.Core.Model.CellParameters(
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.AngleDegrees(90d),
            new Mocassin.Core.Units.AngleDegrees(90d),
            new Mocassin.Core.Units.AngleDegrees(90d));
        var set = entry.Project.Model.ParticleSets[0];
        var sites = Enumerable.Range(0, 1_000)
            .Select(index => new CellSite(
                CellSiteId.New(),
                $"S{index}",
                new Mocassin.Core.Geometry.Fractional3((index + 0.5) / 1_000d, 0.13, 0.27),
                set.Id,
                SiteStability.Stable))
            .ToImmutableArray();
        var structure = entry.Project.Structure with
        {
            SpaceGroup = p1,
            Cell = cell,
            Sites = sites,
            DummyPositions = [],
        };
        var project = entry.Project with { Model = entry.Project.Model with { Structure = structure } };
        var session = ProjectSession.CreateStandalone(project, "thousand-sites.mocprj");

        await HeadlessSession.DispatchAsync(
            () =>
            {
                using var editor = CreateEditor(session);
                var surface = new ModelTableSurface { DataContext = editor };
                var window = new Window { Width = 900, Height = 360, Content = surface };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(1_000, editor.Table.TotalCount);
                    var realized = surface.Rows.GetVisualDescendants().OfType<ListBoxItem>().Count();
                    Assert.InRange(realized, 1, 999);
                    var last = sites[^1];
                    Assert.True(editor.RequestSelection(last.Id.Value));
                    HeadlessSession.Pump(window);
                    surface.Rows.ScrollIntoView(editor.Table.SelectedRow!);
                    HeadlessSession.Pump(window);
                    Assert.Equal(last.Id.Value, editor.Table.SelectedRow?.ObjectId);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task APreviewOfMoreThanOneThousandPositionsIsVirtualized()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var pMinus1 = new SpaceGroupRef(2, AxisSetting.None, OriginChoice.None);
        var cell = new Mocassin.Core.Model.CellParameters(
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.LengthAngstrom(5d),
            new Mocassin.Core.Units.AngleDegrees(80d),
            new Mocassin.Core.Units.AngleDegrees(70d),
            new Mocassin.Core.Units.AngleDegrees(75d));
        var set = entry.Project.Model.ParticleSets[0];
        var sites = Enumerable.Range(0, 1_000)
            .Select(index => new CellSite(
                CellSiteId.New(),
                $"S{index}",
                new Mocassin.Core.Geometry.Fractional3(0.0001 + (index / 2_000d), 0.13, 0.27),
                set.Id,
                SiteStability.Stable))
            .ToImmutableArray();
        var structure = entry.Project.Structure with
        {
            SpaceGroup = pMinus1,
            Cell = cell,
            Sites = sites,
            DummyPositions = [],
        };
        var project = entry.Project with { Model = entry.Project.Model with { Structure = structure } };
        var session = ProjectSession.CreateStandalone(project, "large-p1.mocprj");

        await HeadlessSession.DispatchAsync(
            () =>
            {
                var editor = CreateEditor(session);
                Assert.True(editor.RequestSelection(sites[0].Id.Value));
                var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
                Assert.True(detail.WholeStructureRows.Count > 1_000);

                var view = new CellSiteDetailView { DataContext = detail };
                var window = new Window { Width = 1000, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var list = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "P1 whole-structure rows");
                    Assert.Equal(detail.WholeStructureRows.Count, list.ItemCount);
                    Assert.InRange(
                        list.GetVisualDescendants().OfType<ListBoxItem>().Count(),
                        1,
                        detail.WholeStructureRows.Count - 1);
                }
                finally
                {
                    window.Close();
                    editor.Dispose();
                }
            });
    }

    [Fact]
    public async Task TheEnergyOnlyDeleteIsOfferedAndIsOneUndoEntry()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O transition");
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);

        Assert.True(detail.HasDependents);
        Assert.True(detail.CanDeleteEnergyOnly);
        Assert.All(detail.Dependents, usage => Assert.True(usage.IsEnergyReference));
        Assert.Contains("Unstable environment", detail.EnergyDeleteText, StringComparison.Ordinal);

        editor.RemoveCommand.Execute(null);
        Assert.True(editor.HasBlockedDelete);
        Assert.Contains("Unstable environment", editor.BlockedDeleteMessage, StringComparison.Ordinal);

        detail.RequestEnergyDeleteCommand.Execute(null);
        Assert.True(detail.HasPendingEnergyDelete);
        var undoDepth = entry.Session.Document.UndoStack.Length;
        detail.ConfirmEnergyDeleteCommand.Execute(null);

        Assert.DoesNotContain(
            entry.Session.Project.Structure.Sites,
            candidate => candidate.Id == site.Id);
        Assert.Empty(entry.Session.Project.UnstableEnvironments);
        Assert.Empty(entry.Session.Project.Clusters);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Contains(entry.Session.Project.Structure.Sites, candidate => candidate.Id == site.Id);
        Assert.NotEmpty(entry.Session.Project.UnstableEnvironments);
    }

    [Fact]
    public async Task TemplateSiteEnergyUsageIsAdvisoryAndLeavesTheEntryUntouched()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = CreateEditor(entry);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);

        var usage = Assert.Single(detail.Dependents);
        Assert.Equal(ModelUsageKind.ParameterizationTemplate, usage.Kind);
        Assert.Equal("Parameterization template (site energies)", usage.Description);
        Assert.False(usage.IsBlocking);
        Assert.True(usage.IsNavigable);
        Assert.Equal("siteEnergies", usage.Property);
        Assert.False(detail.CanDeleteEnergyOnly);
        Assert.True(editor.TryRemoveSelected());
        Assert.False(editor.HasBlockedDelete);
        Assert.DoesNotContain(entry.Session.Project.Structure.Sites, candidate => candidate.Id == site.Id);
        Assert.Contains(
            Assert.Single(entry.Session.Project.Parameterizations).SiteEnergies,
            candidate => candidate.SiteId == site.Id && candidate.ParticleId == oxygen);
    }

    [Fact]
    public async Task CombinedBlockingEnergyReferenceAndTemplateSiteEnergyStillOffersEnergyOnlyDelete()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O transition");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var combined = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies =
                    [
                        .. template.SiteEnergies,
                        new SiteEnergyValue(site.Id, oxygen, new EnergyEv(0.2)),
                    ],
                },
            ],
        };
        var session = ProjectSession.CreateStandalone(combined, entry.Path);
        using var editor = CreateEditor(session);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);

        Assert.True(detail.HasDependents);
        Assert.Contains(
            detail.Dependents,
            usage => usage.Kind == ModelUsageKind.ParameterizationTemplate && !usage.IsBlocking);
        Assert.Contains(
            detail.Dependents,
            usage => usage.IsBlocking && usage.IsEnergyReference);
        Assert.True(detail.CanDeleteEnergyOnly);
        Assert.True(detail.RequestEnergyDeleteCommand.CanExecute(null));
        Assert.Contains("Unstable environment", detail.EnergyDeleteText, StringComparison.Ordinal);
        Assert.Contains("Oxygen migration edge", detail.EnergyDeleteText, StringComparison.Ordinal);
        Assert.DoesNotContain("Ceria parameters", detail.EnergyDeleteText, StringComparison.Ordinal);

        detail.RequestEnergyDeleteCommand.Execute(null);
        Assert.True(detail.HasPendingEnergyDelete);
        var undoDepth = session.Document.UndoStack.Length;
        detail.ConfirmEnergyDeleteCommand.Execute(null);

        Assert.Equal(undoDepth + 1, session.Document.UndoStack.Length);
        Assert.DoesNotContain(session.Project.Structure.Sites, candidate => candidate.Id == site.Id);
        Assert.Empty(session.Project.UnstableEnvironments);
        Assert.Empty(session.Project.Clusters);
        Assert.Contains(
            Assert.Single(session.Project.Parameterizations).SiteEnergies,
            candidate => candidate.SiteId == site.Id && candidate.ParticleId == oxygen);
        Assert.True(session.EditCoordinator.Undo());
        Assert.Contains(session.Project.Structure.Sites, candidate => candidate.Id == site.Id);
        Assert.NotEmpty(session.Project.UnstableEnvironments);
        Assert.Contains(
            Assert.Single(session.Project.Parameterizations).SiteEnergies,
            candidate => candidate.SiteId == site.Id && candidate.ParticleId == oxygen);
    }

    [Fact]
    public async Task ANonEnergyDependentDisablesTheEnergyOnlyActionAndWarnsOnStability()
    {
        var entry = await LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.MetropolisTransitions[0];
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Id == transition.SiteAId);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);

        Assert.True(detail.HasDependents);
        Assert.False(detail.CanDeleteEnergyOnly);
        Assert.Contains(detail.Dependents, usage => usage.Kind == ModelUsageKind.Transition);
        Assert.True(detail.HasStabilityWarning);
        Assert.Contains("TRN012/TRN020", detail.StabilityWarning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpeningADependentRequestsShellNavigation()
    {
        var entry = await LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.MetropolisTransitions[0];
        var site = entry.Project.Structure.Sites.First(candidate => candidate.Id == transition.SiteAId);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        var dependent = detail.Dependents.First(usage => usage.Kind == ModelUsageKind.Transition);
        ModelPath? requested = null;
        detail.NavigationRequested += (_, path) => requested = path;

        detail.OpenDependentCommand.Execute(dependent);

        Assert.NotNull(requested);
        Assert.Equal(dependent.Reference.Domain, requested!.Domain);
        Assert.Equal(dependent.Reference.ObjectId, requested.ObjectId);
    }

    [Fact]
    public async Task AKmcResolvedPathIsADependentAndAWarning()
    {
        var entry = await LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        using var editor = CreateEditor(entry);
        var transition = entry.Project.KineticTransitions[0];
        var resolver = Mocassin.Symmetry.Transitions.TransitionPathResolver.TryCreate(
            entry.Project.Structure,
            catalog: null,
            out var pathResolver,
            out _);
        Assert.True(resolver);
        var path = pathResolver!.TryResolve(transition, out _)!;
        var siteId = path.Positions[0].SiteId;
        Assert.True(editor.RequestSelection(siteId.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);

        Assert.Contains(detail.Dependents, usage => usage.Kind == ModelUsageKind.Transition);
        Assert.True(detail.HasStabilityWarning);
    }

    [Fact]
    public async Task ReadOnlyDisablesTheSiteFormAndActions()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = CreateEditor(session);
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.True(editor.RequestSelection(entry.Project.Structure.Sites[0].Id.Value));
        var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.False(detail.RequestEnergyDeleteCommand.CanExecute(null));
    }

    private static SitesEditorViewModel CreateEditor(Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new StructurePreviewService(),
            new StructureValidator());

    private static SitesEditorViewModel CreateEditor(ProjectSession session) =>
        new(session, new ShellRegionsViewModel(), new StructurePreviewService(), new StructureValidator());

    private static async Task<Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry> LoadAsync(
        params string[] relativePath)
    {
        var path = RepositoryPaths.Combine(relativePath);
        var store = new ProjectStore(new ManualTimeProvider(), new ProjectStoreOptions { ValidateOnLoad = false });
        var result = await store.LoadAsync(path);
        if (result.Project is null)
        {
            throw new InvalidOperationException($"The fixture {path} did not load: {result.FailureKind}.");
        }

        return new Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry(
            result.Project,
            path,
            new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero),
            isReadOnly: false);
    }
}
