// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Tests.Parameterization.Workspace;

/// <summary>
/// Pins the workspace service: model-only compile, catalog/slot read models, quality report, fill defaults,
/// validation, document-size preflight, and signature invariance.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceServiceTests
{
    [Fact]
    public async Task CompileValidatesModelOnlySnapshotAndMatchesDirectCompileWithBuildTemplate()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj")));
        var service = new ParameterizationWorkspaceService();
        var direct = new ModelCompiler().Compile(project);
        Assert.True(direct.IsSuccess);

        var compiled = service.Compile(project);

        Assert.True(compiled.IsSuccess);
        Assert.Equal(direct.Report.ModelSignature, compiled.ModelSignature);
        Assert.DoesNotContain(compiled.Diagnostics, diagnostic => diagnostic.Code == ProjectDiagnosticCodes.UnknownReference);
        Assert.DoesNotContain(compiled.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.ModelSignatureMismatch);
        var created = service.CreateTemplate(project, new ParameterizationTemplateOptions { Name = "Created" });
        Assert.NotNull(created.Template);
        Assert.True(created.Compilation.IsSuccess);
        Assert.DoesNotContain(created.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task CompileStillSucceedsWithStructurallyInvalidTemplateAndClassifiesIncompatible()
    {
        var (project, _) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var invalid = template with
        {
            SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))],
        };
        var invalidProject = project with { Parameterizations = [invalid] };
        var service = new ParameterizationWorkspaceService();

        var compiled = service.Compile(invalidProject);

        Assert.True(compiled.IsSuccess);
        var structural = ProjectValidator.ValidateTemplate(invalid);
        Assert.Contains(structural, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var validated = service.ValidateTemplate(invalidProject, compiled, invalid);
        Assert.Contains(validated, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
    }

    [Fact]
    public async Task CompileReportDocumentHashIsSnapshotLocalAndNotUsed()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var full = new ModelCompiler().Compile(project);
        var snapshot = project with
        {
            Parameterizations = [],
            JobTemplates = [],
            BuildTemplates = [],
        };
        var snapshotResult = new ModelCompiler().Compile(snapshot);
        Assert.True(full.IsSuccess && snapshotResult.IsSuccess);
        Assert.NotEqual(full.Report.InputHashes.Simulations, snapshotResult.Report.InputHashes.Simulations);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        Assert.True(compiled.IsSuccess);
        Assert.Equal(full.Report.ModelSignature, compiled.ModelSignature);
    }

    [Fact]
    public async Task CreateTemplateWritesHeadersAndSummaryMatchingTheCompiledModel()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var created = service.CreateTemplate(
            project,
            new ParameterizationTemplateOptions
            {
                Name = "Fresh parameters",
                Id = ParameterizationId.Create(Uuid7.NewGuid()),
                CreatedUtc = DateTimeOffset.UnixEpoch,
            });

        Assert.NotNull(created.Template);
        Assert.Equal(compiled.ModelSignature, created.Template.ModelSignature);
        Assert.Empty(created.Template.SiteEnergies);
        Assert.Equal(
            model.Energy.PairTableCount,
            created.Template.StablePairSets.Length + created.Template.UnstablePairSets.Length);
        Assert.Equal(model.Energy.ClusterTableCount, created.Template.GroupSets.Length);
        var summary = service.DescribeSummary(project, compiled, created.Template);
        Assert.Equal(0, summary.SetValueCount);
        Assert.Equal(summary.RequiredSlotCount, summary.UnsetValueCount);
    }

    [Fact]
    public async Task CatalogDescribesPairGroupAndRuleSetsWithCompiledMasksOccupationsAndRuleStates()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "samples/step-13-populated/step-13-populated.mocprj");
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        Assert.True(compiled.IsSuccess, string.Join(Environment.NewLine, compiled.Diagnostics));
        var created = service.CreateTemplate(project, new ParameterizationTemplateOptions { Name = "Catalog" });
        Assert.True(created.Template is not null, string.Join(Environment.NewLine, created.Diagnostics));
        Assert.NotNull(created.Template);
        var template = created.Template;

        var pairs = service.DescribePairSets(project, compiled, template);
        var groups = service.DescribeGroupSets(project, compiled, template);
        var rules = service.DescribeRuleSets(project, compiled, template);

        Assert.NotEmpty(pairs);
        Assert.All(pairs, entry =>
        {
            Assert.True(entry.RequiredSlotCount > 0);
            Assert.Equal(0, entry.ExplicitCount);
        });
        Assert.NotEmpty(groups);
        Assert.All(groups, entry => Assert.True(entry.OccupationCount > 0));
        Assert.NotEmpty(rules);
        Assert.All(rules, entry =>
        {
            Assert.Equal(TransitionKind.Kinetic, entry.TransitionKind);
            Assert.True(entry.RuleCount > 0);
            Assert.Equal(0, entry.ExplicitCount);
        });
        Assert.Equal(
            model.Transitions.Collections.Count(static collection => collection.Transition.Kind == TransitionKind.Kinetic),
            rules.Length);
    }

    [Fact]
    public async Task PairSlotsAreCanonicalForStableSymmetricAndChiralTables()
    {
        var service = new ParameterizationWorkspaceService();
        var (chiralProject, _) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "tests/contracts/project-chiral-p4mm.mocprj");
        var chiralCompiled = service.Compile(chiralProject);
        var chiralTemplate = service.CreateTemplate(
            chiralProject,
            new ParameterizationTemplateOptions { Name = "Chiral" }).Template!;
        var chiralPairs = service.DescribePairSets(chiralProject, chiralCompiled, chiralTemplate)
            .Where(entry => entry.IsChiral)
            .ToArray();
        Assert.NotEmpty(chiralPairs);
        foreach (var entry in chiralPairs)
        {
            var slots = service.GetPairSetSlots(chiralProject, chiralCompiled, chiralTemplate, entry.Kind, entry.EnergyId);
            Assert.Equal(entry.RequiredSlotCount, slots.RequiredSlots.Length);
            Assert.All(slots.RequiredSlots, slot => Assert.True(slot.CenterParticleId.Value.CompareTo(slot.PartnerParticleId.Value) <= 0));
        }

        var (stableProject, _) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var stableTemplate = Assert.Single(stableProject.Parameterizations);
        var stableCompiled = service.Compile(stableProject);
        var stablePairs = service.DescribePairSets(stableProject, stableCompiled, stableTemplate)
            .Where(entry => entry.Kind == ParameterizationValueKind.StablePair)
            .ToArray();
        Assert.NotEmpty(stablePairs);
        foreach (var entry in stablePairs)
        {
            var slots = service.GetPairSetSlots(stableProject, stableCompiled, stableTemplate, entry.Kind, entry.EnergyId);
            Assert.Equal(entry.RequiredSlotCount, slots.RequiredSlots.Length);
            Assert.All(slots.RequiredSlots, slot => Assert.True(slot.CenterParticleId.Value.CompareTo(slot.PartnerParticleId.Value) <= 0));
        }
    }

    [Fact]
    public async Task GroupSlotsPageCanonicalOccupationsWithEquivalentCounts()
    {
        var (project, _) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var group = service.DescribeGroupSets(project, compiled, template).First();

        var page = service.GetGroupSetSlots(project, compiled, template, group.ClusterEnergyId, 0, 5);

        Assert.Equal(0, page.Offset);
        Assert.Equal(group.OccupationCount, page.TotalCount);
        Assert.Equal(Math.Min(5, group.OccupationCount), page.Slots.Length);
        Assert.All(page.Slots, slot =>
        {
            Assert.NotEmpty(slot.OccupationParticleIds);
            Assert.True(slot.EquivalentCount > 0);
        });
    }

    [Fact]
    public async Task RuleSlotsPageS0S1S2DirectionFlagsDependentCountAndCopyKey()
    {
        var (project, _) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "samples/step-13-populated/step-13-populated.mocprj");
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var template = service.CreateTemplate(project, new ParameterizationTemplateOptions { Name = "Rules" }).Template!;
        var ruleSet = service.DescribeRuleSets(project, compiled, template).First();

        var page = service.GetRuleSetSlots(
            project,
            compiled,
            template,
            TransitionKind.Kinetic,
            ruleSet.TransitionId,
            0,
            5);

        Assert.Equal(0, page.Offset);
        Assert.Equal(ruleSet.RuleCount, page.TotalCount);
        Assert.NotEmpty(page.Slots);
        Assert.All(page.Slots, slot =>
        {
            Assert.Equal(64, slot.RuleGeometryId.Length);
            Assert.NotEmpty(slot.Nodes);
            Assert.True(slot.DirectionIndex >= 0);
            Assert.True(slot.DependentCount >= 0);
            Assert.False(string.IsNullOrWhiteSpace(slot.CopyKey));
            Assert.True(slot.EffectiveFrequencyHz > 0);
        });
    }

    [Fact]
    public async Task InspectMergesProjectLevelPrm010Proj020WithStructuralAndCompiledDiagnostics()
    {
        var (project, _) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var template = ParameterizationTestSupport.CreateTemplate(project, ParameterizationTestSupport.Compile(project), "Duplicate");
        var duplicate = template with { Id = ParameterizationId.New() };
        var unnamed = template with { Id = ParameterizationId.New(), Name = " " };
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var invalidValue = duplicate with
        {
            SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))],
        };
        var projectWithErrors = project with
        {
            Parameterizations = [duplicate, invalidValue, unnamed],
        };
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(projectWithErrors);
        Assert.True(compiled.IsSuccess);

        var report = service.Inspect(projectWithErrors, compiled, invalidValue);

        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.DuplicateName);
        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Code == ProjectDiagnosticCodes.InvalidMetadata);
    }

    [Fact]
    public async Task InspectExcludesBuildTemplateReferenceDiagnosticsAndMergesRetainedPrm009()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj")));
        var template = Assert.Single(project.Parameterizations);
        var broken = project with
        {
            BuildTemplates =
            [
                project.BuildTemplates[0] with { ParameterizationId = ParameterizationId.New() },
            ],
        };
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(broken);
        Assert.True(compiled.IsSuccess);
        var retained = new Diagnostic(
            ParameterizationDiagnosticCodes.RebaseReport,
            DiagnosticSeverity.Info,
            "Rebased: 1 copied, 0 defaulted.",
            new ModelPath("parameterization", template.Id.Value, "modelSignature"));

        var report = service.Inspect(broken, compiled, template, [retained]);

        Assert.Contains(report.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.RebaseReport);
        Assert.DoesNotContain(report.Diagnostics, diagnostic => diagnostic.Path?.Domain == "buildTemplate");
    }

    [Fact]
    public async Task InspectCountsExplicitZerosChiralConflictsAndFrequencyHistogram()
    {
        var (project, _) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "samples/step-13-populated/step-13-populated.mocprj");
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var created = service.CreateTemplate(project, new ParameterizationTemplateOptions { Name = "Counts" });
        Assert.NotNull(created.Template);
        var filled = service.FillUnsetDefaults(project, compiled, created.Template);
        Assert.True(filled.IsSuccess);

        var report = service.Inspect(project, compiled, filled.Template);

        Assert.True(report.ExplicitZeroPairCount > 0);
        Assert.True(report.ExplicitZeroGroupCount > 0);
        Assert.NotEmpty(report.FrequencyDistribution.Histogram);
        Assert.True(report.FrequencyDistribution.Histogram.Sum(bucket => bucket.Count) > 0);
        Assert.NotNull(report.FrequencyDistribution.MedianHz);

        var (chiralProject, _) = await ParameterizationTestSupport.LoadAndCompileAsync(
            "tests/contracts/project-chiral-p4mm.mocprj");
        var chiralCompiled = service.Compile(chiralProject);
        var chiralTemplate = service.CreateTemplate(
            chiralProject,
            new ParameterizationTemplateOptions { Name = "Chiral conflict" }).Template!;
        var chiralFilled = service.FillUnsetDefaults(chiralProject, chiralCompiled, chiralTemplate);
        Assert.True(chiralFilled.IsSuccess);
        var chiral = service.DescribePairSets(chiralProject, chiralCompiled, chiralFilled.Template)
            .FirstOrDefault(entry => entry.IsChiral);
        Assert.NotNull(chiral);
        var slots = service.GetPairSetSlots(
            chiralProject,
            chiralCompiled,
            chiralFilled.Template,
            chiral!.Kind,
            chiral.EnergyId).RequiredSlots;
        Assert.True(slots.Length > 0);
        var first = slots[0];
        var conflictingSet = chiralFilled.Template.StablePairSets.AddRange(chiralFilled.Template.UnstablePairSets)
            .First(set => set.EnergyId == chiral.EnergyId) with
        {
            Entries =
            [
                new PairEnergyEntry(first.CenterParticleId, first.PartnerParticleId, new EnergyEv(0.1)),
                new PairEnergyEntry(first.PartnerParticleId, first.CenterParticleId, new EnergyEv(0.2)),
            ],
        };
        var conflicting = chiralFilled.Template with
        {
            StablePairSets = chiral.Kind == ParameterizationValueKind.StablePair
                ? chiralFilled.Template.StablePairSets
                    .Select(set => set.EnergyId == chiral.EnergyId ? conflictingSet : set).ToImmutableArray()
                : chiralFilled.Template.StablePairSets,
            UnstablePairSets = chiral.Kind == ParameterizationValueKind.UnstablePair
                ? chiralFilled.Template.UnstablePairSets
                    .Select(set => set.EnergyId == chiral.EnergyId ? conflictingSet : set).ToImmutableArray()
                : chiralFilled.Template.UnstablePairSets,
        };
        var chiralReport = service.Inspect(chiralProject, chiralCompiled, conflicting);
        Assert.True(chiralReport.ChiralPairTableCount > 0);
        Assert.True(chiralReport.ChiralLinkageConflictCount > 0);

        var (ceriaProject, _) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var ceriaCompiled = service.Compile(ceriaProject);
        var ceriaTemplate = Assert.Single(ceriaProject.Parameterizations);
        var stable = service.DescribePairSets(ceriaProject, ceriaCompiled, ceriaTemplate)
            .First(static entry => entry.Kind == ParameterizationValueKind.StablePair);
        var stableSlot = service.GetPairSetSlots(
            ceriaProject,
            ceriaCompiled,
            ceriaTemplate,
            stable.Kind,
            stable.EnergyId).RequiredSlots.First(static slot => slot.CenterParticleId != slot.PartnerParticleId);
        var stableConflict = ceriaTemplate.StablePairSets.Single(set => set.EnergyId == stable.EnergyId) with
        {
            Entries =
            [
                new PairEnergyEntry(stableSlot.CenterParticleId, stableSlot.PartnerParticleId, new EnergyEv(0.1)),
                new PairEnergyEntry(stableSlot.PartnerParticleId, stableSlot.CenterParticleId, new EnergyEv(0.2)),
            ],
        };
        var stableConflicting = ceriaTemplate with
        {
            StablePairSets = ceriaTemplate.StablePairSets
                .Select(set => set.EnergyId == stable.EnergyId ? stableConflict : set)
                .ToImmutableArray(),
        };
        var stableReport = service.Inspect(ceriaProject, ceriaCompiled, stableConflicting);
        Assert.Equal(0, stableReport.ChiralPairTableCount);
        Assert.True(stableReport.ChiralLinkageConflictCount > 0);
    }

    [Fact]
    public async Task FillUnsetDefaultsFillsPairGroupAndRuleDefaultsIncludingExplicitZerosAndLimits()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.CeriaParameters);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var existing = Assert.Single(project.Parameterizations);
        var headerOnly = existing with
        {
            StablePairSets = existing.StablePairSets.Select(set => set with { Entries = [] }).ToImmutableArray(),
            UnstablePairSets = existing.UnstablePairSets.Select(set => set with { Entries = [] }).ToImmutableArray(),
            GroupSets = existing.GroupSets.Select(set => set with { Entries = [] }).ToImmutableArray(),
            TransitionRuleSets = existing.TransitionRuleSets.Select(set => set with { Rules = [] }).ToImmutableArray(),
            SiteEnergies = [],
        };

        var filled = service.FillUnsetDefaults(project, compiled, headerOnly);

        Assert.True(filled.IsSuccess);
        Assert.All(
            filled.Template.StablePairSets.AddRange(filled.Template.UnstablePairSets),
            set => Assert.All(set.Entries, entry => Assert.Equal(0.0, entry.Energy.Value)));
        Assert.All(filled.Template.GroupSets, set => Assert.All(set.Entries, entry => Assert.Equal(0.0, entry.Energy.Value)));
        Assert.All(
            filled.Template.TransitionRuleSets,
            set => Assert.All(set.Rules, rule => Assert.True(rule.Frequency.Value > 0)));
        Assert.Empty(filled.Template.SiteEnergies);
        var summary = service.DescribeSummary(project, compiled, filled.Template);
        Assert.Equal(0, summary.UnsetValueCount);
        Assert.Equal(summary.RequiredSlotCount, summary.SetValueCount);

        var staleProject = ParameterizationTestSupport.ChangeCellParameters(project, 0.05);
        var stale = service.Compile(staleProject);
        var staleResult = service.FillUnsetDefaults(staleProject, stale, headerOnly);
        Assert.False(staleResult.IsSuccess);
        Assert.Contains(staleResult.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.ModelSignatureMismatch);
    }

    [Fact]
    public async Task ValidateDocumentSizeUsesInjectedConfiguredCapAndRejectsOverCapCandidateWithPrm013()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var service = new ParameterizationWorkspaceService(new ProjectStoreOptions { MaxDocumentBytes = 1024 });

        var diagnostics = service.ValidateDocumentSize(project, template.Id);

        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Code == ParameterizationDiagnosticCodes.LimitExceeded &&
            diagnostic.Severity == DiagnosticSeverity.Error &&
            diagnostic.Path?.ObjectId == template.Id.Value);
        Assert.True(service.MeasureDocumentBytes(project) > 1024);
        var large = new ParameterizationWorkspaceService(new ProjectStoreOptions { MaxDocumentBytes = 1_000_000 });
        Assert.Empty(large.ValidateDocumentSize(project, template.Id));
    }

    [Fact]
    public async Task ValidateProjectsCompiledDiagnosticsWithoutApplyingAndDoesNotEmitPrm009()
    {
        var (project, _) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var before = ProjectJson.Serialize(project);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);

        var diagnostics = service.ValidateTemplate(project, compiled, template);

        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.RebaseReport);
        Assert.Equal(before, ProjectJson.Serialize(project));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.RequiredValuesUnset);
    }

    [Fact]
    public async Task ModelSignatureIsInvariantToTemplateEdits()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var service = new ParameterizationWorkspaceService();
        var first = service.Compile(project);
        var template = Assert.Single(project.Parameterizations);
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var edited = project with
        {
            Parameterizations =
            [
                template with { SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(0.4))] },
            ],
        };

        var second = service.Compile(edited);

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Equal(first.ModelSignature, second.ModelSignature);
    }
}
