// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.Packages.Tests.Parameterization;

/// <summary>
/// Acceptance coverage for the workspace service over real sample projects and the real compiler/parameterization
/// application path.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceAcceptanceTests
{
    [Fact]
    public async Task CeriaTemplateCreatedEditedIncludingSiteEnergiesAndAppliedMatchesTheCorePath()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(ParameterizationTestSupport.Ceria);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var created = service.CreateTemplate(project, new ParameterizationTemplateOptions { Name = "Acceptance" });
        Assert.NotNull(created.Template);
        var template = created.Template;
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var edited = ParameterizationTemplateEditor.SetSiteEnergy(
            template,
            site.Id,
            particle,
            new EnergyEv(0.23));
        Assert.True(edited.IsSuccess);
        var projectWithTemplate = project with { Parameterizations = [template] };
        var update = new ProjectEditor().UpdateParameterizationTemplate(
            projectWithTemplate,
            edited.Template);
        Assert.True(update.IsSuccess, string.Join(Environment.NewLine, update.Diagnostics));

        var applied = new ParameterizationService().Apply(projectWithTemplate, model, edited.Template);

        Assert.True(applied.IsSuccess);
        Assert.Contains(applied.Model!.Values.SiteEnergies, value => System.Math.Abs(value - 0.23) < 1e-9);
        Assert.Equal(model.ModelSignature, applied.Model.ModelSignature);
        var direct = new ParameterizationService().Apply(update.Project, model, edited.Template);
        Assert.Equal(direct.Model!.Signature, applied.Model.Signature);
    }

    [Fact]
    public async Task EditedTemplateAppliesWithExpectedSignatureAndValues()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        var pair = service.DescribePairSets(project, compiled, template)
            .First(entry => entry.Kind == ParameterizationValueKind.StablePair);
        var pairSlots = service.GetPairSetSlots(project, compiled, template, pair.Kind, pair.EnergyId).RequiredSlots;
        var pairSlot = pairSlots[0];
        var group = service.DescribeGroupSets(project, compiled, template).First();
        var groupSlots = service.GetGroupSetSlots(project, compiled, template, group.ClusterEnergyId, 0, 5).Slots;
        var groupSlot = groupSlots.First();
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;

        var edited = ParameterizationTemplateEditor.SetPairEnergy(
            template,
            pair.EnergyId,
            pairSlot.CenterParticleId,
            pairSlot.PartnerParticleId,
            new EnergyEv(0.31));
        Assert.True(edited.IsSuccess);
        var withGroup = ParameterizationTemplateEditor.SetGroupEnergy(
            edited.Template,
            group.ClusterEnergyId,
            groupSlot.OccupationParticleIds,
            new EnergyEv(0.41));
        Assert.True(withGroup.IsSuccess);
        var withSite = ParameterizationTemplateEditor.SetSiteEnergy(
            withGroup.Template,
            site.Id,
            particle,
            new EnergyEv(0.51));
        Assert.True(withSite.IsSuccess);
        var applied = new ParameterizationService().Apply(project, model, withSite.Template);
        Assert.True(applied.IsSuccess);
        Assert.Contains(
            applied.Model!.Values.PairTables.SelectMany(static table => table),
            value => System.Math.Abs(value - 0.31) < 1e-9);
        Assert.Contains(
            applied.Model.Values.GroupSets.SelectMany(static table => table),
            value => System.Math.Abs(value - 0.41) < 1e-9);
        Assert.Contains(applied.Model.Values.SiteEnergies, value => System.Math.Abs(value - 0.51) < 1e-9);
        Assert.Equal(model.ModelSignature, applied.Model.ModelSignature);

        var (kmcProject, kmcModel) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaKmc);
        var kmcCompiled = service.Compile(kmcProject);
        var kmcTemplate = service.CreateTemplate(kmcProject, new ParameterizationTemplateOptions { Name = "KMC" }).Template!;
        var ruleSet = service.DescribeRuleSets(kmcProject, kmcCompiled, kmcTemplate).First();
        var ruleSlot = service.GetRuleSetSlots(
            kmcProject,
            kmcCompiled,
            kmcTemplate,
            TransitionKind.Kinetic,
            ruleSet.TransitionId,
            0,
            5).Slots.First();
        var withRule = ParameterizationTemplateEditor.SetRuleFrequency(
            kmcTemplate,
            TransitionKind.Kinetic,
            ruleSet.TransitionId,
            ruleSlot.RuleGeometryId,
            new FrequencyHz(2.5e13));
        Assert.True(withRule.IsSuccess);
        var kmcApplied = new ParameterizationService().Apply(kmcProject, kmcModel, withRule.Template);
        Assert.True(kmcApplied.IsSuccess);
        Assert.Contains(
            kmcApplied.Model!.Values.TransitionRuleFrequencies,
            value => System.Math.Abs(value - 2.5e13) < 1.0);
        Assert.Equal(kmcModel.ModelSignature, kmcApplied.Model.ModelSignature);
    }

    [Fact]
    public async Task WorkspaceWithBuildTemplateCompilesCreatesAndPreparesAnApply()
    {
        var project = ProjectJson.Deserialize(
            File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "project-parameterization-warning.mocprj")));
        var service = new ParameterizationWorkspaceService();
        var compiled = service.Compile(project);
        Assert.True(compiled.IsSuccess);
        Assert.DoesNotContain(compiled.Diagnostics, diagnostic => diagnostic.Code == ProjectDiagnosticCodes.UnknownReference);
        var created = service.CreateTemplate(project, new ParameterizationTemplateOptions { Name = "Build ready" });
        Assert.NotNull(created.Template);
        Assert.Equal(compiled.ModelSignature, created.Template.ModelSignature);
        var directModel = ParameterizationTestSupport.Compile(project);
        var applied = new ParameterizationService().Apply(project, directModel, created.Template);
        Assert.True(applied.IsSuccess);
        Assert.Equal(compiled.ModelSignature, applied.Model!.ModelSignature);
        Assert.Single(project.BuildTemplates);
    }
}
