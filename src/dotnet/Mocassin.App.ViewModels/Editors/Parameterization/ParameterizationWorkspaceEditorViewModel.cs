// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Validation;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// The parameterization workspace editor: the template list, explicit compile/signature session, lifecycle
/// actions, hosted value sections, JSON fragment exchange, rebase entry, and completeness/quality surface.
/// </summary>
internal sealed partial class ParameterizationWorkspaceEditorViewModel :
    ModelEditorViewModel,
    IParameterizationMutationHost
{
    /// <summary>The template-list column policy.</summary>
    public static readonly IReadOnlyList<ModelColumn> Columns =
    [
        new("Name", ModelColumnWidth.Star(2d)),
        new("Signature", ModelColumnWidth.Fixed(110d)),
        new("Created", ModelColumnWidth.Fixed(170d), SortKind: ModelSortKind.Number),
        new(
            "Modified (session)",
            ModelColumnWidth.Fixed(170d),
            SortKind: ModelSortKind.Number,
            AccessibleHeader: "Modified in this session (not stored in the project)",
            AbsentSortsLast: true),
        new("Completeness", ModelColumnWidth.Fixed(120d), SortKind: ModelSortKind.Number, AbsentSortsLast: true),
        new("Usage", ModelColumnWidth.Fixed(70d), SortKind: ModelSortKind.Number),
    ];

    private readonly IParameterizationWorkspaceSource source;
    private readonly IClipboardService clipboard;
    private readonly IStorageService storage;
    private readonly IDialogService dialogs;
    private readonly IUiDispatcher dispatcher;
    private readonly IProjectModelHasher hasher;
    private readonly TimeProvider clock;
    private readonly Dictionary<ParameterizationId, ImmutableArray<Diagnostic>> retainedRebaseDiagnostics = [];
    private readonly Dictionary<ParameterizationId, DateTimeOffset> sessionModified = [];
    private readonly Dictionary<ParameterizationTemplate, ImmutableArray<Diagnostic>> structuralDiagnostics =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ParameterizationTemplate, TemplateSummaryCacheEntry> summaryCache =
        new(ReferenceEqualityComparer.Instance);
    private ParameterizationWorkspaceCompilation? compilation;
    private bool isCompiling;
    private string compileStatusText = "Not compiled.";
    private string compileDiagnosticsText = string.Empty;
    private string? workspaceMessage;
    private bool modelChanged;
    private CancellationTokenSource? compileCts;
    private long compileVersion;
    private bool isOwnEditCommit;
    private ProjectModel? projectDiagnosticsSnapshot;
    private ImmutableArray<Diagnostic> projectDiagnosticsCache = [];
    private ProjectModel? structuralErrorSnapshot;
    private bool hasStructuralProjectErrorsCache;
    private ProjectModel? modelSnapshotValiditySnapshot;
    private bool modelSnapshotValidCache = true;
    private long? cachedDocumentBytes;
    private ProjectModel? cachedDocumentBytesSnapshot;
    private CancellationTokenSource? sizeCacheCts;
    private Task sizeCacheTask = Task.CompletedTask;
    private long documentSizeFastPathCount;
    private long documentSizeExactPreflightCount;
    private bool disposed;

    /// <summary>
    /// Initializes the workspace editor.
    /// </summary>
    /// <param name="session">The project session.</param>
    /// <param name="layout">The shell-owned editor layout.</param>
    /// <param name="source">The workspace service/source seam.</param>
    /// <param name="clipboard">The clipboard boundary.</param>
    /// <param name="storage">The storage boundary.</param>
    /// <param name="dialogs">The dialog boundary.</param>
    /// <param name="dispatcher">The UI dispatcher boundary.</param>
    /// <param name="hasher">The app-local canonical model hasher.</param>
    /// <param name="clock">The injected clock.</param>
    /// <param name="openProblems">The optional Problems-channel activation.</param>
    public ParameterizationWorkspaceEditorViewModel(
        ProjectSession session,
        IEditorPaneLayout layout,
        IParameterizationWorkspaceSource source,
        IClipboardService clipboard,
        IStorageService storage,
        IDialogService dialogs,
        IUiDispatcher dispatcher,
        IProjectModelHasher hasher,
        TimeProvider? clock = null,
        Action? openProblems = null)
        : base(session, ModelEditorDomains.ParameterizationWorkspaceEditor, layout, openProblems)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        this.hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        this.clock = clock ?? TimeProvider.System;
        Table.SetColumns(Columns);
        Table.IsMultiSelectEnabled = true;
        CompileCommand = new AsyncRelayCommand(CompileAsync, () => !isCompiling);
        CancelCompileCommand = new RelayCommand(CancelCompile, () => isCompiling);
        RebaseCommand = new AsyncRelayCommand(RebaseAsync, () => CanRebaseSelected);
        ExportJsonCommand = new AsyncRelayCommand(ExportJsonAsync, () => CanExecuteExportJson);
        ImportJsonCommand = new AsyncRelayCommand(ImportJsonAsync, () => CanImportJson);
        Table.PropertyChanged += OnWorkspaceTablePropertyChanged;
        RebuildRows();
        ScheduleSizeCache(session.Project);
    }

    /// <summary>Gets the workspace service seam.</summary>
    public IParameterizationWorkspaceSource Source => source;

    /// <summary>Gets the clipboard boundary.</summary>
    public IClipboardService Clipboard => clipboard;

    /// <summary>Gets the storage boundary.</summary>
    public IStorageService Storage => storage;

    /// <summary>Gets the dialog boundary.</summary>
    public IDialogService Dialogs => dialogs;

    /// <summary>Gets the UI dispatcher boundary.</summary>
    public IUiDispatcher Dispatcher => dispatcher;

    /// <summary>Gets the effective document-size cap in bytes.</summary>
    public long MaxDocumentBytes => source.MaxDocumentBytes;

    /// <summary>Gets a value indicating whether a workspace commit triggered the current coordinator refresh.</summary>
    public bool IsOwnEditCommit => isOwnEditCommit;

    /// <summary>Gets the latest compilation result, if any.</summary>
    public ParameterizationWorkspaceCompilation? Compilation => compilation;

    /// <summary>Gets a value indicating whether a successful compiled session exists for the current model.</summary>
    public bool IsCompiled => CompilationState.IsSuccess;

    /// <summary>Gets a value indicating whether a compile action/status is needed.</summary>
    public bool IsCompileNeeded => !IsCompiled;

    /// <summary>Gets the current compiled state snapshot.</summary>
    private ParameterizationCompiledModelState CompilationState => new(
        compilation,
        compilation?.ProjectModelHash,
        modelChanged);

    /// <summary>Gets the compiled model signature, or null.</summary>
    public string? CompiledModelSignature => CompilationState.ModelSignature;

    /// <summary>Gets the latest compile diagnostics.</summary>
    public ImmutableArray<Diagnostic> CompileDiagnostics => CompilationState.Diagnostics;

    /// <summary>Gets a value indicating whether a compile is running.</summary>
    public bool IsCompiling
    {
        get => isCompiling;
        private set
        {
            if (SetProperty(ref isCompiling, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                CompileCommand.NotifyCanExecuteChanged();
                CancelCompileCommand.NotifyCanExecuteChanged();
                AddCommand.NotifyCanExecuteChanged();
                DuplicateCommand.NotifyCanExecuteChanged();
                ImportJsonCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether an edit/compile operation is busy.</summary>
    public bool IsBusy => isCompiling;

    /// <summary>Gets the compile status text.</summary>
    public string CompileStatusText
    {
        get => compileStatusText;
        private set => SetProperty(ref compileStatusText, value);
    }

    /// <summary>Gets the compile diagnostic text.</summary>
    public string CompileDiagnosticsText
    {
        get => compileDiagnosticsText;
        private set
        {
            if (SetProperty(ref compileDiagnosticsText, value))
            {
                OnPropertyChanged(nameof(HasCompileDiagnostics));
            }
        }
    }

    /// <summary>Gets a value indicating whether compile diagnostics are present.</summary>
    public bool HasCompileDiagnostics => !string.IsNullOrWhiteSpace(CompileDiagnosticsText);

    /// <summary>Gets a value indicating whether the model-change banner is visible.</summary>
    public bool ModelChangedBannerVisible => modelChanged;

    /// <summary>Gets the model-change banner text.</summary>
    public string ModelChangedBannerText => modelChanged
        ? "The model changed; compile the model to compare templates."
        : string.Empty;

    /// <summary>Gets the inline workspace message.</summary>
    public string? WorkspaceMessage
    {
        get => workspaceMessage;
        private set
        {
            if (SetProperty(ref workspaceMessage, value))
            {
                OnPropertyChanged(nameof(HasWorkspaceMessage));
            }
        }
    }

    /// <summary>Gets the inline workspace message under the alias used by detail bindings.</summary>
    public string? Message => WorkspaceMessage;

    /// <summary>Gets a value indicating whether an inline workspace message is present.</summary>
    public bool HasWorkspaceMessage => !string.IsNullOrWhiteSpace(WorkspaceMessage);

    /// <summary>Gets a value indicating whether the project has structural validation errors.</summary>
    public bool HasStructuralProjectErrors => ComputeHasStructuralProjectErrors(Project);

    /// <summary>Gets a value indicating whether the project has structural validation errors.</summary>
    bool IParameterizationMutationHost.CanEditWorkspace => CanEdit;

    /// <summary>Gets the workspace gate explanation under the section-binding alias.</summary>
    public string GateMessage => WorkspaceGateMessage;

    /// <summary>Clears the inline workspace message.</summary>
    public void ClearMessage() => SetWorkspaceMessage(null);

    /// <summary>Gets the workspace gate explanation.</summary>
    public string WorkspaceGateMessage
    {
        get
        {
            if (!CanEdit)
            {
                return ProjectEditCoordinator.ReadOnlyMessage;
            }

            if (isCompiling || IsBusy)
            {
                return "A compile or edit is in progress; wait for it to finish.";
            }

            if (HasStructuralProjectErrors)
            {
                return "The project has structural validation errors; delete the offending template(s) or repair the project in Problems before editing.";
            }

            var selected = SelectedTemplate;
            if (selected is not null && IsIncompatible(selected))
            {
                return "This template is incompatible; editing is disabled. Delete it when permitted by Core validation.";
            }

            return string.Empty;
        }
    }

    /// <summary>Gets the compile command.</summary>
    public IAsyncRelayCommand CompileCommand { get; }

    /// <summary>Gets the cancel-compile command.</summary>
    public IRelayCommand CancelCompileCommand { get; }

    /// <summary>Gets the rebase command.</summary>
    public IAsyncRelayCommand RebaseCommand { get; }

    /// <summary>Gets the JSON export command.</summary>
    public IAsyncRelayCommand ExportJsonCommand { get; }

    /// <summary>Gets the JSON import command.</summary>
    public IAsyncRelayCommand ImportJsonCommand { get; }

    /// <summary>Gets the number of cached-bound preflight fast paths taken.</summary>
    internal long DocumentSizeFastPathCount => Interlocked.Read(ref documentSizeFastPathCount);

    /// <summary>Gets the number of exact preflights taken.</summary>
    internal long DocumentSizeExactPreflightCount => Interlocked.Read(ref documentSizeExactPreflightCount);

    /// <summary>Gets the background size-cache task for the latest snapshot.</summary>
    internal Task SizeCacheTask => sizeCacheTask;

    /// <summary>Gets the cached serialized byte length for the current snapshot, if ready.</summary>
    internal long? CachedDocumentBytes =>
        ReferenceEquals(cachedDocumentBytesSnapshot, Project) ? cachedDocumentBytes : null;

    /// <summary>Gets the selected template, if a row is selected.</summary>
    public ParameterizationTemplate? SelectedTemplate =>
        Table.SelectedRow is { } row ? FindTemplate(row.ObjectId) : null;

    /// <summary>Gets the selected templates in table order.</summary>
    public IReadOnlyList<ParameterizationTemplate> SelectedTemplates
    {
        get
        {
            var ids = Table.SelectedRows.Count > 0
                ? Table.SelectedRows.Select(static row => row.ObjectId).ToArray()
                : Table.SelectedRow is { } single ? [single.ObjectId] : [];
            var result = new List<ParameterizationTemplate>(ids.Length);
            foreach (var id in ids)
            {
                if (FindTemplate(id) is { } template)
                {
                    result.Add(template);
                }
            }

            return result;
        }
    }

    /// <summary>Gets a value indicating whether the selected template can be rebased.</summary>
    public bool CanRebaseSelected
    {
        get
        {
            var template = SelectedTemplate;
            return CanEdit &&
                !IsBusy &&
                !isCompiling &&
                !HasStructuralProjectErrors &&
                template is not null &&
                !IsIncompatible(template) &&
                IsCompiled &&
                GetSignatureStatus(template) == ParameterizationSignatureStatus.Stale;
        }
    }

    /// <summary>Gets a value indicating whether JSON export is currently executable.</summary>
    public bool CanExecuteExportJson
    {
        get
        {
            var selected = SelectedTemplates;
            return selected.Count > 0 && selected.All(template => CanExportTemplate(template));
        }
    }

    /// <summary>Gets a value indicating whether JSON import is currently executable.</summary>
    public bool CanImportJson => CanEdit && !IsBusy && !isCompiling && !HasStructuralProjectErrors;

    /// <summary>Gets a value indicating whether the session can add a template.</summary>
    protected override bool CanAdd =>
        CanEdit && !IsBusy && !isCompiling && !HasStructuralProjectErrors && IsModelSnapshotValid(Project);

    /// <summary>Gets a value indicating whether the selected templates can be duplicated.</summary>
    protected override bool CanDuplicateSelection
    {
        get
        {
            var selected = SelectedTemplates;
            return CanEdit &&
                !IsBusy &&
                !isCompiling &&
                !HasStructuralProjectErrors &&
                selected.Count > 0 &&
                selected.All(template => !IsIncompatible(template));
        }
    }

    /// <summary>Finds one template by stable id in the current project.</summary>
    /// <param name="templateId">The template identifier.</param>
    /// <returns>The template, or null.</returns>
    public ParameterizationTemplate? FindTemplate(Guid templateId)
    {
        var id = ParameterizationId.Create(templateId);
        var templates = Project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : Project.Parameterizations;
        return templates.FirstOrDefault(candidate => candidate is not null && candidate.Id == id);
    }

    /// <summary>Finds one template by stable id in the current project.</summary>
    /// <param name="templateId">The template identifier.</param>
    /// <returns>The template, or null.</returns>
    public ParameterizationTemplate? FindTemplate(ParameterizationId templateId) => FindTemplate(templateId.Value);

    /// <summary>Gets the retained rebase diagnostic for one template.</summary>
    /// <param name="templateId">The template id.</param>
    /// <returns>The retained diagnostics, or an empty array.</returns>
    public ImmutableArray<Diagnostic> GetRetainedRebaseDiagnostics(ParameterizationId templateId) =>
        retainedRebaseDiagnostics.TryGetValue(templateId, out var diagnostics) ? diagnostics : [];

    /// <summary>Gets the session-local modified timestamp for a template.</summary>
    /// <param name="templateId">The template id.</param>
    /// <param name="modifiedUtc">The timestamp when present.</param>
    /// <returns><see langword="true"/> when a session edit exists.</returns>
    public bool TryGetSessionModified(ParameterizationId templateId, out DateTimeOffset modifiedUtc) =>
        sessionModified.TryGetValue(templateId, out modifiedUtc);

    /// <summary>Gets the signature status of one template.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The status.</returns>
    public ParameterizationSignatureStatus GetSignatureStatus(ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (IsIncompatible(template))
        {
            return ParameterizationSignatureStatus.Incompatible;
        }

        if (!IsCompiled)
        {
            return ParameterizationSignatureStatus.Unknown;
        }

        return string.Equals(template.ModelSignature, CompiledModelSignature, StringComparison.Ordinal)
            ? ParameterizationSignatureStatus.Current
            : ParameterizationSignatureStatus.Stale;
    }

    /// <summary>Gets the status tone for a signature status.</summary>
    /// <param name="status">The signature status.</param>
    /// <returns>The cell tone.</returns>
    public static ModelCellTone ToneFor(ParameterizationSignatureStatus status) => status switch
    {
        ParameterizationSignatureStatus.Current => ModelCellTone.Success,
        ParameterizationSignatureStatus.Stale => ModelCellTone.Warning,
        ParameterizationSignatureStatus.Incompatible => ModelCellTone.Error,
        _ => ModelCellTone.Neutral,
    };

    /// <summary>Gets the display text for a signature status.</summary>
    /// <param name="status">The signature status.</param>
    /// <returns>The text.</returns>
    public static string TextFor(ParameterizationSignatureStatus status) => status switch
    {
        ParameterizationSignatureStatus.Current => "Current",
        ParameterizationSignatureStatus.Stale => "Stale",
        ParameterizationSignatureStatus.Incompatible => "Incompatible",
        _ => "Unknown",
    };

    /// <inheritdoc />
    public bool IsIncompatible(ParameterizationTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (GetStructuralDiagnostics(template).Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.ModelSignature))
        {
            return true;
        }

        if (template.ModelSignature.Length != 64)
        {
            return true;
        }

        foreach (var character in template.ModelSignature)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool CanEditTemplate(ParameterizationTemplate? template) =>
        CanEdit &&
        template is not null &&
        !HasStructuralProjectErrors &&
        !IsIncompatible(template) &&
        FindTemplate(template.Id) is not null;

    /// <inheritdoc />
    public bool CanRepairTemplate(ParameterizationTemplate? template) =>
        CanEdit &&
        template is not null &&
        FindTemplate(template.Id) is not null &&
        !IsBuildReferenced(template.Id);

    /// <summary>Determines whether one template is referenced by any build template.</summary>
    /// <param name="templateId">The template identifier.</param>
    /// <returns><see langword="true"/> when a build template references it.</returns>
    public bool IsBuildReferenced(ParameterizationId templateId)
    {
        var buildTemplates = Project.BuildTemplates.IsDefault
            ? ImmutableArray<BuildTemplate>.Empty
            : Project.BuildTemplates;
        return buildTemplates.Any(candidate => candidate is not null && candidate.ParameterizationId == templateId);
    }

    /// <summary>Gets the names of build templates referencing one parameterization template.</summary>
    /// <param name="templateId">The template identifier.</param>
    /// <returns>The referencing build-template names.</returns>
    public IReadOnlyList<string> BuildTemplateNamesFor(ParameterizationId templateId)
    {
        var buildTemplates = Project.BuildTemplates.IsDefault
            ? ImmutableArray<BuildTemplate>.Empty
            : Project.BuildTemplates;
        return buildTemplates
            .Where(candidate => candidate is not null && candidate.ParameterizationId == templateId)
            .Select(static candidate => candidate.Name)
            .ToArray();
    }

    /// <inheritdoc />
    public bool CanExportTemplate(ParameterizationTemplate? template) =>
        template is not null &&
        FindTemplate(template.Id) is not null &&
        !IsIncompatible(template);

    /// <summary>Gets the structural diagnostics of one template (cached by reference).</summary>
    internal ImmutableArray<Diagnostic> GetStructuralDiagnostics(ParameterizationTemplate template)
    {
        if (!structuralDiagnostics.TryGetValue(template, out var diagnostics))
        {
            diagnostics = ProjectValidator.ValidateTemplate(template);
            structuralDiagnostics[template] = diagnostics;
        }

        return diagnostics;
    }

    /// <summary>Gets the project-level diagnostics (cached by snapshot).</summary>
    internal ImmutableArray<Diagnostic> GetProjectDiagnostics(ProjectModel project)
    {
        if (!ReferenceEquals(projectDiagnosticsSnapshot, project))
        {
            projectDiagnosticsSnapshot = project;
            projectDiagnosticsCache = ProjectValidator.Validate(project);
        }

        return projectDiagnosticsCache;
    }

    /// <summary>Gets the summary for one template against the current compiled session.</summary>
    internal ParameterizationSummary? GetSummary(ParameterizationTemplate template)
    {
        if (!IsCompiled || compilation is not { IsSuccess: true } active || modelChanged)
        {
            return null;
        }

        if (summaryCache.TryGetValue(template, out var entry) &&
            ReferenceEquals(entry.Project, Project) &&
            ReferenceEquals(entry.Compilation, active) &&
            ReferenceEquals(entry.Template, template))
        {
            return entry.Summary;
        }

        try
        {
            var summary = source.DescribeSummary(Project, active, template);
            summaryCache[template] = new TemplateSummaryCacheEntry(Project, active, template, summary);
            return summary;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Applies one inline workspace message.</summary>
    /// <param name="message">The message, or null.</param>
    public void SetWorkspaceMessage(string? message)
    {
        WorkspaceMessage = message;
        OnPropertyChanged(nameof(Message));
    }

    /// <summary>Formats a diagnostic list as inline text.</summary>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <returns>The text.</returns>
    public static string FormatDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(
            Environment.NewLine,
            diagnostics.Select(static diagnostic => diagnostic.Path is null
                ? $"{diagnostic.Code}: {diagnostic.Message}"
                : $"{diagnostic.Code}: {diagnostic.Message} ({diagnostic.Path})"));

    /// <summary>Replaces a template in a candidate project snapshot.</summary>
    internal static ProjectModel ReplaceTemplate(ProjectModel project, ParameterizationTemplate template)
    {
        var templates = project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : project.Parameterizations;
        var builder = templates.ToBuilder();
        for (var index = 0; index < builder.Count; index++)
        {
            if (builder[index] is { } current && current.Id == template.Id)
            {
                builder[index] = template;
                return project with { Parameterizations = builder.ToImmutable() };
            }
        }

        return project;
    }

    /// <summary>Appends templates to a candidate project snapshot.</summary>
    internal static ProjectModel AppendTemplates(
        ProjectModel project,
        IEnumerable<ParameterizationTemplate> templates)
    {
        var existing = project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : project.Parameterizations;
        return project with { Parameterizations = [.. existing, .. templates] };
    }

    protected override ImmutableArray<ModelTableRow> BuildRows(ProjectModel project)
    {
        if (source is null || hasher is null)
        {
            return [];
        }

        InvalidateIfModelChanged(project);
        var rows = ImmutableArray.CreateBuilder<ModelTableRow>();
        var templates = project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : project.Parameterizations;
        foreach (var template in templates)
        {
            if (template is null)
            {
                continue;
            }

            rows.Add(BuildTemplateRow(project, template));
        }

        return rows.ToImmutable();
    }

    private ModelTableRow BuildTemplateRow(ProjectModel project, ParameterizationTemplate template)
    {
        var status = GetSignatureStatus(template);
        var statusText = TextFor(status);
        var createdText = template.CreatedUtc.ToUniversalTime()
            .ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
        var createdSort = (double)template.CreatedUtc.UtcDateTime.Ticks;

        ModelTableCell modifiedCell;
        if (sessionModified.TryGetValue(template.Id, out var modified))
        {
            var text = modified.ToUniversalTime()
                .ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
            modifiedCell = ModelTableCell.OfNumber((double)modified.UtcDateTime.Ticks, text);
        }
        else
        {
            modifiedCell = ModelTableCell.OfNumber(0d, "—") with { IsAbsent = true };
        }

        ModelTableCell completenessCell;
        var summary = status == ParameterizationSignatureStatus.Current ? GetSummary(template) : null;
        if (summary is not null)
        {
            var required = summary.RequiredSlotCount;
            var set = summary.SetValueCount;
            var ratio = required == 0 ? 1d : set / (double)required;
            var percent = Math.Round(ratio * 100d, MidpointRounding.AwayFromZero);
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"{set}/{required} ({percent:0}%)");
            completenessCell = ModelTableCell.OfNumber(ratio, text);
        }
        else
        {
            completenessCell = ModelTableCell.OfNumber(0d, "—") with { IsAbsent = true };
        }

        var usageCount = UsageCountFor(project, template);
        var signatureCell = ModelTableCell.OfText(statusText) with { Tone = ToneFor(status) };
        var severity = SeverityFor(project, template, status);
        return new ModelTableRow(
            template.Id.Value,
            [
                ModelTableCell.OfText(template.Name),
                signatureCell,
                ModelTableCell.OfNumber(createdSort, createdText),
                modifiedCell,
                completenessCell,
                ModelTableCell.OfNumber(usageCount),
            ],
            severity,
            severity == ModelRowSeverity.None ? string.Empty : severity.ToString())
        {
            SearchText = template.Id.Value.ToString("D", CultureInfo.InvariantCulture),
        };
    }

    private static int UsageCountFor(ProjectModel project, ParameterizationTemplate template)
    {
        var buildTemplates = project.BuildTemplates.IsDefault
            ? ImmutableArray<BuildTemplate>.Empty
            : project.BuildTemplates;
        return buildTemplates.Count(candidate =>
            candidate is not null && candidate.ParameterizationId == template.Id);
    }

    private ModelRowSeverity SeverityFor(
        ProjectModel project,
        ParameterizationTemplate template,
        ParameterizationSignatureStatus status)
    {
        if (status == ParameterizationSignatureStatus.Incompatible)
        {
            return ModelRowSeverity.Error;
        }

        var projectDiagnostics = GetProjectDiagnostics(project).Where(diagnostic =>
            diagnostic.Path is { } path &&
            string.Equals(path.Domain, ModelEditorDomains.Parameterization, StringComparison.Ordinal) &&
            path.ObjectId == template.Id.Value);
        var hasError = false;
        var hasWarning = false;
        foreach (var diagnostic in projectDiagnostics)
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                hasError = true;
            }
            else if (diagnostic.Severity == DiagnosticSeverity.Warning)
            {
                hasWarning = true;
            }
        }

        if (hasError || GetStructuralDiagnostics(template).Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return ModelRowSeverity.Error;
        }

        if (hasWarning || status == ParameterizationSignatureStatus.Stale)
        {
            return ModelRowSeverity.Warning;
        }

        return ModelRowSeverity.None;
    }

    protected override ModelDetailViewModel? CreateDetail(ProjectModel project, Guid objectId) =>
        FindTemplate(objectId) is null
            ? null
            : new ParameterizationTemplateDetailViewModel(this, objectId);

    protected override bool IsValueChanged(ProjectModel previous, ProjectModel current, Guid objectId) => false;

    protected override bool IsReadOnlyObject(Guid objectId) => false;

    protected override void RefreshOptions(ProjectModel project)
    {
        InvalidateIfModelChanged(project);
        OnPropertyChanged(nameof(IsCompiled));
        OnPropertyChanged(nameof(IsCompileNeeded));
        OnPropertyChanged(nameof(CompiledModelSignature));
        OnPropertyChanged(nameof(CompileDiagnostics));
        OnPropertyChanged(nameof(ModelChangedBannerVisible));
        OnPropertyChanged(nameof(ModelChangedBannerText));
        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(SelectedTemplates));
        OnPropertyChanged(nameof(CanRebaseSelected));
        OnPropertyChanged(nameof(CanExecuteExportJson));
        OnPropertyChanged(nameof(CanImportJson));
        OnPropertyChanged(nameof(HasStructuralProjectErrors));
        OnPropertyChanged(nameof(WorkspaceGateMessage));
        OnPropertyChanged(nameof(GateMessage));
        AddCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        RebaseCommand.NotifyCanExecuteChanged();
        ExportJsonCommand.NotifyCanExecuteChanged();
        ImportJsonCommand.NotifyCanExecuteChanged();
    }

    protected override IReadOnlyList<string> GetInspectorDetails(ModelTableRow row)
    {
        if (FindTemplate(row.ObjectId) is not { } template)
        {
            return [];
        }

        var status = GetSignatureStatus(template);
        var buildTemplates = Project.BuildTemplates.IsDefault
            ? ImmutableArray<BuildTemplate>.Empty
            : Project.BuildTemplates;
        var usageNames = buildTemplates
            .Where(candidate => candidate is not null && candidate.ParameterizationId == template.Id)
            .Select(static candidate => candidate.Name)
            .ToArray();
        var details = new List<string>
        {
            $"Template ID: {template.Id.Value:D}",
            $"Signature status: {TextFor(status)}",
            $"Template signature: {template.ModelSignature}",
            $"Compiled signature: {CompiledModelSignature ?? "not compiled"}",
            $"Created (UTC): {template.CreatedUtc.ToUniversalTime():yyyy-MM-dd HH:mm:ss}",
            $"Modified (session, not persisted): {(sessionModified.TryGetValue(template.Id, out var modified) ? modified.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) : "—")}",
            $"Build-template usage: {(usageNames.Length == 0 ? "none" : string.Join(", ", usageNames))} ({usageNames.Length})",
        };
        if (GetSummary(template) is { } summary)
        {
            details.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Completeness: {summary.SetValueCount}/{summary.RequiredSlotCount} required required values ({summary.UnsetValueCount} unset, {summary.NonDefaultValueCount} non-default)"));
        }
        else
        {
            details.Add("Completeness: unavailable until compiled and Current");
        }

        var report = (Detail as ParameterizationTemplateDetailViewModel)?.CurrentReport;
        details.Add(report is null
            ? "Chiral linkage: —"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Chiral linkage: {report.ChiralPairTableCount} chiral pair table(s), {report.ChiralLinkageConflictCount} conflict(s)"));
        if (Detail is ParameterizationTemplateDetailViewModel detail)
        {
            details.AddRange(detail.GetInspectorLines());
        }

        return details;
    }

    protected override IReadOnlyList<string> GetInspectorDetails()
    {
        var templates = Project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : Project.Parameterizations;
        return
        [
            $"Parameterization templates: {templates.Count(static template => template is not null)}",
            $"Compiled model: {(IsCompiled ? CompiledModelSignature ?? "compiled" : modelChanged ? "model changed; compile required" : "not compiled")}",
            $"Document size limit: {MaxDocumentBytes} bytes",
        ];
    }

    protected override bool ShouldReload(ProjectChangedEventArgs args) => true;

    protected override void OnDisposed()
    {
        Table.PropertyChanged -= OnWorkspaceTablePropertyChanged;
        disposed = true;
        compileCts?.Cancel();
        compileCts?.Dispose();
        compileCts = null;
        sizeCacheCts?.Cancel();
        sizeCacheCts?.Dispose();
        sizeCacheCts = null;
        base.OnDisposed();
    }

    /// <summary>Checks a candidate template edit against the document-size bound/preflight without committing.</summary>
    /// <param name="project">The current project snapshot.</param>
    /// <param name="template">The candidate template.</param>
    /// <param name="upperBoundDelta">A conservative upper bound of serialized byte growth.</param>
    /// <returns>The size diagnostics (empty when within the cap).</returns>
    public ImmutableArray<Diagnostic> Preflight(
        ProjectModel project,
        ParameterizationTemplate template,
        long upperBoundDelta)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        if (ReferenceEquals(project, Project) && TryCachedBoundFastPath(upperBoundDelta, out _))
        {
            return ImmutableArray<Diagnostic>.Empty;
        }

        return RunExactSizePreflight(ReplaceTemplate(project, template), template.Id);
    }

    private void OnWorkspaceTablePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ModelTableViewModel.SelectedRow) &&
            args.PropertyName != nameof(ModelTableViewModel.SelectedRows))
        {
            return;
        }

        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(SelectedTemplates));
        OnPropertyChanged(nameof(CanRebaseSelected));
        OnPropertyChanged(nameof(CanExecuteExportJson));
        RebaseCommand.NotifyCanExecuteChanged();
        ExportJsonCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
    }

    private bool ComputeHasStructuralProjectErrors(ProjectModel project)
    {
        if (!ReferenceEquals(structuralErrorSnapshot, project))
        {
            structuralErrorSnapshot = project;
            hasStructuralProjectErrorsCache = GetProjectDiagnostics(project)
                .Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

        return hasStructuralProjectErrorsCache;
    }

    private bool IsModelSnapshotValid(ProjectModel project)
    {
        if (!ReferenceEquals(modelSnapshotValiditySnapshot, project))
        {
            modelSnapshotValiditySnapshot = project;
            var snapshot = project with
            {
                Parameterizations = [],
                JobTemplates = [],
                BuildTemplates = [],
            };
            modelSnapshotValidCache = !ProjectValidationService.Validate(snapshot)
                .Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

        return modelSnapshotValidCache;
    }

    private sealed record TemplateSummaryCacheEntry(
        ProjectModel Project,
        ParameterizationWorkspaceCompilation Compilation,
        ParameterizationTemplate Template,
        ParameterizationSummary Summary);
}
