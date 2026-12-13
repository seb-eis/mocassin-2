// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Jobs;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// The 25B2 acceptance: the ceria-reduction doping is previewed for charge neutrality, and the panel's applied counts
/// are the shared generator's counts rather than a UI floor.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingPreviewAcceptanceTests
{
    [Fact]
    public async Task CeriaReductionDopingIsChargeNeutralAtOnePercentInTenCubed()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        using var editor = DopingTestSupport.Editor(entry);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var preview = editor.Auxiliary!.Preview;
        preview.SupercellA = "10";
        preview.SupercellB = "10";
        preview.SupercellC = "10";
        Assert.Single(preview.Fractions).FractionText = "0.01";

        await preview.CompileCommand.ExecuteAsync(null);

        Assert.True(preview.HasPreview, preview.StatusText);
        Assert.Equal(36000, preview.Report!.TotalPositions);
        var application = Assert.Single(preview.Report.Applications);
        Assert.Equal(4000, application.AvailablePrimary);
        Assert.Equal(40, application.RequestedPrimary);
        Assert.Equal(40, application.AppliedPrimary);
        Assert.Equal(20, application.AppliedDependent);
        Assert.Equal(0.01, application.EffectiveFraction, 12);
        Assert.Equal(0, preview.Report.TotalChargeBefore);
        Assert.Equal(0, preview.Report.TotalChargeAfter);
        Assert.True(preview.Report.IsChargeNeutral);
        Assert.True(editor.Auxiliary.Sequence.Rows.Single().AppliedText.Contains(
            "applied 40 primary / 20 dependent",
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReducedAppliedCountMatchesTheSharedGeneratorNotFloor()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var real = DopingTestSupport.RealSource();
        using var editor = DopingTestSupport.Editor(entry, real);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var preview = editor.Auxiliary!.Preview;
        preview.SupercellA = "10";
        preview.SupercellB = "10";
        preview.SupercellC = "10";
        Assert.Single(preview.Fractions).FractionText = "0.00075";

        await preview.CompileCommand.ExecuteAsync(null);

        Assert.True(preview.HasPreview, preview.StatusText);
        var application = Assert.Single(preview.Report!.Applications);
        Assert.Equal(3, application.RequestedPrimary);
        Assert.Equal(2, application.AppliedPrimary);
        Assert.Equal(1, application.AppliedDependent);
        var row = Assert.Single(preview.Applications);
        Assert.Equal(3, row.RequestedPrimary);
        Assert.Equal(2, row.AppliedPrimary);
        Assert.Contains(
            "applied 2 primary / 1 dependent",
            editor.Auxiliary.Sequence.Rows.Single().AppliedText,
            StringComparison.Ordinal);

        var compilation = real.Compile(entry.Project, CancellationToken.None);
        var direct = real.TryCreatePreview(
            entry.Project,
            compilation,
            new LatticeRequest(10, 10, 10),
            [new DopingValue(doping.Id, 0.00075)],
            out _);
        Assert.NotNull(direct);
        Assert.Equal(direct!.Report.ToDopingInfo(), preview.Report.ToDopingInfo());
    }
}
