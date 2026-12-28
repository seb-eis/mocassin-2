// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Editors.Parameterization.Signatures;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    private readonly object defaultMarkerGate = new();
    private Guid? defaultBuildTemplateId;
    private Task defaultMarkerPersistence = Task.CompletedTask;
    private string editorMessage = string.Empty;
    private bool programmaticSelectionChange;

    /// <summary>Gets the app-local default build-template marker, or null.</summary>
    public Guid? DefaultBuildTemplateId => defaultBuildTemplateId;

    /// <summary>Gets the ordered background persistence chain for the app-local default marker (test seam).</summary>
    internal Task PendingDefaultMarkerPersistence
    {
        get
        {
            lock (defaultMarkerGate)
            {
                return defaultMarkerPersistence;
            }
        }
    }

    public string EditorMessage
    {
        get => editorMessage;
        private set
        {
            if (SetProperty(ref editorMessage, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasEditorMessage));
            }
        }
    }

    public bool HasEditorMessage => !string.IsNullOrWhiteSpace(EditorMessage);

    public string EmptyStateMessage => Descriptor.EmptyMessage;

    public bool IsEmpty => BuildEditBuilder.Templates(CurrentProject).Length == 0;

    public BuildTemplate? SelectedTemplate =>
        Table.SelectedRow is { } row ? FindCurrentTemplate(row.ObjectId) : null;

    public bool IsNoSelectionVisible => Detail is null;

    public bool IsNewTemplateForm => BuildDetail is { IsNewDetail: true };

    public string DefaultTemplateName =>
        defaultBuildTemplateId is { } id && FindCurrentTemplate(id) is { } template
            ? template.Name
            : "(none)";

    public string NoSelectionText
    {
        get
        {
            if (IsEmpty)
            {
                return EmptyStateMessage;
            }

            var templates = BuildEditBuilder.Templates(CurrentProject);
            return $"No selection: {templates.Length} build template(s). {DiagnosticSummary.SummaryText}";
        }
    }

    /// <summary>Determines whether a build template is the app-local default.</summary>
    public bool IsDefaultTemplate(BuildTemplateId id) => defaultBuildTemplateId == id.Value;

    /// <summary>Determines whether a build template id is the app-local default.</summary>
    public bool IsDefaultTemplate(Guid id) => defaultBuildTemplateId == id;

    /// <summary>
    /// Sets or clears the app-local default marker without a project edit or undo entry and awaits its
    /// background persistence.
    /// </summary>
    /// <param name="templateId">The default build-template id, or null to clear the marker.</param>
    public async Task SetDefaultTemplateAsync(Guid? templateId)
    {
        projectDefaultsSelected = false;
        if (templateId is { } id && FindCurrentTemplate(id) is null)
        {
            return;
        }

        if (defaultBuildTemplateId == templateId)
        {
            return;
        }

        var previousDefault = defaultBuildTemplateId;
        defaultBuildTemplateId = templateId;
        var persistence = PersistDefaultMarkerAsync(templateId);
        NotifyDefaultChanged();
        if (previousDefault != defaultBuildTemplateId)
        {
            OnEffectiveSelectionChanged();
        }

        await persistence.ConfigureAwait(true);
    }

    /// <summary>Opens the uncommitted new-template form with optional shortcut prefills.</summary>
    public void OpenNewTemplateForm(JobTemplateId? prefilledJobTemplate, ParameterizationId? prefilledParameterization)
    {
        EditorMessage = string.Empty;
        if (IsRecoveryMode || HasRecoveryIdentityBlocker)
        {
            EditorMessage = HasRecoveryIdentityBlocker
                ? "Project-level duplicate build-template identifiers or null entries are view-only; repair the project JSON."
                : "Recovery mode: adding a whole template is disabled; repair or remove existing templates first.";
            return;
        }

        var project = CurrentProject;
        var name = BuildEditBuilder.NextUniqueName(
            BuildEditBuilder.Templates(project).Select(static template => template.Name),
            "Build template");
        var output = BuildEditBuilder.NextNewOutputStem(project, Session.Path);
        var jobs = BuildEditBuilder.JobTemplates(project);
        var parameters = BuildEditBuilder.Parameterizations(project);
        JobTemplateId? selectedJob = prefilledJobTemplate
            ?? (jobs.Length > 0 ? jobs[0].Id : null);
        var selectedParameterization = prefilledParameterization
            ?? (parameters.Length == 1 ? parameters[0].Id : null);
        var detail = new BuildTemplateDetailViewModel(
            this,
            BuildTemplateId.New(),
            isNew: true,
            selectedJob,
            selectedParameterization,
            name,
            output);
        programmaticSelectionChange = true;
        try
        {
            Table.UpdateSelection([]);
            ShowDetail(detail);
        }
        finally
        {
            programmaticSelectionChange = false;
        }

        SelectSection(BuildWorkspaceSection.BuildTemplate);
        OnTemplateSelectionChanged(allowPreflightSchedule: true);
    }

    /// <summary>
    /// Refreshes after a template add/update commit or recovery stage.
    /// </summary>
    internal void AfterTemplateCommitted(Guid objectId, bool isNew)
    {
        if (isNew
            && defaultBuildTemplateId is null
            && BuildEditBuilder.Templates(Project).Length == 1)
        {
            defaultBuildTemplateId = objectId;
            _ = PersistDefaultMarkerAsync(objectId);
        }

        NotifyDefaultChanged();
        programmaticSelectionChange = true;
        try
        {
            RefreshRowsPreserving(objectId);
            RequestSelection(objectId);
        }
        finally
        {
            programmaticSelectionChange = false;
        }

        if (isNew && FindCurrentTemplate(objectId) is { } committed)
        {
            ShowDetail(new BuildTemplateDetailViewModel(this, committed.Id, isNew: false));
        }
        else
        {
            BuildDetail?.RefreshFromWorkspace();
        }

        OnTemplateSelectionChanged(allowPreflightSchedule: false);
    }

    internal void AfterOverlayStaged(Guid? selectId)
    {
        AfterRecoveryOverlayChanged(selectId);
    }

    private ImmutableArray<ModelTableRow> BuildRowsFor(ProjectModel project)
    {
        var builder = ImmutableArray.CreateBuilder<ModelTableRow>();
        var diagnostics = MergeDiagnostics(project, Session).Sorted;
        foreach (var template in BuildEditBuilder.Templates(project))
        {
            var jobTemplates = BuildEditBuilder.JobTemplates(project);
            var job = jobTemplates.FirstOrDefault(candidate => candidate.Id == template.JobTemplateId);
            var parameters = BuildEditBuilder.Parameterizations(project);
            var parameterization = parameters.FirstOrDefault(candidate => candidate.Id == template.ParameterizationId);
            var jobText = job?.Name ?? string.Create(CultureInfo.InvariantCulture, $"(missing) {template.JobTemplateId.Value:D}");
            var parameterizationText = parameterization?.Name
                ?? string.Create(CultureInfo.InvariantCulture, $"(missing) {template.ParameterizationId.Value:D}");
            var signature = parameterization is null
                ? ParameterizationSignatureStatus.Unknown
                : ParameterizationSignatureStatusClassifier.Classify(
                    parameterization,
                    compilation is { IsSuccess: true } && !modelChangedBannerVisible,
                    compilation?.ModelSignature);
            var signatureText = SignatureText(signature);
            var signatureTone = SignatureTone(signature);
            var severity = SeverityFor(diagnostics, template.Id.Value);
            var rowSeverity = severity == "Error"
                ? ModelRowSeverity.Error
                : severity == "Warning" ? ModelRowSeverity.Warning : ModelRowSeverity.None;
            var isDefault = defaultBuildTemplateId == template.Id.Value;
            var nameCell = string.IsNullOrWhiteSpace(template.Name)
                ? new ModelTableCell("(empty)")
                : ModelTableCell.OfText(template.Name);
            var jobCell = job is null
                ? ModelTableCell.OfText(jobText) with { Tone = ModelCellTone.Error }
                : ModelTableCell.OfText(jobText);
            var parameterizationCell = parameterization is null
                ? ModelTableCell.OfText(parameterizationText) with { Tone = ModelCellTone.Error }
                : ModelTableCell.OfText(parameterizationText);
            var outputCell = string.IsNullOrWhiteSpace(template.OutputName)
                ? ModelTableCell.OfText("(empty)") with { Tone = ModelCellTone.Error }
                : ModelTableCell.OfText(BuildEditBuilder.OutputStem(template.OutputName));
            builder.Add(new ModelTableRow(
                template.Id.Value,
                [
                    nameCell,
                    ModelTableCell.OfText(isDefault ? "Default" : string.Empty),
                    jobCell,
                    parameterizationCell,
                    outputCell,
                    new ModelTableCell(signatureText) { Tone = signatureTone },
                    new ModelTableCell(severity) { Tone = severity switch { "Error" => ModelCellTone.Error, "Warning" => ModelCellTone.Warning, _ => ModelCellTone.None } },
                ],
                rowSeverity,
                severity == "None" ? string.Empty : severity)
            {
                SearchText = template.Id.Value.ToString("D", CultureInfo.InvariantCulture),
            });
        }

        return builder.ToImmutable();
    }

    private static string SeverityFor(ImmutableArray<Diagnostic> diagnostics, Guid id)
    {
        var relevant = diagnostics.Where(diagnostic =>
            diagnostic.Path is not null &&
            string.Equals(diagnostic.Path.Domain, ModelEditorDomains.BuildTemplate, StringComparison.Ordinal) &&
            diagnostic.Path.ObjectId == id).ToArray();
        if (relevant.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return "Error";
        }

        return relevant.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning) ? "Warning" : "None";
    }

    internal string SignatureTextFor(BuildTemplate template)
    {
        var parameterization = BuildEditBuilder.Parameterizations(CurrentProject)
            .FirstOrDefault(candidate => candidate.Id == template.ParameterizationId);
        if (parameterization is null)
        {
            return "Unknown";
        }

        var status = ParameterizationSignatureStatusClassifier.Classify(
            parameterization,
            compilation is { IsSuccess: true } && !modelChangedBannerVisible,
            compilation?.ModelSignature);
        return SignatureText(status);
    }

    private static string SignatureText(ParameterizationSignatureStatus status) => status switch
    {
        ParameterizationSignatureStatus.Current => "Current",
        ParameterizationSignatureStatus.Stale => "Stale",
        ParameterizationSignatureStatus.Incompatible => "Incompatible",
        _ => "Unknown",
    };

    private static ModelCellTone SignatureTone(ParameterizationSignatureStatus status) => status switch
    {
        ParameterizationSignatureStatus.Current => ModelCellTone.Success,
        ParameterizationSignatureStatus.Stale => ModelCellTone.Warning,
        ParameterizationSignatureStatus.Incompatible => ModelCellTone.Error,
        _ => ModelCellTone.Neutral,
    };

    private Task PersistDefaultMarkerAsync(Guid? templateId)
    {
        var projectId = Session.Id;
        var projectPath = Session.Path;
        var lastUsedUtc = clock.GetUtcNow();
        Task next;
        lock (defaultMarkerGate)
        {
            var previous = defaultMarkerPersistence;
            next = PersistDefaultMarkerCoreAsync(previous, projectId, projectPath, templateId, lastUsedUtc);
            defaultMarkerPersistence = next;
        }

        return next;
    }

    private async Task PersistDefaultMarkerCoreAsync(
        Task previous,
        Guid projectId,
        string projectPath,
        Guid? templateId,
        DateTimeOffset lastUsedUtc)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or InvalidOperationException
                                              or ArgumentException)
        {
            // A prior persistence failure is reported by its own continuation; keep the ordered chain alive.
        }

        try
        {
            var result = await buildSettings.UpdateDefaultAsync(
                projectId,
                projectPath,
                templateId,
                lastUsedUtc).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                await ReportDefaultMarkerErrorAsync(
                    $"The default build-template preference could not be saved: {result.Message ?? "settings write failed."}")
                    .ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or InvalidOperationException
                                              or ArgumentException)
        {
            await ReportDefaultMarkerErrorAsync(
                $"The default build-template preference could not be saved: {exception.Message}")
                .ConfigureAwait(false);
        }
    }

    private Task ReportDefaultMarkerErrorAsync(string message) =>
        dispatcher.InvokeAsync(
            () =>
            {
                if (!disposed)
                {
                    EditorMessage = message;
                }
            },
            CancellationToken.None);

    private void NotifyDefaultChanged()
    {
        OnPropertyChanged(nameof(DefaultBuildTemplateId));
        OnPropertyChanged(nameof(DefaultTemplateName));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(NoSelectionText));
        OnPropertyChanged(nameof(IsNoSelectionVisible));
        OnPropertyChanged(nameof(IsNewTemplateForm));
        RefreshRowsPreserving(Table.SelectedRow?.ObjectId);
        BuildDetail?.RefreshFromWorkspace();
        NewTemplateCommand.NotifyCanExecuteChanged();
    }

    private void RefreshRowsPreserving(Guid? selectId)
    {
        Table.SetRows(BuildRowsFor(CurrentProject), selectId ?? Table.SelectedRow?.ObjectId);
    }

    private void OnTemplateSelectionChanged(bool allowPreflightSchedule = true)
    {
        if (allowPreflightSchedule && Table.SelectedRow is not null)
        {
            projectDefaultsSelected = false;
        }

        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(IsNoSelectionVisible));
        OnPropertyChanged(nameof(IsNewTemplateForm));
        OnPropertyChanged(nameof(NoSelectionText));
        OnPropertyChanged(nameof(SelectedTemplateId));
        BuildDetail?.RefreshFromWorkspace();
        if (allowPreflightSchedule && !programmaticSelectionChange)
        {
            OnEffectiveSelectionChanged();
        }
        else
        {
            RefreshEffectiveSelectionCore(allowPreflightSchedule: false);
        }

        UpdateTargetPathState();
        NotifyBuildCommands();
    }

    /// <summary>Gets the raw selected template id, if any.</summary>
    public Guid? SelectedTemplateId => Table.SelectedRow?.ObjectId;
}
