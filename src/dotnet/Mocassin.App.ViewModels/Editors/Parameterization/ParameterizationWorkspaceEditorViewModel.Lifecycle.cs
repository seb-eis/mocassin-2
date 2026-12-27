// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Packages.Parameterization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Parameters: no. This file owns template lifecycle, JSON fragment exchange, rebase entry, and template commits.
/// </summary>
internal sealed partial class ParameterizationWorkspaceEditorViewModel
{
    /// <inheritdoc />
    protected override void AddCore()
    {
        if (!CanAdd)
        {
            SetWorkspaceMessage(AddGateMessage());
            return;
        }

        var snapshot = Project;
        if (!IsModelSnapshotValid(snapshot))
        {
            SetWorkspaceMessage("The model has structural validation errors; fix them before creating a template.");
            return;
        }

        var names = ExistingNames(snapshot);
        var name = UniqueName("Parameters", names);
        var now = clock.GetUtcNow().ToUniversalTime();
        var options = new ParameterizationTemplateOptions
        {
            Name = name,
            Id = ParameterizationId.Create(Uuid7.NewGuid(now)),
            CreatedUtc = now,
        };
        ParameterizationWorkspaceCreationResult created;
        try
        {
            created = source.CreateTemplate(snapshot, options);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetWorkspaceMessage(exception.Message);
            return;
        }

        if (created.Template is not { } template)
        {
            var errors = created.Diagnostics.IsDefaultOrEmpty
                ? []
                : created.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            SetWorkspaceMessage(errors.Length == 0
                ? "The parameterization template could not be created."
                : FormatDiagnostics(errors));
            return;
        }

        if (created.Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            SetWorkspaceMessage(FormatDiagnostics(created.Diagnostics));
            return;
        }

        var candidate = AppendTemplates(snapshot, [template]);
        var sizeDiagnostics = RunExactSizePreflight(candidate, template.Id);
        if (HasErrors(sizeDiagnostics, out var sizeMessage))
        {
            SetWorkspaceMessage(sizeMessage);
            return;
        }

        EditApplyResult result;
        isOwnEditCommit = true;
        try
        {
            result = Coordinator.Apply(
                "Add parameterization template",
                (editor, project) => editor.AddParameterizationTemplate(project, template));
        }
        finally
        {
            isOwnEditCommit = false;
        }

        if (result.Outcome != EditApplyOutcome.Applied)
        {
            SetWorkspaceMessage(RejectionText(result, "The parameterization template could not be added."));
            return;
        }

        if (created.Compilation.IsSuccess)
        {
            compilation = created.Compilation;
            modelChanged = false;
            summaryCache.Clear();
            CompileStatusText = "Compiled.";
            CompileDiagnosticsText = string.Empty;
            RefreshAfterCompiledStateChange();
        }

        SetWorkspaceMessage(null);
        if (result.HasChange)
        {
            RequestSelection(template.Id.Value);
        }
    }

    private string AddGateMessage()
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
            return "The project has structural validation errors; delete the offending template(s) or repair the project in Problems before adding a template.";
        }

        if (!IsModelSnapshotValid(Project))
        {
            return "The model has structural validation errors; fix them before creating a template.";
        }

        return "The parameterization template cannot be added now.";
    }

    /// <inheritdoc />
    protected override void DuplicateManyCore(IReadOnlyList<Guid> objectIds)
    {
        if (!CanDuplicateSelection || objectIds.Count == 0)
        {
            SetWorkspaceMessage(WorkspaceGateMessage.Length == 0
                ? "Select a Current, Stale, or Unknown template without structural project errors to duplicate."
                : WorkspaceGateMessage);
            return;
        }

        var snapshot = Project;
        var names = ExistingNames(snapshot);
        var now = clock.GetUtcNow().ToUniversalTime();
        var copies = new List<ParameterizationTemplate>();
        foreach (var objectId in objectIds)
        {
            if (FindTemplate(objectId) is not { } sourceTemplate)
            {
                continue;
            }

            var name = UniqueName($"{sourceTemplate.Name} copy", names);
            var copy = sourceTemplate with
            {
                Id = ParameterizationId.Create(Uuid7.NewGuid(now)),
                Name = name,
                CreatedUtc = now,
            };
            copies.Add(copy);
        }

        if (copies.Count == 0)
        {
            SetWorkspaceMessage("No selected parameterization template exists.");
            return;
        }

        var candidate = AppendTemplates(snapshot, copies);
        var sizeDiagnostics = RunExactSizePreflight(candidate, copies[0].Id);
        if (HasErrors(sizeDiagnostics, out var sizeMessage))
        {
            SetWorkspaceMessage(sizeMessage);
            return;
        }

        var steps = copies.Select(copy =>
            (Func<ProjectEditor, ProjectModel, ProjectEditResult>)((editor, project) =>
                editor.AddParameterizationTemplate(project, copy)));
        EditApplyResult result;
        isOwnEditCommit = true;
        try
        {
            result = Coordinator.Apply(
                "Duplicate parameterization templates",
                BulkEditComposer.Compose(steps));
        }
        finally
        {
            isOwnEditCommit = false;
        }

        if (result.Outcome != EditApplyOutcome.Applied)
        {
            SetWorkspaceMessage(RejectionText(result, "The parameterization templates could not be duplicated."));
            return;
        }

        SetWorkspaceMessage(null);
        if (result.HasChange)
        {
            RequestSelection(copies[0].Id.Value);
        }
    }

    /// <inheritdoc />
    protected override bool RemoveManyCore(IReadOnlyList<Guid> objectIds)
    {
        if (objectIds.Count == 0)
        {
            return false;
        }

        var snapshot = Project;
        var orderedTemplates = (snapshot.Parameterizations.IsDefault
                ? ImmutableArray<ParameterizationTemplate>.Empty
                : snapshot.Parameterizations)
            .Where(static template => template is not null)
            .ToArray();
        var removed = objectIds.ToHashSet();
        var firstRemovedIndex = Array.FindIndex(orderedTemplates, template => removed.Contains(template.Id.Value));
        var nextSelection = orderedTemplates
            .Skip(firstRemovedIndex < 0 ? 0 : firstRemovedIndex + 1)
            .FirstOrDefault(template => !removed.Contains(template.Id.Value))
            ?? orderedTemplates.Take(Math.Max(0, firstRemovedIndex < 0 ? 0 : firstRemovedIndex))
                .LastOrDefault(template => !removed.Contains(template.Id.Value));
        var ids = objectIds.Select(ParameterizationId.Create).ToImmutableArray();
        EditApplyResult result;
        isOwnEditCommit = true;
        try
        {
            result = Coordinator.Apply(
                "Remove parameterization templates",
                (editor, project) => editor.RemoveParameterizationTemplates(project, ids));
        }
        finally
        {
            isOwnEditCommit = false;
        }

        if (result.Outcome != EditApplyOutcome.Applied)
        {
            SetWorkspaceMessage(RejectionText(result, "The parameterization templates could not be removed."));
            return false;
        }

        SetWorkspaceMessage(null);
        if (result.HasChange)
        {
            if (nextSelection is not null)
            {
                RequestSelection(nextSelection.Id.Value);
            }
            else
            {
                Table.UpdateSelection([]);
            }
        }

        return true;
    }

    /// <inheritdoc />
    protected override string FormatBlockedDeleteMessage(IReadOnlyList<ModelUsageEntry> blocking) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"The {Descriptor.ObjectNoun} is used by {blocking.Count} object(s): {string.Join(", ", blocking.Select(static entry => entry.DisplayName))}. Build-template editing and unlinking are deferred to 26C; remove or repair the build template outside the parameterization workspace before deleting this template.");

    /// <inheritdoc />
    public EditApplyResult CommitTemplate(
        ParameterizationTemplate template,
        string description,
        long upperBoundDelta)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (TryGateTemplate(template, out var gateResult))
        {
            return gateResult;
        }

        if (!TryCachedBoundFastPath(upperBoundDelta, out _))
        {
            var candidate = ReplaceTemplate(Project, template);
            var diagnostics = RunExactSizePreflight(candidate, template.Id);
            if (HasErrors(diagnostics, out var message))
            {
                SetWorkspaceMessage(message);
                return Rejected(message, diagnostics);
            }
        }

        return CommitTemplateCore(template, description);
    }

    /// <inheritdoc />
    public EditApplyResult CommitRepair(ParameterizationTemplate template, string description)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (!CanEdit)
        {
            return new EditApplyResult(EditApplyOutcome.ReadOnly, null, ProjectEditCoordinator.ReadOnlyMessage);
        }

        if (IsBuildReferenced(template.Id))
        {
            var blocked = string.Create(
                CultureInfo.InvariantCulture,
                $"This template is referenced by build template(s) {string.Join(", ", BuildTemplateNamesFor(template.Id))}; build-template editing and unlinking are deferred to 26C, so the template cannot be repaired here.");
            SetWorkspaceMessage(blocked);
            return new EditApplyResult(EditApplyOutcome.Rejected, null, blocked);
        }

        var candidate = ReplaceTemplate(Project, template);
        var diagnostics = RunExactSizePreflight(candidate, template.Id);
        if (HasErrors(diagnostics, out var message))
        {
            SetWorkspaceMessage(message);
            return Rejected(message, diagnostics);
        }

        return CommitTemplateCore(template, description);
    }

    /// <inheritdoc />
    public EditApplyResult CommitTemplateExact(ParameterizationTemplate template, string description)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (TryGateTemplate(template, out var gateResult))
        {
            return gateResult;
        }

        var candidate = ReplaceTemplate(Project, template);
        var diagnostics = RunExactSizePreflight(candidate, template.Id);
        if (HasErrors(diagnostics, out var message))
        {
            SetWorkspaceMessage(message);
            return Rejected(message, diagnostics);
        }

        return CommitTemplateCore(template, description);
    }

    /// <inheritdoc />
    public async Task<EditApplyResult> CommitTemplateAsync(
        ParameterizationTemplate template,
        string description,
        bool exactPreflight,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (TryGateTemplate(template, out var gateResult))
        {
            return gateResult;
        }

        if (!exactPreflight)
        {
            return CommitTemplate(template, description, 4096);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = Project;
        var candidate = ReplaceTemplate(snapshot, template);
        ImmutableArray<Diagnostic> diagnostics;
        try
        {
            diagnostics = await RunExactSizePreflightAsync(candidate, template.Id, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            SetWorkspaceMessage("The operation was cancelled.");
            return new EditApplyResult(EditApplyOutcome.Rejected, null, "The operation was cancelled.");
        }

        if (HasErrors(diagnostics, out var message))
        {
            SetWorkspaceMessage(message);
            return Rejected(message, diagnostics);
        }

        if (!ReferenceEquals(Project, snapshot))
        {
            const string changed = "The project changed while validating the edit; retry the operation.";
            SetWorkspaceMessage(changed);
            return new EditApplyResult(EditApplyOutcome.Rejected, null, changed);
        }

        return CommitTemplateCore(template, description);
    }

    private bool TryGateTemplate(ParameterizationTemplate template, out EditApplyResult result)
    {
        if (!CanEdit)
        {
            result = new EditApplyResult(EditApplyOutcome.ReadOnly, null, ProjectEditCoordinator.ReadOnlyMessage);
            return true;
        }

        if (isCompiling || IsBusy)
        {
            const string busy = "A compile or edit is in progress; wait for it to finish.";
            SetWorkspaceMessage(busy);
            result = new EditApplyResult(EditApplyOutcome.Rejected, null, busy);
            return true;
        }

        if (HasStructuralProjectErrors)
        {
            var errors = GetProjectDiagnostics(Project)
                .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            var message = errors.Length == 0
                ? WorkspaceGateMessage
                : FormatDiagnostics(errors);
            SetWorkspaceMessage(message);
            result = Rejected(message, errors);
            return true;
        }

        if (IsIncompatible(template))
        {
            var message = "This template is incompatible; editing is disabled. Delete it when permitted by Core validation.";
            SetWorkspaceMessage(message);
            result = new EditApplyResult(EditApplyOutcome.Rejected, null, message);
            return true;
        }

        result = null!;
        return false;
    }

    private EditApplyResult CommitTemplateCore(ParameterizationTemplate template, string description)
    {
        EditApplyResult result;
        isOwnEditCommit = true;
        try
        {
            result = Coordinator.Apply(
                description,
                (editor, project) => editor.UpdateParameterizationTemplate(project, template));
        }
        finally
        {
            isOwnEditCommit = false;
        }

        if (result.Outcome == EditApplyOutcome.Applied)
        {
            SetWorkspaceMessage(null);
        }
        else
        {
            SetWorkspaceMessage(RejectionText(result, "The template edit was refused."));
        }

        return result;
    }

    private static string RejectionText(EditApplyResult result, string fallback)
    {
        var diagnostics = result.Edit?.Diagnostics;
        if (diagnostics is { IsDefaultOrEmpty: false } value)
        {
            var errors = value
                .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            if (errors.Length > 0)
            {
                return FormatDiagnostics(errors);
            }
        }

        return result.Message ?? fallback;
    }

    private EditApplyResult Rejected(string message, IEnumerable<Diagnostic> diagnostics) =>
        new(
            EditApplyOutcome.Rejected,
            new ProjectEditResult(Project, null, diagnostics.ToImmutableArray()),
            message);

    private static bool HasErrors(IEnumerable<Diagnostic> diagnostics, out string message)
    {
        var errors = diagnostics
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        if (errors.Length == 0)
        {
            message = string.Empty;
            return false;
        }

        message = FormatDiagnostics(errors);
        return true;
    }

    private static HashSet<string> ExistingNames(ProjectModel project)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var templates = project.Parameterizations.IsDefault
            ? ImmutableArray<ParameterizationTemplate>.Empty
            : project.Parameterizations;
        foreach (var template in templates)
        {
            if (template is not null && !string.IsNullOrWhiteSpace(template.Name))
            {
                names.Add(template.Name);
            }
        }

        return names;
    }

    private static string UniqueName(string baseName, HashSet<string> names)
    {
        if (names.Add(baseName))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} {suffix}");
            if (names.Add(candidate))
            {
                return candidate;
            }
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "File-picker and text-file failures become an inline workspace message rather than a crash.")]
    private async Task ExportJsonAsync()
    {
        var selected = SelectedTemplates;
        if (selected.Count == 0)
        {
            SetWorkspaceMessage("Select one or more parameterization templates before exporting.");
            return;
        }

        try
        {
            var exported = source.Export(Project, selected.Select(static template => template.Id).ToImmutableArray());
            if (!exported.IsSuccess)
            {
                SetWorkspaceMessage(exported.Diagnostics.IsDefaultOrEmpty
                    ? "The selected parameterization templates cannot be exported."
                    : FormatDiagnostics(exported.Diagnostics));
                return;
            }

            var safeName = selected.Count == 1 ? SafeName(selected[0].Name) : "parameterizations";
            var path = await storage.PickSaveTextAsync(
                "Export parameterization templates",
                $"{safeName}.mocprj",
                "mocprj");
            if (path is null)
            {
                return;
            }

            await storage.WriteTextAsync(path, exported.Text!);
            SetWorkspaceMessage($"Exported {selected.Count} parameterization template(s) to {FileName(path)}.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SetWorkspaceMessage($"The project fragment could not be written: {exception.Message}");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "File-picker and text-file failures become an inline workspace message rather than a crash.")]
    private async Task ImportJsonAsync()
    {
        if (!CanImportJson)
        {
            SetWorkspaceMessage(WorkspaceGateMessage.Length == 0
                ? "Import is disabled while the project has structural validation errors or is read-only."
                : WorkspaceGateMessage);
            return;
        }

        try
        {
            var path = await storage.PickOpenTextAsync("Import parameterization templates", "mocprj");
            if (path is null)
            {
                return;
            }

            var text = await storage.ReadTextAsync(path);
            var imported = source.Import(text, Project);
            if (!imported.IsSuccess)
            {
                SetWorkspaceMessage(FormatDiagnostics(imported.Diagnostics));
                return;
            }

            var snapshot = Project;
            var candidate = AppendTemplates(snapshot, imported.Templates);
            var sizeDiagnostics = await RunExactSizePreflightAsync(candidate, imported.Templates[0].Id, CancellationToken.None);
            if (HasErrors(sizeDiagnostics, out var sizeMessage))
            {
                SetWorkspaceMessage(sizeMessage);
                return;
            }

            if (!ReferenceEquals(Project, snapshot))
            {
                SetWorkspaceMessage("The project changed while validating the imported templates; retry the import.");
                return;
            }

            var steps = imported.Templates.Select(template =>
                (Func<ProjectEditor, ProjectModel, ProjectEditResult>)((editor, project) =>
                    editor.AddParameterizationTemplate(project, template)));
            EditApplyResult result;
            isOwnEditCommit = true;
            try
            {
                result = Coordinator.Apply(
                    "Import parameterization templates",
                    BulkEditComposer.Compose(steps));
            }
            finally
            {
                isOwnEditCommit = false;
            }

            if (result.Outcome != EditApplyOutcome.Applied)
            {
                SetWorkspaceMessage(result.Message ?? "The imported parameterization templates were refused.");
                return;
            }

            if (result.Edit?.Diagnostics is { IsDefaultOrEmpty: false } acceptedDiagnostics &&
                acceptedDiagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning))
            {
                SetWorkspaceMessage(FormatDiagnostics(
                    acceptedDiagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)));
            }
            else
            {
                SetWorkspaceMessage($"Imported {imported.Templates.Length} parameterization template(s).");
            }

            if (result.HasChange)
            {
                RequestSelection(imported.Templates[0].Id.Value);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SetWorkspaceMessage($"The project fragment could not be read: {exception.Message}");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The dialog boundary failure becomes an inline workspace message rather than a crash.")]
    private async Task RebaseAsync()
    {
        if (!CanRebaseSelected || SelectedTemplate is not { } template || compilation is not { IsSuccess: true } active)
        {
            SetWorkspaceMessage("Rebase requires a compiled model, a structurally valid and signature-valid Stale template, and an editable project without structural errors.");
            return;
        }

        var projectSnapshot = Project;
        var originalSignature = template.ModelSignature;
        var targetSignature = active.ModelSignature!;
        ParameterizationDiff diff;
        try
        {
            diff = source.Diff(projectSnapshot, active, template);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetWorkspaceMessage(exception.Message);
            return;
        }

        var request = new RebaseDialogRequest(
            template.Name,
            originalSignature,
            targetSignature,
            diff,
            options => source.Rebase(projectSnapshot, active, template, options),
            CanConfirm: CanEdit && !HasStructuralProjectErrors && !IsIncompatible(template));
        RebaseDialogResult? confirmed;
        try
        {
            confirmed = await dialogs.ShowRebaseAsync(request);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            SetWorkspaceMessage($"The rebase dialog failed: {exception.Message}");
            return;
        }

        if (confirmed is null)
        {
            return;
        }

        if (!CanEdit ||
            !ReferenceEquals(Project, projectSnapshot) ||
            !ReferenceEquals(compilation, active) ||
            FindTemplate(template.Id) is not { } current ||
            !ReferenceEquals(current, template))
        {
            SetWorkspaceMessage("The project or model changed while the rebase dialog was open. Reopen rebase to continue.");
            return;
        }

        var candidate = ReplaceTemplate(projectSnapshot, confirmed.Preview.Template);
        var sizeDiagnostics = RunExactSizePreflight(candidate, confirmed.Preview.Template.Id);
        if (HasErrors(sizeDiagnostics, out var sizeMessage))
        {
            SetWorkspaceMessage(sizeMessage);
            return;
        }

        var applied = CommitTemplateCore(confirmed.Preview.Template, "Rebase parameterization template");
        if (applied.Outcome != EditApplyOutcome.Applied)
        {
            return;
        }

        if (!confirmed.Preview.Diagnostics.IsDefaultOrEmpty)
        {
            retainedRebaseDiagnostics[template.Id] = confirmed.Preview.Diagnostics;
        }

        if (Detail is ParameterizationTemplateDetailViewModel detail && detail.ObjectId == template.Id.Value)
        {
            detail.RefreshFromWorkspace();
        }

        var report = confirmed.Preview.Diagnostics.FirstOrDefault(static diagnostic =>
            diagnostic.Severity != DiagnosticSeverity.Error);
        SetWorkspaceMessage(report is null
            ? "The parameterization template was rebased."
            : $"{report.Code}: {report.Message}");
        OnPropertyChanged(nameof(SelectedTemplate));
        OnPropertyChanged(nameof(CanRebaseSelected));
        RebaseCommand.NotifyCanExecuteChanged();
    }

    private static string SafeName(string name)
    {
        var builder = new StringBuilder();
        foreach (var character in name)
        {
            if (char.IsLetterOrDigit(character) || character is '-' or '_')
            {
                builder.Append(character);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var result = builder.ToString().Trim('-');
        return string.IsNullOrEmpty(result) ? "parameterization" : result;
    }

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }
}
