// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.Json;
using Mocassin.Cli.Evaluate;
using Mocassin.Cli.Tests.CommandLine;
using Mocassin.Cli.Tests.TestSupport;
using Mocassin.Results.Evaluation;

namespace Mocassin.Cli.Tests.Evaluate;

[Trait("Tier", "PR-fast")]
public sealed class EvaluationOutputContractTests
{
    private static readonly string[] jsonColumns =
    [
        "jobId", "collection", "config", "particle", "direction", "value", "unit", "kind",
        "temperatureK", "electricFieldVm", "status", "ensemble", "particleSymbol", "charge",
        "vacancy", "tracker", "transition", "site", "position", "cellA", "cellB", "cellC",
        "targetParticle", "targetSymbol", "pairI", "pairJ", "histogram", "bin", "energyEv",
        "energyEvPerCell", "shell", "distanceAngstrom", "variant", "quantity",
    ];

    private static readonly string[] csvColumns =
    [
        "job", "collection", "config", "particle", "direction", "value", "unit", "kind",
        "temperature_k", "electric_field_vm", "status", "ensemble", "particle_symbol", "charge",
        "vacancy", "tracker", "transition", "site", "position", "cell_a", "cell_b", "cell_c",
        "target_particle", "target_symbol", "pair_i", "pair_j", "histogram", "bin", "energy_ev",
        "energy_ev_per_cell", "shell", "distance_angstrom", "variant", "quantity",
    ];

    [Fact]
    public async Task EveryQueryJsonAndCsvShareHeaderRowsParametersUnitsAndSchema()
    {
        using var temp = new TempDirectory();
        var packagePath = EvaluationCliFixture.FixturePath;
        var resultsPath = Path.Combine(temp.Path, "evaluation.msr");
        await EvaluationCliFixture.CreateStateStoreAsync(packagePath, resultsPath, 1);
        var (_, info, _) = await EvaluationCliFixture.ReadModelAndJobAsync(packagePath, 1);
        await EvaluationCliFixture.CreateMmcfeDatabaseAsync(temp.Path, 1, 6, info.TemperatureK);

        foreach (var query in new[]
                 {
                     "particle-count", "lattice-meta", "ensemble-meta", "displacement", "msd", "diffusion",
                     "mobility", "transition-mobility", "correlation", "onsager", "static-tracking",
                     "jump-statistics", "coordination", "mmcfe",
                 })
        {
            var arguments = new[]
            {
                "evaluate", packagePath, "--results", resultsPath, "--dir", temp.Path,
                "--query", query, "--jobs", "1",
            };
            var (jsonExit, jsonText, jsonErr) = await CliTestRunner.RunAsync(
                [.. arguments, "--format", "json"]);
            Assert.True(jsonExit == 0, $"{query} JSON exit {jsonExit}: {jsonErr}");
            JsonSchemaAssert.Matches("evaluation-v1", jsonText);
            using var jsonDocument = JsonDocument.Parse(jsonText);
            var root = jsonDocument.RootElement;
            Assert.Equal("evaluation", root.GetProperty("kind").GetString());
            Assert.Equal(query, root.GetProperty("query").GetString());
            Assert.Equal(jsonColumns, root.GetProperty("columns").EnumerateArray().Select(static item => item.GetString()));
            var parameters = root.GetProperty("parameters");
            Assert.Equal(
                [
                    "packagePath", "resultsPath", "dir", "query", "where", "jobs", "jobIds", "parallel",
                    "skipVacancies", "yieldImmobile", "coordinationMode", "maxDistanceAngstrom",
                    "temperatureK", "format", "outputPath",
                ],
                parameters.EnumerateObject().Select(static property => property.Name));
            Assert.Equal(Path.GetFullPath(packagePath), parameters.GetProperty("packagePath").GetString());
            Assert.Equal(Path.GetFullPath(resultsPath), parameters.GetProperty("resultsPath").GetString());
            Assert.Equal(Path.GetFullPath(temp.Path), parameters.GetProperty("dir").GetString());
            Assert.Equal([1], parameters.GetProperty("jobIds").EnumerateArray().Select(static item => item.GetInt32()));
            Assert.True(parameters.GetProperty("parallel").GetInt32() >= 1);
            Assert.Equal("json", parameters.GetProperty("format").GetString());
            Assert.Equal(JsonValueKind.Null, parameters.GetProperty("outputPath").ValueKind);
            var units = root.GetProperty("units");
            var rows = root.GetProperty("rows");
            Assert.True(rows.GetArrayLength() > 0, $"{query} produced no rows.");
            foreach (var row in rows.EnumerateArray())
            {
                foreach (var column in jsonColumns)
                {
                    Assert.True(row.TryGetProperty(column, out _), $"{query} row missing column {column}");
                }

                var quantity = row.GetProperty("quantity").GetString()!;
                Assert.True(units.TryGetProperty(quantity, out var unit), $"{query} units missing {quantity}");
                Assert.Equal(unit.GetString(), row.GetProperty("unit").GetString());
            }

            var (csvExit, csvText, csvErr) = await CliTestRunner.RunAsync(
                [.. arguments, "--format", "csv"]);
            Assert.True(csvExit == 0, $"{query} CSV exit {csvExit}: {csvErr}");
            AssertCsvMatchesJson(csvText, root, query);
        }
    }

    private static void AssertCsvMatchesJson(string csvText, JsonElement root, string query)
    {
        var lines = csvText.Split('\n');
        Assert.True(lines.Length >= 7, $"{query} CSV has too few lines.");
        Assert.Equal("# format=mocassin.evaluation.csv", lines[0]);
        Assert.Equal("# formatVersion=1", lines[1]);
        Assert.Equal("# query=" + query, lines[2]);
        Assert.StartsWith("# parameters=", lines[3], StringComparison.Ordinal);
        Assert.StartsWith("# units=", lines[4], StringComparison.Ordinal);
        using var csvParameters = JsonDocument.Parse(lines[3]["# parameters=".Length..]);
        using var csvUnits = JsonDocument.Parse(lines[4]["# units=".Length..]);
        Assert.Equal("json", root.GetProperty("parameters").GetProperty("format").GetString());
        Assert.Equal("csv", csvParameters.RootElement.GetProperty("format").GetString());
        foreach (var property in csvParameters.RootElement.EnumerateObject())
        {
            if (property.Name == "format")
            {
                continue;
            }

            Assert.True(
                root.GetProperty("parameters").TryGetProperty(property.Name, out var jsonProperty),
                $"Missing parameter {property.Name}");
            Assert.True(
                JsonElement.DeepEquals(jsonProperty, property.Value),
                $"Parameter {property.Name} differs: JSON={jsonProperty.GetRawText()} CSV={property.Value.GetRawText()}");
        }

        Assert.Equal(
            root.GetProperty("parameters").EnumerateObject().Count(),
            csvParameters.RootElement.EnumerateObject().Count());
        Assert.True(JsonElement.DeepEquals(root.GetProperty("units"), csvUnits.RootElement));
        var header = ParseCsvLine(lines[5]);
        Assert.Equal(csvColumns, header);
        var csvRows = lines[6..]
            .Where(static line => line.Length > 0)
            .Select(ParseCsvLine)
            .ToArray();
        var jsonRows = root.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(jsonRows.Length, csvRows.Length);
        for (var rowIndex = 0; rowIndex < jsonRows.Length; rowIndex++)
        {
            var jsonRow = jsonRows[rowIndex];
            var csvRow = csvRows[rowIndex];
            Assert.Equal(header.Length, csvRow.Length);
            for (var column = 0; column < header.Length; column++)
            {
                var jsonColumn = jsonColumns[column];
                var jsonValue = jsonRow.GetProperty(jsonColumn);
                var cell = csvRow[column];
                if (jsonValue.ValueKind == JsonValueKind.Null)
                {
                    Assert.Equal(string.Empty, cell);
                }
                else if (jsonValue.ValueKind == JsonValueKind.Number)
                {
                    Assert.True(
                        double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                        number == jsonValue.GetDouble(),
                        $"{query} row {rowIndex} column {jsonColumn}: CSV '{cell}' != JSON {jsonValue.GetRawText()}");
                }
                else if (jsonValue.ValueKind == JsonValueKind.True)
                {
                    Assert.Equal("true", cell);
                }
                else if (jsonValue.ValueKind == JsonValueKind.False)
                {
                    Assert.Equal("false", cell);
                }
                else
                {
                    Assert.Equal(jsonValue.GetString(), cell);
                }
            }
        }
    }

    [Fact]
    public async Task MapperNormalizesNegativeZeroAndMarksTotalEnsemble()
    {
        var packagePath = EvaluationCliFixture.FixturePath;
        var (model, info, _) = await EvaluationCliFixture.ReadModelAndJobAsync(packagePath, 1);
        var ensemble = new EnsembleMetaResult(info.JobId, 1.0, 10, []);
        var ensembleRows = EvaluationRowMapper.Map("ensemble-meta", info, model, ensemble).Rows;
        var total = Assert.Single(ensembleRows, static row => row.Quantity == "total_particles");
        Assert.Equal("total", total.Ensemble);
        var volume = Assert.Single(ensembleRows, static row => row.Quantity == "volume");
        Assert.Equal("total", volume.Ensemble);

        var staticResult = new StaticTrackingResult(
            info.JobId,
            [
                new StaticTrackerEntry(
                    0, 0, 0, 0, 0, 1, "X", 0.0, false,
                    new Vector3D(-0.0, -0.0, -0.0),
                    new Vector3D(-0.0, -0.0, -0.0),
                    -0.0),
            ]);
        var staticRows = EvaluationRowMapper.Map("static-tracking", info, model, staticResult).Rows
            .Where(static row => row.Quantity is "fractional_displacement" or "velocity" or "speed")
            .ToArray();
        Assert.NotEmpty(staticRows);
        Assert.All(staticRows, static row =>
        {
            Assert.NotNull(row.Value);
            Assert.Equal(0, BitConverter.DoubleToInt64Bits(row.Value!.Value));
        });

        var mmcfe = new MmcfeResult(
            info.JobId,
            [
                new MmcfeVariantResult(
                    model.Signature,
                    "total",
                    info.TemperatureK,
                    1,
                    2,
                    -0.0,
                    -0.0,
                    -0.0,
                    [new MmcfeEnergyPoint(-0.0, -0.0)]),
            ]);
        var mmcfeRows = EvaluationRowMapper.Map("mmcfe", info, model, mmcfe).Rows
            .Where(static row => row.Quantity is "free_energy" or "mean_energy" or "entropy" or "log_dos_per_cell")
            .ToArray();
        Assert.NotEmpty(mmcfeRows);
        Assert.All(mmcfeRows, static row =>
        {
            Assert.NotNull(row.Value);
            Assert.Equal(0, BitConverter.DoubleToInt64Bits(row.Value!.Value));
            if (row.EnergyEvPerCell is { } energy)
            {
                Assert.Equal(0, BitConverter.DoubleToInt64Bits(energy));
            }
        });
    }

    private static string[] ParseCsvLine(string line)
    {
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < line.Length && line[++index] == '"')
                    {
                        current.Append('"');
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    current.Append(character);
                }
            }
            else if (character == '"')
            {
                quoted = true;
            }
            else if (character == ',')
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(character);
            }
        }

        cells.Add(current.ToString());
        return [.. cells];
    }
}
