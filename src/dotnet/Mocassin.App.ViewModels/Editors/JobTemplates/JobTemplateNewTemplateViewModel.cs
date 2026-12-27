// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed class JobTemplateNewTemplateViewModel : ModelDetailViewModel
{
    private readonly JobTemplateEditorViewModel editor;
    private readonly JobTemplateId templateId;
    private string editName;
    private JobTemplateSimulationOption? selectedSimulation;
    private string latticeA = "10";
    private string latticeB = "10";
    private string latticeC = "10";

    public JobTemplateNewTemplateViewModel(JobTemplateEditorViewModel editor, JobTemplateId templateId, string name)
        : base(Guid.NewGuid())
    {
        this.editor = editor;
        this.templateId = templateId;
        editName = name;
        SimulationOptions = editor.BuildSimulationOptions();
        selectedSimulation = SimulationOptions.FirstOrDefault();
        ApplyActionCommand = new RelayCommand(() => Commit(), () => CanApply && CanEditForm);
        RevertActionCommand = new RelayCommand(Revert, () => CanEditForm);
        HasUncommittedChanges = true;
    }

    public JobTemplateEditorViewModel Editor => editor;
    public ObservableCollection<JobTemplateSimulationOption> SimulationOptions { get; }
    public JobTemplateSimulationOption? SelectedSimulation
    {
        get => selectedSimulation;
        set
        {
            if (SetProperty(ref selectedSimulation, value))
            {
                HasUncommittedChanges = true;
                NotifyCanApplyChanged();
            }
        }
    }
    public string EditNameText { get => editName; set { if (SetProperty(ref editName, value ?? string.Empty)) { HasUncommittedChanges = true; NotifyCanApplyChanged(); } } }
    public string LatticeA { get => latticeA; set { if (SetProperty(ref latticeA, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public string LatticeB { get => latticeB; set { if (SetProperty(ref latticeB, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public string LatticeC { get => latticeC; set { if (SetProperty(ref latticeC, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public bool CanEditForm => editor.CanEditJobTemplates;
    public override bool IsNewDetail => true;
    public override bool CanApply => base.CanApply && CanEditForm && SelectedSimulation is not null && HasUncommittedChanges;
    public IRelayCommand ApplyActionCommand { get; }
    public IRelayCommand RevertActionCommand { get; }
    public IRelayCommand? CreateCommand => ApplyActionCommand;

    protected override ProjectEditResult ApplyCore(ProjectEditor projectEditor, ProjectModel projectSnapshot)
    {
        if (SelectedSimulation is null ||
            !TryLattice(out var a, out var b, out var c) ||
            string.IsNullOrWhiteSpace(EditNameText))
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        var collection = new JobCollection(
            JobCollectionId.New(),
            "Default",
            SelectedSimulation.Id,
            BaseSettings: null,
            JobCountPerConfig: null,
            RngSeed: null,
            Optimizers: [],
            Configs: [new JobConfig(JobConfigId.New(), "Default", new LatticeRequest(a, b, c), Overrides: null, Dopings: [])]);
        var template = new JobTemplate(templateId, EditNameText) { Collections = [collection] };
        return projectEditor.AddJobTemplate(projectSnapshot, template);
    }

    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            editor.AfterCommitted(result);
            editor.SelectNode(JobTemplateNodeRef.Template(templateId));
        }
    }

    protected override void RevertCore()
    {
        editName = JobTemplateEditBuilder.NextUniqueName(editor.ExistingTemplateNames(), "Job template");
        selectedSimulation = SimulationOptions.FirstOrDefault();
        latticeA = "10";
        latticeB = "10";
        latticeC = "10";
        OnPropertyChanged(nameof(EditNameText));
        OnPropertyChanged(nameof(SelectedSimulation));
        OnPropertyChanged(nameof(LatticeA));
        OnPropertyChanged(nameof(LatticeB));
        OnPropertyChanged(nameof(LatticeC));
        editor.DiscardNewForm();
    }

    private bool TryLattice(out int a, out int b, out int c)
    {
        a = b = c = 0;
        return TryDimension(LatticeA, out a) && TryDimension(LatticeB, out b) && TryDimension(LatticeC, out c);
    }

    private static bool TryDimension(string text, out int value)
    {
        value = 0;
        if (!NumericExpression.TryParse(text, out var parsed, out _) ||
            parsed != Math.Truncate(parsed) || parsed is < 1 or > 256)
        {
            return false;
        }

        value = (int)parsed;
        return true;
    }
}

internal sealed class JobTemplateNewCollectionViewModel : ModelDetailViewModel
{
    private readonly JobTemplateEditorViewModel editor;
    private readonly JobTemplateId templateId;
    private readonly JobCollectionId collectionId;
    private string editName;
    private JobTemplateSimulationOption? selectedSimulation;
    private string configName = "Default";
    private string latticeA = "10";
    private string latticeB = "10";
    private string latticeC = "10";

    public JobTemplateNewCollectionViewModel(JobTemplateEditorViewModel editor, JobTemplateId templateId, string name)
        : base(Guid.NewGuid())
    {
        this.editor = editor;
        this.templateId = templateId;
        collectionId = JobCollectionId.New();
        editName = name;
        SimulationOptions = editor.BuildSimulationOptions();
        selectedSimulation = SimulationOptions.FirstOrDefault();
        ApplyActionCommand = new RelayCommand(ApplyNewCollection, () => CanApply && CanEditForm);
        RevertActionCommand = new RelayCommand(Revert, () => CanEditForm);
        HasUncommittedChanges = true;
    }

    public JobTemplateEditorViewModel Editor => editor;
    public ObservableCollection<JobTemplateSimulationOption> SimulationOptions { get; }
    public JobTemplateSimulationOption? SelectedSimulation
    {
        get => selectedSimulation;
        set { if (SetProperty(ref selectedSimulation, value)) { HasUncommittedChanges = true; NotifyCanApplyChanged(); } }
    }
    public string EditNameText { get => editName; set { if (SetProperty(ref editName, value ?? string.Empty)) { HasUncommittedChanges = true; NotifyCanApplyChanged(); } } }
    public string ConfigName { get => configName; set { if (SetProperty(ref configName, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public string LatticeA { get => latticeA; set { if (SetProperty(ref latticeA, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public string LatticeB { get => latticeB; set { if (SetProperty(ref latticeB, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public string LatticeC { get => latticeC; set { if (SetProperty(ref latticeC, value ?? string.Empty)) { HasUncommittedChanges = true; } } }
    public bool CanEditForm => editor.CanEditJobTemplates;
    public override bool IsNewDetail => true;
    public override bool CanApply => base.CanApply && CanEditForm && SelectedSimulation is not null && HasUncommittedChanges;
    public IRelayCommand ApplyActionCommand { get; }
    public IRelayCommand RevertActionCommand { get; }

    private void ApplyNewCollection()
    {
        if (!editor.IsRecoveryMode)
        {
            Commit();
            return;
        }

        if (!TryBuildCollection(out var collection))
        {
            return;
        }

        editor.StageNewCollection(templateId, collection!);
    }

    private bool TryBuildCollection(out JobCollection? collection)
    {
        collection = null;
        if (SelectedSimulation is null ||
            !TryLattice(out var a, out var b, out var c) ||
            string.IsNullOrWhiteSpace(EditNameText) ||
            string.IsNullOrWhiteSpace(ConfigName))
        {
            return false;
        }

        collection = new JobCollection(
            collectionId,
            EditNameText,
            SelectedSimulation.Id,
            BaseSettings: null,
            JobCountPerConfig: null,
            RngSeed: null,
            Optimizers: [],
            Configs: [new JobConfig(JobConfigId.New(), ConfigName, new LatticeRequest(a, b, c), Overrides: null, Dopings: [])]);
        return true;
    }

    protected override ProjectEditResult ApplyCore(ProjectEditor projectEditor, ProjectModel projectSnapshot)
    {
        var template = editor.IsRecoveryMode
            ? editor.FindCurrentTemplate(templateId)
            : editor.FindCommittedTemplate(templateId);
        if (template is null || SelectedSimulation is null ||
            !TryLattice(out var a, out var b, out var c) ||
            string.IsNullOrWhiteSpace(EditNameText) ||
            string.IsNullOrWhiteSpace(ConfigName))
        {
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        var collection = new JobCollection(
            collectionId,
            EditNameText,
            SelectedSimulation.Id,
            BaseSettings: null,
            JobCountPerConfig: null,
            RngSeed: null,
            Optimizers: [],
            Configs: [new JobConfig(JobConfigId.New(), ConfigName, new LatticeRequest(a, b, c), Overrides: null, Dopings: [])]);
        var candidate = JobTemplateEditBuilder.AddCollection(template, collection);
        return candidate is null
            ? new ProjectEditResult(projectSnapshot, null, [])
            : projectEditor.UpdateJobTemplate(projectSnapshot, candidate);
    }

    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome == EditApplyOutcome.Applied)
        {
            editor.AfterCommitted(result);
            editor.SelectNode(JobTemplateNodeRef.Collection(collectionId));
        }
    }

    protected override void RevertCore()
    {
        editName = JobTemplateEditBuilder.NextUniqueName(
            JobTemplateEditBuilder.Collections(editor.FindCommittedTemplate(templateId) ?? new JobTemplate(templateId, "")).Select(c => c?.Name ?? ""),
            "Collection");
        selectedSimulation = SimulationOptions.FirstOrDefault();
        configName = "Default";
        latticeA = "10";
        latticeB = "10";
        latticeC = "10";
        OnPropertyChanged(nameof(EditNameText));
        OnPropertyChanged(nameof(SelectedSimulation));
        OnPropertyChanged(nameof(ConfigName));
        OnPropertyChanged(nameof(LatticeA));
        OnPropertyChanged(nameof(LatticeB));
        OnPropertyChanged(nameof(LatticeC));
        editor.DiscardNewForm();
    }

    private bool TryLattice(out int a, out int b, out int c)
    {
        a = b = c = 0;
        return TryDimension(LatticeA, out a) && TryDimension(LatticeB, out b) && TryDimension(LatticeC, out c);
    }

    private static bool TryDimension(string text, out int value)
    {
        value = 0;
        if (!NumericExpression.TryParse(text, out var parsed, out _) ||
            parsed != Math.Truncate(parsed) || parsed is < 1 or > 256)
        {
            return false;
        }

        value = (int)parsed;
        return true;
    }
}
