// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the local guards and the Core agreement: duplicate/range priority, compensation shape/charge, loaded
/// invalid ids, the saturated priority set, and the blocked doping delete.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingEditorGuardTests
{
    [Fact]
    public async Task DuplicatePriorityShowsLat006AndCannotReachTheCoordinator()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "lattice", "ceria-hydration.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var ordered = entry.Project.Dopings.OrderBy(static doping => doping.Priority).ToArray();
        Assert.True(editor.RequestSelection(ordered[0].Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        var rejected = 0;
        entry.Session.EditCoordinator.EditRejected += (_, _) => rejected++;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.PriorityText = ordered[1].Priority.ToString(CultureInfo.InvariantCulture);

        Assert.Contains("LAT006", detail.PriorityError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        var result = detail.Commit();
        Assert.False(result.HasChange);
        Assert.Equal(0, rejected);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task PriorityOutsideZeroTo9999ShowsLat010AndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        detail.PriorityText = "10000";

        Assert.Contains("LAT010", detail.PriorityError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task CompensationWithoutADependentShowsLat008AndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        detail.DependentPicker.Selected = null;

        Assert.True(detail.ChargeCompensation);
        Assert.Contains("LAT008", detail.DependentError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task DependentWithCompensationOffIsClearedByTheToggleAndSavedAsNull()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        var undoDepth = entry.Session.Document.UndoStack.Length;

        detail.ChargeCompensation = false;

        Assert.Null(detail.RawDependentExchangeId);
        Assert.Null(detail.DependentError);
        Assert.True(detail.ApplyCommand.CanExecute(null));
        detail.ApplyCommand.Execute(null);

        var updated = entry.Project.Find(doping.Id)!;
        Assert.False(updated.ChargeCompensation);
        Assert.Null(updated.DependentExchangeId);
        Assert.Equal(undoDepth + 1, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task LoadedDependentWithCompensationOffShowsLat008UntilCleared()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with { ChargeCompensation = false };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Equal(doping.DependentExchangeId, detail.RawDependentExchangeId);
        Assert.Contains("LAT008", detail.DependentError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.True(detail.CanClearDependent);

        detail.ClearDependentCommand.Execute(null);

        Assert.Null(detail.RawDependentExchangeId);
        Assert.Null(detail.DependentError);
        Assert.True(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ZeroOrSameSignDependentDeltaShowsLat009AndDisablesApply()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);
        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);

        detail.DependentPicker.Selected = detail.DependentPicker.FilteredOptions.Single(
            option => option.Value == cerium.Id);

        Assert.Contains("LAT009", detail.DependentError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task UnknownExchangeIdKeepsItsRawValueAndShowsLat007()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with { PrimaryExchangeId = OccupationExchangeId.New() };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Equal(doping.PrimaryExchangeId, detail.RawPrimaryExchangeId);
        Assert.Null(detail.PrimaryPicker.Selected);
        Assert.Contains("LAT007", detail.PrimaryError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task AddAndDuplicateRefuseWhenAllTenThousandPrioritiesAreUsed()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var exchange = entry.Project.OccupationExchanges[0];
        var dopings = Enumerable.Range(0, 10_000)
            .Select(priority => new Doping(
                DopingId.New(),
                $"Doping {priority}",
                priority,
                exchange.Id,
                DependentExchangeId: null,
                ChargeCompensation: false))
            .ToArray();
        var session = LatticeTestSupport.Session(
            LatticeTestSupport.WithDopings(entry.Project, dopings),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        var undoDepth = session.Document.UndoStack.Length;

        editor.AddCommand.Execute(null);

        Assert.Contains("All 10,000", editor.LastEditError!, StringComparison.Ordinal);
        Assert.Equal(10_000, session.Project.Dopings.Length);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);

        Assert.True(editor.RequestSelection(session.Project.Dopings[0].Id.Value));
        editor.DuplicateCommand.Execute(null);

        Assert.Contains("All 10,000", editor.LastEditError!, StringComparison.Ordinal);
        Assert.Equal(10_000, session.Project.Dopings.Length);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task DopingDeleteIsBlockedByAJobTemplateAndNamesIt()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var rejected = 0;
        entry.Session.EditCoordinator.EditRejected += (_, _) => rejected++;
        var undoDepth = entry.Session.Document.UndoStack.Length;

        Assert.False(editor.TryRemoveSelected());

        Assert.Equal(0, rejected);
        Assert.Contains(
            entry.Project.JobTemplates.Single().Name,
            editor.BlockedDeleteMessage!,
            StringComparison.Ordinal);
        Assert.Equal(undoDepth, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.Dopings);
    }

    [Fact]
    public async Task DopingDeletePreCheckAgreesWithCoreJob006()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var doping = entry.Project.Dopings.Single();

        var core = new ProjectEditor().RemoveDoping(entry.Project, doping.Id);

        Assert.False(core.IsSuccess);
        Assert.Contains(
            core.Diagnostics,
            diagnostic => diagnostic.Code == JobDiagnosticCodes.UnknownDoping);
    }
}
