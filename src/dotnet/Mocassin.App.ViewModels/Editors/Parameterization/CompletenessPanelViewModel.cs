// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Diagnostics;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// One quality-problem row with navigation.
/// </summary>
/// <param name="Code">The diagnostic code.</param>
/// <param name="SeverityText">The severity text.</param>
/// <param name="Message">The diagnostic message.</param>
/// <param name="PathText">The path text.</param>
internal sealed record ParameterizationProblemRowViewModel(
    string Code,
    string SeverityText,
    string Message,
    string PathText);

/// <summary>
/// The completeness and quality panel of the parameterization template detail.
/// </summary>
internal sealed partial class CompletenessPanelViewModel : ObservableObject
{
    private readonly ParameterizationTemplateDetailViewModel detail;
    private ParameterizationWorkspaceReport? report;
    private bool showProblems;
    private string? statusMessage;

    /// <summary>
    /// Initializes the completeness panel.
    /// </summary>
    /// <param name="detail">The owning template detail.</param>
    public CompletenessPanelViewModel(ParameterizationTemplateDetailViewModel detail)
    {
        this.detail = detail ?? throw new ArgumentNullException(nameof(detail));
        FillUnsetDefaultsCommand = new AsyncRelayCommand(FillUnsetDefaultsAsync, () => CanFillDefaults);
        ExportReportCommand = new AsyncRelayCommand(ExportReportAsync, () => detail.Template is not null);
        ShowProblemsCommand = new RelayCommand(() => ShowProblems = true);
        OpenProblemsCommand = detail.Workspace.DiagnosticSummary.OpenProblemsCommand;
        NavigateProblemCommand = new RelayCommand<ParameterizationProblemRowViewModel>(
            row =>
            {
                if (row is not null)
                {
                    NavigateToProblem(row);
                }
            });
    }

    /// <summary>Gets the latest quality report.</summary>
    public ParameterizationWorkspaceReport? Report => report;

    /// <summary>Gets the merged problems.</summary>
    public ObservableCollection<ParameterizationProblemRowViewModel> Problems { get; } = [];

    /// <summary>Gets or sets a value indicating whether the problem list is shown.</summary>
    public bool ShowProblems
    {
        get => showProblems;
        set => SetProperty(ref showProblems, value);
    }

    /// <summary>Gets a value indicating whether a problem list has rows.</summary>
    public bool HasProblems => Problems.Count > 0;

    /// <summary>Gets a value indicating whether the model is compiled.</summary>
    public bool IsCompiled => detail.Workspace.Compilation is { IsSuccess: true };

    /// <summary>Gets the compile-needed message.</summary>
    public string CompileNeededText => IsCompiled
        ? string.Empty
        : "Compile model needed for compiled-bound checks.";

    /// <summary>Gets the sets/rules count text.</summary>
    public string SetsRulesText => report?.Summary is { } summary
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"Stable pairs {summary.StablePairTableCount}, unstable pairs {summary.UnstablePairTableCount}, "
            + $"chiral pairs {summary.ChiralPairTableCount}, groups {summary.GroupTableCount}, "
            + $"kinetic rule sets {summary.KineticTransitionRuleSetCount}, "
            + $"Metropolis sets {summary.NonParameterizableRuleSetCount}")
        : "—";

    /// <summary>Gets the unset value count text.</summary>
    public string UnsetText => report?.Summary is { } summary
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{summary.UnsetValueCount} unset of {summary.RequiredSlotCount} required "
            + $"({summary.SetValueCount} set, {summary.NonDefaultValueCount} non-default)")
        : "—";

    /// <summary>Gets the explicit-zero count text.</summary>
    public string ExplicitZeroText => report is null
        ? "—"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"Pair {report.ExplicitZeroPairCount}, group {report.ExplicitZeroGroupCount}, site {report.ExplicitZeroSiteCount}");

    /// <summary>Gets the all-compiled-rule frequency range text from the parameterization summary.</summary>
    public string FrequencyRangeText => report?.Summary is { } summary
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{FormatFrequency(summary.EffectiveFrequencyMinimumHz)} / {FormatFrequency(summary.EffectiveFrequencyMedianHz)} / {FormatFrequency(summary.EffectiveFrequencyMaximumHz)}")
        : "—";

    /// <summary>Gets the chiral-linkage status text.</summary>
    public string ChiralLinkageText => report is null
        ? "—"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{report.ChiralPairTableCount} chiral pair table(s), {report.ChiralLinkageConflictCount} conflict(s)");

    /// <summary>Gets the signature status text.</summary>
    public string SignatureStatusText => detail.SignatureStatusText;

    /// <summary>Gets a value indicating whether fill-defaults is allowed.</summary>
    public bool CanFillDefaults =>
        detail.Workspace.CanEdit &&
        detail.IsCurrentTemplate &&
        !detail.Workspace.HasStructuralProjectErrors;

    /// <summary>Gets the inline status message.</summary>
    public string? StatusMessage
    {
        get => statusMessage;
        private set
        {
            if (SetProperty(ref statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    /// <summary>Gets a value indicating whether a status is present.</summary>
    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    /// <summary>Gets the fill-unset-with-defaults command.</summary>
    public IAsyncRelayCommand FillUnsetDefaultsCommand { get; }

    /// <summary>Gets the export-report command.</summary>
    public IAsyncRelayCommand ExportReportCommand { get; }

    /// <summary>Gets the show-problems command.</summary>
    public IRelayCommand ShowProblemsCommand { get; }

    /// <summary>Gets the open-shared-Problems command.</summary>
    public IRelayCommand OpenProblemsCommand { get; }

    /// <summary>Gets the command that navigates to one quality-problem row.</summary>
    public IRelayCommand<ParameterizationProblemRowViewModel> NavigateProblemCommand { get; }

    /// <summary>
    /// Refreshes the report and problem list.
    /// </summary>
    public void Refresh()
    {
        StatusMessage = null;
        Problems.Clear();
        var template = detail.Template;
        if (template is null)
        {
            report = null;
            NotifyReportProperties();
            return;
        }

        var compilation = detail.Workspace.Compilation ??
            ParameterizationWorkspaceCompilation.Failed(detail.Workspace.CompileDiagnostics);
        report = detail.Workspace.Source.Inspect(
            detail.Workspace.Session.Project,
            compilation,
            template,
            detail.Workspace.GetRetainedRebaseDiagnostics(template.Id));
        foreach (var diagnostic in report.Diagnostics)
        {
            Problems.Add(new ParameterizationProblemRowViewModel(
                diagnostic.Code,
                diagnostic.Severity.ToString(),
                diagnostic.Message,
                diagnostic.Path?.ToString() ?? string.Empty));
        }

        NotifyReportProperties();
    }

    /// <summary>
    /// Navigates to the owning field/section/cell for one problem row.
    /// </summary>
    /// <param name="row">The problem row.</param>
    public void NavigateToProblem(ParameterizationProblemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (report is null)
        {
            return;
        }

        var diagnostic = report.Diagnostics.FirstOrDefault(candidate =>
            string.Equals(candidate.Code, row.Code, StringComparison.Ordinal) &&
            string.Equals(candidate.Message, row.Message, StringComparison.Ordinal));
        detail.Workspace.NavigateToDiagnostic(diagnostic?.Path);
    }

    private async Task FillUnsetDefaultsAsync()
    {
        if (!CanFillDefaults || detail.Template is not { } template || detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var result = await Task.Run(() => detail.Workspace.Source.FillUnsetDefaults(
            detail.Workspace.Session.Project,
            compilation,
            template));
        if (!result.IsSuccess)
        {
            StatusMessage = string.Join(
                "; ",
                result.Diagnostics.Where(static item => item.Severity == DiagnosticSeverity.Error).Select(static item => $"{item.Code}: {item.Message}"));
            return;
        }

        var applied = await detail.Workspace.CommitTemplateAsync(result.Template, "Fill unset defaults", exactPreflight: true);
        StatusMessage = applied.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
            ? applied.HasChange ? "Filled unset required values with defaults." : "No changes."
            : applied.Message;
    }

    private async Task ExportReportAsync()
    {
        if (detail.Template is not { } template || report is null)
        {
            return;
        }

        try
        {
            var usage = detail.Workspace.Usages.GetDependents(
                    Mocassin.App.ViewModels.Editors.ModelObjectRef.ParameterizationTemplate(template.Id))
                .Where(static entry => entry.Kind == Mocassin.App.ViewModels.Editors.Usage.ModelUsageKind.BuildTemplate)
                .Select(static entry => entry.DisplayName)
                .ToImmutableArray();
            var diffSummary = detail.StaleDiffText;
            if (string.IsNullOrWhiteSpace(diffSummary) &&
                detail.Workspace.Compilation is { IsSuccess: true } active)
            {
                try
                {
                    var diff = await Task.Run(() => detail.Workspace.Source.Diff(
                        detail.Workspace.Session.Project,
                        active,
                        template));
                    diffSummary = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{diff.Matched.Length} matched, {diff.Added.Length} added, "
                        + $"{diff.Removed.Length} removed, {diff.GeometryChanges.Length} geometry changed.");
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    diffSummary = "unavailable";
                }
            }

            var text = ParameterizationReportFormatter.Format(
                detail.Workspace.Session.Project,
                template,
                report,
                usage,
                detail.SignatureStatusText,
                detail.Workspace.CompiledModelSignature ?? "not compiled",
                diffSummary);
            var safeName = new string(template.Name.Select(character =>
                char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '-').ToArray()).Trim('-');
            if (string.IsNullOrEmpty(safeName))
            {
                safeName = "parameterization";
            }

            var path = await detail.Workspace.Storage.PickSaveTextAsync(
                "Export parameterization report",
                $"{safeName}-report.md",
                "md");
            if (path is null)
            {
                return;
            }

            await detail.Workspace.Storage.WriteTextAsync(path, text);
            StatusMessage = "Exported the parameterization report.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The report could not be written: {exception.Message}";
        }
    }

    private void NotifyReportProperties()
    {
        OnPropertyChanged(nameof(Report));
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(IsCompiled));
        OnPropertyChanged(nameof(CompileNeededText));
        OnPropertyChanged(nameof(SetsRulesText));
        OnPropertyChanged(nameof(UnsetText));
        OnPropertyChanged(nameof(ExplicitZeroText));
        OnPropertyChanged(nameof(FrequencyRangeText));
        OnPropertyChanged(nameof(ChiralLinkageText));
        OnPropertyChanged(nameof(SignatureStatusText));
        OnPropertyChanged(nameof(CanFillDefaults));
        FillUnsetDefaultsCommand.NotifyCanExecuteChanged();
        ExportReportCommand.NotifyCanExecuteChanged();
    }

    private static string FormatFrequency(double? value) =>
        value is null ? "—" : string.Create(CultureInfo.InvariantCulture, $"{value.Value:G} Hz");
}
