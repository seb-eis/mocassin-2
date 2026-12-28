// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Packages.Build;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// The selected/new build-template form: staged fields, reference pickers, inline diagnostics, signature card,
/// default marker, resolved output path, and one-edit Apply/Revert.
/// </summary>
internal sealed class BuildTemplateDetailViewModel : ModelDetailViewModel
{
    private readonly BuildWorkspaceEditorViewModel editor;
    private readonly bool isNew;
    private readonly JobTemplateId? initialJobTemplateId;
    private readonly ParameterizationId? initialParameterizationId;
    private readonly string initialName;
    private readonly string initialOutputName;
    private string editNameText = string.Empty;
    private string editOutputNameText = string.Empty;
    private string committedName = string.Empty;
    private string committedOutputName = string.Empty;
    private Guid? committedJobTemplateId;
    private Guid? committedParameterizationId;
    private BuildTemplateOptionViewModel? selectedJobTemplateOption;
    private BuildTemplateOptionViewModel? selectedParameterizationOption;
    private string nameError = string.Empty;
    private string outputNameError = string.Empty;
    private string jobTemplateError = string.Empty;
    private string parameterizationError = string.Empty;
    private bool stagedInRecovery;

    /// <summary>
    /// Initializes the form for one new or existing build template.
    /// </summary>
    public BuildTemplateDetailViewModel(
        BuildWorkspaceEditorViewModel editor,
        BuildTemplateId templateId,
        bool isNew,
        JobTemplateId? initialJobTemplateId = null,
        ParameterizationId? initialParameterizationId = null,
        string? initialName = null,
        string? initialOutputName = null)
        : base(templateId.Value)
    {
        this.editor = editor ?? throw new ArgumentNullException(nameof(editor));
        this.isNew = isNew;
        this.initialJobTemplateId = initialJobTemplateId;
        this.initialParameterizationId = initialParameterizationId;
        this.initialName = initialName ?? string.Empty;
        this.initialOutputName = initialOutputName ?? string.Empty;
        OpenJobTemplatesCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.JobTemplate, Guid.Empty)),
            () => editor.CurrentProject.JobTemplates is { IsDefault: false } && editor.CurrentProject.JobTemplates.Length > 0);
        OpenParameterizationsCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.Parameterization, Guid.Empty)));
        SetAsDefaultCommand = new AsyncRelayCommand(
            () => editor.SetDefaultTemplateAsync(ObjectId),
            () => CanSetDefault);
        if (isNew)
        {
            editNameText = this.initialName;
            editOutputNameText = this.initialOutputName;
            committedJobTemplateId = initialJobTemplateId?.Value;
            committedParameterizationId = initialParameterizationId?.Value;
            BuildOptions();
            SelectOptionsById(committedJobTemplateId, committedParameterizationId);
            HasUncommittedChanges = true;
        }
        else
        {
            LoadFromWorkspace();
        }

        RefreshFieldValidation();
    }

    public BuildWorkspaceEditorViewModel Editor => editor;
    public BuildTemplate? Template => editor.FindCurrentTemplate(ObjectId);
    public BuildTemplate? Current => Template;
    public bool IsRecoveryMode => editor.IsRecoveryMode;
    public bool CanEditForm => editor.CanEditBuildTemplates && !(isNew && editor.IsRecoveryMode);
    public override bool IsNewDetail => isNew;
    public bool IsReadOnly => editor.IsReadOnly;
    public string TemplateIdText => ObjectId.ToString("D", CultureInfo.InvariantCulture);
    public string CommittedName => committedName;
    public string CommittedOutputName => committedOutputName;

    public ObservableCollection<BuildTemplateOptionViewModel> JobTemplateOptions { get; } = [];
    public ObservableCollection<BuildTemplateOptionViewModel> ParameterizationOptions { get; } = [];

    public BuildTemplateOptionViewModel? SelectedJobTemplateOption
    {
        get => selectedJobTemplateOption;
        set
        {
            if (SetProperty(ref selectedJobTemplateOption, value))
            {
                OnPropertyChanged(nameof(SelectedJobTemplate));
                OnPropertyChanged(nameof(SelectedJobTemplateId));
                OnPropertyChanged(nameof(JobTemplateMissingText));
                MarkEdited();
            }
        }
    }

    /// <summary>Alias for the job-template picker selection.</summary>
    public BuildTemplateOptionViewModel? SelectedJobTemplate
    {
        get => SelectedJobTemplateOption;
        set => SelectedJobTemplateOption = value;
    }

    public Guid? SelectedJobTemplateId => SelectedJobTemplateOption?.Id;

    public BuildTemplateOptionViewModel? SelectedParameterizationOption
    {
        get => selectedParameterizationOption;
        set
        {
            if (SetProperty(ref selectedParameterizationOption, value))
            {
                OnPropertyChanged(nameof(SelectedParameterization));
                OnPropertyChanged(nameof(SelectedParameterizationId));
                OnPropertyChanged(nameof(ParameterizationMissingText));
                MarkEdited();
            }
        }
    }

    /// <summary>Alias for the parameterization picker selection.</summary>
    public BuildTemplateOptionViewModel? SelectedParameterization
    {
        get => SelectedParameterizationOption;
        set => SelectedParameterizationOption = value;
    }

    public Guid? SelectedParameterizationId => SelectedParameterizationOption?.Id;

    public string EditNameText
    {
        get => editNameText;
        set
        {
            if (SetProperty(ref editNameText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(Name));
                MarkEdited();
            }
        }
    }

    /// <summary>Gets or sets the staged name.</summary>
    public string Name
    {
        get => EditNameText;
        set => EditNameText = value;
    }

    public string EditOutputNameText
    {
        get => editOutputNameText;
        set
        {
            if (SetProperty(ref editOutputNameText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(OutputName));
                MarkEdited();
            }
        }
    }

    /// <summary>Gets or sets the staged output-name stem.</summary>
    public string OutputName
    {
        get => EditOutputNameText;
        set => EditOutputNameText = value;
    }

    public string NameError => nameError;
    public bool HasNameError => !string.IsNullOrWhiteSpace(NameError);
    public string OutputNameError => outputNameError;
    public bool HasOutputNameError => !string.IsNullOrWhiteSpace(OutputNameError);

    public string JobTemplateErrorText => jobTemplateError;
    public bool HasJobTemplateError => !string.IsNullOrWhiteSpace(JobTemplateErrorText);
    public string JobTemplateMissingText => SelectedJobTemplateOption is { IsMissing: true } missing
        ? string.Create(CultureInfo.InvariantCulture, $"(missing) {missing.Id:D}")
        : string.Empty;

    public string ParameterizationErrorText => parameterizationError;
    public bool HasParameterizationError => !string.IsNullOrWhiteSpace(ParameterizationErrorText);
    public string ParameterizationMissingText => SelectedParameterizationOption is { IsMissing: true } missing
        ? string.Create(CultureInfo.InvariantCulture, $"(missing) {missing.Id:D}")
        : string.Empty;

    public string JobTemplateCollectionSummary => SelectedJobTemplateOption?.Description ?? string.Empty;
    public bool HasNoParameterizations => editor.CurrentProject.Parameterizations.IsDefault
        || editor.CurrentProject.Parameterizations.Length == 0;
    public string ParameterizationEmptyNote => HasNoParameterizations
        ? "No parameterization templates exist; open Parameterizations to create one."
        : string.Empty;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound detail property.")]
    public string UsageText => "No objects depend on a build template.";
    public string DuplicateOutputNote { get; private set; } = string.Empty;
    public bool HasDuplicateOutputNote => !string.IsNullOrWhiteSpace(DuplicateOutputNote);

    public string ResolvedOutputPathText
    {
        get
        {
            var candidate = BuildCandidate();
            if (candidate is null)
            {
                return "—";
            }

            return BuildPathResolver.TryResolve(editor.Session.Path, null, candidate, out var path, out var error)
                ? path ?? "—"
                : error ?? "The output path is not valid.";
        }
    }

    public bool IsDefaultTemplate => !isNew && editor.IsDefaultTemplate(ObjectId);
    public string DefaultStatusText => IsDefaultTemplate ? "Default build template" : "Not the default build template";
    public bool CanSetDefault => !isNew && !IsDefaultTemplate;

    public ParameterizationSignatureStatus SignatureStatus
    {
        get
        {
            var candidate = BuildCandidate();
            return candidate is null
                ? ParameterizationSignatureStatus.Unknown
                : editor.GetSignatureStatus(candidate);
        }
    }

    public string SignatureStatusText => SignatureStatus switch
    {
        ParameterizationSignatureStatus.Current => "Current",
        ParameterizationSignatureStatus.Stale => "Stale",
        ParameterizationSignatureStatus.Incompatible => "Incompatible",
        _ => "Unknown",
    };

    public string StoredSignatureText
    {
        get
        {
            var id = SelectedParameterizationOption?.Id ?? committedParameterizationId;
            return id is { } value && editor.CurrentProject.Parameterizations is { IsDefault: false } templates
                ? templates.FirstOrDefault(template => template is not null && template.Id.Value == value)?.ModelSignature ?? "—"
                : "—";
        }
    }

    public string CompiledSignatureText => editor.CompiledModelSignature ?? "—";

    public string SignatureExplanation => SignatureStatus switch
    {
        ParameterizationSignatureStatus.Current => "The referenced parameterization template matches the compiled model signature.",
        ParameterizationSignatureStatus.Stale => "The referenced parameterization template's model signature differs from the compiled model; select another template or rebase it in the Parameterizations workspace.",
        ParameterizationSignatureStatus.Incompatible => "The referenced parameterization template is structurally invalid or malformed.",
        _ => "Compile the model to compare the referenced parameterization template's stored signature.",
    };

    public bool ModelChangedBannerVisible => editor.ModelChangedBannerVisible;
    public string ModelChangedBannerText => editor.ModelChangedBannerText;
    public string CompileStatusText => editor.CompileStatusText;
    public string CompileDiagnosticsText => editor.CompileDiagnosticsText;
    public bool HasCompileDiagnostics => editor.HasCompileDiagnostics;
    public bool IsCompiling => editor.IsCompiling;
    public IAsyncRelayCommand CompileCommand => editor.CompileCommand;
    public IRelayCommand CancelCompileCommand => editor.CancelCompileCommand;

    public IRelayCommand ApplyActionCommand => ApplyCommand;
    public IRelayCommand RevertActionCommand => RevertCommand;
    public IRelayCommand OpenJobTemplatesCommand { get; }
    public IRelayCommand OpenParameterizationsCommand { get; }
    public IAsyncRelayCommand SetAsDefaultCommand { get; }

    public override bool CanApply =>
        base.CanApply
        && CanEditForm
        && !HasNameError
        && !HasOutputNameError
        && !HasJobTemplateError
        && !HasParameterizationError
        && SelectedJobTemplateOption is { IsMissing: false }
        && SelectedParameterizationOption is { IsMissing: false };

    public override bool CanRevert => base.CanRevert && CanEditForm;

    /// <summary>Refreshes staged/committed state from the workspace (foreign edit, staging, default/compile change).</summary>
    public void RefreshFromWorkspace()
    {
        BuildOptions();
        if (isNew)
        {
            SelectOptionsById(SelectedJobTemplateOption?.Id ?? committedJobTemplateId, SelectedParameterizationOption?.Id ?? committedParameterizationId);
            RefreshFieldValidation();
            return;
        }

        var template = editor.FindCurrentTemplate(ObjectId);
        if (template is null)
        {
            RefreshFieldValidation();
            return;
        }

        if (!HasUncommittedChanges)
        {
            Revert();
        }
        else
        {
            SelectOptionsById(SelectedJobTemplateOption?.Id, SelectedParameterizationOption?.Id);
            RefreshFieldValidation();
        }

        OnPropertyChanged(nameof(IsDefaultTemplate));
        OnPropertyChanged(nameof(DefaultStatusText));
        OnPropertyChanged(nameof(CanSetDefault));
        SetAsDefaultCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(SignatureStatus));
        OnPropertyChanged(nameof(SignatureStatusText));
        OnPropertyChanged(nameof(StoredSignatureText));
        OnPropertyChanged(nameof(CompiledSignatureText));
        OnPropertyChanged(nameof(SignatureExplanation));
        OnPropertyChanged(nameof(ModelChangedBannerVisible));
        OnPropertyChanged(nameof(ModelChangedBannerText));
        OnPropertyChanged(nameof(CompileStatusText));
        OnPropertyChanged(nameof(CompileDiagnosticsText));
        OnPropertyChanged(nameof(HasCompileDiagnostics));
        OnPropertyChanged(nameof(IsCompiling));
        OnPropertyChanged(nameof(ResolvedOutputPathText));
        OnPropertyChanged(nameof(HasNoParameterizations));
        OnPropertyChanged(nameof(ParameterizationEmptyNote));
    }

    private void LoadFromWorkspace()
    {
        var template = editor.FindCurrentTemplate(ObjectId);
        if (template is null)
        {
            editNameText = string.Empty;
            editOutputNameText = string.Empty;
            return;
        }

        committedName = template.Name;
        committedOutputName = template.OutputName;
        committedJobTemplateId = template.JobTemplateId.Value;
        committedParameterizationId = template.ParameterizationId.Value;
        editNameText = committedName;
        editOutputNameText = committedOutputName;
        BuildOptions();
        SelectOptionsById(committedJobTemplateId, committedParameterizationId);
        HasUncommittedChanges = false;
        OnPropertyChanged(nameof(EditNameText));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(EditOutputNameText));
        OnPropertyChanged(nameof(OutputName));
        OnPropertyChanged(nameof(CommittedName));
        OnPropertyChanged(nameof(CommittedOutputName));
        OnPropertyChanged(nameof(JobTemplateCollectionSummary));
        OnPropertyChanged(nameof(ResolvedOutputPathText));
        OnPropertyChanged(nameof(SignatureStatus));
        OnPropertyChanged(nameof(SignatureStatusText));
        OnPropertyChanged(nameof(StoredSignatureText));
        OnPropertyChanged(nameof(CompiledSignatureText));
        OnPropertyChanged(nameof(SignatureExplanation));
        OnPropertyChanged(nameof(IsDefaultTemplate));
        OnPropertyChanged(nameof(DefaultStatusText));
        OnPropertyChanged(nameof(CanSetDefault));
        OnPropertyChanged(nameof(JobTemplateMissingText));
        OnPropertyChanged(nameof(ParameterizationMissingText));
        OnPropertyChanged(nameof(UsageText));
        OnPropertyChanged(nameof(ParameterizationEmptyNote));
        OnPropertyChanged(nameof(HasNoParameterizations));
    }

    private void BuildOptions()
    {
        var project = editor.CurrentProject;
        var selectedJobId = selectedJobTemplateOption?.Id ?? committedJobTemplateId;
        var selectedParameterId = selectedParameterizationOption?.Id ?? committedParameterizationId;
        JobTemplateOptions.Clear();
        foreach (var job in BuildEditBuilder.JobTemplates(project))
        {
            var collections = job.Collections is { IsDefault: false } values ? values.Length : 0;
            JobTemplateOptions.Add(new BuildTemplateOptionViewModel(
                job.Id.Value,
                job.Name,
                string.Create(CultureInfo.InvariantCulture, $"{collections} collection(s)")));
        }

        ParameterizationOptions.Clear();
        foreach (var parameterization in BuildEditBuilder.Parameterizations(project))
        {
            ParameterizationOptions.Add(new BuildTemplateOptionViewModel(
                parameterization.Id.Value,
                parameterization.Name,
                "Parameterization template"));
        }

        if (selectedJobId is { } jobId && jobId != Guid.Empty
            && !JobTemplateOptions.Any(option => option.Id == jobId))
        {
            JobTemplateOptions.Add(new BuildTemplateOptionViewModel(
                jobId,
                jobId.ToString("D", CultureInfo.InvariantCulture),
                "(missing)",
                IsMissing: true));
        }

        if (selectedParameterId is { } parameterId && parameterId != Guid.Empty
            && !ParameterizationOptions.Any(option => option.Id == parameterId))
        {
            ParameterizationOptions.Add(new BuildTemplateOptionViewModel(
                parameterId,
                parameterId.ToString("D", CultureInfo.InvariantCulture),
                "(missing)",
                IsMissing: true));
        }
    }

    private void SelectOptionsById(Guid? jobId, Guid? parameterizationId)
    {
        var job = jobId is { } jobValue
            ? JobTemplateOptions.FirstOrDefault(option => option.Id == jobValue)
            : null;
        var parameterization = parameterizationId is { } parameterizationValue
            ? ParameterizationOptions.FirstOrDefault(option => option.Id == parameterizationValue)
            : null;
        if (!ReferenceEquals(selectedJobTemplateOption, job))
        {
            selectedJobTemplateOption = job;
            OnPropertyChanged(nameof(SelectedJobTemplateOption));
            OnPropertyChanged(nameof(SelectedJobTemplate));
            OnPropertyChanged(nameof(SelectedJobTemplateId));
            OnPropertyChanged(nameof(JobTemplateMissingText));
            OnPropertyChanged(nameof(JobTemplateCollectionSummary));
        }

        if (!ReferenceEquals(selectedParameterizationOption, parameterization))
        {
            selectedParameterizationOption = parameterization;
            OnPropertyChanged(nameof(SelectedParameterizationOption));
            OnPropertyChanged(nameof(SelectedParameterization));
            OnPropertyChanged(nameof(SelectedParameterizationId));
            OnPropertyChanged(nameof(ParameterizationMissingText));
        }
    }

    private void MarkEdited()
    {
        HasUncommittedChanges = true;
        RefreshFieldValidation();
    }

    private void RefreshFieldValidation()
    {
        nameError = string.IsNullOrWhiteSpace(EditNameText)
            ? "PROJ020: Build template name must not be empty."
            : string.Empty;
        outputNameError = string.IsNullOrWhiteSpace(EditOutputNameText)
            ? "PROJ020: Build template output name must not be empty."
            : EditOutputNameText.Contains('/', StringComparison.Ordinal)
                || EditOutputNameText.Contains('\\', StringComparison.Ordinal)
                || EditOutputNameText.Contains("..", StringComparison.Ordinal)
                ? "PROJ020: Build template output name must be a file-name stem without path separators or '..'."
                : string.Empty;
        jobTemplateError = ReferenceError(SelectedJobTemplateOption, isJob: true);
        parameterizationError = ReferenceError(SelectedParameterizationOption, isJob: false);

        var project = editor.CurrentProject;
        if (BuildEditBuilder.HasDuplicateOutputStem(
                project,
                isNew ? null : BuildTemplateId.Create(ObjectId),
                EditOutputNameText,
                out var duplicateName))
        {
            DuplicateOutputNote = $"Another build template uses the same output stem: {duplicateName}.";
        }
        else
        {
            DuplicateOutputNote = string.Empty;
        }

        OnPropertyChanged(nameof(NameError));
        OnPropertyChanged(nameof(HasNameError));
        OnPropertyChanged(nameof(OutputNameError));
        OnPropertyChanged(nameof(HasOutputNameError));
        OnPropertyChanged(nameof(JobTemplateErrorText));
        OnPropertyChanged(nameof(HasJobTemplateError));
        OnPropertyChanged(nameof(ParameterizationErrorText));
        OnPropertyChanged(nameof(HasParameterizationError));
        OnPropertyChanged(nameof(JobTemplateMissingText));
        OnPropertyChanged(nameof(ParameterizationMissingText));
        OnPropertyChanged(nameof(JobTemplateCollectionSummary));
        OnPropertyChanged(nameof(HasNoParameterizations));
        OnPropertyChanged(nameof(ParameterizationEmptyNote));
        OnPropertyChanged(nameof(DuplicateOutputNote));
        OnPropertyChanged(nameof(HasDuplicateOutputNote));
        OnPropertyChanged(nameof(ResolvedOutputPathText));
        OnPropertyChanged(nameof(SignatureStatus));
        OnPropertyChanged(nameof(SignatureStatusText));
        OnPropertyChanged(nameof(StoredSignatureText));
        OnPropertyChanged(nameof(SignatureExplanation));
        OnPropertyChanged(nameof(IsDefaultTemplate));
        OnPropertyChanged(nameof(DefaultStatusText));
        OnPropertyChanged(nameof(CanSetDefault));
        SetAsDefaultCommand.NotifyCanExecuteChanged();
        NotifyCanApplyChanged();
    }

    private string ReferenceError(BuildTemplateOptionViewModel? option, bool isJob)
    {
        var kind = isJob ? "job template" : "parameterization";
        if (option is null)
        {
            return $"PROJ010: Select a {kind} for this build template.";
        }

        if (option.IsMissing)
        {
            var project = editor.CurrentProject;
            var wrongDomain = isJob
                ? BuildEditBuilder.Parameterizations(project).Any(candidate => candidate.Id.Value == option.Id)
                  || BuildEditBuilder.Templates(project).Any(candidate => candidate.Id.Value == option.Id)
                : BuildEditBuilder.JobTemplates(project).Any(candidate => candidate.Id.Value == option.Id)
                  || BuildEditBuilder.Templates(project).Any(candidate => candidate.Id.Value == option.Id);
            return wrongDomain
                ? string.Create(CultureInfo.InvariantCulture, $"PROJ011: The {kind} reference points to another domain ({option.Id:D}).")
                : string.Create(CultureInfo.InvariantCulture, $"PROJ010: The project does not contain the {kind} '{option.Id:D}'.");
        }

        return string.Empty;
    }

    private BuildTemplate? BuildCandidate()
    {
        if (SelectedJobTemplateOption is not { } job
            || SelectedParameterizationOption is not { } parameterization)
        {
            return null;
        }

        return new BuildTemplate(
            BuildTemplateId.Create(ObjectId),
            EditNameText,
            JobTemplateId.Create(job.Id),
            ParameterizationId.Create(parameterization.Id),
            EditOutputNameText);
    }

    protected override ProjectEditResult ApplyCore(ProjectEditor projectEditor, ProjectModel projectSnapshot)
    {
        var candidate = BuildCandidate();
        if (candidate is null)
        {
            SetError("Select a job template and a parameterization template.");
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        if (editor.IsRecoveryMode && !isNew)
        {
            if (!CanApply)
            {
                SetError(JobTemplateErrorText is { Length: > 0 } jobError
                    ? jobError
                    : ParameterizationErrorText is { Length: > 0 } parameterizationError
                        ? parameterizationError
                        : OutputNameError is { Length: > 0 } outputError
                            ? outputError
                            : NameError);
                return new ProjectEditResult(projectSnapshot, null, []);
            }

            stagedInRecovery = true;
            editor.StageTemplateUpdate(candidate);
            return new ProjectEditResult(projectSnapshot, null, []);
        }

        return isNew
            ? projectEditor.AddBuildTemplate(projectSnapshot, candidate)
            : projectEditor.UpdateBuildTemplate(projectSnapshot, candidate);
    }

    protected override void RefreshOptionsCore(ProjectModel project) => RefreshFromWorkspace();

    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            return;
        }

        if (stagedInRecovery)
        {
            stagedInRecovery = false;
            editor.AfterOverlayStaged(ObjectId);
            LoadFromWorkspace();
            HasUncommittedChanges = false;
            return;
        }

        if (result.HasChange)
        {
            editor.AfterTemplateCommitted(ObjectId, isNew);
        }
        else if (!isNew)
        {
            HasUncommittedChanges = false;
        }
    }

    protected override void RevertCore()
    {
        if (isNew)
        {
            editor.DiscardNewTemplateForm();
            return;
        }

        LoadFromWorkspace();
    }

    /// <summary>Gets the default focus field name for navigation.</summary>
    public string? FocusTarget { get; private set; }

    public void Focus(string property)
    {
        FocusTarget = property;
        FocusField(property);
    }
}
