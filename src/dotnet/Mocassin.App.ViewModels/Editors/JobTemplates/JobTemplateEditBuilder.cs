// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

/// <summary>
/// Pure candidate builders for the job-template tree actions and forms.
/// </summary>
internal static class JobTemplateEditBuilder
{
    public static ImmutableArray<JobTemplate> Templates(ProjectModel project) =>
        project.JobTemplates.IsDefault
            ? ImmutableArray<JobTemplate>.Empty
            : project.JobTemplates.Where(static template => template is not null).ToImmutableArray();

    public static JobTemplate? FindTemplate(ProjectModel project, JobTemplateId id) =>
        Templates(project).FirstOrDefault(template => template.Id == id);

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

    public static JobTemplate CreateTemplate(string name, SimulationId simulationId)
    {
        var collection = CreateCollection("Default", simulationId);
        return new JobTemplate(JobTemplateId.New(), name) { Collections = [collection] };
    }

    public static JobCollection CreateCollection(string name, SimulationId simulationId) =>
        new(
            JobCollectionId.New(),
            name,
            simulationId,
            BaseSettings: null,
            JobCountPerConfig: null,
            RngSeed: null,
            Optimizers: [],
            Configs: [CreateConfig("Default")]);

    public static JobConfig CreateConfig(string name) =>
        new(JobConfigId.New(), name, new LatticeRequest(10, 10, 10), Overrides: null, Dopings: []);

    public static JobTemplate DuplicateTemplate(JobTemplate source, string newName) =>
        source with
        {
            Id = JobTemplateId.New(),
            Name = newName,
            Collections = source.Collections is { IsDefault: false } collections
                ? [.. collections.Where(static c => c is not null).Select(DuplicateCollectionCore)]
                : source.Collections,
        };

    public static JobCollection DuplicateCollection(JobCollection source, string newName) =>
        DuplicateCollectionCore(source) with { Name = newName };

    public static JobConfig DuplicateConfig(JobConfig source, string newName) =>
        DuplicateConfigCore(source) with { Name = newName };

    public static JobTemplate? ReplaceCollection(JobTemplate template, JobCollection collection)
    {
        var collections = Collections(template);
        var index = IndexOf(collections, collection.Id);
        if (index < 0)
        {
            return null;
        }

        var builder = collections.ToBuilder();
        builder[index] = collection;
        return template with { Collections = builder.ToImmutable() };
    }

    public static JobTemplate? AddCollection(JobTemplate template, JobCollection collection) =>
        template with { Collections = [.. Collections(template), collection] };

    public static JobTemplate? RemoveCollection(JobTemplate template, JobCollectionId id)
    {
        var collections = Collections(template);
        if (collections.Count(static c => c is not null) <= 1 || IndexOf(collections, id) < 0)
        {
            return null;
        }

        return template with { Collections = [.. collections.Where(c => c is null || c.Id != id)] };
    }

    public static JobTemplate? MoveCollection(JobTemplate template, JobCollectionId id, int delta)
    {
        var collections = Collections(template);
        var index = IndexOf(collections, id);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= collections.Length)
        {
            return null;
        }

        var builder = collections.ToBuilder();
        (builder[index], builder[target]) = (builder[target], builder[index]);
        return template with { Collections = builder.ToImmutable() };
    }

    public static JobTemplate? ReplaceConfig(JobTemplate template, JobCollectionId collectionId, JobConfig config)
    {
        var collection = FindCollection(template, collectionId);
        if (collection is null)
        {
            return null;
        }

        var configs = Configs(collection);
        var index = IndexOf(configs, config.Id);
        if (index < 0)
        {
            return null;
        }

        var builder = configs.ToBuilder();
        builder[index] = config;
        return ReplaceCollection(template, collection with { Configs = builder.ToImmutable() });
    }

    public static JobTemplate? AddConfig(JobTemplate template, JobCollectionId collectionId, JobConfig config)
    {
        var collection = FindCollection(template, collectionId);
        return collection is null
            ? null
            : ReplaceCollection(template, collection with { Configs = [.. Configs(collection), config] });
    }

    public static JobTemplate? RemoveConfig(JobTemplate template, JobCollectionId collectionId, JobConfigId configId)
    {
        var collection = FindCollection(template, collectionId);
        if (collection is null)
        {
            return null;
        }

        var configs = Configs(collection);
        if (configs.Count(static c => c is not null) <= 1 || IndexOf(configs, configId) < 0)
        {
            return null;
        }

        return ReplaceCollection(template, collection with
        {
            Configs = [.. configs.Where(c => c is null || c.Id != configId)],
        });
    }

    public static JobTemplate? MoveConfig(
        JobTemplate template,
        JobCollectionId collectionId,
        JobConfigId configId,
        int delta)
    {
        var collection = FindCollection(template, collectionId);
        if (collection is null)
        {
            return null;
        }

        var configs = Configs(collection);
        var index = IndexOf(configs, configId);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= configs.Length)
        {
            return null;
        }

        var builder = configs.ToBuilder();
        (builder[index], builder[target]) = (builder[target], builder[index]);
        return ReplaceCollection(template, collection with { Configs = builder.ToImmutable() });
    }

    public static JobCollection? FindCollection(JobTemplate template, JobCollectionId id) =>
        Collections(template).FirstOrDefault(collection => collection is not null && collection.Id == id);

    public static JobConfig? FindConfig(JobTemplate template, JobCollectionId collectionId, JobConfigId id) =>
        FindCollection(template, collectionId) is { } collection
            ? Configs(collection).FirstOrDefault(config => config is not null && config.Id == id)
            : null;

    public static ImmutableArray<JobCollection> Collections(JobTemplate template) =>
        template.Collections is { IsDefault: false } collections
            ? collections
            : ImmutableArray<JobCollection>.Empty;

    public static ImmutableArray<JobConfig> Configs(JobCollection collection) =>
        collection.Configs is { IsDefault: false } configs
            ? configs
            : ImmutableArray<JobConfig>.Empty;

    private static JobCollection DuplicateCollectionCore(JobCollection source) =>
        source with
        {
            Id = JobCollectionId.New(),
            Configs = source.Configs is { IsDefault: false } configs
                ? [.. configs.Where(static c => c is not null).Select(DuplicateConfigCore)]
                : source.Configs,
        };

    private static JobConfig DuplicateConfigCore(JobConfig source) =>
        source with { Id = JobConfigId.New() };

    private static int IndexOf(ImmutableArray<JobCollection> values, JobCollectionId id)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (values[index] is not null && values[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    private static int IndexOf(ImmutableArray<JobConfig> values, JobConfigId id)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (values[index] is not null && values[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }
}
