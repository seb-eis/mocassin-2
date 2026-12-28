// SPDX-License-Identifier: MIT

using Mocassin.Contracts.State;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies static tracker index mapping, velocity units, limits, and empty MMC behavior.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class StaticTrackingTests
{
    [Fact]
    public async Task StaticTrackerMappingAndVelocityAreAnalytic()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        var position = -1;
        var particle = -1;
        var offset = -1;
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var staticPerCell = model.PositionCount * (model.ParticleCount - 1);
            var cells = checked(info.LatticeA * info.LatticeB * info.LatticeC);
            var trackers = new McsVector3[staticPerCell * cells];
            for (var index = 0; index < trackers.Length; index++)
            {
                trackers[index] = new McsVector3(0, 0, 0);
            }

            for (var p = 0; p < model.PositionCount && offset < 0; p++)
            {
                for (var q = 1; q < model.ParticleCount; q++)
                {
                    var value = model.Transitions.StaticTrackerMapping[p * model.ParticleCount + q];
                    if (value >= 0)
                    {
                        position = p;
                        particle = q;
                        offset = value;
                        break;
                    }
                }
            }

            if (offset < 0)
            {
                return;
            }

            trackers[offset] = new McsVector3(-0.0, 0.5, 0);
            doc.StaticTrackers = [.. trackers];
            doc.Metadata.TrackerCounts.Static = (uint)trackers.Length;
            doc.Metadata.TrackerCounts.Mobile = 0;
            doc.Metadata.TrackerCounts.Global = 0;
            doc.MobileMapping = [];
            doc.MobileTrackers = [];
            doc.GlobalTrackers = [];
            doc.JumpStatistics = [];
        }, simulatedTimeS: time);
        if (offset < 0)
        {
            return;
        }

        var result = Assert.Single(await new StaticTrackingEvaluation(sample.Package, JobQuery.All).RunAsync());
        var staticPerCell = sample.Model.PositionCount * (sample.Model.ParticleCount - 1);
        var entry = result.Entries.Single(item =>
            item.CellA == 0 && item.CellB == 0 && item.CellC == 0 &&
            item.Position == position && item.ParticleIndex == particle);
        Assert.Equal(offset, entry.TrackerIndex);
        Assert.Equal(0.0, entry.FractionalDisplacement.X);
        Assert.Equal(0, BitConverter.DoubleToInt64Bits(entry.FractionalDisplacement.X));
        Assert.Equal(0.5, entry.FractionalDisplacement.Y);
        var cartesian = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0, 0.5, 0)) * 1e-10;
        var expected = new Vector3D(cartesian.X / time, cartesian.Y / time, cartesian.Z / time);
        Assert.NotNull(entry.VelocityMps);
        Assert.Equal(expected.X, entry.VelocityMps!.Value.X, 12);
        Assert.Equal(expected.Y, entry.VelocityMps.Value.Y, 12);
        Assert.Equal(expected.Z, entry.VelocityMps.Value.Z, 12);
        Assert.Equal(expected.Magnitude, entry.SpeedMps!.Value, 12);
        Assert.All(result.Entries, item => Assert.True(item.TrackerIndex >= 0));
        Assert.Equal(result.Entries.OrderBy(static item => item.TrackerIndex), result.Entries);
        Assert.Equal(staticPerCell, sample.Model.PositionCount * (sample.Model.ParticleCount - 1));
    }

    [Fact]
    public async Task ZeroTimeReturnsNullVelocityAndLimitCountsEntries()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, (doc, model, info) =>
        {
            var staticPerCell = model.PositionCount * (model.ParticleCount - 1);
            var cells = checked(info.LatticeA * info.LatticeB * info.LatticeC);
            var trackers = new McsVector3[staticPerCell * cells];
            for (var index = 0; index < trackers.Length; index++)
            {
                trackers[index] = new McsVector3(0, 0, 0);
            }

            doc.StaticTrackers = [.. trackers];
            doc.Metadata.TrackerCounts.Static = (uint)trackers.Length;
            doc.Metadata.TrackerCounts.Mobile = 0;
        }, simulatedTimeS: 0.0);
        var result = Assert.Single(await new StaticTrackingEvaluation(sample.Package, JobQuery.All).RunAsync());
        Assert.All(result.Entries, static entry =>
        {
            Assert.Null(entry.VelocityMps);
            Assert.Null(entry.SpeedMps);
        });

        var limited = await new StaticTrackingEvaluation(sample.Package, JobQuery.All, new EvaluationOptions
        {
            MaxEntriesPerJob = 1,
        }).RunWithOutcomesAsync();
        var failure = Assert.Single(limited.Failures);
        Assert.Equal("RES011", failure.Error.Code);
        Assert.Equal(sample.Info.JobId, failure.JobId);
    }

    [Fact]
    public async Task MmcStateProducesEmptyStaticTrackerList()
    {
        using var temp = new TemporaryDirectory();
        await using var sample = await EvaluationSample.CreateAsync(temp.Path, state: false);
        await using var context = EvaluationSample.CreateDirectContext(sample, mmc: true);
        var evaluation = new StaticTrackingEvaluation(sample.Package, JobQuery.All);
        var method = typeof(StaticTrackingEvaluation).GetMethod(
            "Evaluate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var result = (StaticTrackingResult)method.Invoke(evaluation, [context])!;
        Assert.Empty(result.Entries);
        Assert.Equal(sample.Info.JobId, result.JobId);
    }
}
