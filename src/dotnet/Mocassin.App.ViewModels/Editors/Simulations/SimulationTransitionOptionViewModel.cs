// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Model.Transitions;

namespace Mocassin.App.ViewModels.Editors.Simulations;

/// <summary>
/// One row in the simulation transition checkbox list.
/// </summary>
internal sealed partial class SimulationTransitionOptionViewModel : ObservableObject
{
    private readonly Action<SimulationTransitionOptionViewModel, bool> onToggled;
    private bool isChecked;
    private bool suppress;

    /// <summary>
    /// Initializes a transition option row.
    /// </summary>
    public SimulationTransitionOptionViewModel(
        TransitionRef reference,
        string name,
        string mechanism,
        string pathLengthText,
        string expectedRulesText,
        int usageCount,
        bool isChecked,
        Action<SimulationTransitionOptionViewModel, bool> onToggled)
    {
        Reference = reference;
        Name = name;
        Mechanism = mechanism;
        ChainName = mechanism;
        Pattern = string.Empty;
        PathLengthText = pathLengthText;
        ExpectedRulesText = expectedRulesText;
        UsageCount = usageCount;
        this.isChecked = isChecked;
        this.onToggled = onToggled;
    }

    /// <summary>Gets the transition reference.</summary>
    public TransitionRef Reference { get; }

    /// <summary>Gets the transition display name.</summary>
    public string Name { get; }

    /// <summary>Gets the owning chain and pattern description.</summary>
    public string Mechanism { get; }

    /// <summary>Gets the chain name.</summary>
    public string ChainName { get; }

    /// <summary>Gets the chain pattern name.</summary>
    public string Pattern { get; }

    /// <summary>Gets the path length text.</summary>
    public string PathLengthText { get; }

    /// <summary>Gets the expected-rule count text.</summary>
    public string ExpectedRulesText { get; }

    /// <summary>Gets the number of simulations referencing the transition.</summary>
    public int UsageCount { get; }

    /// <summary>Gets the usage text.</summary>
    public string UsageText => UsageCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets the labelled path-length text.</summary>
    public string PathLengthDisplayText => $"Path length: {PathLengthText} points";

    /// <summary>Gets the labelled expected-rules text with the conservation-filtering caveat.</summary>
    public string ExpectedRulesDisplayText =>
        $"Expected rules (before conservation filtering): {ExpectedRulesText}";

    /// <summary>Gets the labelled usage text.</summary>
    public string UsageDisplayText =>
        UsageCount == 1 ? "Usage: 1 simulation" : $"Usage: {UsageCount} simulations";

    /// <summary>Gets the accessible checkbox name including the transition name.</summary>
    public string CheckBoxAccessibleName => $"Assign transition {Name}";

    /// <summary>Gets or sets a value indicating whether the row is checked.</summary>
    public bool IsChecked
    {
        get => isChecked;
        set
        {
            if (!SetProperty(ref isChecked, value) || suppress)
            {
                return;
            }

            onToggled(this, value);
        }
    }

    /// <summary>Sets the checked state without invoking the toggle callback.</summary>
    public void SetCheckedSilently(bool value)
    {
        suppress = true;
        try
        {
            IsChecked = value;
        }
        finally
        {
            suppress = false;
        }
    }
}
