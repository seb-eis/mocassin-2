// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed partial class JobTemplateEditorViewModel : ModelEditorViewModel
{
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Domain is not (ModelEditorDomains.JobTemplate or ModelEditorDomains.JobCollection or ModelEditorDomains.JobConfig))
        {
            return base.TryNavigate(path, intent);
        }

        if (path.Domain == ModelEditorDomains.JobTemplate)
        {
            if (path.ObjectId == Guid.Empty)
            {
                ClearNodeSelection();
                if (intent == NavigationIntent.FocusProperty && !string.IsNullOrWhiteSpace(path.Property))
                {
                    focusTarget = path.Property == "templateList" ? "template" : ResolveFocusTarget([path.Property], path.Property);
                    OnPropertyChanged(nameof(FocusTarget));
                    RequestFocus(focusTarget);
                }

                return true;
            }

            if (FindCurrentTemplate(JobTemplateId.Create(path.ObjectId)) is null)
            {
                return false;
            }

            SelectNode(JobTemplateNodeRef.Template(JobTemplateId.Create(path.ObjectId)));
            if (!string.IsNullOrWhiteSpace(path.Property))
            {
                NavigateProperty(path.Property, intent);
            }

            return true;
        }

        if (path.Domain == ModelEditorDomains.JobCollection)
        {
            if (!FindNodeExists(JobTemplateNodeRef.Collection(JobCollectionId.Create(path.ObjectId))))
            {
                return false;
            }

            SelectNode(JobTemplateNodeRef.Collection(JobCollectionId.Create(path.ObjectId)));
            if (!string.IsNullOrWhiteSpace(path.Property))
            {
                NavigateProperty(path.Property, intent);
            }

            return true;
        }

        if (!FindNodeExists(JobTemplateNodeRef.Config(JobConfigId.Create(path.ObjectId))))
        {
            return false;
        }

        SelectNode(JobTemplateNodeRef.Config(JobConfigId.Create(path.ObjectId)));
        if (!string.IsNullOrWhiteSpace(path.Property))
        {
            NavigateProperty(path.Property, intent);
        }

        return true;
    }

    private void NavigateProperty(string property, NavigationIntent intent)
    {
        var focus = intent == NavigationIntent.FocusProperty;
        var parts = property.Split('/');
        if (parts[0] == "collections" && parts.Length >= 2 && Guid.TryParse(parts[1], out var collectionGuid))
        {
            if (FindNodeExists(JobTemplateNodeRef.Collection(JobCollectionId.Create(collectionGuid))))
            {
                SelectNode(JobTemplateNodeRef.Collection(JobCollectionId.Create(collectionGuid)));
            }
        }

        if (parts.Length >= 4 && parts[2] == "configs" && Guid.TryParse(parts[3], out var configGuid) &&
            FindNodeExists(JobTemplateNodeRef.Config(JobConfigId.Create(configGuid))))
        {
            SelectNode(JobTemplateNodeRef.Config(JobConfigId.Create(configGuid)));
        }

        var leaf = parts[^1];
        if (leaf is "configs" && parts.Length >= 2 && Guid.TryParse(parts[1], out var collectionConfigGuid))
        {
            if (FindNodeExists(JobTemplateNodeRef.Collection(JobCollectionId.Create(collectionConfigGuid))))
            {
                SelectNode(JobTemplateNodeRef.Collection(JobCollectionId.Create(collectionConfigGuid)));
            }
        }

        var target = ResolveFocusTarget(parts, leaf);
        focusTarget = target;
        if (focus)
        {
            RequestFocus(target);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Navigation helper bound to the editor instance.")]
    private string ResolveFocusTarget(string[] parts, string leaf)
    {
        var property = parts.Length switch
        {
            >= 3 when parts[^2] == "collections" => "collection:" + parts[^1],
            _ => leaf,
        };
        if (property.StartsWith("baseSettings.", StringComparison.Ordinal))
        {
            return property["baseSettings.".Length..];
        }

        if (property.StartsWith("overrides.", StringComparison.Ordinal))
        {
            return property["overrides.".Length..];
        }

        return property switch
        {
            "name" => "name",
            "simulationId" => "simulation",
            "selectionOptimizers" => "selectionOptimizers",
            "lattice" => "latticeA",
            "dopings" => "dopings",
            "overrides" => "overrides",
            "baseSettings" => "baseSettings",
            "preview" => "preview",
            "buildShortcut" => "preview",
            "collections" => "template",
            "configs" => "configs",
            _ => parts.Length >= 2 && (parts[0] == "baseSettings" || parts[0] == "overrides") ? parts[^1] : "general",
        };
    }

    protected override IReadOnlyList<string> GetInspectorDetails()
    {
        return
        [
            $"Templates: {JobTemplateEditBuilder.Templates(CurrentProject).Length}",
            $"Collections: {JobTemplateEditBuilder.Templates(CurrentProject).Sum(t => JobTemplateEditBuilder.Collections(t).Length)}",
            $"Configurations: {JobTemplateEditBuilder.Templates(CurrentProject).Sum(t => JobTemplateEditBuilder.Collections(t).Sum(c => c is null ? 0 : JobTemplateEditBuilder.Configs(c).Length))}",
            $"Total jobs: {TotalJobsText}",
            $"Compile: {ExpansionPreview.StatusText}",
            $"Validation: {DiagnosticSummary.SummaryText}",
        ];
    }

    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var details = new List<string>();
        if (FindCurrentTemplate(JobTemplateId.Create(row.ObjectId)) is { } template)
        {
            var summary = source.Describe(CurrentProject, template);
            details.Add($"Type: Job template");
            details.Add($"ID: {template.Id.Value:D}");
            details.Add($"Collections: {summary.CollectionCount}");
            details.Add($"Configurations: {summary.ConfigCount}");
            details.Add($"Jobs: {summary.TotalJobs}");
            details.Add($"Build templates: {UsageEntriesForTemplate(template.Id).Length}");
            details.Add($"Preview seed fingerprint: {SeedFingerprint}");
        }
        else if (FindNodeExists(JobTemplateNodeRef.Collection(JobCollectionId.Create(row.ObjectId))))
        {
            details.Add("Type: Job collection");
            details.Add($"ID: {row.ObjectId:D}");
            var collection = JobTemplateEditBuilder.Templates(CurrentProject)
                .SelectMany(template => JobTemplateEditBuilder.Collections(template))
                .FirstOrDefault(candidate => candidate is not null && candidate.Id.Value == row.ObjectId);
            if (collection is not null)
            {
                var simulation = FindSimulation(collection.SimulationId);
                details.Add($"Simulation: {simulation?.Name ?? "unknown"} ({simulation?.Kind})");
                details.Add($"Configurations: {JobTemplateEditBuilder.Configs(collection).Count(static c => c is not null)}");
                details.Add($"Optimizers: {collection.Optimizers?.Length ?? 0}");
            }
        }
        else if (FindNodeExists(JobTemplateNodeRef.Config(JobConfigId.Create(row.ObjectId))))
        {
            details.Add("Type: Job configuration");
            details.Add($"ID: {row.ObjectId:D}");
            details.Add($"Jobs: {ExpansionPreview.TotalJobsText}");
            details.Add($"Estimated energy-table memory: {(Detail as JobTemplateConfigDetailViewModel)?.EstimatedEnergyTableMemoryText ?? "—"}");
            details.Add($"Total positions: {(Detail as JobTemplateConfigDetailViewModel)?.TotalPositionsText ?? "—"}");
        }

        details.Add($"Validation: {DiagnosticSummary.SummaryText}");
        return details;
    }

    protected override void OnDisposed()
    {
        disposed = true;
        compileCts?.Cancel();
        previewCts?.Cancel();
        compileCts?.Dispose();
        previewCts?.Dispose();
        ExpansionPreview.Dispose();
    }
}
