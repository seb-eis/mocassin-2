// SPDX-License-Identifier: MIT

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

        Assert.Equal("ebce09366dd8b2a9235189ee36ce1bc388c757e054803667637b172d0b532fc1", applied.ModelSignature);
        Assert.Equal("e65e4ee50a8c99db432bfb91a39fc2dd212e44cc7f012f1078e005706172a73d", applied.Signature);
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

        Assert.Equal("065c10dc5e7529d1ddc3c5ce7e8e2a4950ffbf58bda9b16c3eae66d6929e3b54", applied.ModelSignature);
        Assert.Equal("a9503c05d167106d7fbd176fa6f61ec135ffc1484feef7bce0721b99e1f0d096", applied.Signature);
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
            "fc2e61b1496cc3af802a32151be70302793b420764664da7a43c691bbee502cb",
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
            "32bc119769b76498405fc1a6e5143636a0eb862716cd64bc667a450104550d9d",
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
