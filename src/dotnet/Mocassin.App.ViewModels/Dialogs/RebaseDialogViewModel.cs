// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Dialogs;

/// <summary>
/// The parameterization-template rebase dialog: diff categories, strategies, tolerance, per-item nearest
/// confirmation, migration report, and explicit confirmation.
/// </summary>
internal sealed partial class RebaseDialogViewModel : DialogViewModel
{
    private readonly RebaseDialogRequest request;
    private ParameterizationRebaseStrategy strategy = ParameterizationRebaseStrategy.KeepMatching;
    private string toleranceText = "100";
    private string? errorMessage;
    private string reportSummary = string.Empty;
    private string diffSummary = string.Empty;
    private ParameterizationRebaseOptions? resultOptions;
    private ParameterizationRebaseResult? result;

    /// <summary>
    /// Initializes the dialog.
    /// </summary>
    /// <param name="request">The dialog request.</param>
    public RebaseDialogViewModel(RebaseDialogRequest request)
        : base("Rebase parameterization template", request.TemplateName)
    {
        this.request = request ?? throw new ArgumentNullException(nameof(request));
        TemplateName = request.TemplateName;
        OriginalSignature = request.OriginalSignature;
        TargetSignature = request.TargetSignature;
        Strategies = [ParameterizationRebaseStrategy.KeepMatching, ParameterizationRebaseStrategy.NearestGeometry, ParameterizationRebaseStrategy.Reset];
        foreach (var entry in request.Diff.Matched)
        {
            UnchangedRows.Add(FormatEntry("Unchanged", entry));
        }

        foreach (var entry in request.Diff.Added)
        {
            AddedRows.Add(FormatEntry("Added", entry));
        }

        foreach (var entry in request.Diff.Removed)
        {
            RemovedRows.Add(FormatEntry("Removed", entry));
        }

        foreach (var change in request.Diff.GeometryChanges)
        {
            GeometryRows.Add(new RebaseDiffRowViewModel(
                "Geometry changed",
                $"{FormatKey(change.RemovedKey)} -> {FormatKey(change.AddedKey)}",
                string.Empty,
                change.Reason));
        }

        LoadNearestCandidates();
        Recompute();
        ApplyCommand = new RelayCommand(Apply, () => CanApply);
    }

    /// <summary>Gets the template name.</summary>
    public string TemplateName { get; }

    /// <summary>Gets the stored template signature.</summary>
    public string OriginalSignature { get; }

    /// <summary>Gets the target compiled-model signature.</summary>
    public string TargetSignature { get; }

    /// <summary>Gets the available strategies.</summary>
    public IReadOnlyList<ParameterizationRebaseStrategy> Strategies { get; }

    /// <summary>Gets the unchanged rows.</summary>
    public ObservableCollection<RebaseDiffRowViewModel> UnchangedRows { get; } = [];

    /// <summary>Gets the added rows.</summary>
    public ObservableCollection<RebaseDiffRowViewModel> AddedRows { get; } = [];

    /// <summary>Gets the removed rows.</summary>
    public ObservableCollection<RebaseDiffRowViewModel> RemovedRows { get; } = [];

    /// <summary>Gets the geometry-change rows.</summary>
    public ObservableCollection<RebaseDiffRowViewModel> GeometryRows { get; } = [];

    /// <summary>Gets the unique nearest-geometry candidates.</summary>
    public ObservableCollection<RebaseNearestMatchViewModel> NearestMatches { get; } = [];

    /// <summary>Gets or sets the selected strategy.</summary>
    public ParameterizationRebaseStrategy SelectedStrategy
    {
        get => strategy;
        set
        {
            if (SetProperty(ref strategy, value))
            {
                OnPropertyChanged(nameof(SelectedStrategyLabel));
                OnPropertyChanged(nameof(IsNearestStrategy));
                if (value == ParameterizationRebaseStrategy.NearestGeometry)
                {
                    LoadNearestCandidates();
                }

                Recompute();
                ApplyCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets a value indicating whether the selected strategy is Nearest geometry.</summary>
    public bool IsNearestStrategy => SelectedStrategy == ParameterizationRebaseStrategy.NearestGeometry;

    /// <summary>Gets the display label for the selected strategy.</summary>
    public string SelectedStrategyLabel => SelectedStrategy switch
    {
        ParameterizationRebaseStrategy.KeepMatching => "Keep matching",
        ParameterizationRebaseStrategy.NearestGeometry => "Nearest geometry",
        _ => "Reset",
    };

    /// <summary>Gets or sets the nearest-geometry tolerance in fm.</summary>
    public string ToleranceText
    {
        get => toleranceText;
        set
        {
            if (SetProperty(ref toleranceText, value ?? string.Empty))
            {
                if (SelectedStrategy == ParameterizationRebaseStrategy.NearestGeometry)
                {
                    LoadNearestCandidates();
                }

                Recompute();
                ApplyCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the inline error message.</summary>
    public string? ErrorMessage
    {
        get => errorMessage;
        private set
        {
            if (SetProperty(ref errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>Gets a value indicating whether an error is present.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>Gets the migration report summary.</summary>
    public string ReportSummary
    {
        get => reportSummary;
        private set => SetProperty(ref reportSummary, value);
    }

    /// <summary>Gets the diff summary.</summary>
    public string DiffSummary
    {
        get => diffSummary;
        private set => SetProperty(ref diffSummary, value);
    }

    /// <summary>Gets a value indicating whether applying is enabled.</summary>
    public bool CanApply =>
        request.CanConfirm &&
        ErrorMessage is null &&
        result is not null &&
        resultOptions is not null;

    /// <summary>Gets the apply command.</summary>
    public IRelayCommand ApplyCommand { get; }

    /// <summary>Gets the confirmed result, or null when cancelled/not confirmed.</summary>
    public RebaseDialogResult? SelectedResult =>
        Result?.Kind == DialogResultKind.Confirmed && resultOptions is not null && result is not null
            ? new RebaseDialogResult(resultOptions, result)
            : null;

    /// <summary>Gets the current preview result.</summary>
    public ParameterizationRebaseResult? PreviewResult => result;

    private void LoadNearestCandidates()
    {
        var previousSelection = NearestMatches.ToDictionary(
            static row => new ParameterizationDescriptorMatchKey(row.Detail.RemovedKey, row.Detail.AddedKey),
            static row => row.IsSelected);
        NearestMatches.Clear();
        if (!int.TryParse(ToleranceText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tolerance) ||
            tolerance < 0)
        {
            return;
        }

        try
        {
            var preview = request.Preview(new ParameterizationRebaseOptions
            {
                Strategy = ParameterizationRebaseStrategy.NearestGeometry,
                NearestDistanceToleranceFm = tolerance,
            });
            foreach (var detail in preview.Report.DescriptorMatchDetails)
            {
                var row = new RebaseNearestMatchViewModel(detail);
                var key = new ParameterizationDescriptorMatchKey(detail.RemovedKey, detail.AddedKey);
                if (previousSelection.TryGetValue(key, out var wasSelected))
                {
                    row.IsSelected = wasSelected;
                }

                row.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(RebaseNearestMatchViewModel.IsSelected))
                    {
                        Recompute();
                        ApplyCommand.NotifyCanExecuteChanged();
                    }
                };
                NearestMatches.Add(row);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            _ = exception;
        }
    }

    private void Recompute()
    {
        if (!int.TryParse(ToleranceText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tolerance) ||
            tolerance < 0)
        {
            ErrorMessage = "Tolerance must be a non-negative integer in femtometres.";
            result = null;
            resultOptions = null;
            ReportSummary = string.Empty;
            OnPropertyChanged(nameof(CanApply));
            return;
        }

        try
        {
            ImmutableHashSet<ParameterizationDescriptorMatchKey>? selection = null;
            if (SelectedStrategy == ParameterizationRebaseStrategy.NearestGeometry)
            {
                selection = NearestMatches
                    .Where(static row => row.IsSelected)
                    .Select(static row => new ParameterizationDescriptorMatchKey(
                        row.Detail.RemovedKey,
                        row.Detail.AddedKey))
                    .ToImmutableHashSet();
            }

            var options = new ParameterizationRebaseOptions
            {
                Strategy = SelectedStrategy,
                NearestDistanceToleranceFm = tolerance,
                DescriptorMatchSelection = selection,
            };
            var preview = request.Preview(options);
            ErrorMessage = null;
            resultOptions = options;
            result = preview;
            var report = preview.Report;
            var diagnostic = preview.Diagnostics.FirstOrDefault(static item =>
                item.Code == Mocassin.Core.Diagnostics.ParameterizationDiagnosticCodes.RebaseReport);
            var summaryText = string.Create(
                CultureInfo.InvariantCulture,
                $"Copied {report.CopiedValues}, defaulted {report.DefaultedValues}, dropped {report.DroppedValues}, ambiguous {report.AmbiguousMatches}, descriptor matches {report.DescriptorMatches}.");
            ReportSummary = diagnostic is null
                ? summaryText
                : $"{summaryText} {diagnostic.Code}: {diagnostic.Message}";
            DiffSummary = string.Create(
                CultureInfo.InvariantCulture,
                $"{request.Diff.Matched.Length} unchanged, {request.Diff.Added.Length} added, "
                + $"{request.Diff.Removed.Length} removed, {request.Diff.GeometryChanges.Length} geometry changed.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            ErrorMessage = exception.Message;
            result = null;
            resultOptions = null;
            ReportSummary = string.Empty;
        }

        OnPropertyChanged(nameof(CanApply));
    }

    private void Apply()
    {
        if (!CanApply || resultOptions is null || result is null)
        {
            return;
        }

        Close(DialogResult.Confirmed);
    }

    private static RebaseDiffRowViewModel FormatEntry(string kind, ParameterizationDiffEntry entry) =>
        new(kind, FormatKey(entry.Key), FormatValue(entry.Key, entry.TemplateValue), entry.Descriptor ?? string.Empty);

    private static string FormatKey(ParameterizationValueKey key)
    {
        var set = key.SetId ?? key.TransitionId?.ToString("D", CultureInfo.InvariantCulture) ?? string.Empty;
        var entry = key.EntryId ??
            (key.SiteId is { } site && key.ParticleId is { } particle
                ? $"{site.Value:D}/{particle.Value:D}"
                : string.Empty);
        return string.IsNullOrEmpty(set) ? entry : $"{key.Kind}:{set}/{entry}";
    }

    private static string FormatValue(ParameterizationValueKey key, double? value) =>
        value is null
            ? string.Empty
            : key.Kind == ParameterizationValueKind.RuleFrequency
                ? string.Create(CultureInfo.InvariantCulture, $"{value.Value:G} Hz")
                : string.Create(CultureInfo.InvariantCulture, $"{value.Value:G} eV");
}

/// <summary>
/// One display row in the rebase diff or migration report.
/// </summary>
/// <param name="Kind">The category.</param>
/// <param name="Key">The stable key text.</param>
/// <param name="Value">The value text.</param>
/// <param name="Descriptor">The descriptor/reason text.</param>
internal sealed record RebaseDiffRowViewModel(string Kind, string Key, string Value, string Descriptor)
{
    /// <summary>Gets the compact display text.</summary>
    public string DisplayText => string.Join(
        " · ",
        new[] { Key, Value, Descriptor }.Where(static item => !string.IsNullOrWhiteSpace(item)));
}

/// <summary>
/// One per-item nearest-geometry match with a confirmation checkbox.
/// </summary>
internal sealed partial class RebaseNearestMatchViewModel : ObservableObject
{
    private bool isSelected = true;

    /// <summary>
    /// Initializes the row.
    /// </summary>
    /// <param name="detail">The descriptor match detail.</param>
    public RebaseNearestMatchViewModel(ParameterizationDescriptorMatch detail)
    {
        Detail = detail ?? throw new ArgumentNullException(nameof(detail));
    }

    /// <summary>Gets the match detail.</summary>
    public ParameterizationDescriptorMatch Detail { get; }

    /// <summary>Gets or sets whether the match is accepted.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }

    /// <summary>Gets the display text.</summary>
    public string DisplayText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Detail.RemovedKey.SetId}/{Detail.RemovedKey.EntryId} ({Detail.SourceDistanceBucketFm} fm) -> "
        + $"{Detail.AddedKey.SetId}/{Detail.AddedKey.EntryId} ({Detail.TargetDistanceBucketFm} fm), "
        + $"{Detail.Value:G} eV");
}
