// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed partial class JobTemplateEditorViewModel : ModelEditorViewModel
{
    private bool CommitCandidate(JobTemplate candidate, bool isAdd, JobTemplateNodeRef select)
    {
        var result = Coordinator.Apply(
            isAdd ? "Add job template" : "Update job template",
            (editor, project) => isAdd ? editor.AddJobTemplate(project, candidate) : editor.UpdateJobTemplate(project, candidate));
        return HandleResult(result, select);
    }

    private bool HandleResult(EditApplyResult result, JobTemplateNodeRef? select)
    {
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            EditorMessage = result.Message ?? string.Join(
                " ",
                (result.Edit?.Diagnostics ?? []).Select(static d => $"{d.Code}: {d.Message}"));
            return false;
        }

        EditorMessage = string.Empty;
        if (result.HasChange)
        {
            AfterCommitted(result);
            if (select is { } node && FindNodeExists(node))
            {
                SelectNode(node);
            }
        }

        return true;
    }

    public void AfterCommitted(EditApplyResult result)
    {
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            return;
        }

        if (recoverySession is not null && !HasJobStructuralErrors(Project))
        {
            recoverySession = null;
            if (compilation is null)
            {
                ExpansionPreview.SetStale("Not compiled — compile to preview.");
            }
        }

        RebuildTree();
        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(RecoveryBannerText));
        OnPropertyChanged(nameof(HasInvalidJobTemplates));
        OnPropertyChanged(nameof(HasStructuralProjectErrors));
        CompileCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        SchedulePreview();
    }

    public bool ToggleNodeExpansion(JobTemplateNodeRef node)
    {
        if (node.Kind == JobTemplateNodeKind.Template)
        {
            var expanded = !expandedTemplates.TryGetValue(node.Id, out var value) || value;
            expandedTemplates[node.Id] = !expanded;
            RebuildTree();
            return true;
        }

        if (node.Kind == JobTemplateNodeKind.Collection)
        {
            if (!expandedCollections.Add(node.Id))
            {
                expandedCollections.Remove(node.Id);
            }

            RebuildTree();
            return true;
        }

        return false;
    }

    public bool ExpandNode(JobTemplateNodeRef node)
    {
        if (node.Kind == JobTemplateNodeKind.Template)
        {
            expandedTemplates[node.Id] = true;
        }
        else if (node.Kind == JobTemplateNodeKind.Collection)
        {
            expandedCollections.Add(node.Id);
        }

        RebuildTree();
        return true;
    }

    public bool CollapseNode(JobTemplateNodeRef node)
    {
        if (node.Kind == JobTemplateNodeKind.Template)
        {
            expandedTemplates[node.Id] = false;
        }
        else if (node.Kind == JobTemplateNodeKind.Collection)
        {
            expandedCollections.Remove(node.Id);
        }

        RebuildTree();
        return true;
    }

    public void FocusSelectedDetail()
    {
        if (SelectedNode is { } node)
        {
            focusTarget = node.Kind switch
            {
                JobTemplateNodeKind.Template => "name",
                JobTemplateNodeKind.Collection => "name",
                _ => "latticeA",
            };
            OnPropertyChanged(nameof(FocusTarget));
            RequestFocus(focusTarget);
        }
    }

    public bool SelectNode(JobTemplateNodeRef node)
    {
        if (!FindNodeExists(node))
        {
            return false;
        }

        if (node.Kind == JobTemplateNodeKind.Template)
        {
            ExpandTemplate(node.Id);
        }
        else if (node.Kind == JobTemplateNodeKind.Collection)
        {
            expandedCollections.Add(node.Id);
        }
        else if (FindCollectionIdForConfig(JobConfigId.Create(node.Id)) is { } owningCollection)
        {
            expandedCollections.Add(owningCollection.Value);
        }

        selectedNode = node;
        OnPropertyChanged(nameof(SelectedNode));
        OnPropertyChanged(nameof(SelectedTemplateNode));
        OnPropertyChanged(nameof(IsCompactPreviewVisible));
        RebuildTree();
        var ok = Table.SelectObject(node.Id);
        if (ok)
        {
            var row = TreeNodes.FirstOrDefault(candidate => candidate.Reference == node);
            selectedTreeRow = row;
            OnPropertyChanged(nameof(SelectedTreeRow));
        }

        return ok;
    }

    private void ClearNodeSelection()
    {
        selectedNode = null;
        selectedTreeRow = null;
        OnPropertyChanged(nameof(SelectedNode));
        OnPropertyChanged(nameof(SelectedTemplateNode));
        OnPropertyChanged(nameof(SelectedTreeRow));
        OnPropertyChanged(nameof(IsCompactPreviewVisible));
        Table.UpdateSelection([]);
        ShowDetail(null);
    }

    private void SelectNextAfterRemoval(Guid id, JobTemplateNodeKind kind)
    {
        var templates = JobTemplateEditBuilder.Templates(CurrentProject);
        if (templates.IsDefaultOrEmpty)
        {
            SelectedNode = null;
            return;
        }

        SelectNode(JobTemplateNodeRef.Template(templates[0].Id));
    }

    private void RefreshDetailFromSelection()
    {
        if (SelectedNode is { } node && FindNodeExists(node))
        {
            Table.SetRows(BuildRowsFrom(CurrentProject), node.Id);
            if (Detail is not null && Detail.IsNewDetail == false && Detail.ObjectId == node.Id)
            {
                Detail.RefreshOptions(CurrentProject);
            }

            return;
        }

        if (Detail is { IsNewDetail: true })
        {
            return;
        }

        Table.SetRows(BuildRowsFrom(CurrentProject), null);
        SelectedNode = null;
    }

    private void RebuildTree()
    {
        var current = CurrentProject;
        var selectedId = SelectedNode?.Id;
        TreeNodes.Clear();
        treeNodesByRef.Clear();
        var diagnostics = CurrentDiagnostics(current);
        foreach (var template in JobTemplateEditBuilder.Templates(current))
        {
            var expanded = !expandedTemplates.TryGetValue(template.Id.Value, out var value) || value;
            expandedTemplates[template.Id.Value] = expanded;
            var summary = source.Describe(current, template);
            var tSeverity = SeverityFor(diagnostics, ModelEditorDomains.JobTemplate, template.Id.Value);
            var templateNode = new JobTemplateTreeNodeViewModel(
                JobTemplateNodeRef.Template(template.Id),
                "Template",
                template.Name,
                $"{summary.CollectionCount} collection(s), {summary.TotalJobs} job(s)",
                tSeverity == "None" ? string.Empty : tSeverity,
                tSeverity,
                0,
                string.Empty,
                true,
                expanded);
            TreeNodes.Add(templateNode);
            treeNodesByRef[templateNode.Reference] = templateNode;
            if (!expanded)
            {
                continue;
            }

            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                var cExpanded = expandedCollections.Contains(collection.Id.Value);
                var simulation = FindSimulation(collection.SimulationId);
                var configs = JobTemplateEditBuilder.Configs(collection);
                var cSeverity = SeverityFor(diagnostics, ModelEditorDomains.JobCollection, collection.Id.Value);
                var collectionNode = new JobTemplateTreeNodeViewModel(
                    JobTemplateNodeRef.Collection(collection.Id),
                    "Collection",
                    collection.Name,
                    simulation is null ? "unknown simulation" : $"{simulation.Kind} {simulation.Name}",
                    cSeverity == "None" ? string.Empty : cSeverity,
                    cSeverity,
                    1,
                    template.Name,
                    configs.Length > 0,
                    cExpanded);
                TreeNodes.Add(collectionNode);
                treeNodesByRef[collectionNode.Reference] = collectionNode;
                if (!cExpanded)
                {
                    continue;
                }

                foreach (var config in configs.Where(static cfg => cfg is not null))
                {
                    var cfgSeverity = SeverityFor(diagnostics, ModelEditorDomains.JobConfig, config.Id.Value);
                    var configNode = new JobTemplateTreeNodeViewModel(
                        JobTemplateNodeRef.Config(config.Id),
                        "Configuration",
                        config.Name,
                        $"{config.Lattice.A}×{config.Lattice.B}×{config.Lattice.C}, {config.Dopings?.Length ?? 0} doping(s)",
                        cfgSeverity == "None" ? string.Empty : cfgSeverity,
                        cfgSeverity,
                        2,
                        $"{template.Name} / {collection.Name}",
                        false,
                        false);
                    TreeNodes.Add(configNode);
                    treeNodesByRef[configNode.Reference] = configNode;
                }
            }
        }

        if (selectedNode is { } selectedRef && treeNodesByRef.TryGetValue(selectedRef, out var selectedRow))
        {
            selectedTreeRow = selectedRow;
            OnPropertyChanged(nameof(SelectedTreeRow));
        }
    }

    private ImmutableArray<ModelTableRow> BuildRowsFrom(ProjectModel project)
    {
        var builder = ImmutableArray.CreateBuilder<ModelTableRow>();
        var diagnostics = CurrentDiagnostics(project);
        foreach (var template in JobTemplateEditBuilder.Templates(project))
        {
            builder.Add(NodeRow(ModelEditorDomains.JobTemplate, template.Id.Value, template.Name, diagnostics));
            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                builder.Add(NodeRow(ModelEditorDomains.JobCollection, collection.Id.Value, collection.Name, diagnostics));
                foreach (var config in JobTemplateEditBuilder.Configs(collection).Where(static c => c is not null))
                {
                    builder.Add(NodeRow(ModelEditorDomains.JobConfig, config.Id.Value, config.Name, diagnostics));
                }
            }
        }

        return builder.ToImmutable();
    }

    private static ModelTableRow NodeRow(
        string domain,
        Guid id,
        string name,
        ImmutableArray<Diagnostic> diagnostics)
    {
        var severity = SeverityFor(diagnostics, domain, id);
        var rowSeverity = severity == "Error" ? ModelRowSeverity.Error : severity == "Warning" ? ModelRowSeverity.Warning : ModelRowSeverity.None;
        return new ModelTableRow(id, [ModelTableCell.OfText(name)], rowSeverity, severity == "None" ? string.Empty : severity);
    }

    private static string SeverityFor(ImmutableArray<Diagnostic> diagnostics, string domain, Guid id)
    {
        var relevant = diagnostics.Where(diagnostic =>
            diagnostic.Path is not null &&
            string.Equals(diagnostic.Path.Domain, domain, StringComparison.Ordinal) &&
            diagnostic.Path.ObjectId == id).ToArray();
        if (relevant.Any(static d => d.Severity == DiagnosticSeverity.Error))
        {
            return "Error";
        }

        return relevant.Any(static d => d.Severity == DiagnosticSeverity.Warning) ? "Warning" : "None";
    }

    private ImmutableArray<Diagnostic> CurrentDiagnostics(ProjectModel project)
    {
        var bag = new DiagnosticBag();
        bag.AddRange(Session.ValidationCoordinator.Diagnostics);
        bag.AddRange(ProjectValidator.Validate(project));
        return bag.Sorted;
    }

    private static bool HasIdentityBlocker(ProjectModel project)
    {
        var templates = project.JobTemplates;
        if (templates.IsDefault)
        {
            return false;
        }

        var seen = new HashSet<Guid>();
        foreach (var template in templates)
        {
            if (template is null || !seen.Add(template.Id.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasJobStructuralErrors(ProjectModel project)
    {
        var diagnostics = ProjectValidator.Validate(project);
        return diagnostics.Any(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error &&
            (diagnostic.Path is { Domain: ModelEditorDomains.JobTemplate or ModelEditorDomains.JobCollection or ModelEditorDomains.JobConfig } ||
             diagnostic.Code.StartsWith("JOB", StringComparison.Ordinal) ||
             (diagnostic.Code == "PROJ020" && diagnostic.Path is { Domain: ModelEditorDomains.JobTemplate })));
    }

    private static ImmutableArray<JobTemplate> InvalidTemplates(ProjectModel project)
    {
        var diagnostics = ProjectValidator.Validate(project);
        var ids = new HashSet<Guid>();
        foreach (var diagnostic in diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error))
        {
            if (diagnostic.Path is null)
            {
                continue;
            }

            if (diagnostic.Path.Domain == ModelEditorDomains.JobTemplate)
            {
                ids.Add(diagnostic.Path.ObjectId);
            }
            else if (diagnostic.Path.Domain is ModelEditorDomains.JobCollection or ModelEditorDomains.JobConfig)
            {
                var template = JobTemplateEditBuilder.Templates(project).FirstOrDefault(candidate =>
                    JobTemplateEditBuilder.Collections(candidate).Any(collection =>
                        collection is not null &&
                        (collection.Id.Value == diagnostic.Path.ObjectId ||
                         JobTemplateEditBuilder.Configs(collection).Any(cfg => cfg is not null && cfg.Id.Value == diagnostic.Path.ObjectId))));
                if (template is not null)
                {
                    ids.Add(template.Id.Value);
                }
            }
        }

        return [.. JobTemplateEditBuilder.Templates(project).Where(template => ids.Contains(template.Id.Value))];
    }

    private void ExpandTemplate(Guid id) => expandedTemplates[id] = true;

    private bool FindNodeExists(JobTemplateNodeRef node)
    {
        var current = CurrentProject;
        return node.Kind switch
        {
            JobTemplateNodeKind.Template => JobTemplateEditBuilder.FindTemplate(current, JobTemplateId.Create(node.Id)) is not null,
            JobTemplateNodeKind.Collection => JobTemplateEditBuilder.Templates(current).Any(t =>
                JobTemplateEditBuilder.FindCollection(t, JobCollectionId.Create(node.Id)) is not null),
            JobTemplateNodeKind.Config => JobTemplateEditBuilder.Templates(current).Any(t =>
                JobTemplateEditBuilder.Collections(t).Any(c => c is not null &&
                    JobTemplateEditBuilder.Configs(c).Any(cfg => cfg is not null && cfg.Id.Value == node.Id))),
            _ => false,
        };
    }
}
