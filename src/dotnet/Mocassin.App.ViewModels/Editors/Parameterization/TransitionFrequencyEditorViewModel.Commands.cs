// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

internal sealed partial class TransitionFrequencyEditorViewModel
{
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
