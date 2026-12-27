// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed partial class JobTemplateEditorViewModel : ModelEditorViewModel
{
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(1d)),
    ];

    private readonly IJobTemplatePreviewSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly TimeProvider timeProvider;
    private readonly IBuildTemplateShortcut buildShortcut;
    private readonly Dictionary<Guid, bool> expandedTemplates = [];
    private readonly HashSet<Guid> expandedCollections = [];
    private readonly Dictionary<JobTemplateNodeRef, JobTemplateTreeNodeViewModel> treeNodesByRef = [];
    private LatticePreviewCompilation? compilation;
    private CancellationTokenSource? compileCts;
    private long compileVersion;
    private JobTemplateRecoverySession? recoverySession;
    private JobTemplateNodeRef? selectedNode;
    private JobTemplateTreeNodeViewModel? selectedTreeRow;
    private string editorMessage = string.Empty;
    private string recoveryMessage = string.Empty;
    private string focusTarget = string.Empty;
    private bool disposed;
    private bool isCompiling;

    public JobTemplateEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IJobTemplatePreviewSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        TimeProvider? timeProvider,
        IBuildTemplateShortcut buildShortcut,
        Action? openProblems = null)
        : base(session, ModelEditorDomains.JobTemplatesEditor, layout, openProblems)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.buildShortcut = buildShortcut ?? throw new ArgumentNullException(nameof(buildShortcut));
        Table.SetColumns(Columns);
        ExpansionPreview = new JobTemplateExpansionPreviewViewModel(
            source,
            modelHasher,
            dispatcher,
            this.timeProvider,
            buildShortcut,
            path => RequestNavigation(path));
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Detail))
            {
                OnPropertyChanged(nameof(IsNoSelectionVisible));
                OnPropertyChanged(nameof(NoSelectionText));
            }
        };
        ExpansionPreview.PreviewApplied += (_, _) =>
        {
            ExpandPreviewEffects();
            OnPropertyChanged(nameof(TotalJobsText));
            OnPropertyChanged(nameof(JobIdRangeText));
            OnPropertyChanged(nameof(SeedFingerprint));
            OnPropertyChanged(nameof(EstimatedPackageSizeText));
            OnPropertyChanged(nameof(EstimatedPackageBytesText));
        };
        NewTemplateCommand = new RelayCommand(OpenNewTemplateForm, () => CanEditJobTemplates && !IsRecoveryMode);
        MoveUpCommand = new RelayCommand(() => MoveSelected(-1), () => CanMoveSelected(-1));
        MoveDownCommand = new RelayCommand(() => MoveSelected(1), () => CanMoveSelected(1));
        CompileCommand = new AsyncRelayCommand(CompileAsync, () => !IsCompiling && !IsRecoveryMode);
        CancelCompileCommand = new RelayCommand(CancelCompile, () => IsCompiling);
        ApplyRecoveryCommand = new AsyncRelayCommand(ApplyRecoveryAsync, () => IsRecoveryMode && RecoverySessionHasChanges && CanEditJobTemplates);
        DiscardRecoveryCommand = new RelayCommand(DiscardRecovery, () => IsRecoveryMode);
        StageRemoveInvalidCommand = new RelayCommand(StageRemoveAllInvalid, () => IsRecoveryMode && HasInvalidJobTemplates && CanEditJobTemplates);
        RefreshPreviewCommand = new AsyncRelayCommand(RefreshPreviewNowAsync, () => compilation is { IsSuccess: true } && !IsRecoveryMode);
        OpenConfigFromCollectionCommand = new RelayCommand<JobConfigId>(OpenConfigFromCollection);
        if (HasJobStructuralErrors(Project))
        {
            recoverySession = new JobTemplateRecoverySession(Project);
            ExpansionPreview.SetStale("Recovery mode — Apply recovery to preview.");
        }

        RebuildTree();
        Table.SetRows(BuildRowsFrom(CurrentProject), null);
    }

    public IJobTemplatePreviewSource Source => source;
    public JobTemplateExpansionPreviewViewModel ExpansionPreview { get; }
    public ObservableCollection<JobTemplateTreeNodeViewModel> TreeNodes { get; } = [];
    public IReadOnlyList<EditableListAction> RowActions => ListActions;
    public IRelayCommand NewTemplateCommand { get; }
    public IRelayCommand MoveUpCommand { get; }
    public IRelayCommand MoveDownCommand { get; }
    public IAsyncRelayCommand CompileCommand { get; }
    public IRelayCommand CancelCompileCommand { get; }
    public IAsyncRelayCommand ApplyRecoveryCommand { get; }
    public IRelayCommand DiscardRecoveryCommand { get; }
    public IRelayCommand StageRemoveInvalidCommand { get; }
    public IAsyncRelayCommand RefreshPreviewCommand { get; }
    public IRelayCommand<JobConfigId> OpenConfigFromCollectionCommand { get; }

    public ProjectModel ProjectSnapshot => Project;
    public ProjectModel CurrentProject => recoverySession?.Candidate ?? Project;
    public bool IsRecoveryMode => recoverySession is not null;
    public bool HasRecoveryIdentityBlocker => HasIdentityBlocker(Project);
    public bool CanEditJobTemplates => CanEdit && !HasRecoveryIdentityBlocker;
    public LatticePreviewCompilation? Compilation => compilation;
    public bool IsCompiling => isCompiling;
    public string CompileStatusText => ExpansionPreview.StatusText;
    public string CompileDiagnosticsText => ExpansionPreview.CompileDiagnosticsText;
    public bool HasCompileDiagnostics => ExpansionPreview.HasCompileDiagnostics;
    public string ModelChangedBannerText => ExpansionPreview.IsStale
        ? "The model changed — compile to preview again."
        : string.Empty;
    public bool ModelChangedBannerVisible => ExpansionPreview.IsStale;
    public bool HasStructuralProjectErrors => HasJobStructuralErrors(CurrentProject);
    public bool HasInvalidJobTemplates => InvalidTemplates(CurrentProject).Length > 0;
    public string EditorMessage { get => editorMessage; private set { if (SetProperty(ref editorMessage, value)) { OnPropertyChanged(nameof(HasEditorMessage)); } } }
    public bool HasEditorMessage => !string.IsNullOrWhiteSpace(EditorMessage);
    public string RecoveryMessage { get => recoveryMessage; private set { if (SetProperty(ref recoveryMessage, value)) { OnPropertyChanged(nameof(HasRecoveryMessage)); } } }
    public bool HasRecoveryMessage => !string.IsNullOrWhiteSpace(RecoveryMessage);
    public string RecoveryBannerText
    {
        get
        {
            if (!IsRecoveryMode)
            {
                return string.Empty;
            }

            if (HasRecoveryIdentityBlocker)
            {
                return "The project contains duplicate job-template identifiers or null job-template entries. "
                    + "These project-level identity errors are not job-template repair targets (no identifier is rewritten); "
                    + "repair the project JSON. Staging and Apply recovery are disabled.";
            }

            return $"The project contains invalid job templates: {string.Join(", ", InvalidTemplates(CurrentProject).Select(t => t.Name))}. "
                + "Edit nodes or remove templates in the recovery overlay; Apply recovery validates the final candidate in one undo entry. "
                + "Core validates the whole project, so while these errors remain no edit commits in any editor; unrelated errors are named by domain/code and must be resolved in their owning editor or the project JSON (no cross-domain recovery in 26B).";
        }
    }
    public string RecoveryError { get; private set; } = string.Empty;
    public bool HasRecoveryError => !string.IsNullOrWhiteSpace(RecoveryError);
    public bool RecoverySessionHasChanges => recoverySession?.HasStagedChanges == true;
    public string EmptyStateMessage => Descriptor.EmptyMessage;
    public bool IsEmpty => JobTemplateEditBuilder.Templates(CurrentProject).Length == 0;
    public bool IsCompactPreviewVisible => SelectedTemplateNode is not null;
    public string NoSelectionText
    {
        get
        {
            if (IsEmpty)
            {
                return EmptyStateMessage;
            }

            var templates = JobTemplateEditBuilder.Templates(CurrentProject);
            var collectionCount = templates.Sum(static template => JobTemplateEditBuilder.Collections(template).Length);
            var configCount = templates.Sum(static template => JobTemplateEditBuilder.Collections(template)
                .Sum(static collection => collection is null ? 0 : JobTemplateEditBuilder.Configs(collection).Length));
            return $"No selection: {templates.Length} template(s), {collectionCount} collection(s), {configCount} configuration(s), total jobs: {TotalJobsText}. {DiagnosticSummary.SummaryText}";
        }
    }

    public bool IsNoSelectionVisible => Detail is null;
    public string FocusTarget => focusTarget;
    public string TotalJobsText => ExpansionPreview.TotalJobsText;
    public string JobIdRangeText => ExpansionPreview.JobIdRangeText;
    public string SeedFingerprint => ExpansionPreview.SeedFingerprint;
    public string EstimatedPackageSizeText => ExpansionPreview.EstimatedPackageSizeText;
    public string EstimatedPackageBytesText => ExpansionPreview.EstimatedPackageBytesText;

    public JobTemplateTreeNodeViewModel? SelectedTreeRow
    {
        get => selectedTreeRow;
        set
        {
            if (SetProperty(ref selectedTreeRow, value) && value is not null)
            {
                SelectNode(value.Reference);
            }
        }
    }

    public JobTemplateNodeRef? SelectedNode
    {
        get => selectedNode;
        private set
        {
            if (SetProperty(ref selectedNode, value))
            {
                OnPropertyChanged(nameof(SelectedTemplateNode));
                OnPropertyChanged(nameof(IsCompactPreviewVisible));
            }
        }
    }

    public JobTemplate? SelectedTemplateNode =>
        SelectedNode is { Kind: JobTemplateNodeKind.Template } selected
            ? FindCurrentTemplate(JobTemplateId.Create(selected.Id))
            : null;

    public string SelectNodeText => SelectedNode is null ? "No selection" : SelectedNode.Value.Kind.ToString();

    public override IReadOnlyList<EditableListAction> ListActions =>
    [
        new("add", "Add", AddCommand, false, "Add a child to the selected node (Ctrl+N)."),
        new("remove", "Remove", RemoveCommand, true, "Remove the selected node (Delete)."),
        new("duplicate", "Duplicate", DuplicateCommand, true, "Duplicate the selected node (Ctrl+D)."),
        new("move-up", "Move up", MoveUpCommand, true, "Move the selected collection or configuration up."),
        new("move-down", "Move down", MoveDownCommand, true, "Move the selected collection or configuration down."),
    ];

    public override bool CanMutateSelection => CanEditJobTemplates && SelectedNode is not null;

    protected override IReadOnlyCollection<string> Domains =>
        [ModelEditorDomains.JobTemplate, ModelEditorDomains.JobCollection, ModelEditorDomains.JobConfig];

    protected override bool CanAdd => CanEditJobTemplates;

    protected override bool CanDuplicateSelection => base.CanDuplicateSelection && !IsRecoveryMode;

    protected override ImmutableArray<ModelTableRow> BuildRows(ProjectModel project)
    {
        // The base constructor calls BuildRows before derived fields are initialized; use the safe project snapshot.
        return BuildRowsFrom(Project);
    }

    protected override ModelDetailViewModel? CreateDetail(ProjectModel project, Guid objectId)
    {
        var current = CurrentProject;
        if (FindTemplateIn(current, objectId) is { } template)
        {
            ExpandTemplate(template.Id.Value);
            return new JobTemplateTemplateDetailViewModel(this, objectId);
        }

        foreach (var candidate in JobTemplateEditBuilder.Templates(current))
        {
            var collections = JobTemplateEditBuilder.Collections(candidate);
            foreach (var collection in collections.Where(static c => c is not null))
            {
                if (collection.Id.Value == objectId)
                {
                    ExpandTemplate(candidate.Id.Value);
                    expandedCollections.Add(collection.Id.Value);
                    return new JobTemplateCollectionDetailViewModel(this, collection.Id);
                }

                foreach (var config in JobTemplateEditBuilder.Configs(collection).Where(static cfg => cfg is not null))
                {
                    if (config.Id.Value == objectId)
                    {
                        ExpandTemplate(candidate.Id.Value);
                        expandedCollections.Add(collection.Id.Value);
                        return new JobTemplateConfigDetailViewModel(this, collection.Id, config.Id);
                    }
                }
            }
        }

        return null;
    }

    protected override bool IsValueChanged(ProjectModel previous, ProjectModel current, Guid objectId) =>
        !Equals(FindNodeValue(previous, objectId), FindNodeValue(current, objectId));

    private static object? FindNodeValue(ProjectModel project, Guid objectId)
    {
        foreach (var template in JobTemplateEditBuilder.Templates(project))
        {
            if (template.Id.Value == objectId)
            {
                return template;
            }

            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                if (collection.Id.Value == objectId)
                {
                    return collection;
                }

                foreach (var config in JobTemplateEditBuilder.Configs(collection).Where(static c => c is not null))
                {
                    if (config.Id.Value == objectId)
                    {
                        return config;
                    }
                }
            }
        }

        return null;
    }

    protected override void BeforeProjectChanged(ProjectChangedEventArgs args)
    {
        if (args.Kind == ProjectChangeKind.Saved)
        {
            return;
        }

        if (args.Kind == ProjectChangeKind.Replaced)
        {
            var hadStagedRecovery = recoverySession?.HasStagedChanges == true;
            compileCts?.Cancel();
            compilation = null;
            recoverySession = null;
            expandedCollections.Clear();
            ExpansionPreview.Clear();
            ExpansionPreview.SetStale("Not compiled — compile to preview.");
            RecoveryMessage = hadStagedRecovery
                ? "The project was replaced; staged recovery changes were discarded."
                : string.Empty;
            return;
        }

        if (recoverySession is not null && args.Kind is ProjectChangeKind.Edited or ProjectChangeKind.Undo or ProjectChangeKind.Redo)
        {
            recoverySession.Discard();
            RecoveryMessage = "The project changed elsewhere; staged recovery changes were discarded.";
            recoverySession = HasJobStructuralErrors(args.Current) ? new JobTemplateRecoverySession(args.Current) : null;
        }

        if (compilation is { IsSuccess: true } active)
        {
            var hash = modelHasher.ComputeModel(args.Current);
            if (!string.Equals(active.ProjectModelHash, hash, StringComparison.Ordinal))
            {
                compileCts?.Cancel();
                compilation = null;
                ExpansionPreview.SetStale("The model changed — compile to preview again.");
            }
        }
    }

    protected override void RefreshOptions(ProjectModel project)
    {
        if (recoverySession is null && HasJobStructuralErrors(project))
        {
            recoverySession = new JobTemplateRecoverySession(project);
        }

        if (IsRecoveryMode)
        {
            ExpansionPreview.SetStale("Recovery mode — Apply recovery to preview.");
        }

        RebuildTree();
        RefreshDetailFromSelection();
        if (compilation is { IsSuccess: true })
        {
            SchedulePreview();
        }

        OnPropertyChanged(nameof(IsRecoveryMode));
        OnPropertyChanged(nameof(HasRecoveryIdentityBlocker));
        OnPropertyChanged(nameof(CanEditJobTemplates));
        OnPropertyChanged(nameof(HasStructuralProjectErrors));
        OnPropertyChanged(nameof(HasInvalidJobTemplates));
        OnPropertyChanged(nameof(RecoveryBannerText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(NoSelectionText));
        OnPropertyChanged(nameof(IsCompactPreviewVisible));
        OnPropertyChanged(nameof(IsNoSelectionVisible));
        NewTemplateCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        CompileCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        ApplyRecoveryCommand.NotifyCanExecuteChanged();
        DiscardRecoveryCommand.NotifyCanExecuteChanged();
        StageRemoveInvalidCommand.NotifyCanExecuteChanged();
        AddCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    protected override void AddCore()
    {
        EditorMessage = string.Empty;
        if (SelectedNode is null)
        {
            OpenNewTemplateForm();
            return;
        }

        if (SelectedNode is { Kind: JobTemplateNodeKind.Template } templateSelected)
        {
            OpenNewCollectionForm(templateSelected.Id);
            return;
        }

        AddConfigToSelectedCollection();
    }

    protected override void DuplicateCore(Guid objectId)
    {
        EditorMessage = string.Empty;
        var current = CurrentProject;
        if (FindTemplateIn(current, objectId) is { } template)
        {
            if (IsRecoveryMode)
            {
                EditorMessage = "Recovery mode: adding or duplicating a whole template is disabled; repair or remove existing templates first.";
                return;
            }

            var name = JobTemplateEditBuilder.NextUniqueName(
                JobTemplateEditBuilder.Templates(current).Select(static t => t.Name),
                $"{template.Name} copy");
            var copy = JobTemplateEditBuilder.DuplicateTemplate(template, name);
            CommitCandidate(copy, true, JobTemplateNodeRef.Template(copy.Id));
            return;
        }

        foreach (var candidate in JobTemplateEditBuilder.Templates(current))
        {
            foreach (var collection in JobTemplateEditBuilder.Collections(candidate).Where(static c => c is not null))
            {
                if (collection.Id.Value == objectId)
                {
                    var name = JobTemplateEditBuilder.NextUniqueName(
                        JobTemplateEditBuilder.Collections(candidate).Select(static c => c?.Name ?? string.Empty),
                        $"{collection.Name} copy");
                    var duplicate = JobTemplateEditBuilder.DuplicateCollection(collection, name);
                    var updated = JobTemplateEditBuilder.AddCollection(candidate, duplicate);
                    if (updated is not null)
                    {
                        // Insert after source by rebuilding authored order.
                        var list = JobTemplateEditBuilder.Collections(updated).ToList();
                        list.Remove(duplicate);
                        var index = list.FindIndex(c => c is not null && c.Id == collection.Id);
                        list.Insert(index + 1, duplicate);
                        updated = updated with { Collections = [.. list] };
                        if (IsRecoveryMode)
                        {
                            StageTemplateUpdate(updated, JobTemplateNodeRef.Collection(duplicate.Id));
                        }
                        else
                        {
                            CommitCandidate(updated, false, JobTemplateNodeRef.Collection(duplicate.Id));
                        }
                    }

                    return;
                }

                foreach (var config in JobTemplateEditBuilder.Configs(collection).Where(static cfg => cfg is not null))
                {
                    if (config.Id.Value == objectId)
                    {
                        var name = JobTemplateEditBuilder.NextUniqueName(
                            JobTemplateEditBuilder.Configs(collection).Select(static cfg => cfg?.Name ?? string.Empty),
                            $"{config.Name} copy");
                        var duplicate = JobTemplateEditBuilder.DuplicateConfig(config, name);
                        var updated = JobTemplateEditBuilder.AddConfig(candidate, collection.Id, duplicate);
                        if (updated is not null)
                        {
                            var updatedCollection = JobTemplateEditBuilder.FindCollection(updated, collection.Id)!;
                            var list = JobTemplateEditBuilder.Configs(updatedCollection).ToList();
                            list.Remove(duplicate);
                            var index = list.FindIndex(c => c is not null && c.Id == config.Id);
                            list.Insert(index + 1, duplicate);
                            updated = JobTemplateEditBuilder.ReplaceCollection(
                                updated,
                                updatedCollection with { Configs = [.. list] });
                        }

                        if (updated is not null)
                        {
                            if (IsRecoveryMode)
                            {
                                StageTemplateUpdate(updated, JobTemplateNodeRef.Config(duplicate.Id));
                            }
                            else
                            {
                                CommitCandidate(updated, false, JobTemplateNodeRef.Config(duplicate.Id));
                            }
                        }

                        return;
                    }
                }
            }
        }
    }

    protected override bool RemoveCore(Guid objectId)
    {
        EditorMessage = string.Empty;
        var current = CurrentProject;
        if (FindTemplateIn(current, objectId) is { } template)
        {
            var selected = JobTemplateNodeRef.Template(template.Id);
            if (IsRecoveryMode)
            {
                StageRemoveTemplate(template.Id);
                SelectNextAfterRemoval(template.Id.Value, JobTemplateNodeKind.Template);
                return true;
            }

            var result = Coordinator.Apply(
                "Remove job template",
                (editor, project) => editor.RemoveJobTemplate(project, template.Id));
            return HandleResult(result, selected);
        }

        foreach (var candidate in JobTemplateEditBuilder.Templates(current))
        {
            foreach (var collection in JobTemplateEditBuilder.Collections(candidate).Where(static c => c is not null))
            {
                if (collection.Id.Value == objectId)
                {
                    var updated = JobTemplateEditBuilder.RemoveCollection(candidate, collection.Id);
                    if (updated is null)
                    {
                        EditorMessage = "JOB001: A template must keep at least one collection.";
                        return false;
                    }

                    if (IsRecoveryMode)
                    {
                        StageTemplateUpdate(updated);
                    }
                    else
                    {
                        CommitCandidate(updated, false, JobTemplateNodeRef.Template(candidate.Id));
                    }

                    return true;
                }

                foreach (var config in JobTemplateEditBuilder.Configs(collection).Where(static cfg => cfg is not null))
                {
                    if (config.Id.Value == objectId)
                    {
                        var updated = JobTemplateEditBuilder.RemoveConfig(candidate, collection.Id, config.Id);
                        if (updated is null)
                        {
                            EditorMessage = "JOB003: A collection must keep at least one configuration.";
                            return false;
                        }

                        if (IsRecoveryMode)
                        {
                            StageTemplateUpdate(updated);
                        }
                        else
                        {
                            CommitCandidate(updated, false, JobTemplateNodeRef.Collection(collection.Id));
                        }

                        return true;
                    }
                }
            }
        }

        return false;
    }

    private void AddConfigToSelectedCollection()
    {
        if (SelectedNode is not { Kind: JobTemplateNodeKind.Collection or JobTemplateNodeKind.Config } selected)
        {
            return;
        }

        var current = CurrentProject;
        foreach (var template in JobTemplateEditBuilder.Templates(current))
        {
            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                var isTargetCollection = collection.Id.Value == selected.Id ||
                    (selected.Kind == JobTemplateNodeKind.Config &&
                     JobTemplateEditBuilder.Configs(collection).Any(c => c is not null && c.Id.Value == selected.Id));
                if (!isTargetCollection)
                {
                    continue;
                }

                var name = JobTemplateEditBuilder.NextUniqueName(
                    JobTemplateEditBuilder.Configs(collection).Select(static c => c?.Name ?? string.Empty),
                    $"Config {JobTemplateEditBuilder.Configs(collection).Count(static c => c is not null) + 1}");
                var config = JobTemplateEditBuilder.CreateConfig(name);
                var updated = JobTemplateEditBuilder.AddConfig(template, collection.Id, config);
                if (updated is null)
                {
                    EditorMessage = "JOB020: The configuration cap was reached.";
                    return;
                }

                if (IsRecoveryMode)
                {
                    StageTemplateUpdate(updated);
                    SelectNode(JobTemplateNodeRef.Config(config.Id));
                }
                else
                {
                    CommitCandidate(updated, false, JobTemplateNodeRef.Config(config.Id));
                }

                return;
            }
        }
    }

    private void OpenNewTemplateForm()
    {
        if (!CanEditJobTemplates || IsRecoveryMode)
        {
            EditorMessage = IsRecoveryMode
                ? "Recovery mode: Apply or discard the recovery overlay before adding a new template."
                : ProjectEditCoordinator.ReadOnlyMessage;
            return;
        }

        var name = JobTemplateEditBuilder.NextUniqueName(ExistingTemplateNames(), "Job template");
        var form = new JobTemplateNewTemplateViewModel(this, JobTemplateId.New(), name);
        SelectedTreeRow = null;
        SelectedNode = null;
        ShowDetail(form);
    }

    private void OpenNewCollectionForm(Guid templateIdGuid)
    {
        if (!CanEditJobTemplates)
        {
            return;
        }

        var template = IsRecoveryMode
            ? FindCurrentTemplate(JobTemplateId.Create(templateIdGuid))
            : FindCommittedTemplate(JobTemplateId.Create(templateIdGuid));
        if (template is null)
        {
            return;
        }

        var name = JobTemplateEditBuilder.NextUniqueName(
            JobTemplateEditBuilder.Collections(template).Select(static c => c?.Name ?? string.Empty),
            "Collection");
        var form = new JobTemplateNewCollectionViewModel(this, template.Id, name);
        ShowDetail(form);
    }

    private void OpenConfigFromCollection(JobConfigId configId)
    {
        if (configId.Value != Guid.Empty)
        {
            SelectNode(JobTemplateNodeRef.Config(configId));
        }
    }

    public void DiscardNewForm()
    {
        ShowDetail(null);
    }

    public bool TryApplyActiveDetail()
    {
        IRelayCommand? command = Detail switch
        {
            JobTemplateTemplateDetailViewModel detail => detail.ApplyActionCommand,
            JobTemplateCollectionDetailViewModel detail => detail.ApplyActionCommand,
            JobTemplateConfigDetailViewModel detail => detail.ApplyActionCommand,
            JobTemplateNewTemplateViewModel detail => detail.ApplyActionCommand,
            JobTemplateNewCollectionViewModel detail => detail.ApplyActionCommand,
            _ => null,
        };
        if (command is null || !command.CanExecute(null))
        {
            return false;
        }

        command.Execute(null);
        return true;
    }

    private void MoveSelected(int delta)
    {
        if (SelectedNode is null)
        {
            return;
        }

        var current = CurrentProject;
        foreach (var template in JobTemplateEditBuilder.Templates(current))
        {
            if (SelectedNode is { Kind: JobTemplateNodeKind.Collection } cSelected && JobTemplateEditBuilder.FindCollection(template, JobCollectionId.Create(cSelected.Id)) is not null)
            {
                var moved = JobTemplateEditBuilder.MoveCollection(template, JobCollectionId.Create(cSelected.Id), delta);
                if (moved is not null)
                {
                    if (IsRecoveryMode)
                    {
                        StageTemplateUpdate(moved, cSelected);
                    }
                    else
                    {
                        CommitCandidate(moved, false, cSelected);
                    }
                }

                return;
            }

            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                if (SelectedNode is { Kind: JobTemplateNodeKind.Config } cfgSelected &&
                    JobTemplateEditBuilder.FindConfig(template, collection.Id, JobConfigId.Create(cfgSelected.Id)) is not null)
                {
                    var moved = JobTemplateEditBuilder.MoveConfig(template, collection.Id, JobConfigId.Create(cfgSelected.Id), delta);
                    if (moved is not null)
                    {
                        if (IsRecoveryMode)
                        {
                            StageTemplateUpdate(moved, cfgSelected);
                        }
                        else
                        {
                            CommitCandidate(moved, false, cfgSelected);
                        }
                    }

                    return;
                }
            }
        }
    }

    private bool CanMoveSelected(int delta)
    {
        if (!CanEditJobTemplates || SelectedNode is null)
        {
            return false;
        }

        return SelectedNode.Value.Kind is JobTemplateNodeKind.Collection or JobTemplateNodeKind.Config;
    }
}
