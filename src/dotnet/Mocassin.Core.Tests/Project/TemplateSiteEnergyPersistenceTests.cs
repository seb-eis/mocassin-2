// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;

namespace Mocassin.Core.Tests.Project;

[Trait("Tier", "PR-fast")]
public sealed class TemplateSiteEnergyPersistenceTests
{
    [Fact]
    public async Task TemplateSiteEnergiesRoundTripCanonicalAndPreserveExplicitZero()
    {
        var directory = Directory.CreateTempSubdirectory("mocassin-template-site-energies-");
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(
                RepositoryPaths.Combine(
                    "samples",
                    "parameterizations",
                    "ceria-parameters.mocprj")))!.AsObject();
            var template = root["parameterizations"]![0]!.AsObject();
            var original = template["siteEnergies"]!.AsArray();
            var reversed = new JsonArray();
            foreach (var item in original.Reverse())
            {
                reversed.Add(item!.DeepClone());
            }

            template["siteEnergies"] = reversed;
            var inputPath = Path.Combine(directory.FullName, "reversed.mocprj");
            await File.WriteAllTextAsync(inputPath, root.ToJsonString());
            var store = new ProjectStore();
            var loaded = await store.LoadAsync(inputPath);
            Assert.True(loaded.IsSuccess, string.Join(Environment.NewLine, loaded.Diagnostics));

            var loadedTemplate = Assert.Single(loaded.Project!.Parameterizations);
            Assert.Equal(2, loadedTemplate.SiteEnergies.Length);
            Assert.Contains(loadedTemplate.SiteEnergies, static entry => entry.Energy.Value == 0.1);
            Assert.Contains(loadedTemplate.SiteEnergies, static entry => entry.Energy.Value == 0.0);

            var outputPath = Path.Combine(directory.FullName, "canonical.mocprj");
            var saved = await store.SaveAsync(loaded.Project, outputPath);
            Assert.True(saved.IsSuccess, string.Join(Environment.NewLine, saved.Diagnostics));
            var savedRoot = JsonNode.Parse(await File.ReadAllTextAsync(outputPath))!.AsObject();
            var entries = savedRoot["parameterizations"]![0]!["siteEnergies"]!.AsArray();
            Assert.Equal(2, entries.Count);
            Assert.Equal(
                ["siteId", "particleId", "energyEv"],
                entries[0]!.AsObject().Select(static property => property.Key));
            Assert.Equal(
                "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f06",
                entries[0]!["siteId"]!.GetValue<string>());
            Assert.Equal(
                "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f01",
                entries[0]!["particleId"]!.GetValue<string>());
            Assert.Equal(0.1, entries[0]!["energyEv"]!.GetValue<double>());
            Assert.Equal(
                "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5f02",
                entries[1]!["particleId"]!.GetValue<string>());
            Assert.Equal(0.0, entries[1]!["energyEv"]!.GetValue<double>());

            var reloaded = await store.LoadAsync(outputPath);
            Assert.True(reloaded.IsSuccess);
            using var firstDocument = System.Text.Json.JsonDocument.Parse(
                ProjectCanonicalizer.ToCanonicalJson(loaded.Project));
            using var secondDocument = System.Text.Json.JsonDocument.Parse(
                ProjectCanonicalizer.ToCanonicalJson(reloaded.Project!));
            Assert.Equal(
                firstDocument.RootElement.GetProperty("parameterizations").GetRawText(),
                secondDocument.RootElement.GetProperty("parameterizations").GetRawText());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task MissingSiteEnergiesLoadsEmpty()
    {
        var directory = Directory.CreateTempSubdirectory("mocassin-template-site-energies-");
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(
                RepositoryPaths.Combine(
                    "tests",
                    "contracts",
                    "project-parameterizations-populated.mocprj")))!.AsObject();
            root["parameterizations"]![0]!.AsObject().Remove("siteEnergies");
            var path = Path.Combine(directory.FullName, "missing-site-energies.mocprj");
            await File.WriteAllTextAsync(path, root.ToJsonString());

            var loaded = await new ProjectStore().LoadAsync(path);

            Assert.True(loaded.IsSuccess, string.Join(Environment.NewLine, loaded.Diagnostics));
            Assert.Empty(Assert.Single(loaded.Project!.Parameterizations).SiteEnergies);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LegacySiteEnergyOverridesIsRejected()
    {
        var directory = Directory.CreateTempSubdirectory("mocassin-template-site-energies-");
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(
                RepositoryPaths.Combine(
                    "samples",
                    "parameterizations",
                    "ceria-parameters.mocprj")))!.AsObject();
            var template = root["parameterizations"]![0]!.AsObject();
            var entries = template["siteEnergies"]!.DeepClone();
            template.Remove("siteEnergies");
            template["siteEnergyOverrides"] = entries;
            var path = Path.Combine(directory.FullName, "legacy-overrides.mocprj");
            await File.WriteAllTextAsync(path, root.ToJsonString());

            var loaded = await new ProjectStore().LoadAsync(path);

            Assert.False(loaded.IsSuccess);
            Assert.Null(loaded.Project);
            Assert.Contains(
                loaded.Diagnostics,
                static diagnostic => diagnostic.Code == ProjectDiagnosticCodes.InvalidDocument);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
