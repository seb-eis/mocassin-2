// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.Compilation.Compiler;
using Mocassin.Compilation.Transitions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Symmetry;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.Packages.Tests.Parameterization;

/// <summary>
/// Acceptance tests for <see cref="ParameterizationFactory.Create"/> and <see cref="ParameterizationFactory.Describe"/>.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationFactoryTests
{
    private static readonly DateTimeOffset created = DateTimeOffset.Parse(
        "2026-11-14T12:00:00Z",
        CultureInfo.InvariantCulture);

    [Fact]
    public async Task CreatedTemplateHasNoSiteEntries()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var factory = new ParameterizationFactory(new FixedTimeProvider(created));

        var result = factory.Create(project, model, new ParameterizationTemplateOptions { Name = "Ceria copy parameters" });

        Assert.Empty(result.Diagnostics);
        Assert.Equal(model.ModelSignature, result.Template.ModelSignature);
        Assert.Equal("Ceria copy parameters", result.Template.Name);
        Assert.Equal(created, result.Template.CreatedUtc);
        Assert.Equal(7, result.Template.Id.Value.Version);
        Assert.Empty(result.Template.SiteEnergies);

        var sets = result.Template.StablePairSets.AddRange(result.Template.UnstablePairSets);
        Assert.Equal(model.Energy.PairTableCount, sets.Length);
        Assert.Equal(
            model.Energy.PairTables.Select(static table => table.EnergyId).OrderBy(static id => id, StringComparer.Ordinal),
            sets.Select(static set => set.EnergyId).OrderBy(static id => id, StringComparer.Ordinal));
        Assert.All(sets, set => Assert.Empty(set.Entries));

        foreach (var table in model.Energy.PairTables)
        {
            var set = sets.Single(candidate => candidate.EnergyId == table.EnergyId);
            var geometry = ParameterizationTestSupport.Representative(model, table);
            Assert.Equal(geometry.CenterSiteId, set.CenterSiteId);
            Assert.Equal(geometry.PartnerSiteId, set.PartnerSiteId);
            Assert.Equal(geometry.DistanceBucketFm, set.DistanceBucketFm);
            Assert.Equal(geometry.IsChiral, set.IsChiral);
            var expectedStable = model.Structure.Sites[geometry.CenterSiteIndex].Stability ==
                                 Mocassin.Core.Model.Structure.SiteStability.Stable;
            Assert.Equal(expectedStable, result.Template.StablePairSets.Contains(set));
        }

        Assert.Equal(model.Energy.ClusterTableCount, result.Template.GroupSets.Length);
        Assert.All(result.Template.GroupSets, set => Assert.Empty(set.Entries));
        Assert.Empty(result.Template.TransitionRuleSets);
        Assert.Equal(ParameterizationFactory.Describe(project, model), result.Summary);
        Assert.False(result.Summary.HasExplicitValues);
    }

    [Fact]
    public async Task CeriaKmcCreatesKineticRuleHeadersOnly()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.CeriaKmc);
        var factory = new ParameterizationFactory(new FixedTimeProvider(created));

        var result = factory.Create(project, model, ParameterizationTemplateOptions.Default);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(model.Transitions.Collections.Length, result.Template.TransitionRuleSets.Length);
        foreach (var collection in model.Transitions.Collections)
        {
            var set = result.Template.TransitionRuleSets.Single(
                candidate => candidate.TransitionKind == collection.Transition.Kind &&
                             candidate.TransitionId == collection.Transition.Id);
            Assert.Empty(set.Rules);
            Assert.Equal(TransitionKind.Kinetic, set.TransitionKind);
        }

        Assert.Equal(model.Transitions.CollectionCount, result.Summary.KineticTransitionRuleSetCount);
        Assert.Equal(model.Transitions.RuleCount, result.Summary.KineticRuleSlotCount);
        Assert.Equal(0, result.Summary.NonParameterizableRuleSetCount);
        Assert.Equal(0, result.Summary.ExplicitRuleFrequencyCount);
        Assert.Equal(CompiledJumpRule.DefaultFrequencyHz, result.Summary.EffectiveFrequencyMinimumHz);
        Assert.Equal(CompiledJumpRule.DefaultFrequencyHz, result.Summary.EffectiveFrequencyMedianHz);
        Assert.Equal(CompiledJumpRule.DefaultFrequencyHz, result.Summary.EffectiveFrequencyMaximumHz);
    }

    [Fact]
    public async Task BariumZirconateReducesReferenceSitePairTables()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.BariumZirconate);
        Assert.Equal(4, model.Energy.PairTables.Length);
        Assert.Equal(51, model.Energy.PairGeometries.Length);
        Assert.DoesNotContain(model.Energy.PairGeometries, static geometry => geometry.IsChiral);

        var factory = new ParameterizationFactory(new FixedTimeProvider(created));
        var result = factory.Create(project, model, new ParameterizationTemplateOptions { Name = "Barium zirconate" });

        var sets = result.Template.StablePairSets.AddRange(result.Template.UnstablePairSets);
        Assert.Equal(4, sets.Length);
        Assert.Equal(4, sets.Select(static set => set.EnergyId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(0, result.Summary.ChiralPairTableCount);
        Assert.All(sets, static set => Assert.Empty(set.Entries));
        Assert.False(result.Summary.HasExplicitValues);
    }

    [Fact]
    public async Task ChiralFixtureCreatesOneSharedHeaderPerChiralPair()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "tests/contracts/project-chiral-p1.mocprj");
        var chiralGeometries = model.Energy.PairGeometries.Where(static geometry => geometry.IsChiral).ToArray();
        Assert.Equal(8, chiralGeometries.Length);

        var factory = new ParameterizationFactory(new FixedTimeProvider(created));
        var result = factory.Create(project, model, new ParameterizationTemplateOptions { Name = "Chiral" });

        var sets = result.Template.StablePairSets.AddRange(result.Template.UnstablePairSets);
        var chiralSets = sets.Where(static set => set.IsChiral).ToArray();
        Assert.Equal(4, chiralSets.Length);
        Assert.Equal(4, chiralSets.Select(static set => set.EnergyId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, result.Summary.ChiralPairTableCount);

        foreach (var set in chiralSets)
        {
            var table = model.Energy.PairTables.Single(candidate => candidate.EnergyId == set.EnergyId);
            var geometries = model.Energy.PairGeometries.Where(
                geometry => geometry.PairTableIndex == table.Index).ToArray();
            Assert.Equal(2, geometries.Length);
            var representative = Assert.Single(
                geometries,
                geometry => string.Equals(geometry.GeometryId, table.EnergyId, StringComparison.Ordinal));
            Assert.Equal(representative.CenterSiteId, set.CenterSiteId);
            Assert.Equal(representative.PartnerSiteId, set.PartnerSiteId);
            Assert.Empty(set.Entries);
        }

        Assert.False(result.Summary.HasExplicitValues);
    }

    [Fact]
    public void Pm3mMultiplicityOneSameSiteShellCompilesAndParameterizesWithoutContractError()
    {
        var project = CreatePm3mSingleSiteProject();
        var compilation = new ModelCompiler().Compile(project);
        Assert.True(
            compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(static item => item.ToString())));
        var model = compilation.Model!;
        var table = Assert.Single(model.Energy.PairTables);
        var geometry = Assert.Single(model.Energy.PairGeometries);
        Assert.Equal(table.Index, geometry.PairTableIndex);
        Assert.False(geometry.IsChiral);
        Assert.Null(geometry.ChiralPartnerGeometryId);

        var factory = new ParameterizationFactory(new FixedTimeProvider(created));
        var createdResult = factory.Create(project, model, new ParameterizationTemplateOptions { Name = "Pm3m" });
        Assert.Empty(createdResult.Diagnostics);
        var set = Assert.Single(createdResult.Template.StablePairSets);
        Assert.False(set.IsChiral);
        Assert.Equal(table.EnergyId, set.EnergyId);
        var summary = ParameterizationFactory.Describe(project, model, createdResult.Template);
        Assert.Equal(1, summary.StablePairTableCount);
        Assert.Equal(0, summary.ChiralPairTableCount);

        var service = new ParameterizationService();
        var apply = service.Apply(project, model, createdResult.Template);
        Assert.True(
            apply.IsSuccess,
            string.Join(Environment.NewLine, apply.Diagnostics.Select(static item => item.ToString())));
        Assert.DoesNotContain(
            service.Validate(project, model, createdResult.Template),
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.NotNull(service.Diff(project, model, createdResult.Template));

        var workspace = new ParameterizationWorkspaceService();
        var workspaceCompilation = workspace.Compile(project);
        Assert.True(
            workspaceCompilation.IsSuccess,
            string.Join(Environment.NewLine, workspaceCompilation.Diagnostics.Select(static item => item.ToString())));
        var workspaceCreated = workspace.CreateTemplate(
            project,
            new ParameterizationTemplateOptions { Name = "Pm3m workspace" });
        Assert.NotNull(workspaceCreated.Template);
        Assert.DoesNotContain(
            workspaceCreated.Diagnostics,
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var report = workspace.Inspect(project, workspaceCompilation, workspaceCreated.Template!);
        Assert.NotNull(report.Summary);
        Assert.Equal(0, report.ChiralPairTableCount);
        Assert.Equal(0, report.ChiralLinkageConflictCount);
    }

    [Fact]
    public async Task Step11SamplePreservesReciprocalChiralLinks()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "samples/step-11-cluster-expansion/step-11-cluster-expansion.mocprj");
        Assert.Equal(3, model.Energy.PairTables.Length);
        var chiralTables = model.Energy.PairTables
            .Where(table => model.Energy.PairGeometries.Any(
                geometry => geometry.PairTableIndex == table.Index && geometry.IsChiral))
            .ToArray();
        Assert.Equal(2, chiralTables.Length);

        foreach (var table in chiralTables)
        {
            var geometries = model.Energy.PairGeometries
                .Where(geometry => geometry.PairTableIndex == table.Index)
                .ToArray();
            Assert.True(geometries.Length >= 2);
            foreach (var geometry in geometries)
            {
                Assert.True(geometry.IsChiral);
                Assert.Equal(table.EnergyId, geometry.EnergyId);
                Assert.NotNull(geometry.ChiralPartnerGeometryId);
                var partner = Assert.Single(
                    geometries,
                    candidate => string.Equals(
                        candidate.GeometryId,
                        geometry.ChiralPartnerGeometryId,
                        StringComparison.Ordinal));
                Assert.Equal(geometry.GeometryId, partner.ChiralPartnerGeometryId);
                Assert.Equal(table.EnergyId, partner.EnergyId);
            }
        }

        var template = new ParameterizationFactory(new FixedTimeProvider(created))
            .Create(project, model, new ParameterizationTemplateOptions { Name = "Step 11 chiral" })
            .Template;
        var sets = template.StablePairSets.AddRange(template.UnstablePairSets);
        Assert.Equal(model.Energy.PairTableCount, sets.Length);
        Assert.Equal(chiralTables.Length, sets.Count(static set => set.IsChiral));
    }

    [Fact]
    public async Task OptionsOverrideTheIdentityAndTimestamp()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var id = ParameterizationId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e80"));
        var timestamp = DateTimeOffset.Parse("2020-01-02T03:04:05+02:00", CultureInfo.InvariantCulture);
        var factory = new ParameterizationFactory(new FixedTimeProvider(created));

        var result = factory.Create(
            project,
            model,
            new ParameterizationTemplateOptions { Name = "Named", Id = id, CreatedUtc = timestamp });

        Assert.Equal(id, result.Template.Id);
        Assert.Equal(timestamp.ToUniversalTime(), result.Template.CreatedUtc);
    }

    [Fact]
    public async Task DuplicateNameReportsPrm010WithoutMutatingTheProject()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var existing = Assert.Single(project.Parameterizations);
        var factory = new ParameterizationFactory(new FixedTimeProvider(created));

        var duplicate = factory.Create(
            project,
            model,
            new ParameterizationTemplateOptions { Name = existing.Name.ToUpper(CultureInfo.InvariantCulture) });

        var warning = Assert.Single(duplicate.Diagnostics);
        Assert.Equal(ParameterizationDiagnosticCodes.DuplicateName, warning.Code);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("parameterization", warning.Path?.Domain);
        Assert.Equal(duplicate.Template.Id.Value, warning.Path?.ObjectId);
        Assert.Equal("name", warning.Path?.Property);
        Assert.Single(project.Parameterizations);

        var unique = factory.Create(
            project,
            model,
            new ParameterizationTemplateOptions { Name = "Another template" });
        Assert.Empty(unique.Diagnostics);
    }

    [Fact]
    public async Task CreationRejectsContractViolatingCompiledModels()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var factory = new ParameterizationFactory(new FixedTimeProvider(created));

        var truncatedTable = model with
        {
            Energy = model.Energy with
            {
                PairTables = [.. model.Energy.PairTables.Select(
                    (table, index) => index == 0 ? table with { Values = table.Values.RemoveAt(0) } : table)],
            },
        };
        var missingGeometry = model with
        {
            Energy = model.Energy with { PairGeometries = [] },
        };
        var truncatedCluster = model with
        {
            Energy = model.Energy with
            {
                ClusterTables = [.. model.Energy.ClusterTables.Select(
                    table => table with { Energies = [] })],
            },
        };

        Assert.Throws<InvalidOperationException>(
            () => factory.Create(project, truncatedTable, ParameterizationTemplateOptions.Default));
        Assert.Throws<InvalidOperationException>(
            () => factory.Create(project, missingGeometry, ParameterizationTemplateOptions.Default));
        Assert.Throws<InvalidOperationException>(
            () => factory.Create(project, truncatedCluster, ParameterizationTemplateOptions.Default));
    }

    [Fact]
    public async Task CreationAndSummaryAreCultureIndependent()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var factory = new ParameterizationFactory(new FixedTimeProvider(created));
        var options = new ParameterizationTemplateOptions { Name = "Ceria copy parameters" };
        var invariant = factory.Create(project, model, options);
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
            var localized = factory.Create(project, model, options);

            Assert.Equal(invariant.Template.Name, localized.Template.Name);
            Assert.Equal(invariant.Template.ModelSignature, localized.Template.ModelSignature);
            Assert.Equal(invariant.Template.CreatedUtc, localized.Template.CreatedUtc);
            Assert.Equal(invariant.Summary, localized.Summary);
            Assert.Equal(invariant.Diagnostics.Length, localized.Diagnostics.Length);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public async Task CreationDoesNotMutateTheProject()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var before = Mocassin.Core.Project.ProjectCanonicalizer.ToCanonicalJson(project);

        _ = new ParameterizationFactory(new FixedTimeProvider(created))
            .Create(project, model, ParameterizationTemplateOptions.Default);

        Assert.Equal(before, Mocassin.Core.Project.ProjectCanonicalizer.ToCanonicalJson(project));
    }

    private static Project CreatePm3mSingleSiteProject()
    {
        var particleId = ParticleId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-6a2b3c4d8f20"));
        var particleSetId = ParticleSetId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-6a2b3c4d8f30"));
        var siteId = CellSiteId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-6a2b3c4d8f10"));
        var particle = new Particle(particleId, "P0", "P0", new ChargeElementary(0.0), false);
        var particleSet = new ParticleSet(particleSetId, "Set", [particle.Id]);
        var model = new ModelDefinition
        {
            Particles = [particle],
            ParticleSets = [particleSet],
            Structure = new StructureModel(
                "Pm-3m single-site metal",
                new SpaceGroupRef(221, AxisSetting.None, OriginChoice.None),
                new CellParameters(
                    new LengthAngstrom(4.0),
                    new LengthAngstrom(4.0),
                    new LengthAngstrom(4.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0),
                    new AngleDegrees(90.0)),
                [
                    new CellSite(siteId, "M", new Fractional3(0.0, 0.0, 0.0), particleSet.Id, SiteStability.Stable),
                ],
                []),
            StableEnvironment = new StableEnvironment(new LengthAngstrom(4.5), []),
        };

        return new Project(
            "https://mocassin.dev/schemas/project-v1.json",
            1,
            new ProjectMetadata(
                Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-6a2b3c4d8f40"),
                new string('c', 64),
                "Pm-3m single-site metal",
                "Pm-3m multiplicity-1 same-site shell fixture.",
                created,
                created),
            model,
            [],
            [],
            [],
            ViewSettings.Default);
    }
}
