// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Ids;
using Mocassin.Core.Units;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins add/edit/duplicate/remove, picker filtering, the derived charge delta and usage, and both advisories.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class OccupationExchangeEditorTests
{
    [Fact]
    public async Task AddCreatesAValidDefaultExchangeAndSelectsItAsOneUndoEntry()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Null(editor.LastEditError);
        Assert.Equal(3, entry.Project.OccupationExchanges.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var added = Assert.Single(
            entry.Project.OccupationExchanges,
            exchange => exchange.Name == "Occupation exchange 1");
        Assert.Equal(LatticeTestSupport.Site(entry.Project, "Ce").Id, added.SiteId);
        Assert.Equal(LatticeTestSupport.Particle(entry.Project, "Ce4+").Id, added.SourceParticleId);
        Assert.Equal(LatticeTestSupport.Particle(entry.Project, "Ce3+").Id, added.TargetParticleId);
        Assert.Equal(added.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public Task RedundantOccupationExchangeSearchBoxesAreRemovedAndTheDropDownsStillSelect() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var editor = new OccupationExchangeEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel());
                var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
                Assert.True(editor.RequestSelection(exchange.Id.Value));
                var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
                var document = new ModelEditorDocumentViewModel(
                    ModelEditorDomains.OccupationExchangesEditor,
                    editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBox>(),
                        box => AutomationProperties.GetName(box) is
                            "Occupation-exchange site search"
                            or "Occupation-exchange source search"
                            or "Occupation-exchange target search");
                    var source = window.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => AutomationProperties.GetName(combo) == "Occupation-exchange source particle");
                    Assert.True(source.IsEffectivelyEnabled);
                    var ce3 = LatticeTestSupport.Particle(entry.Project, "Ce3+").Id;
                    source.SelectedItem = source.Items.Cast<object>()
                        .Single(option => ((Mocassin.App.ViewModels.Editors.ReferencePicker.ReferenceOption<
                            Mocassin.Core.Ids.ParticleId>)option).Value == ce3);
                    HeadlessSession.Pump(window);
                    Assert.Equal(ce3, detail.RawSourceParticleId);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task AddRefusesWhenNoStableSiteHasATwoParticleSet()
    {
        var entry = await Mocassin.App.Tests.TestSupport.ProjectFixtures.LoadCeriaAsync();
        var oxygenSet = entry.Project.Find(LatticeTestSupport.Site(entry.Project, "O").ParticleSetId)!;
        var oxygen = LatticeTestSupport.Particle(entry.Project, "O2-").Id;
        var reduced = entry.Session.EditCoordinator.Apply(
            "Reduce oxygen set",
            (projectEditor, project) => projectEditor.UpdateParticleSet(
                project,
                oxygenSet with { ParticleIds = [oxygen] }));
        Assert.Equal(EditApplyOutcome.Applied, reduced.Outcome);
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Contains("at least two particles", editor.LastEditError!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task ApplyEditsNameSiteSourceAndTargetAsOneUndoEntry()
    {
        var fixture = await LatticeTestSupport.LoadCeriaReductionAsync();
        var entry = new Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry(
            LatticeTestSupport.WithDopings(fixture.Project, []),
            fixture.Path,
            fixture.LastWrittenUtc,
            isReadOnly: false);
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.Name = "Cerium reduction";
        detail.SourcePicker.Selected = detail.SourcePicker.FilteredOptions.Single(
            option => option.Value == LatticeTestSupport.Particle(entry.Project, "Ce3+").Id);
        detail.TargetPicker.Selected = detail.TargetPicker.FilteredOptions.Single(
            option => option.Value == LatticeTestSupport.Particle(entry.Project, "Ce4+").Id);

        Assert.True(detail.ApplyCommand.CanExecute(null));
        var applied = detail.Commit();

        Assert.True(applied.HasChange, $"outcome={applied.Outcome} message={applied.Message} error={detail.ErrorMessage}");
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var updated = entry.Project.Find(exchange.Id)!;
        Assert.Equal("Cerium reduction", updated.Name);
        Assert.Equal(LatticeTestSupport.Particle(entry.Project, "Ce3+").Id, updated.SourceParticleId);
        Assert.Equal(LatticeTestSupport.Particle(entry.Project, "Ce4+").Id, updated.TargetParticleId);
        Assert.Equal(exchange.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task DuplicateCreatesANewIdentityAndUniqueNameAsOneUndoEntry()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        editor.DuplicateCommand.Execute(null);

        Assert.Equal(3, entry.Project.OccupationExchanges.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        var copy = Assert.Single(
            entry.Project.OccupationExchanges,
            candidate => candidate.Name == "Ce4+ -> Ce3+ copy");
        Assert.NotEqual(exchange.Id, copy.Id);
        Assert.Equal(exchange.SiteId, copy.SiteId);
        Assert.Equal(exchange.SourceParticleId, copy.SourceParticleId);
        Assert.Equal(exchange.TargetParticleId, copy.TargetParticleId);
        Assert.Equal(copy.Id.Value, editor.Table.SelectedRow?.ObjectId);
    }

    [Fact]
    public async Task RemoveUnusedExchangeIsOneUndoEntry()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        editor.AddCommand.Execute(null);
        var added = editor.Table.SelectedRow!;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.True(editor.RemoveCommand.CanExecute(null));
        editor.RemoveCommand.Execute(null);

        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
        Assert.DoesNotContain(entry.Project.OccupationExchanges, exchange => exchange.Id.Value == added.ObjectId);
    }

    [Fact]
    public async Task RemoveBlockedByDopingListsTheDependentAndChangesNothing()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(editor.TryRemoveSelected());

        Assert.Contains("Reduce ceria", editor.BlockedDeleteMessage!, StringComparison.Ordinal);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
    }

    [Fact]
    public async Task SourceAndTargetPickersShowOnlyTheSitesParticleSet()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var ceDetail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Equal(
            [
                LatticeTestSupport.Particle(entry.Project, "Ce4+").Id,
                LatticeTestSupport.Particle(entry.Project, "Ce3+").Id,
            ],
            ceDetail.SourcePicker.FilteredOptions.Select(option => option.Value).ToArray());
        Assert.Equal(
            [
                LatticeTestSupport.Particle(entry.Project, "Ce4+").Id,
                LatticeTestSupport.Particle(entry.Project, "Ce3+").Id,
            ],
            ceDetail.TargetPicker.FilteredOptions.Select(option => option.Value).ToArray());
        Assert.Equal(
            [
                LatticeTestSupport.Site(entry.Project, "Ce").Id,
                LatticeTestSupport.Site(entry.Project, "O").Id,
            ],
            ceDetail.SitePicker.FilteredOptions.Select(option => option.Value).ToArray());

        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        Assert.True(editor.RequestSelection(oxygen.Id.Value));
        var oxygenDetail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        Assert.Equal(
            [
                LatticeTestSupport.Particle(entry.Project, "O2-").Id,
                LatticeTestSupport.Particle(entry.Project, "Vacancy").Id,
            ],
            oxygenDetail.SourcePicker.FilteredOptions.Select(option => option.Value).ToArray());
    }

    [Fact]
    public async Task ChangingSiteResetsPickersToTheNewSet()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        detail.SitePicker.Selected = detail.SitePicker.FilteredOptions.Single(
            option => option.Value == LatticeTestSupport.Site(entry.Project, "O").Id);

        Assert.Equal(LatticeTestSupport.Site(entry.Project, "O").Id, detail.RawSiteId);
        Assert.Equal(LatticeTestSupport.Particle(entry.Project, "O2-").Id, detail.RawSourceParticleId);
        Assert.Equal(LatticeTestSupport.Particle(entry.Project, "Vacancy").Id, detail.RawTargetParticleId);
    }

    [Fact]
    public async Task SourceEqualsTargetShowsLat005AndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        var source = LatticeTestSupport.Particle(entry.Project, "Ce4+").Id;

        detail.SourcePicker.Selected = detail.SourcePicker.FilteredOptions.Single(option => option.Value == source);
        detail.TargetPicker.Selected = detail.TargetPicker.FilteredOptions.Single(option => option.Value == source);

        Assert.Contains("LAT005", detail.TargetError, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task SourceNotDefaultShowsAnAdvisoryWarning()
    {
        var fixture = await LatticeTestSupport.LoadCeriaReductionAsync();
        var entry = new Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry(
            LatticeTestSupport.WithDopings(fixture.Project, []),
            fixture.Path,
            fixture.LastWrittenUtc,
            isReadOnly: false);
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        detail.SourcePicker.Selected = detail.SourcePicker.FilteredOptions.Single(
            option => option.Value == LatticeTestSupport.Particle(entry.Project, "Ce3+").Id);
        detail.TargetPicker.Selected = detail.TargetPicker.FilteredOptions.Single(
            option => option.Value == LatticeTestSupport.Particle(entry.Project, "Ce4+").Id);

        Assert.True(detail.HasSourceDefaultWarning);
        Assert.Contains("not this site's default", detail.SourceDefaultWarning!, StringComparison.Ordinal);
        Assert.True(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task SourceNotDefaultAdvisoryIsSuppressedWhenTheSiteHasNoDefault()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.Site(entry.Project, "Ce");
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var invalidSite = ce with { ParticleSetId = ParticleSetId.New() };
        var invalid = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Structure = entry.Project.Model.Structure with
                {
                    Sites = [invalidSite, .. entry.Project.Structure.Sites.Where(site => site.Id != ce.Id)],
                },
            },
        };
        var session = LatticeTestSupport.Session(invalid, entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Equal("—", detail.SiteDefaultText);
        Assert.Contains("no usable particle set", detail.SiteError!, StringComparison.Ordinal);
        Assert.False(detail.HasSourceDefaultWarning);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChargedVacancyShowsAnAdvisory()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var vacancy = LatticeTestSupport.Particle(entry.Project, "Vacancy");
        var charged = entry.Session.EditCoordinator.Apply(
            "Charge the vacancy",
            (projectEditor, project) => projectEditor.UpdateParticle(
                project,
                vacancy with { Charge = new ChargeElementary(-1d) }));
        Assert.Equal(EditApplyOutcome.Applied, charged.Outcome);
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        Assert.True(editor.RequestSelection(oxygen.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.True(detail.HasChargedVacancyWarning);
        Assert.Contains("charged vacancy", detail.ChargedVacancyWarning!, StringComparison.OrdinalIgnoreCase);
        Assert.True(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChargeDeltaIsTargetMinusSourceInElementaryCharges()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());

        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(cerium.Id.Value));
        Assert.Contains("-1 e", Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail).ChargeDeltaText);

        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        Assert.True(editor.RequestSelection(oxygen.Id.Value));
        Assert.Contains("+2 e", Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail).ChargeDeltaText);
    }

    [Fact]
    public async Task UsageColumnCountsDirectDopings()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(cerium.Id.Value));

        var row = editor.Table.SelectedRow!;
        Assert.Equal("1", row.Cells[5].Text);
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        Assert.StartsWith("1 doping(s)", detail.UsageText, StringComparison.Ordinal);
    }
}
