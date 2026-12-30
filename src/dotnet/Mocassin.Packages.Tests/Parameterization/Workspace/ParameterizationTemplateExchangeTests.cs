// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Tests.Parameterization.Workspace;

/// <summary>
/// Pins the JSON <c>.mocprj</c> fragment exchange: valid fragment envelope, selected templates only, validation,
/// schemas/unknown fields, duplicate ids/names, cap handling, and canonicalization.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationTemplateExchangeTests
{
    [Fact]
    public async Task ExportWritesValidProjectFragmentWithOnlySelectedTemplates()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var original = Assert.Single(project.Parameterizations);
        var second = original with { Id = ParameterizationId.New(), Name = "Second parameters" };
        var withTwo = project with { Parameterizations = [original, second] };
        var exchange = new ParameterizationTemplateExchange();

        var result = exchange.Export(withTwo, [original.Id]);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Text);
        var fragment = ProjectJson.Deserialize(result.Text!);
        var exported = Assert.Single(fragment.Parameterizations);
        Assert.Equal(original.Id, exported.Id);
        Assert.Equal(original.Name, exported.Name);
        Assert.Empty(fragment.Model.Particles);
        Assert.Empty(fragment.JobTemplates);
        Assert.Empty(fragment.BuildTemplates);
        Assert.Empty(ProjectValidationService.Validate(fragment).Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var root = JsonNode.Parse(result.Text!)!.AsObject();
        Assert.True(root.ContainsKey("schemaVersion"));
        Assert.DoesNotContain(root, property => property.Key is "templateEnvelope" or "templates");
    }

    [Fact]
    public async Task ExportRefusesIncompatibleAndStructurallyInvalidTemplates()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var badSignature = project with
        {
            Parameterizations = [template with { ModelSignature = "not-a-signature" }],
        };
        var badValue = project with
        {
            Parameterizations =
            [
                template with { SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))] },
            ],
        };
        var exchange = new ParameterizationTemplateExchange();

        var malformed = exchange.Export(badSignature, [template.Id]);
        var structural = exchange.Export(badValue, [template.Id]);

        Assert.False(malformed.IsSuccess);
        Assert.Contains(malformed.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.False(structural.IsSuccess);
        Assert.Contains(structural.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
    }

    [Fact]
    public async Task FragmentRoundTripPreservesIdsSignaturesCreatedAndExplicitValues()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var exchange = new ParameterizationTemplateExchange();
        var exported = exchange.Export(project, [template.Id]);
        Assert.True(exported.IsSuccess);
        var destination = project with { Parameterizations = [] };

        var imported = exchange.Import(exported.Text!, destination);

        Assert.True(imported.IsSuccess);
        var restored = Assert.Single(imported.Templates);
        Assert.Equal(template.Id, restored.Id);
        Assert.Equal(template.Name, restored.Name);
        Assert.Equal(template.ModelSignature, restored.ModelSignature);
        Assert.Equal(template.CreatedUtc, restored.CreatedUtc);
        Assert.Equal(template.SiteEnergies.ToArray(), restored.SiteEnergies.ToArray());
        Assert.Equal(
            template.StablePairSets.AddRange(template.UnstablePairSets).SelectMany(set => set.Entries).ToArray(),
            restored.StablePairSets.AddRange(restored.UnstablePairSets).SelectMany(set => set.Entries).ToArray());
        var afterImport = destination with { Parameterizations = [restored] };
        var reexported = exchange.Export(afterImport, [restored.Id]);
        Assert.True(reexported.IsSuccess);
        Assert.Equal(exported.Text, reexported.Text);
    }

    [Fact]
    public async Task ImportRejectsMalformedJsonSchemaUnknownFieldsAndOldSiteEnergyProperties()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var exchange = new ParameterizationTemplateExchange();
        var valid = exchange.Export(project, [Assert.Single(project.Parameterizations).Id]);
        Assert.True(valid.IsSuccess);
        var destination = project with { Parameterizations = [] };

        var malformed = exchange.Import("{", destination);
        var wrongSchema = exchange.Import(Mutate(valid.Text!, root => root["schemaVersion"] = 999), destination);
        var unknown = exchange.Import(Mutate(valid.Text!, root => root["unknownField"] = true), destination);
        var oldSiteEnergy = exchange.Import(
            Mutate(valid.Text!, root => root["model"]!.AsObject()["siteEnergies"] = new JsonArray()),
            destination);

        Assert.False(malformed.IsSuccess);
        Assert.False(wrongSchema.IsSuccess);
        Assert.False(unknown.IsSuccess);
        Assert.False(oldSiteEnergy.IsSuccess);
    }

    [Fact]
    public async Task ImportRejectsFullProjectWithUnrelatedValidationErrorAndOversizeFragment()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var exchange = new ParameterizationTemplateExchange();
        var original = Assert.Single(project.Parameterizations);
        var exported = exchange.Export(project, [original.Id]);
        Assert.True(exported.IsSuccess);
        var brokenFullProject = project with
        {
            Metadata = project.Metadata with { Name = " " },
        };
        var destination = project with { Parameterizations = [] };

        var unrelated = exchange.Import(ProjectJson.Serialize(brokenFullProject), destination);
        var small = new ParameterizationTemplateExchange(new ProjectStoreOptions { MaxDocumentBytes = 128 });
        var oversize = small.Import(exported.Text!, destination);

        Assert.False(unrelated.IsSuccess);
        Assert.Contains(unrelated.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.False(oversize.IsSuccess);
        Assert.Contains(oversize.Diagnostics, diagnostic => diagnostic.Code == ProjectDiagnosticCodes.InvalidDocument);
    }

    [Fact]
    public async Task ImportValidatesStructuralPrmErrorsAndCombinedDuplicateIds()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var original = Assert.Single(project.Parameterizations);
        var site = project.Model.Structure.Sites[0];
        var particle = project.Model.Particles.First(candidate => candidate.Id != ParticleId.Void).Id;
        var exchange = new ParameterizationTemplateExchange();
        var valid = exchange.Export(project, [original.Id]);
        Assert.True(valid.IsSuccess);

        var structuralProject = project with
        {
            Parameterizations =
            [
                original with { SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))] },
            ],
        };
        var structural = exchange.Import(ProjectJson.Serialize(structuralProject), project with { Parameterizations = [] });
        var duplicateId = exchange.Import(valid.Text!, project);

        Assert.False(structural.IsSuccess);
        Assert.Contains(structural.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        Assert.False(duplicateId.IsSuccess);
        Assert.Contains(duplicateId.Diagnostics, diagnostic => diagnostic.Code == ProjectDiagnosticCodes.DuplicateId);
    }

    [Fact]
    public async Task ImportAllowsDuplicateNamesAsWarningAndRespectsTemplateCap()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var original = Assert.Single(project.Parameterizations);
        var sameName = original with { Id = ParameterizationId.New(), Name = original.Name };
        var exchange = new ParameterizationTemplateExchange();
        var exported = exchange.Export(project with { Parameterizations = [sameName] }, [sameName.Id]);
        Assert.True(exported.IsSuccess);

        var duplicateName = exchange.Import(exported.Text!, project);

        Assert.True(duplicateName.IsSuccess);
        Assert.Contains(duplicateName.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.DuplicateName);
        Assert.Single(duplicateName.Templates);

        var many = Enumerable.Range(0, ParameterizationLimits.TemplatesPerProject)
            .Select(index => original with
            {
                Id = ParameterizationId.New(),
                Name = $"Template {index}",
            })
            .ToImmutableArray();
        var fullProject = project with { Parameterizations = many };
        var atCap = exchange.Import(exported.Text!, fullProject);
        Assert.False(atCap.IsSuccess);
        Assert.Contains(atCap.Diagnostics, diagnostic => diagnostic.Code == ParameterizationDiagnosticCodes.LimitExceeded);
    }

    [Fact]
    public async Task ExportCanonicalizesOrderSymmetricFoldingAndSignedZero()
    {
        var project = await ParameterizationTestSupport.LoadProjectAsync(ParameterizationTestSupport.CeriaParameters);
        var template = Assert.Single(project.Parameterizations);
        var site = project.Model.Structure.Sites[0];
        var particles = project.Model.Particles.Where(candidate => candidate.Id != ParticleId.Void).ToArray();
        var pairSet = template.StablePairSets.First(set => !set.IsChiral);
        var entries = pairSet.Entries.IsDefault ? [] : pairSet.Entries;
        var first = entries.First();
        var second = first with { PartnerParticleId = particles.Single(static particle => particle.IsVacancy).Id };
        var mirroredFirst = first with
        {
            CenterParticleId = first.PartnerParticleId,
            PartnerParticleId = first.CenterParticleId,
            Energy = new EnergyEv(0.5),
        };
        var reordered = pairSet with
        {
            Entries =
            [
                second with { Energy = new EnergyEv(-0.0) },
                mirroredFirst,
                first with { Energy = new EnergyEv(0.5) },
            ],
        };
        var modified = project with
        {
            Parameterizations =
            [
                template with
                {
                    StablePairSets = template.StablePairSets.Select(set => set.EnergyId == pairSet.EnergyId ? reordered : set).ToImmutableArray(),
                    SiteEnergies = [new SiteEnergyValue(site.Id, particles[0].Id, new EnergyEv(-0.0))],
                },
            ],
        };
        var exchange = new ParameterizationTemplateExchange();

        var result = exchange.Export(modified, [template.Id]);

        Assert.True(result.IsSuccess);
        Assert.DoesNotMatch(new Regex("-0\\.0(?![0-9])"), result.Text!);
        var imported = exchange.Import(result.Text!, project with { Parameterizations = [] });
        Assert.True(imported.IsSuccess);
        var restored = Assert.Single(imported.Templates);
        var restoredSet = restored.StablePairSets.Single(set => set.EnergyId == pairSet.EnergyId);
        Assert.Equal(
            restoredSet.Entries.OrderBy(static entry => entry.CenterParticleId.Value)
                .ThenBy(static entry => entry.PartnerParticleId.Value).Select(static entry => (entry.CenterParticleId, entry.PartnerParticleId)),
            restoredSet.Entries.Select(static entry => (entry.CenterParticleId, entry.PartnerParticleId)));
        Assert.Equal(0.0, restored.SiteEnergies.Single().Energy.Value);
        Assert.False(double.IsNegative(restored.SiteEnergies.Single().Energy.Value));
    }

    private static string Mutate(string text, Action<JsonObject> mutation)
    {
        var root = JsonNode.Parse(text)!.AsObject();
        mutation(root);
        return root.ToJsonString();
    }
}
