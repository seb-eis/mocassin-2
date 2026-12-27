// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// One kinetic transition rule-set row in the frequency editor.
/// </summary>
/// <param name="Entry">The catalog entry.</param>
/// <param name="TransitionName">The transition display name.</param>
internal sealed record TransitionRuleSetRowViewModel(
    ParameterizationRuleSetCatalogEntry Entry,
    string TransitionName)
{
    /// <summary>Gets the rule count summary.</summary>
    public string RuleText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Entry.ExplicitCount}/{Entry.RuleCount}");

    /// <summary>Gets the status text.</summary>
    public string StatusText => Entry.HasUnsetRules
        ? "Unset"
        : Entry.NonDefaultCount > 0 ? "Non-default" : "Explicit default";
}

/// <summary>
/// One transition-rule row.
/// </summary>
/// <param name="Entry">The rule slot.</param>
/// <param name="TransitionId">The transition identifier.</param>
/// <param name="TransitionName">The transition display name.</param>
/// <param name="State0Text">The S0 particle path text.</param>
/// <param name="State1Text">The S1 particle path text.</param>
/// <param name="State2Text">The S2 particle path text.</param>
/// <param name="FlagsText">The derived flags text.</param>
internal sealed record TransitionRuleRowViewModel(
    ParameterizationRuleSlot Entry,
    Guid TransitionId,
    string TransitionName,
    string State0Text,
    string State1Text,
    string State2Text,
    string FlagsText)
{
    /// <summary>Gets the rule id display text.</summary>
    public string RuleIdText => Entry.RuleGeometryId.Length > 12
        ? Entry.RuleGeometryId[..12] + "…"
        : Entry.RuleGeometryId;

    /// <summary>Gets the full rule id accessible text.</summary>
    public string RuleIdAccessible => Entry.RuleGeometryId;

    /// <summary>Gets the frequency text.</summary>
    public string FrequencyText => Entry.EffectiveFrequencyHz.ToString("G", CultureInfo.InvariantCulture);

    /// <summary>Gets the representative direction index.</summary>
    public int Direction => Entry.DirectionIndex;

    /// <summary>Gets the dependent direction count.</summary>
    public int DependentCount => Entry.DependentCount;

    /// <summary>Gets the status text.</summary>
    public string StatusText => !Entry.IsExplicit
        ? "Unset"
        : Entry.IsNonDefault ? "Non-default" : "Explicit default";
}

/// <summary>
/// One histogram bucket row.
/// </summary>
/// <param name="Label">The bucket label.</param>
/// <param name="Count">The bucket count.</param>
internal sealed record FrequencyHistogramRowViewModel(string Label, int Count)
{
    /// <summary>Gets the accessible text.</summary>
    public string DisplayText => string.Create(CultureInfo.InvariantCulture, $"{Label}: {Count} rule(s)");
}

/// <summary>
/// The transition-rule frequency editor section: transition grouping, filters, paging, editing, bulk
/// defaults/scaling/copy-transition-set, distribution and histogram, and CSV exchange.
/// </summary>
internal sealed partial class TransitionFrequencyEditorViewModel : ObservableObject
{
    /// <summary>The row page size.</summary>
    public const int PageSize = 50;

    private readonly ParameterizationTemplateDetailViewModel detail;
    private readonly List<TransitionRuleSetRowViewModel> allSets = [];
    private readonly List<TransitionRuleRowViewModel> allRows = [];
    private ParameterizationValueFilter valueFilter;
    private TransitionRuleSetRowViewModel? selectedTransition;
    private TransitionRuleSetRowViewModel? copySourceTransition;
    private int pageIndex;
    private string? statusMessage;
    private string scaleFactorText = "1";
    private bool isBusy;
    private TransitionRuleRowViewModel? selectedRule;
    private string selectedFrequencyText = string.Empty;

    /// <summary>
    /// Initializes the frequency editor.
    /// </summary>
    /// <param name="detail">The owning template detail.</param>
    public TransitionFrequencyEditorViewModel(ParameterizationTemplateDetailViewModel detail)
    {
        this.detail = detail ?? throw new ArgumentNullException(nameof(detail));
        PreviousPageCommand = new RelayCommand(() => MovePage(-1), () => pageIndex > 0);
        NextPageCommand = new RelayCommand(() => MovePage(1), () => pageIndex + 1 < PageCount);
        FillDefaultCommand = new AsyncRelayCommand(FillDefaultAsync, () => CanEditCurrent);
        ScaleCommand = new AsyncRelayCommand(ScaleAsync, () => CanEditCurrent);
        ClearEntriesCommand = new AsyncRelayCommand(ClearEntriesAsync, () => CanEditCurrent);
        CopyTransitionSetCommand = new AsyncRelayCommand(CopyTransitionSetAsync, () => CanEditCurrent && CopySourceTransition is not null);
        ImportCsvCommand = new AsyncRelayCommand(ImportCsvAsync, () => CanEditCurrent);
        ExportCsvCommand = new AsyncRelayCommand(ExportCsvAsync, () => IsAvailable);
        ApplyFrequencyCommand = new RelayCommand(ApplyFrequency, () => CanEditCurrent && SelectedRule is not null);
        ClearFrequencyCommand = new RelayCommand(ClearFrequency, () => CanEditCurrent && SelectedRule is not null);
        ClearTransitionFilterCommand = new RelayCommand(ClearTransitionFilter, () => SelectedTransition is not null);
    }

    /// <summary>Gets the transition rows.</summary>
    public ObservableCollection<TransitionRuleSetRowViewModel> Transitions { get; } = [];

    /// <summary>Gets the visible rule rows.</summary>
    public ObservableCollection<TransitionRuleRowViewModel> Rows { get; } = [];

    /// <summary>Gets the histogram rows.</summary>
    public ObservableCollection<FrequencyHistogramRowViewModel> HistogramRows { get; } = [];

    /// <summary>Gets the value filter options.</summary>
    public IReadOnlyList<ParameterizationValueFilter> ValueFilters { get; } =
        [ParameterizationValueFilter.All, ParameterizationValueFilter.Unset, ParameterizationValueFilter.NonZero];

    /// <summary>Gets a value indicating whether a compiled current template is available.</summary>
    public bool IsAvailable => detail.IsCurrentTemplate;

    /// <summary>Gets a value indicating whether editing is allowed.</summary>
    public bool CanEditCurrent => detail.Workspace.CanEdit && !detail.Workspace.HasStructuralProjectErrors && detail.IsCurrentTemplate;

    /// <summary>Gets or sets the value filter.</summary>
    public ParameterizationValueFilter ValueFilter
    {
        get => valueFilter;
        set
        {
            if (SetProperty(ref valueFilter, value))
            {
                if (selectedTransition is not null)
                {
                    pageIndex = 0;
                    LoadRows();
                }
            }
        }
    }

    /// <summary>Gets or sets the selected transition filter; null shows all transitions.</summary>
    public TransitionRuleSetRowViewModel? SelectedTransition
    {
        get => selectedTransition;
        set
        {
            if (SetProperty(ref selectedTransition, value))
            {
                pageIndex = 0;
                LoadRows();
                NotifyCommands();
                ClearTransitionFilterCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the source transition for Copy transition set.</summary>
    public TransitionRuleSetRowViewModel? CopySourceTransition
    {
        get => copySourceTransition;
        set
        {
            if (SetProperty(ref copySourceTransition, value))
            {
                CopyTransitionSetCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the selected rule row.</summary>
    public TransitionRuleRowViewModel? SelectedRule
    {
        get => selectedRule;
        set
        {
            if (SetProperty(ref selectedRule, value))
            {
                SelectedFrequencyText = value?.FrequencyText ?? string.Empty;
                ApplyFrequencyCommand.NotifyCanExecuteChanged();
                ClearFrequencyCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the selected rule's editable frequency text.</summary>
    public string SelectedFrequencyText
    {
        get => selectedFrequencyText;
        set => SetProperty(ref selectedFrequencyText, value ?? string.Empty);
    }

    /// <summary>Gets the command that commits the selected rule frequency text.</summary>
    public IRelayCommand ApplyFrequencyCommand { get; }

    /// <summary>Gets the command that clears the selected rule frequency entry.</summary>
    public IRelayCommand ClearFrequencyCommand { get; }

    /// <summary>Gets the command that clears the transition filter to show all transitions.</summary>
    public IRelayCommand ClearTransitionFilterCommand { get; }

    /// <summary>Gets or sets the scale factor text.</summary>
    public string ScaleFactorText
    {
        get => scaleFactorText;
        set => SetProperty(ref scaleFactorText, value ?? string.Empty);
    }

    /// <summary>Gets the zero-based page index.</summary>
    public int PageIndex
    {
        get => pageIndex;
        private set => SetProperty(ref pageIndex, value);
    }

    /// <summary>Gets the page count.</summary>
    public int PageCount => allRows.Count == 0 ? 0 : (allRows.Count + PageSize - 1) / PageSize;

    /// <summary>Gets the page text.</summary>
    public string PageText => allRows.Count == 0
        ? "0 of 0"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"{pageIndex * PageSize + 1}–{Math.Min((pageIndex + 1) * PageSize, allRows.Count)} of {allRows.Count}");

    /// <summary>Gets the minimum effective frequency text.</summary>
    public string MinimumFrequencyText => FormatFrequency(detail.CurrentReport?.FrequencyDistribution.MinimumHz);

    /// <summary>Gets the median effective frequency text.</summary>
    public string MedianFrequencyText => FormatFrequency(detail.CurrentReport?.FrequencyDistribution.MedianHz);

    /// <summary>Gets the maximum effective frequency text.</summary>
    public string MaximumFrequencyText => FormatFrequency(detail.CurrentReport?.FrequencyDistribution.MaximumHz);

    /// <summary>Gets or sets a value indicating whether a bulk operation is running.</summary>
    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                NotifyCommands();
            }
        }
    }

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

    /// <summary>Gets the previous-page command.</summary>
    public IRelayCommand PreviousPageCommand { get; }

    /// <summary>Gets the next-page command.</summary>
    public IRelayCommand NextPageCommand { get; }

    /// <summary>Gets the fill-10^13 command.</summary>
    public IAsyncRelayCommand FillDefaultCommand { get; }

    /// <summary>Gets the scale-by-factor command.</summary>
    public IAsyncRelayCommand ScaleCommand { get; }

    /// <summary>Gets the clear-entries command.</summary>
    public IAsyncRelayCommand ClearEntriesCommand { get; }

    /// <summary>Gets the copy-transition-set command.</summary>
    public IAsyncRelayCommand CopyTransitionSetCommand { get; }

    /// <summary>Gets the CSV import command.</summary>
    public IAsyncRelayCommand ImportCsvCommand { get; }

    /// <summary>Gets the CSV export command.</summary>
    public IAsyncRelayCommand ExportCsvCommand { get; }

    /// <summary>
    /// Refreshes the transition catalog, rule rows, and distribution.
    /// </summary>
    public void Refresh()
    {
        StatusMessage = null;
        allSets.Clear();
        Transitions.Clear();
        var project = detail.Workspace.Session.Project;
        var compilation = detail.Workspace.Compilation;
        var template = detail.Template;
        if (!detail.IsCurrentTemplate || compilation is not { IsSuccess: true } || template is null)
        {
            allRows.Clear();
            Rows.Clear();
            HistogramRows.Clear();
            OnPropertyChanged(nameof(MinimumFrequencyText));
            OnPropertyChanged(nameof(MedianFrequencyText));
            OnPropertyChanged(nameof(MaximumFrequencyText));
            return;
        }

        var entries = detail.Workspace.Source.DescribeRuleSets(project, compilation, template);
        var previousId = SelectedTransition?.Entry.TransitionId;
        var previousSource = CopySourceTransition?.Entry.TransitionId;
        foreach (var entry in entries
                     .OrderBy(entry => TransitionName(entry.TransitionId), StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static entry => entry.TransitionId))
        {
            var row = new TransitionRuleSetRowViewModel(entry, TransitionName(entry.TransitionId));
            allSets.Add(row);
            Transitions.Add(row);
        }

        selectedTransition = previousId is null
            ? null
            : Transitions.FirstOrDefault(row => row.Entry.TransitionId == previousId);
        OnPropertyChanged(nameof(SelectedTransition));
        copySourceTransition = previousSource is null
            ? null
            : Transitions.FirstOrDefault(row => row.Entry.TransitionId == previousSource);
        OnPropertyChanged(nameof(CopySourceTransition));
        LoadRows();
        LoadDistribution();
        NotifyCommands();
    }

    /// <summary>
    /// Sets one rule's frequency from text.
    /// </summary>
    /// <param name="row">The rule row.</param>
    /// <param name="text">The invariant expression or blank to clear.</param>
    /// <returns><see langword="true"/> when applied.</returns>
    public bool SetFrequency(TransitionRuleRowViewModel row, string text)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanEditCurrent || detail.Template is not { } template)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return false;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            var cleared = ParameterizationTemplateEditor.ClearRuleFrequency(
                template,
                TransitionKind.Kinetic,
                row.TransitionId,
                row.Entry.RuleGeometryId);
            if (!cleared.IsSuccess)
            {
                StatusMessage = cleared.Diagnostics.FirstOrDefault()?.Message;
                return false;
            }

            var clearResult = detail.Workspace.CommitTemplate(cleared.Template, "Clear rule frequency", 4096);
            StatusMessage = clearResult.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : clearResult.Message;
            return clearResult.Outcome == ViewModels.Editing.EditApplyOutcome.Applied;
        }

        if (!TryParseFrequency(text, out var frequency, out var error))
        {
            StatusMessage = error;
            return false;
        }

        var edited = ParameterizationTemplateEditor.SetRuleFrequency(
            template,
            TransitionKind.Kinetic,
            row.TransitionId,
            row.Entry.RuleGeometryId,
            new FrequencyHz(frequency));
        if (!edited.IsSuccess)
        {
            StatusMessage = edited.Diagnostics.FirstOrDefault()?.Message;
            return false;
        }

        var result = detail.Workspace.CommitTemplate(edited.Template, "Set rule frequency", 4096);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        return result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied;
    }

    private void ClearTransitionFilter()
    {
        SelectedTransition = null;
        ClearTransitionFilterCommand.NotifyCanExecuteChanged();
    }

    private void ApplyFrequency()
    {
        if (SelectedRule is { } row)
        {
            _ = SetFrequency(row, SelectedFrequencyText);
            RebindSelectedRule(row);
        }
    }

    private void ClearFrequency()
    {
        if (SelectedRule is { } row)
        {
            _ = SetFrequency(row, string.Empty);
            RebindSelectedRule(row);
        }
    }

    private void RebindSelectedRule(TransitionRuleRowViewModel row)
    {
        var replacement = Rows.FirstOrDefault(candidate =>
            candidate.TransitionId == row.TransitionId &&
            string.Equals(candidate.Entry.RuleGeometryId, row.Entry.RuleGeometryId, StringComparison.Ordinal));
        if (replacement is not null && !ReferenceEquals(replacement, SelectedRule))
        {
            SelectedRule = replacement;
        }
    }

    private async Task FillDefaultAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        IsBusy = true;
        try
        {
            var candidate = BuildCandidate(template, (row, _) => 1e13);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Fill rule frequencies with 1e13 Hz", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ScaleAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        if (!NumericExpression.TryParse(ScaleFactorText, out var factor, out var parseError) ||
            !double.IsFinite(factor) || factor <= 0.0)
        {
            StatusMessage = parseError ?? "Scale factor must be a positive finite expression.";
            return;
        }

        var scope = ScopeRows();
        foreach (var row in scope)
        {
            var value = row.Entry.EffectiveFrequencyHz * factor;
            if (!IsValidFrequency(value))
            {
                StatusMessage = $"Rule {row.Entry.RuleGeometryId} would have an invalid frequency after scaling.";
                return;
            }
        }

        IsBusy = true;
        try
        {
            var candidate = BuildCandidate(template, (row, _) => row.Entry.EffectiveFrequencyHz * factor);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Scale rule frequencies", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ClearEntriesAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        var candidate = BuildCandidate(template, static (_, _) => null);
        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Clear rule frequencies", exactPreflight: true);
        StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied ? null : result.Message;
    }

    private async Task CopyTransitionSetAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template || CopySourceTransition is null ||
            SelectedTransition is null || detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = "Select a target transition and a source transition before copying.";
            return;
        }

        if (CopySourceTransition.Entry.TransitionId == SelectedTransition.Entry.TransitionId)
        {
            StatusMessage = "Choose a different source transition.";
            return;
        }

        var sourceSlots = ReadSlots(compilation, template, CopySourceTransition.Entry.TransitionId)
            .GroupBy(static row => row.Entry.CopyKey, StringComparer.Ordinal)
            .Where(static group => group.Count() == 1)
            .ToDictionary(static group => group.Key, static group => group.Single(), StringComparer.Ordinal);
        var targetSlots = ReadSlots(compilation, template, SelectedTransition.Entry.TransitionId)
            .GroupBy(static row => row.Entry.CopyKey, StringComparer.Ordinal)
            .Where(static group => group.Count() == 1)
            .Select(static group => group.Single())
            .ToArray();
        var mappings = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var target in targetSlots)
        {
            if (sourceSlots.TryGetValue(target.Entry.CopyKey, out var source))
            {
                mappings[target.Entry.RuleGeometryId] = source.Entry.EffectiveFrequencyHz;
            }
        }

        if (mappings.Count == 0)
        {
            StatusMessage = "No unique semantic rule pairs match between the source and target transitions; nothing was copied.";
            return;
        }

        var candidate = template;
        foreach (var (ruleId, frequency) in mappings)
        {
            var edited = ParameterizationTemplateEditor.SetRuleFrequency(
                candidate,
                TransitionKind.Kinetic,
                SelectedTransition.Entry.TransitionId,
                ruleId,
                new FrequencyHz(frequency));
            if (!edited.IsSuccess)
            {
                StatusMessage = edited.Diagnostics.FirstOrDefault()?.Message;
                return;
            }

            candidate = edited.Template;
        }

        var result = await detail.Workspace.CommitTemplateAsync(candidate, "Copy transition set frequencies", exactPreflight: true);
        if (result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied)
        {
            StatusMessage = $"Copied {mappings.Count} rule frequencies; {targetSlots.Length - mappings.Count} target rule(s) unmatched.";
        }
        else
        {
            StatusMessage = result.Message;
        }
    }

    private async Task ExportCsvAsync()
    {
        if (detail.Template is not { } template || detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = "Compile the model to export rule frequencies.";
            return;
        }

        try
        {
            var text = ParameterizationValueCsv.FormatFrequencies(
                detail.Workspace.Session.Project,
                compilation,
                template,
                detail.Workspace.Source);
            var path = await detail.Workspace.Storage.PickSaveTextAsync("Export rule frequencies", "rule-frequencies.csv", "csv");
            if (path is null)
            {
                return;
            }

            await detail.Workspace.Storage.WriteTextAsync(path, text);
            StatusMessage = $"Exported {FileName(path)}.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The CSV could not be written: {exception.Message}";
        }
    }

    private async Task ImportCsvAsync()
    {
        if (!CanEditCurrent || detail.Template is not { } template ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            StatusMessage = detail.Workspace.GateMessage;
            return;
        }

        try
        {
            var path = await detail.Workspace.Storage.PickOpenTextAsync("Import rule frequencies", "csv");
            if (path is null)
            {
                return;
            }

            var text = await detail.Workspace.Storage.ReadTextAsync(path);
            var parsed = ParameterizationValueCsv.ParseFrequencies(
                text,
                detail.Workspace.Session.Project,
                compilation,
                template,
                detail.Workspace.Source);
            if (!parsed.IsSuccess)
            {
                StatusMessage = parsed.Error;
                return;
            }

            var candidate = parsed.Apply(template);
            var result = await detail.Workspace.CommitTemplateAsync(candidate, "Import rule frequencies", exactPreflight: true);
            StatusMessage = result.Outcome == ViewModels.Editing.EditApplyOutcome.Applied
                ? result.HasChange ? $"Imported {parsed.RowCount} rule frequencies." : "No changes."
                : result.Message;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            StatusMessage = $"The CSV could not be read: {exception.Message}";
        }
    }

    private IEnumerable<TransitionRuleRowViewModel> ScopeRows() =>
        SelectedTransition is null
            ? allRows
            : allRows.Where(row => row.TransitionId == SelectedTransition.Entry.TransitionId);

    private ParameterizationTemplate BuildCandidate(
        ParameterizationTemplate template,
        Func<TransitionRuleRowViewModel, double?, double?> valueSelector)
    {
        var filtered = ScopeRows().ToArray();
        var grouped = filtered.GroupBy(static row => row.TransitionId);
        var sets = template.TransitionRuleSets.ToBuilder();
        foreach (var group in grouped)
        {
            var transitionId = group.Key;
            var setIndex = -1;
            for (var index = 0; index < sets.Count; index++)
            {
                if (sets[index] is { } matchingSet &&
                    matchingSet.TransitionKind == TransitionKind.Kinetic &&
                    matchingSet.TransitionId == transitionId)
                {
                    setIndex = index;
                    break;
                }
            }

            if (setIndex < 0)
            {
                continue;
            }

            var set = sets[setIndex];
            var existing = (set.Rules.IsDefault ? ImmutableArray<RuleFrequencyEntry>.Empty : set.Rules)
                .Where(static rule => rule is not null)
                .ToDictionary(static rule => rule.RuleGeometryId, StringComparer.Ordinal);
            foreach (var row in group)
            {
                var value = valueSelector(row, existing.TryGetValue(row.Entry.RuleGeometryId, out var entry)
                    ? entry.Frequency.Value
                    : null);
                if (value is { } frequency)
                {
                    existing[row.Entry.RuleGeometryId] = new RuleFrequencyEntry(
                        row.Entry.RuleGeometryId,
                        new FrequencyHz(frequency));
                }
                else
                {
                    existing.Remove(row.Entry.RuleGeometryId);
                }
            }

            sets[setIndex] = set with
            {
                Rules = [.. existing.Values.OrderBy(static rule => rule.RuleGeometryId, StringComparer.Ordinal)],
            };
        }

        return template with { TransitionRuleSets = sets.ToImmutable() };
    }

    /// <summary>
    /// Finds and selects one rule row by transition and stable rule id.
    /// </summary>
    /// <param name="transitionId">The transition id.</param>
    /// <param name="ruleGeometryId">The stable rule id.</param>
    /// <param name="focus">Whether the request is a focus request.</param>
    /// <returns><see langword="true"/> when the rule row exists.</returns>
    public bool TrySelectRule(Guid transitionId, string ruleGeometryId, bool focus)
    {
        _ = focus;
        if (SelectedTransition is { } selected && selected.Entry.TransitionId != transitionId)
        {
            SelectedTransition = Transitions.FirstOrDefault(row => row.Entry.TransitionId == transitionId);
        }
        else if (SelectedTransition is null)
        {
            SelectedTransition = Transitions.FirstOrDefault(row => row.Entry.TransitionId == transitionId);
        }

        if (SelectedTransition is null || SelectedTransition.Entry.TransitionId != transitionId)
        {
            return false;
        }

        if (ValueFilter != ParameterizationValueFilter.All)
        {
            ValueFilter = ParameterizationValueFilter.All;
        }
        else
        {
            LoadRows();
        }

        var index = allRows.FindIndex(row =>
            row.TransitionId == transitionId &&
            string.Equals(row.Entry.RuleGeometryId, ruleGeometryId, StringComparison.Ordinal));
        if (index < 0)
        {
            return false;
        }

        PageIndex = index / PageSize;
        BuildPage();
        SelectedRule = Rows.FirstOrDefault(row =>
            row.TransitionId == transitionId &&
            string.Equals(row.Entry.RuleGeometryId, ruleGeometryId, StringComparison.Ordinal));
        return SelectedRule is not null;
    }

    private void LoadRows()
    {
        allRows.Clear();
        Rows.Clear();
        SelectedRule = null;
        HistogramRows.Clear();
        if (!detail.IsCurrentTemplate ||
            detail.Template is not { } template ||
            detail.Workspace.Compilation is not { IsSuccess: true } compilation)
        {
            NotifyPage();
            return;
        }

        var transitions = SelectedTransition is null ? Transitions.ToArray() : [SelectedTransition];
        foreach (var transition in transitions)
        {
            foreach (var row in ReadSlots(compilation, template, transition.Entry.TransitionId))
            {
                allRows.Add(row);
            }
        }

        var filtered = ValueFilter switch
        {
            ParameterizationValueFilter.Unset => allRows.Where(static row => !row.Entry.IsExplicit).ToList(),
            ParameterizationValueFilter.NonZero => allRows.Where(static row => row.Entry.IsExplicit && row.Entry.IsNonDefault).ToList(),
            _ => allRows.ToList(),
        };
        allRows.Clear();
        allRows.AddRange(filtered);
        BuildPage();
        LoadDistribution();
    }

    private TransitionRuleRowViewModel[] ReadSlots(
        ParameterizationWorkspaceCompilation compilation,
        ParameterizationTemplate template,
        Guid transitionId)
    {
        var result = new List<TransitionRuleRowViewModel>();
        var offset = 0;
        while (true)
        {
            var page = detail.Workspace.Source.GetRuleSetSlots(
                detail.Workspace.Session.Project,
                compilation,
                template,
                TransitionKind.Kinetic,
                transitionId,
                offset,
                500);
            if (page.Slots.IsDefaultOrEmpty)
            {
                break;
            }

            foreach (var slot in page.Slots)
            {
                result.Add(MapRow(slot, transitionId));
            }

            offset += page.Slots.Length;
            if (offset >= page.TotalCount)
            {
                break;
            }
        }

        return [.. result];
    }

    private TransitionRuleRowViewModel MapRow(ParameterizationRuleSlot slot, Guid transitionId)
    {
        var s0 = string.Join(" / ", slot.Nodes.Select(node => ParticleName(node.State0Particle)));
        var s1 = string.Join(" / ", slot.Nodes.Select(node => ParticleName(node.State1Particle)));
        var s2 = string.Join(" / ", slot.Nodes.Select(node => ParticleName(node.State2Particle)));
        var flags = slot.IsInverse || slot.DependentCount > 0
            ? string.Join(", ", new[]
            {
                slot.IsInverse ? "inverse" : string.Empty,
                slot.DependentCount > 0 ? "merged" : string.Empty,
            }.Where(static text => text.Length > 0))
            : "—";
        return new TransitionRuleRowViewModel(
            slot,
            transitionId,
            TransitionName(transitionId),
            s0,
            s1,
            s2,
            flags);
    }

    private void LoadDistribution()
    {
        HistogramRows.Clear();
        var distribution = detail.CurrentReport?.FrequencyDistribution;
        if (distribution?.Histogram is { IsDefaultOrEmpty: false } buckets)
        {
            foreach (var bucket in buckets)
            {
                HistogramRows.Add(new FrequencyHistogramRowViewModel(bucket.Label, bucket.Count));
            }
        }

        OnPropertyChanged(nameof(MinimumFrequencyText));
        OnPropertyChanged(nameof(MedianFrequencyText));
        OnPropertyChanged(nameof(MaximumFrequencyText));
    }

    private void BuildPage()
    {
        var previousRule = SelectedRule;
        Rows.Clear();
        var start = pageIndex * PageSize;
        foreach (var row in allRows.Skip(start).Take(PageSize))
        {
            Rows.Add(row);
        }

        SelectedRule = previousRule is null
            ? Rows.FirstOrDefault()
            : Rows.FirstOrDefault(row =>
                row.TransitionId == previousRule.TransitionId &&
                string.Equals(row.Entry.RuleGeometryId, previousRule.Entry.RuleGeometryId, StringComparison.Ordinal))
                ?? Rows.FirstOrDefault();
        NotifyPage();
    }

    private void MovePage(int delta)
    {
        var next = Math.Clamp(pageIndex + delta, 0, Math.Max(0, PageCount - 1));
        if (next == pageIndex)
        {
            return;
        }

        PageIndex = next;
        BuildPage();
    }

    private void NotifyPage()
    {
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(PageText));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    private static bool TryParseFrequency(string text, out double frequency, out string? error)
    {
        frequency = 0.0;
        error = null;
        if (!NumericExpression.TryParse(text, out frequency, out error))
        {
            return false;
        }

        if (!IsValidFrequency(frequency))
        {
            error = "Frequency must be finite, positive, and quantizable to 12 decimals.";
            return false;
        }

        return true;
    }

    private static bool IsValidFrequency(double frequency) =>
        double.IsFinite(frequency) && frequency > 0.0 && double.IsFinite(frequency * 1e12);

    private static string FormatFrequency(double? value) =>
        value is null ? "—" : string.Create(CultureInfo.InvariantCulture, $"{value.Value:G} Hz");

    private string TransitionName(Guid id) =>
        detail.Workspace.Session.Project.KineticTransitions.FirstOrDefault(transition => transition.Id.Value == id)?.Name
        ?? id.ToString("D", CultureInfo.InvariantCulture);

    private string ParticleName(ParticleId id) =>
        id == ParticleId.Void
            ? "∅"
            : detail.Workspace.Session.Project.Particles.FirstOrDefault(particle => particle.Id == id)?.Name
                ?? id.Value.ToString("D", CultureInfo.InvariantCulture);

    private static string FileName(string path)
    {
        var normalized = path.Replace('\\', '/');
        var index = normalized.LastIndexOf('/');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }

    private void NotifyCommands()
    {
        FillDefaultCommand.NotifyCanExecuteChanged();
        ScaleCommand.NotifyCanExecuteChanged();
        ClearEntriesCommand.NotifyCanExecuteChanged();
        CopyTransitionSetCommand.NotifyCanExecuteChanged();
        ApplyFrequencyCommand.NotifyCanExecuteChanged();
        ClearFrequencyCommand.NotifyCanExecuteChanged();
        ImportCsvCommand.NotifyCanExecuteChanged();
        ExportCsvCommand.NotifyCanExecuteChanged();
    }
}
