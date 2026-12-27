// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed class JobTemplateTemplateDetailViewModel : ModelDetailViewModel
{
    private readonly JobTemplateEditorViewModel editor;
    private string editNameText = string.Empty;
    private string committedName = string.Empty;
    private JobTemplateSummary? summary;

    public JobTemplateTemplateDetailViewModel(JobTemplateEditorViewModel editor, Guid templateId)
        : base(templateId)
    {
        this.editor = editor ?? throw new ArgumentNullException(nameof(editor));
        ApplyActionCommand = new RelayCommand(ApplyAction, () => CanApply && CanEditForm);
        SelectCollectionCommand = new RelayCommand<JobCollectionId>(id =>
        {
            if (id != default)
            {
                editor.SelectNode(JobTemplateNodeRef.Collection(id));
            }
        });
        RevertActionCommand = new RelayCommand(() => { Revert(); }, () => CanRevert && CanEditForm);
        ReloadFromCurrent();
    }

    public JobTemplateEditorViewModel Editor => editor;
    public JobTemplate? Template => editor.FindCurrentTemplate(JobTemplateId.Create(ObjectId));
    public bool IsRecoveryMode => editor.IsRecoveryMode;
    public bool CanEditForm => editor.CanEditJobTemplates;
    public JobTemplateExpansionPreviewViewModel Preview => editor.ExpansionPreview;
    public JobTemplate? Current => Template;
    public string TemplateIdText => ObjectId.ToString("D", CultureInfo.InvariantCulture);
    public string UsageText
    {
        get
        {
            if (Template is not { } template)
            {
                return "—";
            }

            var usages = editor.UsageEntriesForTemplate(template.Id);
            if (usages.IsDefaultOrEmpty)
            {
                return "No build templates reference this job template.";
            }

            return string.Join(", ", usages.Select(static entry => entry.DisplayName));
        }
    }

    public string CollectionSummaryText
    {
        get
        {
            if (Template is not { } template)
            {
                return "—";
            }

            var collections = JobTemplateEditBuilder.Collections(template);
            return collections.IsDefaultOrEmpty
                ? "No collections."
                : string.Join(
                    "; ",
                    collections.Where(static c => c is not null).Select(collection =>
                    {
                        var simulation = editor.FindSimulation(collection.SimulationId);
                        var count = JobTemplateEditBuilder.Configs(collection).Length;
                        return $"{collection.Name}: {(simulation?.Kind == Core.Model.Simulations.SimulationKind.Kmc ? "KMC" : simulation?.Kind == Core.Model.Simulations.SimulationKind.Mmc ? "MMC" : "unknown")} {simulation?.Name ?? "unknown"}, {count} config(s)";
                    }));
        }
    }

    public string CountsText => summary is null
        ? "—"
        : $"{summary.CollectionCount} collection(s), {summary.ConfigCount} configuration(s), {summary.TotalJobs.ToString(CultureInfo.InvariantCulture)} job(s)";

    public string EditNameText
    {
        get => editNameText;
        set
        {
            if (SetProperty(ref editNameText, value ?? string.Empty))
            {
                HasUncommittedChanges = !string.Equals(editNameText, committedName, StringComparison.Ordinal);
                ApplyActionCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public ObservableCollection<JobTemplateCollectionSummaryRow> CollectionRows { get; } = [];
    public IRelayCommand ApplyActionCommand { get; }
    public IRelayCommand RevertActionCommand { get; }
    public IRelayCommand<JobCollectionId> SelectCollectionCommand { get; }

    public override bool IsNewDetail => false;
    public override bool CanApply => base.CanApply && CanEditForm;

    public void ReloadFromCurrent()
    {
        var template = Template;
        committedName = template?.Name ?? string.Empty;
        editNameText = committedName;
        summary = template is null ? null : editor.Source.Describe(editor.ProjectSnapshot, template);
        OnPropertyChanged(nameof(EditNameText));
        OnPropertyChanged(nameof(CommittedName));
        OnPropertyChanged(nameof(Template));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(CountsText));
        OnPropertyChanged(nameof(UsageText));
        OnPropertyChanged(nameof(CollectionSummaryText));
        CollectionRows.Clear();
        if (template is not null)
        {
            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                var simulation = editor.FindSimulation(collection.SimulationId);
                var count = JobTemplateEditBuilder.Configs(collection).Length;
                var kind = simulation?.Kind == Core.Model.Simulations.SimulationKind.Kmc
                    ? "KMC"
                    : simulation?.Kind == Core.Model.Simulations.SimulationKind.Mmc ? "MMC" : "unknown";
                var collectionSummary = summary?.Collections.FirstOrDefault(candidate => candidate.Id == collection.Id);
                var perConfig = collectionSummary?.EffectiveJobCount;
                var effectiveJobs = (perConfig ?? 0) * count;
                var optimizerCount = collection.Optimizers is { IsDefaultOrEmpty: false } optimizers
                    ? optimizers.Count(static optimizer => optimizer is not null)
                    : 0;
                var seedSource = editor.Source.ResolveSettingsHints(editor.ProjectSnapshot, collection, null).SeedSource;
                var configIds = JobTemplateEditBuilder.Configs(collection)
                    .Where(static config => config is not null)
                    .Select(static config => config.Id.Value)
                    .ToHashSet();
                var diagnostics = (summary?.Diagnostics ?? [])
                    .Concat(editor.ExpansionPreview.Diagnostics)
                    .Where(diagnostic => diagnostic.Path is not null &&
                        ((diagnostic.Path.Domain == ModelEditorDomains.JobCollection &&
                          diagnostic.Path.ObjectId == collection.Id.Value) ||
                         (diagnostic.Path.Domain == ModelEditorDomains.JobConfig &&
                          configIds.Contains(diagnostic.Path.ObjectId))))
                    .ToArray();
                var status = diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    ? "Error"
                    : diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)
                        ? "Warning"
                        : "OK";
                CollectionRows.Add(new JobTemplateCollectionSummaryRow(
                    collection.Id,
                    collection.Name,
                    $"{kind} {simulation?.Name ?? "unknown"}",
                    count,
                    effectiveJobs,
                    perConfig,
                    optimizerCount,
                    seedSource,
                    status));
            }
        }

        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(CanEditForm));
    }

    public string CommittedName => committedName;

    protected override ProjectEditResult ApplyCore(ProjectEditor projectEditor, ProjectModel projectSnapshot)
    {
        var current = editor.FindCommittedTemplate(JobTemplateId.Create(ObjectId));
        if (current is null)
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        return projectEditor.UpdateJobTemplate(projectSnapshot, current with { Name = EditNameText });
    }

    protected override void RefreshOptionsCore(ProjectModel project) => ReloadFromCurrent();

    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            ReloadFromCurrent();
            editor.AfterCommitted(result);
        }
    }

    protected override void RevertCore() => ReloadFromCurrent();

    private void ApplyAction()
    {
        if (!CanEditForm)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(EditNameText))
        {
            SetError("PROJ020: Job template name must not be empty.");
            return;
        }

        if (editor.IsRecoveryMode)
        {
            var current = Template;
            if (current is not null)
            {
                editor.StageTemplateUpdate(current with { Name = EditNameText });
                Revert();
            }

            return;
        }

        Commit();
    }
}
