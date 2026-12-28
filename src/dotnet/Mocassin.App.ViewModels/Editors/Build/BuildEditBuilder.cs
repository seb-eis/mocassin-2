// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// Pure candidate builders for build-template forms, unique names/stems, and canonical ordering.
/// </summary>
internal static class BuildEditBuilder
{
    /// <summary>Gets the non-null build templates in authored order.</summary>
    public static ImmutableArray<BuildTemplate> Templates(ProjectModel project) =>
        project.BuildTemplates.IsDefault
            ? ImmutableArray<BuildTemplate>.Empty
            : project.BuildTemplates.Where(static template => template is not null).ToImmutableArray();

    /// <summary>Gets the build templates in canonical ascending-id order.</summary>
    public static ImmutableArray<BuildTemplate> CanonicalTemplates(ProjectModel project) =>
        [.. Templates(project).OrderBy(static template => template.Id.Value)];

    /// <summary>Finds one non-null build template by id.</summary>
    public static BuildTemplate? FindTemplate(ProjectModel project, BuildTemplateId id) =>
        Templates(project).FirstOrDefault(template => template.Id == id);

    /// <summary>Finds one non-null build template by raw id.</summary>
    public static BuildTemplate? FindTemplate(ProjectModel project, Guid id) =>
        Templates(project).FirstOrDefault(template => template.Id.Value == id);

    /// <summary>Gets the non-null job templates in authored order.</summary>
    public static ImmutableArray<JobTemplate> JobTemplates(ProjectModel project) =>
        project.JobTemplates.IsDefault
            ? ImmutableArray<JobTemplate>.Empty
            : project.JobTemplates.Where(static template => template is not null).ToImmutableArray();

    /// <summary>Gets the non-null parameterization templates in authored order.</summary>
    public static ImmutableArray<ParameterizationTemplate> Parameterizations(ProjectModel project) =>
        project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : project.Parameterizations.Where(static template => template is not null).ToImmutableArray();

    /// <summary>Creates a case-insensitively unique name using the shared numbered suffix.</summary>
    public static string NextUniqueName(IEnumerable<string> existingNames, string baseName)
    {
        var names = existingNames
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(baseName))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} {suffix}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Creates a case-insensitively unique output stem.</summary>
    public static string NextUniqueStem(IEnumerable<string> existingOutputNames, string baseStem)
    {
        var stems = existingOutputNames
            .Select(OutputStem)
            .Where(static stem => !string.IsNullOrWhiteSpace(stem))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!stems.Contains(baseStem))
        {
            return baseStem;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseStem} {suffix}");
            if (!stems.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Gets the output stem without an optional <c>.msl</c> suffix.</summary>
    public static string OutputStem(string? outputName)
    {
        var value = outputName?.Trim() ?? string.Empty;
        return value.EndsWith(".msl", StringComparison.OrdinalIgnoreCase)
            ? value[..^4]
            : value;
    }

    /// <summary>Validates the output-name stem rule shared with <c>BuildPathResolver</c>/Core.</summary>
    public static bool IsValidOutputStem(string? outputName) =>
        !string.IsNullOrWhiteSpace(outputName)
        && !outputName.Contains('/', StringComparison.Ordinal)
        && !outputName.Contains('\\', StringComparison.Ordinal)
        && !outputName.Contains("..", StringComparison.Ordinal);

    /// <summary>Gets the project file stem without directory or extension.</summary>
    public static string FileStem(string path)
    {
        var fileName = FileName(path);
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    /// <summary>Gets the bare file name from a path using both platform separators.</summary>
    public static string FileName(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        var separator = path.LastIndexOfAny(['/', '\\']);
        return separator >= 0 ? path[(separator + 1)..] : path;
    }

    /// <summary>Gets the default output stem for a new template.</summary>
    public static string NextNewOutputStem(ProjectModel project, string projectPath) =>
        NextUniqueStem(
            Templates(project).Select(static template => template.OutputName),
            FileStem(projectPath));

    /// <summary>Gets the unique output stem for a duplicate.</summary>
    public static string NextDuplicateOutputStem(
        ProjectModel project,
        string projectPath,
        BuildTemplate source)
    {
        var baseStem = string.IsNullOrWhiteSpace(OutputStem(source.OutputName))
            ? FileStem(projectPath)
            : OutputStem(source.OutputName);
        return NextUniqueStem(
            Templates(project).Select(static template => template.OutputName),
            $"{baseStem}-copy");
    }

    /// <summary>Creates a new complete template with a fresh id.</summary>
    public static BuildTemplate CreateTemplate(
        string name,
        JobTemplateId jobTemplateId,
        ParameterizationId parameterizationId,
        string outputName) =>
        new(BuildTemplateId.New(), name, jobTemplateId, parameterizationId, outputName);

    /// <summary>Duplicates one template with a fresh id.</summary>
    public static BuildTemplate DuplicateTemplate(
        BuildTemplate source,
        string newName,
        string newOutputName) =>
        source with
        {
            Id = BuildTemplateId.New(),
            Name = newName,
            OutputName = newOutputName,
        };

    /// <summary>Finds another template using the same output stem.</summary>
    public static bool HasDuplicateOutputStem(
        ProjectModel project,
        BuildTemplateId? excludingId,
        string outputName,
        out string? duplicateName)
    {
        duplicateName = null;
        var stem = OutputStem(outputName);
        if (string.IsNullOrWhiteSpace(stem))
        {
            return false;
        }

        foreach (var template in Templates(project))
        {
            if (excludingId is { } id && template.Id == id)
            {
                continue;
            }

            if (string.Equals(OutputStem(template.OutputName), stem, StringComparison.OrdinalIgnoreCase))
            {
                duplicateName = template.Name;
                return true;
            }
        }

        return false;
    }
}
