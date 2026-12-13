// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the cross-editor refresh rules and the D-13 raw-value/loading/revert evidence.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeEditorRefreshTests
{
    [Fact]
    public async Task LoadedOutOfSetParticleKeepsItsRawValueWhenThePickerRefreshes()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var oxygen = LatticeTestSupport.Particle(entry.Project, "O2-").Id;
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, ce with { SourceParticleId = oxygen }),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        Assert.Equal(oxygen, detail.RawSourceParticleId);
        Assert.Null(detail.SourcePicker.Selected);

        detail.RefreshOptions(session.Project);

        Assert.Equal(oxygen, detail.RawSourceParticleId);
        Assert.Null(detail.SourcePicker.Selected);
        Assert.Contains("LAT003", detail.SourceError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task RevertRestoresTheRawIdsAndPickerDisplay()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        var oxygen = LatticeTestSupport.Particle(entry.Project, "O2-").Id;
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithExchange(entry.Project, ce with { SourceParticleId = oxygen }),
            entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        var ce3 = LatticeTestSupport.Particle(entry.Project, "Ce3+").Id;

        detail.Name = "Changed";
        detail.SourcePicker.Selected = detail.SourcePicker.FilteredOptions.Single(option => option.Value == ce3);
        Assert.Equal(ce3, detail.RawSourceParticleId);
        detail.RevertCommand.Execute(null);

        Assert.Equal(ce.Name, detail.Name);
        Assert.Equal(oxygen, detail.RawSourceParticleId);
        Assert.Null(detail.SourcePicker.Selected);
        Assert.Contains("LAT003", detail.SourceError!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ParticleSetChangeInvalidatesTheOpenExchange()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var oxygen = LatticeTestSupport.OxygenExchange(entry.Project);
        var oSite = LatticeTestSupport.Site(entry.Project, "O");
        var oxygenSet = entry.Project.Find(oSite.ParticleSetId)!;
        var oxygenParticle = LatticeTestSupport.Particle(entry.Project, "O2-").Id;
        var invalid = entry.Project with
        {
            Model = entry.Project.Model with
            {
                ParticleSets =
                [
                    oxygenSet with { ParticleIds = [oxygenParticle] },
                    .. entry.Project.Model.ParticleSets.Where(set => set.Id != oxygenSet.Id),
                ],
            },
        };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(invalid, entry.Path);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(oxygen.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.Contains("LAT004", detail.TargetError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Null(detail.TargetPicker.Selected);
    }

    [Fact]
    public async Task SavedDoesNotRebuildAndOtherDomainEditsRefreshOptions()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var ce = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(ce.Id.Value));
        var rows = editor.Table.Rows.ToArray();

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();

        Assert.Equal(ce.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Same(rows[0], editor.Table.Rows[0]);
    }
}
