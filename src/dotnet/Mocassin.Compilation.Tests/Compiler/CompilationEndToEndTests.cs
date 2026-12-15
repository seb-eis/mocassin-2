// SPDX-License-Identifier: MIT

using Mocassin.Compilation.Signatures;

namespace Mocassin.Compilation.Tests.Compiler;

/// <summary>
/// Exercises the complete compiler through its public API on a real project.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class CompilationEndToEndTests
{
    [Fact]
    public async Task CeriaKmcCompilesDeterministicallyThroughThePublicApi()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var compiler = new ModelCompiler();

        var first = compiler.Compile(project);
        var second = compiler.Compile(project);

        Assert.True(first.IsSuccess, string.Join(Environment.NewLine, first.Diagnostics.Select(static item => item.ToString())));
        Assert.True(second.IsSuccess);
        Assert.NotNull(first.Model);
        Assert.NotNull(second.Model);
        Assert.False(string.IsNullOrWhiteSpace(first.Model!.ModelSignature));
        Assert.Equal(first.Model.ModelSignature, second.Model!.ModelSignature);
        Assert.Equal(CompiledModelJson.Write(first.Model), CompiledModelJson.Write(second.Model));
        Assert.Contains("compiled-inspection-v1", CompiledModelJson.Write(first.Model), StringComparison.Ordinal);
        Assert.NotEmpty(first.Model.Transitions.Rules);
        Assert.NotEmpty(first.Model.Simulations);
        Assert.Equal(10, first.Report.Stages.Length);
    }

    [Fact]
    public async Task RuntimeSettingsDoNotChangeTheModelSignature()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var compiler = new ModelCompiler();
        var baseline = compiler.Compile(project);
        var simulation = (Core.Model.Simulations.KineticSimulation)project.Model.Simulations[0];
        var changed = project with
        {
            Model = project.Model with
            {
                Simulations = [simulation with { TemperatureK = 1500.0, TargetMcsp = 5000 }],
            },
        };

        var updated = compiler.Compile(changed);

        Assert.True(baseline.IsSuccess);
        Assert.True(updated.IsSuccess);
        Assert.Equal(baseline.Model!.ModelSignature, updated.Model!.ModelSignature);
    }

    [Fact]
    public async Task CallerCacheReusesStructureRulesAndSigningKeys()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var cache = new RecordingCache(256);
        var compiler = new ModelCompiler();
        var options = new CompilationOptions { Cache = cache };

        Assert.True(compiler.Compile(project, options).IsSuccess);
        Assert.True(compiler.Compile(project, options).IsSuccess);

        Assert.Contains(cache.Hits, static key => key.StartsWith("structure|", StringComparison.Ordinal));
        Assert.Contains(cache.Hits, static key => key.StartsWith("rules|", StringComparison.Ordinal));
        Assert.Contains(cache.Hits, static key => key.StartsWith("signing|", StringComparison.Ordinal));
        Assert.Same(cache, options.Cache);
    }


    [Fact]
    public async Task TemplateSiteEnergyEditReusesStructureRulesEncodingAndSigningCaches()
    {
        var bare = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var site = bare.Structure.Sites[0];
        var set = bare.Model.ParticleSets.First(candidate => candidate.Id == site.ParticleSetId);
        var template = new Core.Model.ParameterizationTemplate(
            Core.Ids.ParameterizationId.New(),
            "Template",
            "signature",
            DateTimeOffset.UnixEpoch,
            siteEnergies:
            [
                new Core.Model.SiteEnergyValue(site.Id, set.ParticleIds[0], new Core.Units.EnergyEv(0.5)),
            ]);
        var project = bare with { Parameterizations = [template] };
        var cache = new RecordingCache(256);
        var compiler = new ModelCompiler();
        var options = new CompilationOptions { Cache = cache };
        var baseline = compiler.Compile(project, options);
        Assert.True(baseline.IsSuccess);
        cache.Hits.Clear();

        var entry = template.SiteEnergies[0];
        var edited = project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies =
                    [
                        .. template.SiteEnergies.Where(candidate =>
                            candidate.SiteId != entry.SiteId || candidate.ParticleId != entry.ParticleId),
                        new Core.Model.SiteEnergyValue(
                            entry.SiteId,
                            entry.ParticleId,
                            new Core.Units.EnergyEv(entry.Energy.Value + 0.25)),
                    ],
                },
            ],
        };
        var updated = compiler.Compile(edited, options);

        Assert.True(updated.IsSuccess);
        Assert.Equal(baseline.Model!.ModelSignature, updated.Model!.ModelSignature);
        Assert.Equal(
            CompiledModelJson.Write(baseline.Model),
            CompiledModelJson.Write(updated.Model));
        Assert.Contains(cache.Hits, static key => key.StartsWith("structure|", StringComparison.Ordinal));
        Assert.Contains(cache.Hits, static key => key.StartsWith("rules|", StringComparison.Ordinal));
        Assert.Contains(cache.Hits, static key => key.StartsWith("encoding|", StringComparison.Ordinal));
        Assert.Contains(cache.Hits, static key => key.StartsWith("signing|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EncodingKeyReusesOnParameterizationEditAndMissesOnModelOrRuntimeEdit()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var site = project.Structure.Sites[0];
        var set = project.Model.ParticleSets.First(candidate => candidate.Id == site.ParticleSetId);
        var template = new Core.Model.ParameterizationTemplate(
            Core.Ids.ParameterizationId.New(),
            "Template",
            "signature",
            DateTimeOffset.UnixEpoch,
            siteEnergies:
            [
                new Core.Model.SiteEnergyValue(site.Id, set.ParticleIds[0], new Core.Units.EnergyEv(0.5)),
            ]);
        var withTemplate = project with { Parameterizations = [template] };
        var cache = new RecordingCache(256);
        var compiler = new ModelCompiler();
        var options = new CompilationOptions { Cache = cache };
        Assert.True(compiler.Compile(withTemplate, options).IsSuccess);

        cache.Hits.Clear();
        var changedTemplate = withTemplate with
        {
            Parameterizations = [template with { SiteEnergies = [new Core.Model.SiteEnergyValue(site.Id, set.ParticleIds[0], new Core.Units.EnergyEv(-0.5))] }],
        };
        Assert.True(compiler.Compile(changedTemplate, options).IsSuccess);
        Assert.Contains(cache.Hits, static key => key.StartsWith("encoding|", StringComparison.Ordinal));

        cache.Hits.Clear();
        var simulation = (Core.Model.Simulations.KineticSimulation)changedTemplate.Model.Simulations[0];
        var changedRuntime = changedTemplate with
        {
            Model = changedTemplate.Model with
            {
                Simulations = [simulation with { TemperatureK = 1500.0 }],
            },
        };
        Assert.True(compiler.Compile(changedRuntime, options).IsSuccess);
        Assert.DoesNotContain(cache.Hits, static key => key.StartsWith("encoding|", StringComparison.Ordinal));
    }

    private sealed class RecordingCache(int capacity) : ICompilationCache
    {
        private readonly StageCache inner = new(capacity);

        public HashSet<string> Hits { get; } = new(StringComparer.Ordinal);

        public CompilationCacheStatistics Statistics => inner.Statistics;

        public bool TryGet<T>(string key, out T? value)
            where T : class
        {
            var found = inner.TryGet(key, out value);
            if (found)
            {
                Hits.Add(key);
            }

            return found;
        }

        public T GetOrAdd<T>(string key, Func<T> factory)
            where T : class => inner.GetOrAdd(key, factory);
    }
}

/// <summary>
/// Covers the simulation-selection cache key.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationSelectionHashTests
{
    [Fact]
    public async Task RuntimeSettingsDoNotChangeTheSelectionHashButReferencesDo()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var baseline = ProjectHasher.ComputeSimulationSelection(project);
        var simulation = (Core.Model.Simulations.KineticSimulation)project.Model.Simulations[0];
        var changed = project with
        {
            Model = project.Model with
            {
                Simulations = [simulation with { TemperatureK = 1600.0 }],
            },
        };

        Assert.Equal(baseline, ProjectHasher.ComputeSimulationSelection(changed));

        var withoutTransition = changed with
        {
            Model = changed.Model with
            {
                Simulations = [(Core.Model.Simulations.KineticSimulation)changed.Model.Simulations[0] with { TransitionIds = [] }],
            },
        };
        Assert.NotEqual(baseline, ProjectHasher.ComputeSimulationSelection(withoutTransition));
    }
}

/// <summary>
/// Covers cache invalidation for single-domain edits.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class CacheInvalidationTests
{
    [Fact]
    public async Task ParticleChargeEditMissesTheRulesCacheAndChangesTheModel()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var cache = new RecordingRecordingCache(256);
        var compiler = new ModelCompiler();
        var options = new CompilationOptions { Cache = cache };
        var baseline = compiler.Compile(project, options);
        Assert.True(baseline.IsSuccess);
        cache.Hits.Clear();

        var oxygen = project.Particles.First(static particle => particle.Symbol == "O");
        var edited = project with
        {
            Model = project.Model with
            {
                Particles = [.. project.Particles.Select(particle => particle.Id == oxygen.Id
                    ? particle with { Charge = new Core.Units.ChargeElementary(-1.0) }
                    : particle)],
            },
        };
        var updated = compiler.Compile(edited, options);

        Assert.True(updated.IsSuccess);
        Assert.NotEqual(baseline.Model!.ModelSignature, updated.Model!.ModelSignature);
        Assert.DoesNotContain(cache.Hits, static key => key.StartsWith("rules|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnergyEnvironmentEditReusesStructureAndRulesButMissesEncoding()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var cache = new RecordingRecordingCache(256);
        var compiler = new ModelCompiler();
        var options = new CompilationOptions { Cache = cache };
        Assert.True(compiler.Compile(project, options).IsSuccess);
        cache.Hits.Clear();

        var edited = project with
        {
            Model = project.Model with
            {
                StableEnvironment = project.Model.StableEnvironment with
                {
                    Cutoff = new Core.Units.LengthAngstrom(2.5),
                },
            },
        };
        var updated = compiler.Compile(edited, options);

        Assert.True(updated.IsSuccess);
        Assert.Contains(cache.Hits, static key => key.StartsWith("structure|", StringComparison.Ordinal));
        Assert.Contains(cache.Hits, static key => key.StartsWith("rules|", StringComparison.Ordinal));
        Assert.DoesNotContain(cache.Hits, static key => key.StartsWith("encoding|", StringComparison.Ordinal));
    }

    private sealed class RecordingRecordingCache(int capacity) : ICompilationCache
    {
        private readonly StageCache inner = new(capacity);

        public HashSet<string> Hits { get; } = new(StringComparer.Ordinal);

        public CompilationCacheStatistics Statistics => inner.Statistics;

        public bool TryGet<T>(string key, out T? value)
            where T : class
        {
            var found = inner.TryGet(key, out value);
            if (found)
            {
                Hits.Add(key);
            }

            return found;
        }

        public T GetOrAdd<T>(string key, Func<T> factory)
            where T : class => inner.GetOrAdd(key, factory);
    }
}

/// <summary>
/// Covers structure-cache invalidation when particle-set membership changes.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class ParticleSetCacheTests
{
    [Fact]
    public async Task ParticleSetMembershipEditMissesTheStructureCache()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);
        var cache = new RecordingSetCache(256);
        var compiler = new ModelCompiler();
        var options = new CompilationOptions { Cache = cache };
        var baseline = compiler.Compile(project, options);
        Assert.True(baseline.IsSuccess);
        cache.Hits.Clear();

        var oxygen = project.Particles.First(static particle => particle.Symbol == "O");
        var site = project.Structure.Sites[0];
        var set = project.Model.ParticleSets.First(item => item.Id == site.ParticleSetId);
        var reduced = set with { ParticleIds = [oxygen.Id] };
        var edited = project with
        {
            Model = project.Model with
            {
                ParticleSets = [.. project.Model.ParticleSets.Select(item => item.Id == reduced.Id ? reduced : item)],
            },
        };
        var updated = compiler.Compile(edited, options);

        Assert.True(updated.IsSuccess);
        Assert.NotEqual(baseline.Model!.ModelSignature, updated.Model!.ModelSignature);
        Assert.DoesNotContain(cache.Hits, static key => key.StartsWith("structure|", StringComparison.Ordinal));
    }

    private sealed class RecordingSetCache(int capacity) : ICompilationCache
    {
        private readonly StageCache inner = new(capacity);

        public HashSet<string> Hits { get; } = new(StringComparer.Ordinal);

        public CompilationCacheStatistics Statistics => inner.Statistics;

        public bool TryGet<T>(string key, out T? value)
            where T : class
        {
            var found = inner.TryGet(key, out value);
            if (found)
            {
                Hits.Add(key);
            }

            return found;
        }

        public T GetOrAdd<T>(string key, Func<T> factory)
            where T : class => inner.GetOrAdd(key, factory);
    }
}
