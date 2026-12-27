// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.JobTemplates.Rows;

internal sealed class JobTemplateDopingRowViewModel : ObservableObject
{
    private readonly Action? fractionChanged;
    private string fractionText;
    private int requestedPrimary;
    private int appliedPrimary;
    private int appliedDependent;
    private string effectiveFractionText = "—";
    private string statusText = "Pending apply";
    private string chargeContributionText = "—";
    private string neutralityContributionText = "—";

    public JobTemplateDopingRowViewModel(
        DopingId dopingId,
        string name,
        int priority,
        double fraction,
        Action? fractionChanged = null)
    {
        DopingId = dopingId;
        Name = name;
        Priority = priority;
        this.fractionChanged = fractionChanged;
        fractionText = fraction.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }

    public DopingId DopingId { get; }
    public string Name { get; }
    public int Priority { get; }
    public string PriorityText => Priority.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string DopingIdText => DopingId.Value.ToString("D");

    public string FractionText
    {
        get => fractionText;
        set
        {
            if (SetProperty(ref fractionText, value ?? string.Empty))
            {
                fractionChanged?.Invoke();
            }
        }
    }

    public int RequestedPrimary { get => requestedPrimary; set => SetProperty(ref requestedPrimary, value); }
    public int AppliedPrimary { get => appliedPrimary; set => SetProperty(ref appliedPrimary, value); }
    public int AppliedDependent { get => appliedDependent; set => SetProperty(ref appliedDependent, value); }
    public string EffectiveFractionText { get => effectiveFractionText; set => SetProperty(ref effectiveFractionText, value); }
    public string StatusText { get => statusText; set => SetProperty(ref statusText, value); }
    public string ChargeContributionText { get => chargeContributionText; set => SetProperty(ref chargeContributionText, value); }
    public string NeutralityContributionText { get => neutralityContributionText; set => SetProperty(ref neutralityContributionText, value); }
    public string AppliedText => $"{AppliedPrimary}";
    public string DependentText => $"{AppliedDependent}";
}
