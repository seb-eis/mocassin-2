// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Energy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>The parsed CSV result: non-zero cells or a line/column error.</summary>
internal sealed record SiteEnergyCsvResult(
    bool IsSuccess,
    ImmutableArray<SiteEnergyCellValue> Cells,
    string? Error = null,
    string? Code = null,
    int? Line = null,
    int? Column = null)
{
    /// <summary>Creates a failed result.</summary>
    public static SiteEnergyCsvResult Fail(string error, int line, int column, string? code = null) =>
        new(false, [], error, code, line, column);
}

/// <summary>
/// The pure full-snapshot CSV formatter/parser. The first two columns are positional metadata; later columns are
/// particles by position. Values are invariant eV; blank/0 means no entry.
/// </summary>
internal static class SiteEnergyCsv
{
    /// <summary>Formats the selected template's site energies as a full snapshot.</summary>
    /// <param name="project">The project snapshot.</param>
    /// <param name="template">The selected parameterization template.</param>
    /// <returns>The CSV text.</returns>
    public static string Format(ProjectModel project, ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        var sites = project.Model.Structure.Sites.IsDefault ? [] : project.Model.Structure.Sites;
        var particles = SiteEnergyTable.UsedParticles(project);
        var particleById = (project.Model.Particles.IsDefault ? [] : project.Model.Particles)
            .ToDictionary(static particle => particle.Id, static particle => particle.Name);
        var builder = new StringBuilder();
        builder.Append("siteId,siteName");
        foreach (var particleId in particles)
        {
            builder.Append(',');
            AppendField(builder, particleById.GetValueOrDefault(particleId, particleId.Value.ToString("D")));
        }

        builder.Append('\n');
        foreach (var site in sites)
        {
            builder.Append(site.Id.Value.ToString("D", CultureInfo.InvariantCulture));
            builder.Append(',');
            AppendField(builder, site.Name);
            foreach (var particleId in particles)
            {
                builder.Append(',');
                if (!SiteEnergyTable.IsValidCombination(project, site.Id, particleId))
                {
                    continue;
                }

                var value = SiteEnergyTable.Value(template, site.Id, particleId);
                builder.Append(value.ToString("G", CultureInfo.InvariantCulture));
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Parses a full-snapshot CSV.</summary>
    /// <param name="text">The CSV text (an optional BOM is accepted).</param>
    /// <param name="project">The current project snapshot.</param>
    /// <returns>The parsed non-zero cells or a line/column error.</returns>
    public static SiteEnergyCsvResult Parse(string text, ProjectModel project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var fields = ParseFields(text);
        if (!fields.IsSuccess)
        {
            return new SiteEnergyCsvResult(false, [], fields.Error, null, fields.Line, fields.Column);
        }

        var rows = fields.Rows;
        if (rows.Count == 0)
        {
            return SiteEnergyCsvResult.Fail("The CSV is empty.", 1, 1);
        }

        var header = rows[0];
        if (header.Count < 2
            || !string.Equals(header[0], "siteId", StringComparison.Ordinal)
            || !string.Equals(header[1], "siteName", StringComparison.Ordinal))
        {
            return SiteEnergyCsvResult.Fail(
                "The header must start with the positional columns siteId,siteName.",
                1,
                1);
        }

        var usedParticles = SiteEnergyTable.UsedParticles(project);
        var particleByName = new Dictionary<string, ParticleId>(StringComparer.Ordinal);
        foreach (var particle in project.Model.Particles.IsDefault ? [] : project.Model.Particles)
        {
            if (!particleByName.TryAdd(particle.Name, particle.Id))
            {
                return SiteEnergyCsvResult.Fail(
                    "Particle names must be unique before CSV import.",
                    1,
                    1,
                    ParticleDiagnosticCodes.InvalidName);
            }
        }

        var particleColumns = new ParticleId[header.Count - 2];
        var seenColumns = new HashSet<ParticleId>();
        for (var column = 2; column < header.Count; column++)
        {
            if (!particleByName.TryGetValue(header[column], out var particleId))
            {
                return SiteEnergyCsvResult.Fail(
                    $"Unknown particle column '{header[column]}'.",
                    1,
                    column + 1,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
            }

            if (!seenColumns.Add(particleId))
            {
                return SiteEnergyCsvResult.Fail(
                    $"Duplicate particle column '{header[column]}'.",
                    1,
                    column + 1,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
            }

            particleColumns[column - 2] = particleId;
        }

        if (particleColumns.Length != usedParticles.Length
            || !particleColumns.SequenceEqual(usedParticles))
        {
            return SiteEnergyCsvResult.Fail(
                "The particle columns must match the current used-particle set exactly, in canonical order.",
                1,
                1);
        }

        var sites = (project.Model.Structure.Sites.IsDefault ? [] : project.Model.Structure.Sites)
            .ToDictionary(static site => site.Id);
        var seenSites = new HashSet<CellSiteId>();
        var cells = ImmutableArray.CreateBuilder<SiteEnergyCellValue>();
        for (var rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            if (row.Count != header.Count)
            {
                return SiteEnergyCsvResult.Fail(
                    "Every CSV row must have the same number of fields as the header.",
                    rowIndex + 1,
                    1);
            }

            if (!Guid.TryParse(row[0], out var siteGuid) || !sites.ContainsKey(CellSiteId.Create(siteGuid)))
            {
                return SiteEnergyCsvResult.Fail(
                    $"Unknown site id '{row[0]}'.",
                    rowIndex + 1,
                    1,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
            }

            var siteId = CellSiteId.Create(siteGuid);
            if (!seenSites.Add(siteId))
            {
                return SiteEnergyCsvResult.Fail(
                    "The CSV contains a site more than once.",
                    rowIndex + 1,
                    1,
                    ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
            }

            for (var column = 2; column < header.Count; column++)
            {
                var textValue = row[column];
                if (string.IsNullOrWhiteSpace(textValue))
                {
                    continue;
                }

                if (!double.TryParse(
                        textValue.Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var value)
                    || !double.IsFinite(value))
                {
                    return SiteEnergyCsvResult.Fail(
                        $"Cell '{textValue}' is not a finite invariant number.",
                        rowIndex + 1,
                        column + 1,
                        ParameterizationDiagnosticCodes.InvalidEnergy);
                }

                if (value < EnergyLimits.MinEnergy.Value || value > EnergyLimits.MaxEnergy.Value)
                {
                    return SiteEnergyCsvResult.Fail(
                        "Every site energy must be within -100..100 eV.",
                        rowIndex + 1,
                        column + 1,
                        ParameterizationDiagnosticCodes.InvalidEnergy);
                }

                if (value == 0d)
                {
                    continue;
                }

                var particleId = particleColumns[column - 2];
                if (!SiteEnergyTable.IsValidCombination(project, siteId, particleId))
                {
                    return SiteEnergyCsvResult.Fail(
                        $"Particle '{header[column]}' cannot occupy site '{row[1]}'.",
                        rowIndex + 1,
                        column + 1,
                        ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
                }

                cells.Add(new SiteEnergyCellValue(siteId, particleId, value));
            }
        }

        if (seenSites.Count != sites.Count)
        {
            return SiteEnergyCsvResult.Fail(
                "The CSV must contain every current site exactly once.",
                1,
                1,
                ParameterizationDiagnosticCodes.InvalidSiteEnergyTarget);
        }

        return new SiteEnergyCsvResult(true, cells.ToImmutable());
    }

    private static CsvFields ParseFields(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new CsvFields(false, [], "The CSV is empty.", 1, 1);
        }

        if (text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var line = 1;
        var column = 1;
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index += 2;
                        column++;
                        continue;
                    }

                    quoted = false;
                    index++;
                    column++;
                    continue;
                }

                if (character == '\n')
                {
                    line++;
                    column = 1;
                }
                else
                {
                    column++;
                }

                field.Append(character);
                index++;
                continue;
            }

            switch (character)
            {
                case '"':
                    if (field.Length != 0)
                    {
                        return new CsvFields(
                            false,
                            [],
                            "A quoted field must start at the field boundary.",
                            line,
                            column);
                    }

                    quoted = true;
                    index++;
                    column++;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    index++;
                    column++;
                    break;
                case '\r':
                    if (index + 1 < text.Length && text[index + 1] == '\n')
                    {
                        index++;
                    }

                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                    index++;
                    line++;
                    column = 1;
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                    index++;
                    line++;
                    column = 1;
                    break;
                default:
                    field.Append(character);
                    index++;
                    column++;
                    break;
            }
        }

        if (quoted)
        {
            return new CsvFields(false, [], "An unclosed quoted field was found.", line, column);
        }

        row.Add(field.ToString());
        if (row.Count != 1 || row[0].Length != 0)
        {
            rows.Add(row);
        }

        return new CsvFields(true, rows, null, line, column);
    }

    private static void AppendField(StringBuilder builder, string value)
    {
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            builder.Append(value);
            return;
        }

        builder.Append('"');
        builder.Append(value.Replace("\"", "\"\"", StringComparison.Ordinal));
        builder.Append('"');
    }

    private sealed record CsvFields(
        bool IsSuccess,
        IReadOnlyList<IReadOnlyList<string>> Rows,
        string? Error,
        int Line,
        int Column);
}
