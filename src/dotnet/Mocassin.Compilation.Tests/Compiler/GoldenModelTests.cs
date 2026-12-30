// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;
using Mocassin.Compilation.Signatures;

namespace Mocassin.Compilation.Tests.Compiler;

/// <summary>
/// Pins the deterministic ceria compiled-model signature and inspection JSON.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class GoldenModelTests
{
    [Fact]
    public async Task CeriaKmcSignatureMatchesTheGoldenVector()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/simulations/ceria-kmc.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess);
        var json = CompiledModelJson.Write(result.Model!);
        Assert.Equal("25d085c83179fb4e1a8e898888d6a6eb31f8d0d34278c519b627c1f1d5891bac", result.Model!.ModelSignature);
        Assert.Equal("c8d9c2f3ce19dacad36b145b672eb5ee39236854938233dac32c884a459ea988", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))));
        Assert.Contains("compiled-inspection-v1", CompiledModelJson.Write(result.Model), StringComparison.Ordinal);
    }
}

/// <summary>
/// Pins additional sample signatures and structural counts.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class GoldenSampleTests
{
    [Fact]
    public async Task VehicleCompilesToAStableSignature()
    {
        var project = StageTestSupport.WithFirstSimulationTransition(
            await StageTestSupport.LoadProjectAsync("samples/transitions/vehicle5.mocprj"),
            kinetic: true);

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal("60d55e7b1cff33e64235be08f8f5b943fe155754be253b8211981f267dd10d3d", result.Model!.ModelSignature);
        Assert.Equal(0, result.Model.Transitions.InverseRuleCount);
    }

    [Theory]
    [InlineData("samples/ceria/ceria.mocprj", false, "ebce09366dd8b2a9235189ee36ce1bc388c757e054803667637b172d0b532fc1")]
    [InlineData("samples/barium-zirconate/barium-zirconate.mocprj", false, "065c10dc5e7529d1ddc3c5ce7e8e2a4950ffbf58bda9b16c3eae66d6929e3b54")]
    [InlineData("samples/simulations/ceria-mmc.mocprj", true, "f33110768ab312e5f794caba48af7d674276d7983dfe91b33c039944beba8841")]
    public async Task SampleCompilesToAStableSignature(string sample, bool addSimulation, string expectedSignature)
    {
        var project = await StageTestSupport.LoadProjectAsync(sample);
        if (addSimulation)
        {
            project = StageTestSupport.WithFirstSimulationTransition(project, kinetic: false);
        }

        var result = new ModelCompiler().Compile(project);

        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(static item => item.ToString())));
        Assert.Equal(expectedSignature, result.Model!.ModelSignature);
    }
}
