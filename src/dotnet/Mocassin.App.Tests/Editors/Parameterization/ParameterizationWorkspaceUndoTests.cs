// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins one-undo semantics across lifecycle, bulk, CSV/JSON exchange, fill defaults, and rebase, plus
/// selection/section/filter/active-cell preservation through undo/redo and same-value no-op save-point handling.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceUndoTests
{
    [Fact]
    public async Task EveryLifecycleEditBulkImportRebaseFillCsvIsOneUndoEntry()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var storage = new FakeStorageService();
        using var workspace = ParameterizationTestSupport.Create(entry, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        AssertOneUndo(entry, () => workspace.AddCommand.Execute(null));
        var added = workspace.SelectedTemplate!;
        detail = ParameterizationTestSupport.RequireDetail(workspace, added.Id.Value);
        detail.EditNameText = "Renamed template";
        AssertOneUndo(entry, () => detail.Commit());
        AssertOneUndo(entry, () => workspace.DuplicateCommand.Execute(null));
        AssertOneUndo(entry, () => workspace.TryRemoveSelected());
        detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        AssertOneUndo(entry, () => detail.SiteEnergies.Matrix.Commit(
            detail.SiteEnergies.Matrix.Matrix.ActiveCell,
            "0.26"));

        detail.SelectSection(ParameterizationSectionKind.StablePairs);
        detail.StablePairs.SelectedSet = detail.StablePairs.Sets.First(row => row.Entry.RequiredSlotCount > 0);
        AssertOneUndoSync(entry, () => detail.StablePairs.SetAllZeroCommand.ExecuteAsync(null));
        AssertOneUndoSync(entry, () => detail.StablePairs.ClearEntriesCommand.ExecuteAsync(null));

        detail.SelectSection(ParameterizationSectionKind.GroupEnergies);
        AssertOneUndoSync(entry, () => detail.Groups.SetFilteredZeroCommand.ExecuteAsync(null));
        AssertOneUndoSync(entry, () => detail.Groups.ClearEntriesCommand.ExecuteAsync(null));

        detail.SelectSection(ParameterizationSectionKind.Completeness);
        AssertOneUndoSync(entry, () => detail.Completeness.FillUnsetDefaultsCommand.ExecuteAsync(null));

        storage.OpenPath = "/virtual/site.csv";
        storage.Files[storage.OpenPath] = SiteEnergyCsv.Format(entry.Project, workspace.FindTemplate(template.Id)!);
        await detail.SiteEnergies.ImportCommand.ExecuteAsync(null);
        Assert.NotNull(detail.SiteEnergies.PendingImport);
        AssertOneUndo(entry, () => detail.SiteEnergies.ApplyImportCommand.Execute(null));

        var copy = template with { Id = ParameterizationId.New(), Name = "Imported template" };
        var fragment = new ParameterizationTemplateExchange().Export(
            entry.Project with { Parameterizations = [copy] },
            [copy.Id]);
        Assert.True(fragment.IsSuccess);
        storage.OpenPath = "/virtual/import.mocprj";
        storage.Files[storage.OpenPath] = fragment.Text!;
        await AssertOneUndoAsync(entry, () => workspace.ImportJsonCommand.ExecuteAsync(null));

        var frequencyEntry = await ParameterizationTestSupport.LoadCeriaKmcAsync();
        using var frequencyWorkspace = ParameterizationTestSupport.Create(frequencyEntry);
        await ParameterizationTestSupport.CompileAsync(frequencyWorkspace);
        frequencyWorkspace.AddCommand.Execute(null);
        var frequencyTemplate = frequencyWorkspace.SelectedTemplate!;
        var frequencyDetail = ParameterizationTestSupport.RequireDetail(frequencyWorkspace, frequencyTemplate.Id.Value);
        frequencyDetail.Frequencies.SelectedTransition = frequencyDetail.Frequencies.Transitions[0];
        var frequencyRow = frequencyDetail.Frequencies.Rows[0];
        AssertOneUndo(frequencyEntry, () => frequencyDetail.Frequencies.SetFrequency(frequencyRow, "2.2e13"));

        var dialogs = new RecordingDialogService
        {
            RebaseHandler = request =>
            {
                var options = new ParameterizationRebaseOptions();
                return new RebaseDialogResult(options, request.Preview(options));
            },
        };
        var staleEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var staleWorkspace = ParameterizationTestSupport.Create(staleEntry, dialogs: dialogs);
        await ParameterizationTestSupport.CompileAsync(staleWorkspace);
        var cell = staleEntry.Project.Model.Structure.Cell;
        staleEntry.Session.EditCoordinator.Apply(
            "Change model",
            (editor, project) => editor.SetCellParameters(
                project,
                cell with
                {
                    A = new LengthAngstrom(cell.A.Value + 0.05),
                    B = new LengthAngstrom(cell.B.Value + 0.05),
                    C = new LengthAngstrom(cell.C.Value + 0.05),
                }));
        await ParameterizationTestSupport.CompileAsync(staleWorkspace);
        var staleTemplate = Assert.Single(staleEntry.Project.Parameterizations);
        ParameterizationTestSupport.RequireDetail(staleWorkspace, staleTemplate.Id.Value);
        AssertOneUndoSync(staleEntry, () => staleWorkspace.RebaseCommand.ExecuteAsync(null));
    }

    [Fact]
    public async Task UndoRedoPreservesTemplateSelectionSectionFiltersAndActiveCell()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
        detail.SiteEnergies.SearchText = "O";
        detail.SiteEnergies.StabilityFilter = SiteEnergyStabilityFilter.Stable;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        var active = detail.SiteEnergies.Matrix.Matrix.ActiveCell;

        Assert.True(detail.SiteEnergies.Matrix.Commit(active, "0.26").IsSuccess);
        Assert.True(entry.Session.EditCoordinator.Undo());

        Assert.Equal(template.Id.Value, workspace.Table.SelectedRow!.ObjectId);
        Assert.Equal(template.Id.Value, workspace.Detail!.ObjectId);
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
        Assert.Equal("O", detail.SiteEnergies.SearchText);
        Assert.Equal(SiteEnergyStabilityFilter.Stable, detail.SiteEnergies.StabilityFilter);
        Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.Equal(oxygen, detail.SiteEnergies.Matrix.ActiveParticleId);

        Assert.True(entry.Session.EditCoordinator.Redo());

        Assert.Equal(template.Id.Value, workspace.Detail!.ObjectId);
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
        Assert.Equal("O", detail.SiteEnergies.SearchText);
        Assert.Equal(SiteEnergyStabilityFilter.Stable, detail.SiteEnergies.StabilityFilter);
        Assert.Equal(site.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
        Assert.Equal(oxygen, detail.SiteEnergies.Matrix.ActiveParticleId);
        Assert.Equal(active.Row, detail.SiteEnergies.Matrix.Matrix.ActiveCell.Row);
        Assert.Equal(active.Column, detail.SiteEnergies.Matrix.Matrix.ActiveCell.Column);
        Assert.Equal(0.26, SiteEnergyTable.Value(workspace.FindTemplate(template.Id), site.Id, oxygen), 10);
    }

    [Fact]
    public async Task SameValueCommitIsNoOpAndSavePointStaysCorrect()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        var existing = SiteEnergyTable.Value(workspace.FindTemplate(template.Id), site.Id, oxygen);
        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();
        Assert.False(entry.Session.IsDirty);
        var undo = entry.Session.Document.UndoStack.Length;
        var cell = detail.SiteEnergies.Matrix.Matrix.ActiveCell;

        var same = detail.SiteEnergies.Matrix.Commit(
            cell,
            existing.ToString("G", System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(same.IsSuccess);
        Assert.False(same.HasChange);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.False(entry.Session.IsDirty);

        var changed = detail.SiteEnergies.Matrix.Commit(cell, "0.42");
        Assert.True(changed.IsSuccess);
        Assert.True(changed.HasChange);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.True(entry.Session.IsDirty);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.False(entry.Session.IsDirty);
    }

    private static void AssertOneUndo(ProjectWorkspaceEntry entry, Action operation)
    {
        var before = entry.Session.Document.UndoStack.Length;
        operation();
        Assert.Equal(before + 1, entry.Session.Document.UndoStack.Length);
    }

    private static void AssertOneUndoSync(
        ProjectWorkspaceEntry entry,
        Func<Task> operation)
    {
        var before = entry.Session.Document.UndoStack.Length;
        operation().GetAwaiter().GetResult();
        Assert.Equal(before + 1, entry.Session.Document.UndoStack.Length);
    }

    private static async Task AssertOneUndoAsync(
        ProjectWorkspaceEntry entry,
        Func<Task> operation)
    {
        var before = entry.Session.Document.UndoStack.Length;
        await operation();
        Assert.Equal(before + 1, entry.Session.Document.UndoStack.Length);
    }
}
