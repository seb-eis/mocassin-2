// SPDX-License-Identifier: MIT

using Mocassin.Core.Model;
using Mocassin.Packages.Parameterization;

namespace Mocassin.Packages.Tests.Parameterization;

/// <summary>
/// Independent equivalence evidence for moving site energies from the model background into parameterization
/// templates: expected dense tables and signature goldens are literals or checked-in pre-change fixtures.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationSiteEnergyEquivalenceTests
{
    [Fact]
    public async Task CeriaTemplateSiteEnergiesReproduceTheLegacyDenseBackgroundAndSignature()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.Ceria);
        var template = Assert.Single(project.Parameterizations);

        var applied = new ParameterizationService().Apply(project, model, template).Model!;

        Assert.Equal("a9e0a45aec33294202b59fdb17c82335121d292ca96f579c479b85898cd0d113", applied.ModelSignature);
        Assert.Equal("987b0f3d98e00c42217f1a1e92c55d14feb4231fd0c3daf2846dc042d776e4d1", applied.Signature);
        Assert.Equal(
            Dense(144, (38, -0.5), (46, -0.5), (62, -0.5), (70, -0.5), (110, -0.5), (118, -0.5), (134, -0.5), (142, -0.5)),
            applied.Values.SiteEnergies.ToArray());
    }

    [Fact]
    public async Task MovedBariumZirconateSiteEnergiesReproduceLegacyAppliedValues()
    {
        var (project, model) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.BariumZirconate);
        var template = Assert.Single(project.Parameterizations);

        var applied = new ParameterizationService().Apply(project, model, template).Model!;

        Assert.Equal("5e62f9dd602110edc5007ad8eb384b0b25047a9205dfe3a5af9797e0f4e38b62", applied.ModelSignature);
        Assert.Equal("0887573d4c51f127c06745749868898874decbbfb844ceed182a73fe5ea75564", applied.Signature);
        Assert.Equal(
            Dense(
                119,
                (12, 0.2), (19, 0.2), (24, -0.4), (33, 0.2), (40, 0.2), (47, 0.2), (54, 0.2), (61, 0.2),
                (66, -0.4), (75, 0.2), (82, 0.2), (87, -0.4), (103, 0.2), (110, 0.2), (117, 0.2)),
            applied.Values.SiteEnergies.ToArray());
    }

    [Fact]
    public async Task TemplateOverridesMergedIntoEffectiveSiteEnergiesPreserveGoldenSignatures()
    {
        var (ceriaProject, ceriaModel) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.CeriaParameters);
        var ceriaTemplate = Assert.Single(ceriaProject.Parameterizations);
        var ceriaApplied = new ParameterizationService().Apply(ceriaProject, ceriaModel, ceriaTemplate).Model!;

        Assert.Equal(2, ceriaTemplate.SiteEnergies.Length);
        Assert.Contains(ceriaTemplate.SiteEnergies, static entry => entry.Energy.Value == 0.1);
        Assert.Contains(ceriaTemplate.SiteEnergies, static entry => entry.Energy.Value == 0.0);
        Assert.Equal(
            "8f86a7f92b55e0d045a381576f6f19016391815b93c0867040d82d0f65f0dbff",
            ceriaApplied.Signature);
        AssertGoldenAppliedSiteEnergies(
            "parameterization-ceria.json",
            ceriaApplied.Signature,
            ceriaApplied.Values.SiteEnergies.ToArray());

        var (bariumProject, bariumModel) = await ParameterizationTestSupport.LoadAndCompileAsync(
            ParameterizationTestSupport.BariumZirconateParameters);
        var bariumTemplate = Assert.Single(bariumProject.Parameterizations);
        var bariumApplied = new ParameterizationService().Apply(bariumProject, bariumModel, bariumTemplate).Model!;

        Assert.Equal(5, bariumTemplate.SiteEnergies.Length);
        Assert.Single(bariumTemplate.SiteEnergies, static entry => entry.Energy.Value == -0.4);
        Assert.Equal(2, bariumTemplate.SiteEnergies.Count(static entry => entry.Energy.Value == 0.2));
        Assert.Equal(2, bariumTemplate.SiteEnergies.Count(static entry => entry.Energy.Value == 0.0));
        Assert.Equal(
            "828a54944a9873e5b00b09db8f368240e4c7d7729088476bd4d481a5da46e07f",
            bariumApplied.Signature);
        AssertGoldenAppliedSiteEnergies(
            "parameterization-barium-zirconate.json",
            bariumApplied.Signature,
            bariumApplied.Values.SiteEnergies.ToArray());
    }

    private static void AssertGoldenAppliedSiteEnergies(string fileName, string signature, double[] actual)
    {
        var path = RepositoryPaths.Combine(
            "tests",
            "contracts",
            "parameterizations",
            fileName);
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        Assert.Equal(signature, root.GetProperty("signatureHex").GetString());
        var expected = root.GetProperty("siteEnergies")
            .EnumerateArray()
            .Select(static value => value.GetDouble())
            .ToArray();
        Assert.Equal(expected, actual);
    }

    private static double[] Dense(int length, params (int Index, double Value)[] entries)
    {
        var values = new double[length];
        foreach (var (index, value) in entries)
        {
            values[index] = value;
        }

        return values;
    }
}
