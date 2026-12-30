// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

internal sealed partial class ParameterizationWorkspaceEditorViewModel
{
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
        UpdateEmptyStatePanel();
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
            ? "Chiral/symmetric linkage: —"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Chiral/symmetric linkage: {report.ChiralPairTableCount} chiral pair table(s), {report.ChiralLinkageConflictCount} mirrored conflict(s)"));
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
        operationCts?.Cancel();
        operationCts?.Dispose();
        operationCts = null;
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
        UpdateEmptyStatePanel();
        RebaseCommand.NotifyCanExecuteChanged();
        ExportJsonCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
    }

    private void UpdateEmptyStatePanel()
    {
        if (Detail is null)
        {
            if (AuxiliaryPanel is ParameterizationWorkspaceEmptyStateViewModel state)
            {
                state.Refresh();
            }
            else
            {
                AuxiliaryPanel = new ParameterizationWorkspaceEmptyStateViewModel(this);
            }

            return;
        }

        if (AuxiliaryPanel is ParameterizationWorkspaceEmptyStateViewModel)
        {
            AuxiliaryPanel = null;
        }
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

/// <summary>
/// The empty/no-selection workspace card: keeps the compile action and status reachable without a selected template.
/// </summary>
internal sealed partial class ParameterizationWorkspaceEmptyStateViewModel : ObservableObject
{
    /// <summary>
    /// Initializes the empty-state card.
    /// </summary>
    /// <param name="workspace">The owning workspace editor.</param>
    public ParameterizationWorkspaceEmptyStateViewModel(ParameterizationWorkspaceEditorViewModel workspace)
    {
        Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
    }

    /// <summary>Gets the owning workspace editor.</summary>
    public ParameterizationWorkspaceEditorViewModel Workspace { get; }

    /// <summary>Gets the next-action message.</summary>
    public string Message => Workspace.Table.TotalCount == 0
        ? "No parameterization templates yet — compile the model and create a template, or open a parameterization sample."
        : "Select a parameterization template to inspect its values, or compile the model.";

    /// <summary>Refreshes the next-action message after the table changes.</summary>
    public void Refresh() => OnPropertyChanged(nameof(Message));
}
