// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using MessagePack;
using Mocassin.Contracts.Packages;
using Mocassin.Results.Packages;
using Mocassin.Results.Packages.Internal;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Packages.Verification;

/// <summary>
/// Covers the model and job payload bounds and semantic checks used by the verifier.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class PayloadValidationTests
{
    [Fact]
    public void TheFixturePayloadsPassDirectValidation()
    {
        var modelErrors = new List<string>();
        var jobErrors = new List<string>();

        PackageVerificationChecks.ValidateModel(Model(), modelErrors);
        PackageVerificationChecks.ValidateJob(Job(), Model(), jobErrors);

        Assert.Empty(modelErrors);
        Assert.Empty(jobErrors);
    }

    [Fact]
    public void DirectionPositionIdAndCollectionIdBoundsAreChecked()
    {
        var payload = Model();
        var direction = payload.Transitions.JumpDirections[0];

        Assert.Contains(
            ValidateModel(WithDirection(payload, direction with { PositionId = payload.Structure.PositionCount })),
            static error => error.Contains("position_id", StringComparison.Ordinal));
        Assert.Contains(
            ValidateModel(WithDirection(
                payload,
                direction with { CollectionId = (uint)payload.Transitions.JumpCollections.Length })),
            static error => error.Contains("collection_id", StringComparison.Ordinal));
    }

    [Fact]
    public void PathNodeShapeLengthAndPositionBoundsAreChecked()
    {
        var payload = Model();
        var direction = payload.Transitions.JumpDirections[0];
        var path = direction.Path.SetItem(0, ImmutableArray.Create(0, 0));
        Assert.Contains(
            ValidateModel(WithDirection(payload, direction with { Path = path })),
            static error => error.Contains("path node", StringComparison.Ordinal));

        var outOfRange = direction.Path.SetItem(
            1,
            ImmutableArray.Create(0, 0, 0, (int)payload.Structure.PositionCount));
        Assert.Contains(
            ValidateModel(WithDirection(payload, direction with { Path = outOfRange })),
            static error => error.Contains("path node", StringComparison.Ordinal));

        var truncated = direction.Path.Take(1).ToImmutableArray();
        var nodeDisplacements = direction.NodeDisplacements?.Take(1).ToImmutableArray();
        var movement = direction.Movement.Take(1).ToImmutableArray();
        Assert.Contains(
            ValidateModel(WithDirection(
                payload,
                direction with
                {
                    Path = truncated,
                    Movement = movement,
                    NodeDisplacements = nodeDisplacements,
                })),
            static error => error.Contains("2 to 10", StringComparison.Ordinal));
    }

    [Fact]
    public void MovementPathVectorAndLengthBoundsAreChecked()
    {
        var payload = Model();
        var direction = payload.Transitions.JumpDirections[0];

        Assert.Contains(
            ValidateModel(WithDirection(
                payload,
                direction with { Movement = direction.Movement.SetItem(0, ImmutableArray.Create(0.0, 0.0)) })),
            static error => error.Contains("movement", StringComparison.Ordinal));
        Assert.Contains(
            ValidateModel(WithDirection(
                payload,
                direction with
                {
                    Movement = direction.Movement.SetItem(
                        0,
                        ImmutableArray.Create(double.NaN, 0.0, 0.0)),
                })),
            static error => error.Contains("movement", StringComparison.Ordinal));
        Assert.Contains(
            ValidateModel(WithDirection(
                payload,
                direction with
                {
                    PathVector = direction.PathVector.SetItem(0, double.PositiveInfinity),
                })),
            static error => error.Contains("path_vector", StringComparison.Ordinal));
        Assert.Contains(
            ValidateModel(WithDirection(payload, direction with { Length = -1.0 })),
            static error => error.Contains("length", StringComparison.Ordinal));
    }

    [Fact]
    public void RuleStateCodesCheckSixBitValuesAndUnusedBits()
    {
        var payload = Model();
        var rule = payload.Transitions.JumpRules[0];
        var collection = payload.Transitions.JumpCollections[(int)rule.CollectionId];
        var pathLength = payload.Transitions.JumpDirections[(int)collection.DirectionIds[0]].Path.Length;

        var badParticle = (rule.State0 & ~0x3FUL) | 63UL;
        foreach (var (expected, mutated) in new[]
                 {
                     ("state0", rule with { State0 = badParticle }),
                     ("state1", rule with { State1 = badParticle }),
                     ("state2", rule with { State2 = badParticle }),
                     ("bits above", rule with { State2 = rule.State2 | (1UL << (6 * pathLength)) }),
                 })
        {
            Assert.Contains(
                ValidateModel(WithRule(payload, mutated)),
                error => error.Contains(expected, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void SelectionMaskAndPositionVector4AreChecked()
    {
        var payload = Model();
        var environment = payload.Structure.Environments[0];
        var mutatedEnvironment = environment with
        {
            SelectionParticleMask = environment.SelectionParticleMask | (1UL << (int)payload.Particle.Count),
        };
        Assert.Contains(
            ValidateModel(payload with
            {
                Structure = payload.Structure with
                {
                    Environments = payload.Structure.Environments.SetItem(0, mutatedEnvironment),
                },
            }),
            static error => error.Contains("selection_particle_mask", StringComparison.Ordinal));

        var position = payload.Structure.Positions[1];
        var mutatedPosition = position with { Vector4 = position.Vector4.SetItem(0, 1) };
        Assert.Contains(
            ValidateModel(payload with
            {
                Structure = payload.Structure with
                {
                    Positions = payload.Structure.Positions.SetItem(1, mutatedPosition),
                },
            }),
            static error => error.Contains("vector4", StringComparison.Ordinal));
    }

    [Fact]
    public void ClusterParticleTableMappingOrderAndRangeAreChecked()
    {
        var payload = AmendModel();
        var table = Assert.Single(payload.Energy.ClusterTables);
        var unsorted = table.ParticleTableMapping.Length >= 2
            ? table.ParticleTableMapping.SetItem(
                0,
                table.ParticleTableMapping[1]).SetItem(
                1,
                table.ParticleTableMapping[0])
            : ImmutableArray.Create((byte)2, (byte)1);
        Assert.Contains(
            ValidateModel(WithClusterTable(
                payload,
                table with { ParticleTableMapping = unsorted })),
            static error => error.Contains("particle_table_mapping", StringComparison.Ordinal));

        var outOfRange = table.ParticleTableMapping.SetItem(
            0,
            (byte)payload.Particle.Count);
        Assert.Contains(
            ValidateModel(WithClusterTable(
                payload,
                table with { ParticleTableMapping = outOfRange })),
            static error => error.Contains("particle-table mapping", StringComparison.Ordinal));
    }

    [Fact]
    public void JobSimulationIndexKindAndOptimizerBoundsAreChecked()
    {
        var model = Model();
        var job = Job();

        Assert.Contains(
            ValidateJob(
                job with { SimulationIndex = (uint)model.Simulations.Length },
                model),
            static error => error.Contains("simulation_index", StringComparison.Ordinal));

        var simulations = model.Simulations.SetItem(
            0,
            model.Simulations[0] with
            {
                Kind = model.Simulations[0].Kind == "kmc" ? "mmc" : "kmc",
            });
        Assert.Contains(
            ValidateJob(job, model with { Simulations = simulations }),
            static error => error.Contains("referenced simulation", StringComparison.Ordinal));

        var optimizer = job.SelectionOptimizers.Length > 0
            ? job.SelectionOptimizers[0]
            : new SelectionOptimizerPayload(0, 0);
        Assert.Contains(
            ValidateJob(
                job with
                {
                    SelectionOptimizers = [optimizer with { PositionId = model.Structure.PositionCount }],
                },
                model),
            static error => error.Contains("position_id", StringComparison.Ordinal));
        Assert.Contains(
            ValidateJob(
                job with
                {
                    SelectionOptimizers = [optimizer with { ParticleId = byte.MaxValue }],
                },
                model),
            static error => error.Contains("particle_id", StringComparison.Ordinal));
        Assert.Contains(
            ValidateJob(
                job with
                {
                    SelectionOptimizers =
                    [
                        new SelectionOptimizerPayload(1, 0),
                        new SelectionOptimizerPayload(0, 0),
                    ],
                },
                model),
            static error => error.Contains("sorted", StringComparison.Ordinal));
    }

    private static ModelPayload Model() =>
        MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "payloads", "model-1.bin")));

    private static JobPayload Job() =>
        MessagePackSerializer.Deserialize<JobPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "payloads", "job-1.bin")));

    private static ModelPayload AmendModel() =>
        MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine(
                "tests",
                "contracts",
                "packages",
                "step-11-amend-2",
                "payloads",
                "model-1.bin")));

    private static List<string> ValidateModel(ModelPayload payload)
    {
        var errors = new List<string>();
        PackageVerificationChecks.ValidateModel(payload, errors);
        return errors;
    }

    private static List<string> ValidateJob(JobPayload payload, ModelPayload model)
    {
        var errors = new List<string>();
        PackageVerificationChecks.ValidateJob(payload, model, errors);
        return errors;
    }

    private static ModelPayload WithDirection(ModelPayload payload, JumpDirectionPayload direction) =>
        payload with
        {
            Transitions = payload.Transitions with
            {
                JumpDirections = payload.Transitions.JumpDirections.SetItem(0, direction),
            },
        };

    private static ModelPayload WithRule(ModelPayload payload, JumpRulePayload rule) =>
        payload with
        {
            Transitions = payload.Transitions with
            {
                JumpRules = payload.Transitions.JumpRules.SetItem(0, rule),
            },
        };

    private static ModelPayload WithClusterTable(ModelPayload payload, ClusterTablePayload table) =>
        payload with
        {
            Energy = payload.Energy with
            {
                ClusterTables = payload.Energy.ClusterTables.SetItem(0, table),
            },
        };
}

/// <summary>
/// Covers end-to-end verifier diagnostics for corrupt model and job payload classes.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class VerifierCorruptPayloadClassTests
{
    [Fact]
    public async Task ACorruptRuleStateCodeIsPkg010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path);
        var payload = PackageTestSupport.DecodePayload<ModelPayload>(
            await PackageTestSupport.ReadModelPayloadAsync(built.Path));
        var rule = payload.Transitions.JumpRules[0];
        var mutated = payload with
        {
            Transitions = payload.Transitions with
            {
                JumpRules = payload.Transitions.JumpRules.SetItem(
                    0,
                    rule with { State0 = (rule.State0 & ~0x3FUL) | 63UL }),
            },
        };
        await PackageTestSupport.WriteModelPayloadAsync(built.Path, PackageTestSupport.Encode(mutated));

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG010");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Message.Contains("state0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACorruptDirectionPositionOrCollectionIsPkg010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path);
        var payload = PackageTestSupport.DecodePayload<ModelPayload>(
            await PackageTestSupport.ReadModelPayloadAsync(built.Path));
        var direction = payload.Transitions.JumpDirections[0];
        var mutated = payload with
        {
            Transitions = payload.Transitions with
            {
                JumpDirections = payload.Transitions.JumpDirections.SetItem(
                    0,
                    direction with { CollectionId = (uint)payload.Transitions.JumpCollections.Length }),
            },
        };
        await PackageTestSupport.WriteModelPayloadAsync(built.Path, PackageTestSupport.Encode(mutated));

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG010");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Message.Contains("collection_id", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACorruptPathNodeIsPkg010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path);
        var payload = PackageTestSupport.DecodePayload<ModelPayload>(
            await PackageTestSupport.ReadModelPayloadAsync(built.Path));
        var direction = payload.Transitions.JumpDirections[0];
        var mutated = payload with
        {
            Transitions = payload.Transitions with
            {
                JumpDirections = payload.Transitions.JumpDirections.SetItem(
                    0,
                    direction with
                    {
                        Path = direction.Path.SetItem(0, ImmutableArray.Create(0, 0, 0, 999)),
                    }),
            },
        };
        await PackageTestSupport.WriteModelPayloadAsync(built.Path, PackageTestSupport.Encode(mutated));

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG010");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Message.Contains("path node", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACorruptJobSimulationIndexIsPkg010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path);
        var payload = PackageTestSupport.DecodePayload<JobPayload>(
            await PackageTestSupport.ReadJobPayloadAsync(built.Path));
        var mutated = payload with { SimulationIndex = 999 };
        await PackageTestSupport.WriteJobPayloadAsync(
            built.Path,
            jobId: 1,
            PackageTestSupport.Encode(mutated));

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG010");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Message.Contains("simulation_index", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACorruptJobOptimizerBoundIsPkg010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path);
        var payload = PackageTestSupport.DecodePayload<JobPayload>(
            await PackageTestSupport.ReadJobPayloadAsync(built.Path));
        var mutated = payload with
        {
            SelectionOptimizers = [new SelectionOptimizerPayload(999, 0)],
        };
        await PackageTestSupport.WriteJobPayloadAsync(
            built.Path,
            jobId: 1,
            PackageTestSupport.Encode(mutated));

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(report.Diagnostics, static diagnostic => diagnostic.Code == "PKG010");
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Message.Contains("optimizer", StringComparison.Ordinal));
    }

    private static Task<PackageVerificationReport> VerifyAsync(string path) =>
        new PackageVerifier().VerifyAsync(path, new PackageVerificationOptions());
}
