// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Build.Deploy;
using Mocassin.App.ViewModels.Editors.Build.Execution;
using Mocassin.App.ViewModels.Editors.Build.Preflight;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;
using Mocassin.App.ViewModels.Settings.Build;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>The three named sections of the Build workspace.</summary>
internal enum BuildWorkspaceSection
{
    /// <summary>The build-template master-detail section.</summary>
    BuildTemplate = 0,

    /// <summary>The build/preflight/result section.</summary>
    Build = 1,

    /// <summary>The local deploy, HPC helper, and history section.</summary>
    DeployAndHistory = 2,
}

/// <summary>
/// The Build workspace master-detail editor: build-template CRUD, default marker, model-only signature check,
/// shared preflight, build run/result/job table, local deploy/HPC helpers, and app-local history.
/// </summary>
internal sealed partial class BuildWorkspaceEditorViewModel : ModelEditorViewModel
{
    /// <summary>Gets the visible build-template table columns.</summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(1.2)),
        new("Default", ModelColumnWidth.Fixed(84)),
        new("Job template", ModelColumnWidth.Star(1)),
        new("Parameterization", ModelColumnWidth.Star(1)),
        new("Output name", ModelColumnWidth.Star(1)),
        new("Signature", ModelColumnWidth.Fixed(110)),
        new("Status", ModelColumnWidth.Fixed(80)),
    ];

    private readonly IBuildWorkspaceSource source;
    private readonly IProjectModelHasher modelHasher;
    private readonly IUiDispatcher dispatcher;
    private readonly IStorageService storage;
    private readonly IDialogService dialogs;
    private readonly IShellLauncher launcher;
    private readonly IClipboardService clipboard;
    private readonly IProjectFileProbe probe;
    private readonly TimeProvider clock;
    private readonly IBuildSettingsService buildSettings;
    private readonly IBuildDiagnosticsService buildDiagnostics;
    private readonly INotificationService notifications;
    private readonly int defaultParallelism;
    private BuildWorkspaceSection selectedSection = BuildWorkspaceSection.BuildTemplate;
    private string? focusTarget;
    private bool disposed;

    /// <summary>
    /// Initializes the Build workspace editor.
    /// </summary>
    public BuildWorkspaceEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IBuildWorkspaceSource source,
        IProjectModelHasher modelHasher,
        IUiDispatcher dispatcher,
        IStorageService storage,
        IDialogService dialogs,
        IShellLauncher launcher,
        IClipboardService clipboard,
        IProjectFileProbe probe,
        IBuildSettingsService buildSettings,
        IBuildDiagnosticsService buildDiagnostics,
        INotificationService notifications,
        TimeProvider? timeProvider,
        int defaultParallelism,
        Action? openProblems = null)
        : base(session, ModelEditorDomains.BuildWorkspaceEditor, layout, openProblems)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.modelHasher = modelHasher ?? throw new ArgumentNullException(nameof(modelHasher));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        clock = timeProvider ?? TimeProvider.System;
        this.buildSettings = buildSettings ?? throw new ArgumentNullException(nameof(buildSettings));
        this.buildDiagnostics = buildDiagnostics ?? throw new ArgumentNullException(nameof(buildDiagnostics));
        this.notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        this.defaultParallelism = Math.Clamp(defaultParallelism, 1, 256);
        parallelismText = this.defaultParallelism.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Preflight = new BuildPreflightViewModel(this, source, dispatcher, clock);
        BuildCoordinator = new ProjectBuildCoordinator(source, dispatcher, clock);
        Result = new BuildResultViewModel(
            source,
            launcher,
            clipboard,
            probe,
            dispatcher,
            diagnostic => TryActivateDiagnostic(diagnostic));
        JobTable = new BuildJobTableViewModel(source, dispatcher);
        Deploy = new BuildDeployViewModel(source, storage, dialogs, launcher, clipboard, probe, dispatcher);
        History = new BuildHistoryViewModel(buildSettings, probe, dialogs, clock);

        Table.SetColumns(Columns);
        NewTemplateCommand = new RelayCommand(() => OpenNewTemplateForm(null, null), () => CanAdd);
        RemoveCommand = new RelayCommand(RequestRemove, () => CanMutateSelection);
        RefreshPreflightCommand = Preflight.RefreshCommand;
        CancelPreflightCommand = Preflight.CancelCommand;
        BuildCommand = new AsyncRelayCommand(BuildAsync, () => CanStartBuild);
        CancelBuildCommand = new RelayCommand(CancelBuild, () => IsBuildActive);
        ExportLogCommand = new AsyncRelayCommand(ExportLogAsync, () => HasRetainedLog);
        ApplyRecoveryCommand = new AsyncRelayCommand(ApplyRecoveryAsync, () => IsRecoveryMode && RecoverySessionHasChanges && CanEditBuildTemplates && !HasRecoveryIdentityBlocker);
        DiscardRecoveryCommand = new RelayCommand(DiscardRecovery, () => IsRecoveryMode && !HasRecoveryIdentityBlocker);
        StageRemoveInvalidCommand = new RelayCommand(StageRemoveAllInvalid, () => IsRecoveryMode && HasInvalidBuildTemplates && CanEditBuildTemplates && !HasRecoveryIdentityBlocker);
        SelectBuildTemplateSectionCommand = new RelayCommand(() => SelectSection(BuildWorkspaceSection.BuildTemplate));
        SelectBuildSectionCommand = new RelayCommand(() => SelectSection(BuildWorkspaceSection.Build));
        SelectDeployHistorySectionCommand = new RelayCommand(() => SelectSection(BuildWorkspaceSection.DeployAndHistory));
        BrowseOutputPathCommand = new AsyncRelayCommand(BrowseOutputPathAsync, () => !IsBuilding);
        CompileCommand = new AsyncRelayCommand(CompileAsync, () => !IsCompiling && !IsRecoveryMode);
        CancelCompileCommand = new RelayCommand(CancelCompile, () => IsCompiling);

        Preflight.Completed += (_, diagnostics) =>
            this.buildDiagnostics.SetDiagnostics(Session.Id, diagnostics);
        History.SelectionChanged += (_, entry) => OnHistorySelectionChanged(entry);
        Table.PropertyChanged += OnBuildTablePropertyChanged;
        BuildCoordinator.Run.PropertyChanged += OnRunPropertyChanged;

        InitializeBuildWorkspace();
    }

    /// <summary>Gets this workspace editor (workspace-relative bindings for directly composed child views).</summary>
    public BuildWorkspaceEditorViewModel Editor => this;

    /// <summary>Gets the project source seam.</summary>
    public IBuildWorkspaceSource Source => source;

    /// <summary>Gets the preflight card.</summary>
    public BuildPreflightViewModel Preflight { get; }

    /// <summary>Gets the per-project build coordinator.</summary>
    public ProjectBuildCoordinator BuildCoordinator { get; }

    /// <summary>Gets the build run state.</summary>
    public BuildRunViewModel Run => BuildCoordinator.Run;

    /// <summary>Gets the result card.</summary>
    public BuildResultViewModel Result { get; }

    /// <summary>Gets the paged job table.</summary>
    public BuildJobTableViewModel JobTable { get; }

    /// <summary>Gets the local deploy and HPC helper view model.</summary>
    public BuildDeployViewModel Deploy { get; }

    /// <summary>Gets the app-local build history list.</summary>
    public BuildHistoryViewModel History { get; }

    /// <summary>Gets the selected workspace section.</summary>
    public BuildWorkspaceSection SelectedSection
    {
        get => selectedSection;
        private set
        {
            if (SetProperty(ref selectedSection, value))
            {
                OnPropertyChanged(nameof(IsBuildTemplateSection));
                OnPropertyChanged(nameof(IsBuildSection));
                OnPropertyChanged(nameof(IsDeployAndHistorySection));
                OnPropertyChanged(nameof(SelectedSectionText));
            }
        }
    }

    public bool IsBuildTemplateSection => SelectedSection == BuildWorkspaceSection.BuildTemplate;
    public bool IsBuildSection => SelectedSection == BuildWorkspaceSection.Build;
    public bool IsDeployAndHistorySection => SelectedSection == BuildWorkspaceSection.DeployAndHistory;
    public string SelectedSectionText => SelectedSection switch
    {
        BuildWorkspaceSection.BuildTemplate => "Build template",
        BuildWorkspaceSection.Build => "Build",
        _ => "Deploy and history",
    };

    /// <summary>Gets the selected template form when the build-template section shows one.</summary>
    public BuildTemplateDetailViewModel? BuildDetail => Detail as BuildTemplateDetailViewModel;

    /// <summary>Gets the pending focus target requested by navigation.</summary>
    public string FocusTarget => focusTarget ?? string.Empty;

    /// <summary>Gets the command that opens the uncommitted new-template form.</summary>
    public IRelayCommand NewTemplateCommand { get; }

    public IAsyncRelayCommand RefreshPreflightCommand { get; }
    public IRelayCommand CancelPreflightCommand { get; }
    public IAsyncRelayCommand BrowseOutputPathCommand { get; }
    public IAsyncRelayCommand CompileCommand { get; }
    public IRelayCommand CancelCompileCommand { get; }
    public IAsyncRelayCommand BuildCommand { get; }
    public IRelayCommand CancelBuildCommand { get; }
    public IAsyncRelayCommand ExportLogCommand { get; }
    public IAsyncRelayCommand ApplyRecoveryCommand { get; }
    public IRelayCommand DiscardRecoveryCommand { get; }
    public IRelayCommand StageRemoveInvalidCommand { get; }
    public IRelayCommand SelectBuildTemplateSectionCommand { get; }
    public IRelayCommand SelectBuildSectionCommand { get; }
    public IRelayCommand SelectDeployHistorySectionCommand { get; }

    /// <summary>Gets the current committed project snapshot.</summary>
    public ProjectModel ProjectSnapshot => Project;

    /// <summary>Gets the current project view (the recovery overlay candidate while staged).</summary>
    public ProjectModel CurrentProject => recoverySession?.Candidate ?? Project;

    /// <summary>Selects one workspace section.</summary>
    /// <param name="section">The section.</param>
    public void SelectSection(BuildWorkspaceSection section)
    {
        SelectedSection = section;
        if (section == BuildWorkspaceSection.Build)
        {
            UpdateTargetPathState();
        }
    }

    /// <inheritdoc />
    protected override bool RetainRemovedDetail => false;

    /// <inheritdoc />
    protected override IReadOnlyCollection<string> Domains => [ModelEditorDomains.BuildTemplate];

    /// <inheritdoc />
    protected override ImmutableArray<ModelTableRow> BuildRows(ProjectModel project) =>
        BuildRowsFor(recoverySession?.Candidate ?? project);

    /// <inheritdoc />
    protected override ModelDetailViewModel? CreateDetail(ProjectModel project, Guid objectId)
    {
        var template = FindCurrentTemplate(objectId);
        return template is null || IsRecoveryMode && HasRecoveryIdentityBlocker
            ? null
            : new BuildTemplateDetailViewModel(this, template.Id, isNew: false);
    }

    /// <inheritdoc />
    protected override bool IsValueChanged(ProjectModel previous, ProjectModel current, Guid objectId)
    {
        var before = BuildEditBuilder.FindTemplate(previous, objectId);
        var after = BuildEditBuilder.FindTemplate(current, objectId);
        return !Equals(before, after);
    }

    /// <inheritdoc />
    protected override void AddCore()
    {
        EditorMessage = string.Empty;
        if (IsRecoveryMode)
        {
            EditorMessage = "Recovery mode: adding a whole template is disabled; repair or remove existing templates first.";
            return;
        }

        OpenNewTemplateForm(null, null);
    }

    /// <inheritdoc />
    protected override void DuplicateCore(Guid objectId)
    {
        EditorMessage = string.Empty;
        if (IsRecoveryMode)
        {
            EditorMessage = "Recovery mode: duplicating a whole template is disabled; repair or remove existing templates first.";
            return;
        }

        var project = CurrentProject;
        var sourceTemplate = BuildEditBuilder.FindTemplate(project, objectId);
        if (sourceTemplate is null)
        {
            return;
        }

        var name = BuildEditBuilder.NextUniqueName(
            BuildEditBuilder.Templates(project).Select(static template => template.Name),
            $"{sourceTemplate.Name} copy");
        var output = BuildEditBuilder.NextDuplicateOutputStem(project, Session.Path, sourceTemplate);
        var copy = BuildEditBuilder.DuplicateTemplate(sourceTemplate, name, output);
        var result = Coordinator.Apply(
            "Add build template",
            (editor, snapshot) => editor.AddBuildTemplate(snapshot, copy));
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            EditorMessage = ErrorText(result);
            return;
        }

        EditorMessage = string.Empty;
        if (result.HasChange)
        {
            AfterTemplateCommitted(copy.Id.Value, isNew: true);
        }
    }

    /// <inheritdoc />
    protected override bool RemoveCore(Guid objectId)
    {
        EditorMessage = string.Empty;
        var current = CurrentProject;
        var template = BuildEditBuilder.FindTemplate(current, objectId);
        if (template is null)
        {
            return false;
        }

        var order = BuildEditBuilder.Templates(current).Select(static item => item.Id.Value).ToList();
        var index = order.IndexOf(objectId);
        var nextId = order.Count <= 1
            ? (Guid?)null
            : index + 1 < order.Count ? order[index + 1] : order[index - 1];

        if (recoverySession is not null)
        {
            recoverySession.StageRemoval(template.Id);
            AfterRecoveryOverlayChanged(nextId);
            return true;
        }

        var result = Coordinator.Apply(
            "Remove build template",
            (editor, snapshot) => editor.RemoveBuildTemplate(snapshot, template.Id));
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            EditorMessage = ErrorText(result);
            return false;
        }

        EditorMessage = string.Empty;
        if (result.HasChange)
        {
            programmaticSelectionChange = true;
            try
            {
                if (nextId is { } select)
                {
                    RequestSelection(select);
                }
                else
                {
                    Table.UpdateSelection([]);
                    ShowDetail(null);
                }
            }
            finally
            {
                programmaticSelectionChange = false;
            }

            OnTemplateSelectionChanged(allowPreflightSchedule: false);
        }

        return true;
    }

    /// <inheritdoc />
    protected override void RefreshOptions(ProjectModel project)
    {
        RefreshWorkspaceAfterProjectChange(project);
    }

    /// <inheritdoc />
    protected override void BeforeProjectChanged(ProjectChangedEventArgs args)
    {
        HandleProjectChangeBeforeReload(args);
    }

    /// <inheritdoc />
    protected override void OnValidationStateChanged()
    {
        RefreshRecoveryDiagnostics();
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Interlocked.Increment(ref buildGeneration);
        Table.PropertyChanged -= OnBuildTablePropertyChanged;
        BuildCoordinator.Run.PropertyChanged -= OnRunPropertyChanged;
        Preflight.Dispose();
        BuildCoordinator.Dispose();
        Result.Dispose();
        JobTable.Dispose();
        Deploy.Dispose();
        buildDiagnostics.Clear(Session.Id);
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails()
    {
        return
        [
            $"Build templates: {BuildEditBuilder.Templates(CurrentProject).Length}",
            $"Default: {DefaultTemplateName}",
            $"Compile: {CompileStatusText}",
            $"Preflight: {Preflight.StatusText}",
            $"Build history entries: {History.Entries.Count}",
            $"Validation: {DiagnosticSummary.SummaryText}",
        ];
    }

    /// <inheritdoc />
    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        var details = new List<string>();
        if (FindCurrentTemplate(row.ObjectId) is { } template)
        {
            details.Add("Type: Build template");
            details.Add($"ID: {template.Id.Value:D}");
            details.Add($"Job template: {template.JobTemplateId.Value:D}");
            details.Add($"Parameterization: {template.ParameterizationId.Value:D}");
            details.Add($"Output name: {template.OutputName}");
            details.Add($"Default: {(IsDefaultTemplate(template.Id) ? "Yes" : "No")}");
            details.Add($"Signature: {SignatureTextFor(template)}");
        }

        details.Add($"Validation: {DiagnosticSummary.SummaryText}");
        return details;
    }

    /// <summary>Finds one non-null template in the committed project.</summary>
    public BuildTemplate? FindCommittedTemplate(Guid objectId) =>
        BuildEditBuilder.FindTemplate(Project, objectId);

    /// <summary>Finds one non-null template in the current overlay/candidate view.</summary>
    public BuildTemplate? FindCurrentTemplate(Guid objectId)
    {
        if (recoverySession is not null)
        {
            return recoverySession.FindTemplate(Mocassin.Core.Ids.BuildTemplateId.Create(objectId));
        }

        return BuildEditBuilder.FindTemplate(Project, objectId);
    }

    private void OnBuildTablePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ModelTableViewModel.SelectedRow))
        {
            OnTemplateSelectionChanged(!programmaticSelectionChange);
        }
    }

    private void OnRunPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(BuildRunViewModel.IsRunning) or nameof(BuildRunViewModel.StatusText))
        {
            NotifyBuildCommands();
        }
    }

    private static DiagnosticBag MergeDiagnostics(ProjectModel project, ProjectSession session)
    {
        var bag = new DiagnosticBag();
        bag.AddRange(session.ValidationCoordinator.Diagnostics);
        bag.AddRange(ProjectValidator.Validate(project));
        return bag;
    }

    private static string ErrorText(EditApplyResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.Message))
        {
            return result.Message!;
        }

        var diagnostics = result.Edit?.Diagnostics ?? [];
        return diagnostics.IsDefaultOrEmpty
            ? "The edit was rejected."
            : string.Join(" ", diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
    }

    private void TryActivateDiagnostic(Diagnostic diagnostic)
    {
        if (diagnostic.Path is { } path)
        {
            RequestNavigation(path);
        }
    }
}
