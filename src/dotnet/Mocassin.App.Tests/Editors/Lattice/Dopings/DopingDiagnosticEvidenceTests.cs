// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Proves the loaded-invalid diagnostic evidence for the doping editor: the inline field, the editor summary and
/// Problems source, the ModelPath property, the per-field focus intent, and Apply disabling. The invalid snapshots
/// are constructed deliberately because the editor pre-check refuses an invalid commit.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingDiagnosticEvidenceTests
{
    [Fact]
    public async Task Lat006DuplicatePriorityFocusesThePriorityField()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "lattice", "ceria-hydration.mocprj");
        var ordered = entry.Project.Dopings.OrderBy(static doping => doping.Priority).ToArray();
        var duplicate = ordered[1] with { Priority = ordered[0].Priority };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [ordered[0], duplicate]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(duplicate.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Contains("LAT006", detail.PriorityError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT006" && diagnostic.Path?.Property == "priority");
        AssertFocus(editor, duplicate.Id.Value, "priority");
    }

    [Fact]
    public async Task Lat007UnknownPrimaryFocusesThePrimaryPicker()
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
        Assert.Contains("LAT007", detail.PrimaryError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT007" && diagnostic.Path?.Property == "primaryExchangeId");
        AssertFocus(editor, doping.Id.Value, "primaryExchangeId");
    }

    [Fact]
    public async Task Lat007UnknownDependentFocusesTheDependentPicker()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with
        {
            DependentExchangeId = OccupationExchangeId.New(),
            ChargeCompensation = true,
        };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Equal(doping.DependentExchangeId, detail.RawDependentExchangeId);
        Assert.Contains("LAT007", detail.DependentError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT007" && diagnostic.Path?.Property == "dependentExchangeId");
        AssertFocus(editor, doping.Id.Value, "dependentExchangeId");
    }

    [Fact]
    public async Task Lat008ShapeFocusesTheDependentPicker()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with { ChargeCompensation = false };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Contains("LAT008", detail.DependentError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT008" && diagnostic.Path?.Property == "dependentExchangeId");
        AssertFocus(editor, doping.Id.Value, "dependentExchangeId");
    }

    [Fact]
    public async Task Lat009ChargeFocusesTheDependentPicker()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var cerium = LatticeTestSupport.CeriumExchange(entry.Project);
        var doping = entry.Project.Dopings.Single() with { DependentExchangeId = cerium.Id };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Contains("LAT009", detail.DependentError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT009" && diagnostic.Path?.Property == "dependentExchangeId");
        AssertFocus(editor, doping.Id.Value, "dependentExchangeId");
    }

    [Fact]
    public async Task Lat010RangeFocusesThePriorityField()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with { Priority = 10_000 };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Contains("LAT010", detail.PriorityError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT010" && diagnostic.Path?.Property == "priority");
        AssertFocus(editor, doping.Id.Value, "priority");
    }

    [Fact]
    public async Task Lat011NameFocusesTheNameField()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with { Name = " " };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.Contains("LAT011", detail.NameError!, StringComparison.Ordinal);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Contains(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Code == "LAT011" && diagnostic.Path?.Property == "name");
        AssertFocus(editor, doping.Id.Value, "name");
    }

    [Fact]
    public async Task DopingDiagnosticSummaryCountsEveryLoadedLatDiagnostic()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var doping = entry.Project.Dopings.Single() with
        {
            Name = " ",
            Priority = 10_000,
            PrimaryExchangeId = OccupationExchangeId.New(),
        };
        var session = await LatticeTestSupport.RevalidatedSessionAsync(
            LatticeTestSupport.WithDopings(entry.Project, [doping]),
            entry.Path);
        using var editor = DopingTestSupport.Editor(session);

        var count = editor.DiagnosticSummary.Diagnostics.Count(diagnostic =>
            diagnostic.Path?.Domain == ModelEditorDomains.Doping
            && diagnostic.Path.ObjectId == doping.Id.Value);
        Assert.Equal(3, count);
    }

    private static void AssertFocus(DopingEditorViewModel editor, Guid dopingId, string property)
    {
        string? focused = null;
        editor.FocusRequested += (_, name) => focused = name;

        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Doping, dopingId, property),
            NavigationIntent.FocusProperty));
        Assert.Equal(property, focused);
    }
}
