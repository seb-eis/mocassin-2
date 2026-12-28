// SPDX-License-Identifier: MIT

using Mocassin.Contracts.State;
using Mocassin.Results.Evaluation;
using Mocassin.Results.Packages;
using Mocassin.Results.Tests.Evaluation.TestSupport;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies per-global-tracker transition mobility evaluation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionMobilityTests
{
    [Fact]
    public async Task SingleGlobalTrackerIsolatesOneTransitionContribution()
    {
        using var temp = new TemporaryDirectory();
        const double time = 2.0;
        const double field = 1000.0;
        var trackerIndex = -1;
        var transitionIndex = -1;
        var particleIndex = -1;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                var transitions = model.Transitions;
                for (var collection = 0; collection < transitions.JumpCollections.Length && trackerIndex < 0; collection++)
                {
                    for (var particle = 1; particle < model.ParticleCount; particle++)
                    {
                        var index = transitions.GlobalTrackerMapping[collection * model.ParticleCount + particle];
                        if (index >= 0)
                        {
                            trackerIndex = index;
                            transitionIndex = collection;
                            particleIndex = particle;
                            break;
                        }
                    }
                }

                if (trackerIndex < 0)
                {
                    return;
                }

                EvaluationStateBuilder.SetSingleParticle(
                    doc,
                    model,
                    info,
                    particleIndex,
                    new Vector3D(0, 0, 0));
                doc.Metadata.TrackerCounts.Global = (uint)(trackerIndex + 1);
                var global = new McsVector3[trackerIndex + 1];
                for (var index = 0; index < global.Length; index++)
                {
                    global[index] = new McsVector3(0, 0, 0);
                }

                global[trackerIndex] = new McsVector3(0.4, 0.1, 0);
                doc.GlobalTrackers = [.. global];
                doc.Metadata.TrackerCounts.Static = 0;
                doc.StaticTrackers = [];
                doc.JumpStatistics = [];
            },
            electricFieldVm: field,
            simulatedTimeS: time);
        if (trackerIndex < 0)
        {
            return;
        }

        var result = Assert.Single(await new TransitionMobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var entry = result.Trackers.Single(item => item.GlobalTrackerIndex == trackerIndex);
        var expected = EvaluationStateBuilder.ToCartesian(sample.Model, new Vector3D(0.4, 0.1, 0)) * 1e-10;
        var charge = sample.Model.ParticleCharges[particleIndex];
        var carrier = charge != 0 && !sample.Model.ParticleVacancyFlags[particleIndex];
        var volume = sample.Context.Geometry.SupercellVolumeM3!.Value;
        var density = 1.0 / volume;
        Assert.Equal(transitionIndex, entry.TransitionIndex);
        Assert.Equal(particleIndex, entry.ParticleIndex);
        Assert.Equal(1, entry.N_s);
        Assert.Equal(expected.X, entry.DisplacementM!.Value.X, 12);
        Assert.Equal(expected.Y, entry.DisplacementM!.Value.Y, 12);
        Assert.Equal(expected.Magnitude, entry.RadialDisplacementM!.Value, 12);
        Assert.Equal(expected.X, entry.MeanDisplacementM!.Value.X, 12);
        if (carrier)
        {
            var mobility = expected.X / (field * time);
            var conductivity = mobility * charge * density * 1.602176634e-19;
            Assert.Equal(mobility, entry.MobilityM2PerVs!.Value, 12);
            Assert.Equal(conductivity, entry.ConductivityContributionSPerM!.Value, 12);
        }
        else
        {
            Assert.Null(entry.MobilityM2PerVs);
            Assert.Null(entry.ConductivityContributionSPerM);
        }
    }

    [Fact]
    public async Task ZeroFieldAndZeroTimeGuardTransportButKeepDisplacement()
    {
        using var temp = new TemporaryDirectory();
        var trackerIndex = -1;
        var particleIndex = -1;
        await using var sample = await EvaluationSample.CreateAsync(
            temp.Path,
            (doc, model, info) =>
            {
                for (var collection = 0; collection < model.Transitions.JumpCollections.Length && trackerIndex < 0; collection++)
                {
                    for (var particle = 1; particle < model.ParticleCount; particle++)
                    {
                        var index = model.Transitions.GlobalTrackerMapping[collection * model.ParticleCount + particle];
                        if (index >= 0)
                        {
                            trackerIndex = index;
                            particleIndex = particle;
                            break;
                        }
                    }
                }

                if (trackerIndex < 0)
                {
                    return;
                }

                EvaluationStateBuilder.SetSingleParticle(doc, model, info, particleIndex, new Vector3D(0, 0, 0));
                doc.Metadata.TrackerCounts.Global = (uint)(trackerIndex + 1);
                var global = new McsVector3[trackerIndex + 1];
                for (var index = 0; index < global.Length; index++)
                {
                    global[index] = new McsVector3(0, 0, 0);
                }

                global[trackerIndex] = new McsVector3(0.4, 0, 0);
                doc.GlobalTrackers = [.. global];
            },
            electricFieldVm: 0.0,
            simulatedTimeS: 2.0);
        if (trackerIndex < 0)
        {
            return;
        }

        var result = Assert.Single(await new TransitionMobilityEvaluation(sample.Package, JobQuery.All).RunAsync());
        var entry = result.Trackers.Single(item => item.GlobalTrackerIndex == trackerIndex);
        Assert.NotNull(entry.DisplacementM);
        Assert.Null(entry.MobilityM2PerVs);
        Assert.Null(entry.ConductivityContributionSPerM);
    }
}
