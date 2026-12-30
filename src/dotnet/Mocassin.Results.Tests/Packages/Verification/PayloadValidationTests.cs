// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using MessagePack;
using Microsoft.Data.Sqlite;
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
    public void RuleStateAdmissionAndSymbolConservationAreChecked()
    {
        var payload = Model();
        var rule = payload.Transitions.JumpRules[0];

        var notAdmitted = rule with { State0 = (rule.State0 & ~0x3FUL) | 3UL };
        Assert.Contains(
            ValidateModel(WithRule(payload, notAdmitted)),
            static error => error.Contains("not admitted", StringComparison.Ordinal));

        var nonConserving = rule with
        {
            State2 = (rule.State2 & ~(0x3FUL << 12)) | (1UL << 12),
        };
        Assert.Contains(
            ValidateModel(WithRule(payload, nonConserving)),
            static error => error.Contains("symbols", StringComparison.Ordinal));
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

    [Fact]
    public void LatticeDimensionsRejectOverflowAndSignedLimit()
    {
        var lattice = Lattice();

        var overflowing = lattice with
        {
            LatticeSize = ImmutableArray.Create(2_147_483_648u, 2_147_483_648u, 2_147_483_648u),
            Lattice = ImmutableArray<byte>.Empty,
        };
        var overflowErrors = new List<string>();
        PackageVerificationChecks.ValidateLattice(
            overflowing,
            particleCount: 5,
            lattice.PositionCount,
            overflowErrors);
        Assert.Contains(
            overflowErrors,
            static error => error.Contains("overflow", StringComparison.OrdinalIgnoreCase));

        var tooLarge = lattice with
        {
            LatticeSize = ImmutableArray.Create(1u << 15, 1u << 15, 1u << 15),
            Lattice = ImmutableArray<byte>.Empty,
        };
        var limitErrors = new List<string>();
        PackageVerificationChecks.ValidateLattice(
            tooLarge,
            particleCount: 5,
            lattice.PositionCount,
            limitErrors);
        Assert.Contains(
            limitErrors,
            static error => error.Contains("signed 32-bit", StringComparison.Ordinal));
    }

    [Fact]
    public void ClusterBytePositionBoundIsTenSlots()
    {
        var payload = MultiCentreClusterModel();
        var baseErrors = new List<string>();
        PackageVerificationChecks.ValidateModel(payload, baseErrors);
        Assert.Empty(baseErrors);

        var environmentIndex = Enumerable.Range(0, payload.Structure.Environments.Length)
            .First(index => !payload.Structure.Environments[index].Clusters.IsDefaultOrEmpty);
        var environment = payload.Structure.Environments[environmentIndex];
        var mutatedLink = environment.Clusters[0] with { BytePosition = 10 };
        var mutatedEnvironment = environment with
        {
            Clusters = environment.Clusters.SetItem(0, mutatedLink),
        };
        var mutated = payload with
        {
            Structure = payload.Structure with
            {
                SiteCount = payload.Structure.PositionCount,
                Environments = payload.Structure.Environments.SetItem(environmentIndex, mutatedEnvironment),
            },
        };

        Assert.Contains(
            ValidateModel(mutated),
            static error => error.Contains("cluster link out of range", StringComparison.Ordinal));

        var boundaryEnvironment = environment with
        {
            Clusters = environment.Clusters.SetItem(0, environment.Clusters[0] with { BytePosition = 9 }),
        };
        var boundary = payload with
        {
            Structure = payload.Structure with
            {
                SiteCount = payload.Structure.PositionCount,
                Environments = payload.Structure.Environments.SetItem(environmentIndex, boundaryEnvironment),
            },
        };
        Assert.Empty(ValidateModel(boundary));
    }

    [Fact]
    public void JobSettingsBoundsAreChecked()
    {
        var model = Model();
        var job = Job();
        var cases = new (JobPayload Payload, string Expected)[]
        {
            (job with { TemperatureK = 0.0 }, "temperature_k"),
            (job with { TargetMcsp = 0 }, "target_mcsp"),
            (
                job with
                {
                    ElectricFieldVm = 1.0,
                    ElectricFieldDirection = ImmutableArray.Create(2.0, 0.0, 0.0),
                },
                "unit vector"
            ),
            (job with { Kind = "kmc", BreakTolerance = 0.5 }, "MMC-only"),
            (job with { Kind = "kmc", BreakSampleLengthMcsp = 1 }, "MMC-only"),
            (job with { Kind = "mmc", PreRunMcsp = 1 }, "pre_run_mcsp"),
        };
        foreach (var (payload, expected) in cases)
        {
            Assert.Contains(
                ValidateJob(payload, model),
                error => error.Contains(expected, StringComparison.Ordinal));
        }

        var simulation = model.Simulations[0];
        var mutatedSimulation = simulation with
        {
            DefaultSettings = simulation.DefaultSettings with { TemperatureK = 0.0 },
        };
        Assert.Contains(
            ValidateModel(model with
            {
                Simulations = model.Simulations.SetItem(0, mutatedSimulation),
            }),
            static error => error.Contains("temperature_k", StringComparison.Ordinal));
    }

    [Fact]
    public void CollectionMaskPairOffsetAndTrackerLengthAreChecked()
    {
        var payload = AmendModel();
        var collection = payload.Transitions.JumpCollections[0] with
        {
            MobileParticleMask = payload.Transitions.JumpCollections[0].MobileParticleMask |
                                 (1UL << (int)payload.Particle.Count),
        };
        Assert.Contains(
            ValidateModel(payload with
            {
                Transitions = payload.Transitions with
                {
                    JumpCollections = payload.Transitions.JumpCollections.SetItem(0, collection),
                },
            }),
            static error => error.Contains("mobile_particle_mask", StringComparison.Ordinal));

        var environmentIndex = Enumerable.Range(0, payload.Structure.Environments.Length)
            .First(index => !payload.Structure.Environments[index].Pairs.IsDefaultOrEmpty);
        var environment = payload.Structure.Environments[environmentIndex];
        var pair = environment.Pairs[0] with
        {
            Offset = environment.Pairs[0].Offset.SetItem(
                0,
                payload.Structure.InteractionRange[0] + 2),
        };
        Assert.Contains(
            ValidateModel(payload with
            {
                Structure = payload.Structure with
                {
                    Environments = payload.Structure.Environments.SetItem(
                        environmentIndex,
                        environment with { Pairs = environment.Pairs.SetItem(0, pair) }),
                },
            }),
            static error => error.Contains("interaction_range", StringComparison.Ordinal));

        var rule = payload.Transitions.JumpRules[0];
        var shortened = rule with { TrackerOrder = rule.TrackerOrder.RemoveAt(0) };
        Assert.Contains(
            ValidateModel(WithRule(payload, shortened)),
            static error => error.Contains("tracker_order", StringComparison.Ordinal));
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

    private static LatticePayload Lattice() =>
        MessagePackSerializer.Deserialize<LatticePayload>(File.ReadAllBytes(
            RepositoryPaths.Combine("tests", "contracts", "packages", "msl-v1", "payloads", "lattice-1.bin")));

    private static ModelPayload MultiCentreClusterModel() =>
        MessagePackSerializer.Deserialize<ModelPayload>(File.ReadAllBytes(
            RepositoryPaths.Combine(
                "tests",
                "contracts",
                "packages",
                "step-14-multi-centre-cluster",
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

    [Fact]
    public async Task AOverflowingLatticeDimensionIsPkg005()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var lattice = PackageTestSupport.DecodePayload<LatticePayload>(
            await PackageTestSupport.ReadLatticePayloadAsync(built.Path));
        var mutated = lattice with
        {
            LatticeSize = ImmutableArray.Create(2_147_483_648u, 2_147_483_648u, 2_147_483_648u),
            Lattice = ImmutableArray<byte>.Empty,
        };
        var signature = LatticeSignatureV1.Compute(built.Applied.ModelSignature, mutated);
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await using (var update = connection.CreateCommand())
            {
                update.CommandText = """
                    UPDATE lattices
                    SET payload = $payload, signature = $signature
                    WHERE lattice_id = (SELECT MIN(lattice_id) FROM lattices);
                    """;
                update.Parameters.Add("$payload", SqliteType.Blob).Value = PackageTestSupport.Encode(mutated);
                update.Parameters.Add("$signature", SqliteType.Text).Value = signature;
                await update.ExecuteNonQueryAsync();
            }

            await using (var updateJobs = connection.CreateCommand())
            {
                updateJobs.CommandText = """
                    UPDATE jobs SET lattice_a = $a, lattice_b = $b, lattice_c = $c WHERE job_id = 1;
                    """;
                updateJobs.Parameters.Add("$a", SqliteType.Integer).Value = unchecked((int)2_147_483_648u);
                updateJobs.Parameters.Add("$b", SqliteType.Integer).Value = unchecked((int)2_147_483_648u);
                updateJobs.Parameters.Add("$c", SqliteType.Integer).Value = unchecked((int)2_147_483_648u);
                await updateJobs.ExecuteNonQueryAsync();
            }
        }

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Code == "PKG005" &&
                                 diagnostic.Message.Contains("overflow", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ACorruptJobTemperatureSettingIsPkg010()
    {
        using var temp = new TemporaryDirectory();
        var built = await PackageTestSupport.BuildAsync(temp.Path, jobCount: 1);
        var payload = PackageTestSupport.DecodePayload<JobPayload>(
            await PackageTestSupport.ReadJobPayloadAsync(built.Path));
        var mutated = payload with { TemperatureK = 0.0 };
        await PackageTestSupport.WriteJobPayloadAsync(built.Path, 1, PackageTestSupport.Encode(mutated));
        await using (var connection = await PackageTestSupport.OpenReadWriteAsync(built.Path))
        {
            await using var update = connection.CreateCommand();
            update.CommandText = "UPDATE jobs SET temperature_k = 0.0 WHERE job_id = 1;";
            await update.ExecuteNonQueryAsync();
        }

        var report = await VerifyAsync(built.Path);

        Assert.False(report.IsValid);
        Assert.Contains(
            report.Diagnostics,
            static diagnostic => diagnostic.Code == "PKG010" &&
                                 diagnostic.Message.Contains("temperature_k", StringComparison.Ordinal));
    }

    private static Task<PackageVerificationReport> VerifyAsync(string path) =>
        new PackageVerifier().VerifyAsync(path, new PackageVerificationOptions());
}
