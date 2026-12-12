// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.ViewModels.Editors.Transitions.Preview;

/// <summary>
/// The shared transition summary facts shown on the KMC and MMC documents. All counts are advisory; the
/// compiler preview remains authoritative.
/// </summary>
internal sealed class TransitionSummaryViewModel : ObservableObject
{
    private string chainText = "—";
    private int positionCount;
    private string expandedPathsText = "—";
    private string expectedRulesText = "—";
    private string inverseText = "—";
    private string reverseText = "—";
    private string validationText = "—";

    /// <summary>Gets the chain name and pattern.</summary>
    public string ChainText
    {
        get => chainText;
        private set => SetProperty(ref chainText, value);
    }

    /// <summary>Gets the chain position count.</summary>
    public int PositionCount
    {
        get => positionCount;
        private set => SetProperty(ref positionCount, value);
    }

    /// <summary>Gets the expanded-path count text.</summary>
    public string ExpandedPathsText
    {
        get => expandedPathsText;
        private set => SetProperty(ref expandedPathsText, value);
    }

    /// <summary>Gets the expected-rule count text, labelled before conservation filtering.</summary>
    public string ExpectedRulesText
    {
        get => expectedRulesText;
        private set => SetProperty(ref expectedRulesText, value);
    }

    /// <summary>Gets the derived automatic-inverse text.</summary>
    public string InverseText
    {
        get => inverseText;
        private set => SetProperty(ref inverseText, value);
    }

    /// <summary>Gets the reverse-link state text.</summary>
    public string ReverseText
    {
        get => reverseText;
        private set => SetProperty(ref reverseText, value);
    }

    /// <summary>Gets the validation-state text.</summary>
    public string ValidationText
    {
        get => validationText;
        private set => SetProperty(ref validationText, value);
    }

    /// <summary>
    /// Updates the summary from the current chain, preview, reverse state, and validation diagnostics.
    /// </summary>
    /// <param name="chain">The current chain, or null.</param>
    /// <param name="preview">The shared transition preview, or null.</param>
    /// <param name="hasReverse">Whether an explicit reverse link is present.</param>
    /// <param name="diagnostics">The current transition validation diagnostics.</param>
    /// <param name="formIncomplete">Whether exact-field or section checks currently block the form.</param>
    public void Update(
        TransitionChain? chain,
        TransitionPreview? preview,
        bool hasReverse,
        IReadOnlyList<Diagnostic> diagnostics,
        bool formIncomplete = false)
    {
        ChainText = chain is null ? "—" : $"{chain.Name} ({chain.Pattern})";
        PositionCount = chain is null || chain.GroupIds.IsDefault ? 0 : chain.GroupIds.Length;
        ExpandedPathsText = preview is null
            ? "—"
            : preview.ExpandedPaths.Length.ToString(CultureInfo.InvariantCulture);
        ExpectedRulesText = preview is null
            ? "—"
            : preview.ExpectedRuleCount.ToString(CultureInfo.InvariantCulture);
        InverseText = chain is null
            ? "—"
            : $"{(TransitionChainPatterns.GeneratesReverse(chain.Pattern) ? "yes" : "no")} (derived from the pattern)";
        ReverseText = hasReverse ? "explicit reverse link" : "no explicit reverse link";
        var errors = diagnostics.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var warnings = diagnostics.Count(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning);
        ValidationText = formIncomplete
            ? "Incomplete form; fix the highlighted fields."
            : errors == 0 && warnings == 0
                ? "OK"
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{errors} error(s), {warnings} warning(s)");
    }
}
