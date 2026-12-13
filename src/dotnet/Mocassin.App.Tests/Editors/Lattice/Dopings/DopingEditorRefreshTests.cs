// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the cross-editor refresh rules and the saved-state preview preservation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingEditorRefreshTests
{
    [Fact]
    public async Task ExchangeRenameRefreshesTheOpenDopingPickers()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);

        var result = entry.Session.EditCoordinator.Apply(
            "Rename exchange",
            (projectEditor, project) => projectEditor.UpdateOccupationExchange(
                project,
                cerium with { Name = "Cerium reduction exchange" }));
        Assert.Equal(EditApplyOutcome.Applied, result.Outcome);

        Assert.Equal(
            "Cerium reduction exchange",
            detail.PrimaryPicker.FilteredOptions.Single(option => option.Value == cerium.Id).DisplayName);
        Assert.Equal(cerium.Id, detail.PrimaryPicker.Selected?.Value);
    }

    [Fact]
    public async Task LoadedUnknownExchangeIdKeepsItsRawValueWhenThePickerRefreshes()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with { PrimaryExchangeId = OccupationExchangeId.New() };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        Assert.Null(detail.PrimaryPicker.Selected);

        detail.RefreshOptions(session.Project);

        Assert.Equal(doping.PrimaryExchangeId, detail.RawPrimaryExchangeId);
        Assert.Null(detail.PrimaryPicker.Selected);
        Assert.Contains("LAT007", detail.PrimaryError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task SavedDoesNotRebuildAndKeepsTheCompiledPreview()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        var preview = editor.Auxiliary!.Preview;
        Assert.Single(preview.Fractions).FractionText = "0.01";
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasPreview);

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();

        Assert.Same(detail, editor.Detail);
        Assert.Equal(doping.Id.Value, editor.Table.SelectedRow?.ObjectId);
        Assert.Same(preview, editor.Auxiliary.Preview);
        Assert.True(editor.Auxiliary.Preview.HasPreview);
    }
}
