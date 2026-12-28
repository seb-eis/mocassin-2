// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.Results.Evaluation;

namespace Mocassin.Results.Tests.Evaluation;

/// <summary>
/// Verifies the shared cross-language formula vector fixture against the .NET formulas.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class FormulaVectorTests
{
    private static readonly Dictionary<string, string> unitByQuantity = new(StringComparer.Ordinal)
    {
        ["conductivity_s_per_m"] = "S/m",
        ["d_sigma_m2_per_s"] = "m²/s",
        ["sigma_norm_s_per_m"] = "S/m",
        ["haven_ratio"] = "1",
        ["mobility_m2_per_vs"] = "m²/(V·s)",
    };

    [Fact]
    public void FixtureMetadataIsCompleteAndNamesAreUnique()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FixturePath()));
        var root = document.RootElement;
        Assert.Equal("mocassin.formula-vectors", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.True(root.GetProperty("tolerance").GetProperty("relative").GetDouble() > 0);
        Assert.True(root.GetProperty("tolerance").GetProperty("absolute").GetDouble() >= 0);
        var cases = root.GetProperty("cases").EnumerateArray().ToArray();
        Assert.NotEmpty(cases);
        Assert.Equal(cases.Length, cases.Select(static item => item.GetProperty("name").GetString()).Distinct().Count());
        foreach (var item in cases)
        {
            var expected = item.GetProperty("expected");
            var units = item.GetProperty("units");
            Assert.Equal(
                expected.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal),
                units.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal));
            foreach (var property in units.EnumerateObject())
            {
                Assert.Equal(unitByQuantity[property.Name], property.Value.GetString());
            }
        }
    }

    [Fact]
    public void EverySharedCaseMatchesTheDotNetFormulasWithinTolerance()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FixturePath()));
        var root = document.RootElement;
        var relative = root.GetProperty("tolerance").GetProperty("relative").GetDouble();
        var absolute = root.GetProperty("tolerance").GetProperty("absolute").GetDouble();
        var count = 0;
        foreach (var item in root.GetProperty("cases").EnumerateArray())
        {
            var formula = item.GetProperty("formula").GetString();
            var input = item.GetProperty("input");
            var expected = item.GetProperty("expected");
            switch (formula)
            {
                case "mobility_transport":
                    {
                        var mobility = input.GetProperty("mobility_m2_per_vs").GetDouble();
                        var charge = input.GetProperty("charge_e").GetDouble();
                        var density = input.GetProperty("density_m3").GetDouble();
                        var temperature = input.GetProperty("temperature_k").GetDouble();
                        var dTracer = input.GetProperty("d_tracer_m2_per_s").GetDouble();
                        var conductivity = MobilityEvaluation.Conductivity(mobility, charge, density);
                        var dSigma = MobilityEvaluation.NernstEinstein(conductivity, charge, density, temperature);
                        var sigmaNorm = MobilityEvaluation.NormalizedConductivity(mobility, density);
                        AssertNumber(expected, "conductivity_s_per_m", conductivity, relative, absolute);
                        AssertNumber(expected, "d_sigma_m2_per_s", dSigma, relative, absolute);
                        AssertNumber(expected, "sigma_norm_s_per_m", sigmaNorm, relative, absolute);
                        AssertNumber(expected, "haven_ratio", MobilityEvaluation.Haven(dTracer, dSigma), relative, absolute);
                        break;
                    }

                case "mobility_transport_total":
                    {
                        var conductivity = 0.0;
                        var sigmaNorm = 0.0;
                        foreach (var species in input.GetProperty("species").EnumerateArray())
                        {
                            var mobility = species.GetProperty("mobility_m2_per_vs").GetDouble();
                            var charge = species.GetProperty("charge_e").GetDouble();
                            var density = species.GetProperty("density_m3").GetDouble();
                            conductivity += MobilityEvaluation.Conductivity(mobility, charge, density)!.Value;
                            sigmaNorm += MobilityEvaluation.NormalizedConductivity(mobility, density)!.Value;
                        }

                        AssertNumber(expected, "conductivity_s_per_m", conductivity, relative, absolute);
                        AssertNumber(expected, "sigma_norm_s_per_m", sigmaNorm, relative, absolute);
                        break;
                    }

                case "mobility_from_mean":
                    {
                        var mean = ReadVector(input.GetProperty("mean_displacement_m"));
                        var direction = ReadVector(input.GetProperty("field_direction"));
                        var field = input.GetProperty("field_v_per_m").GetDouble();
                        var time = input.GetProperty("time_s").GetDouble();
                        var particleCount = input.GetProperty("count").GetInt32();
                        AssertNumber(
                            expected,
                            "mobility_m2_per_vs",
                            EvaluationPhysics.MobilityFromMean(mean, direction, field, time, particleCount),
                            relative,
                            absolute);
                        break;
                    }

                case "guards":
                    {
                        var mobility = input.GetProperty("mobility_m2_per_vs").GetDouble();
                        var charge = input.GetProperty("charge_e").GetDouble();
                        var density = input.GetProperty("density_m3").GetDouble();
                        var temperature = input.GetProperty("temperature_k").GetDouble();
                        var field = input.GetProperty("field_v_per_m").GetDouble();
                        var time = input.GetProperty("time_s").GetDouble();
                        AssertNumber(expected, "conductivity_s_per_m", MobilityEvaluation.Conductivity(mobility, charge, density), relative, absolute);
                        AssertNumber(
                            expected,
                            "d_sigma_m2_per_s",
                            MobilityEvaluation.NernstEinstein(null, charge, density, temperature),
                            relative,
                            absolute);
                        AssertNumber(expected, "sigma_norm_s_per_m", MobilityEvaluation.NormalizedConductivity(mobility, density), relative, absolute);
                        AssertNumber(
                            expected,
                            "mobility_m2_per_vs",
                            EvaluationPhysics.MobilityFromMean(new Vector3D(1, 0, 0), new Vector3D(1, 0, 0), field, time, 1),
                            relative,
                            absolute);
                        break;
                    }

                default:
                    Assert.Fail($"Unknown formula vector formula '{formula}'.");
                    break;
            }

            count++;
        }

        Assert.True(count >= 5);
    }

    private static string FixturePath() =>
        RepositoryPaths.Combine("tests", "contracts", "evaluation", "formula-vectors-v1.json");

    private static Vector3D ReadVector(JsonElement element)
    {
        var values = element.EnumerateArray().Select(static item => item.GetDouble()).ToArray();
        Assert.Equal(3, values.Length);
        return new Vector3D(values[0], values[1], values[2]);
    }

    private static void AssertNumber(
        JsonElement expected,
        string key,
        double? actual,
        double relative,
        double absolute)
    {
        if (expected.GetProperty(key).ValueKind == JsonValueKind.Null)
        {
            Assert.Null(actual);
            Assert.True(actual is null);
            return;
        }

        var target = expected.GetProperty(key).GetDouble();
        Assert.NotNull(actual);
        Assert.True(double.IsFinite(actual!.Value));
        Assert.True(
            Math.Abs(actual.Value - target) <= absolute + relative * Math.Max(Math.Abs(actual.Value), Math.Abs(target)),
            $"{key}: expected {target:R}, got {actual.Value:R}");
    }
}
