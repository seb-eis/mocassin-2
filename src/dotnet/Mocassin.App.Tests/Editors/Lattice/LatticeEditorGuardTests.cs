// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Editing;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the local guards that must refuse before Core: a referenced exchange remove and a source == target apply.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class LatticeEditorGuardTests
{
    [Fact]
    public async Task ReferencedExchangeDeleteIsBlockedBeforeCoreAndNamesTheDoping()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var rejected = 0;
        entry.Session.EditCoordinator.EditRejected += (_, _) => rejected++;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(editor.TryRemoveSelected());

        Assert.Equal(0, rejected);
        Assert.Contains("Reduce ceria", editor.BlockedDeleteMessage!, StringComparison.Ordinal);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(2, entry.Project.OccupationExchanges.Length);
    }

    [Fact]
    public async Task SourceEqualsTargetCannotReachTheCoordinator()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);
        var source = LatticeTestSupport.Particle(entry.Project, "Ce4+").Id;
        detail.SourcePicker.Selected = detail.SourcePicker.FilteredOptions.Single(option => option.Value == source);
        detail.TargetPicker.Selected = detail.TargetPicker.FilteredOptions.Single(option => option.Value == source);
        var rejected = 0;
        entry.Session.EditCoordinator.EditRejected += (_, _) => rejected++;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(detail.ApplyCommand.CanExecute(null));
        var result = detail.Commit();

        Assert.False(result.HasChange);
        Assert.Equal(0, rejected);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Equal(source, entry.Project.Find(exchange.Id)!.SourceParticleId);
    }

    [Fact]
    public async Task ReferencedExchangeDeletePreCheckAgreesWithCore()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        using var editor = new OccupationExchangeEditorViewModel(entry.Session, new ShellRegionsViewModel());
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        Assert.False(editor.TryRemoveSelected());

        var core = new ProjectEditor().RemoveOccupationExchange(entry.Project, exchange.Id);

        Assert.False(core.IsSuccess);
        Assert.Contains(
            core.Diagnostics,
            diagnostic => diagnostic.Related.Any(path =>
                path.Domain == "doping" && path.ObjectId != Guid.Empty));
    }
}
