// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;
using Mocassin.Packages.Jobs;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// The read-only doping-sequence visual: one row per doping in priority order with the authored exchanges/ratio and
/// the applied counts from the current preview report.
/// </summary>
internal sealed partial class DopingSequenceViewModel : ObservableObject
{
    /// <summary>Gets the ordered sequence rows.</summary>
    public ObservableCollection<DopingSequenceRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Rebuilds the sequence from the current model and, when present, the preview report. The report is looked up by
    /// <see cref="DopingId"/>; no count or charge is computed here.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="report">The current preview report, or <see langword="null"/>.</param>
    public void Refresh(ProjectModel project, DopingReport? report)
    {
        ArgumentNullException.ThrowIfNull(project);
        var applications = report is null
            ? new Dictionary<DopingId, DopingApplication>()
            : report.Applications
                .GroupBy(static application => application.DopingId)
                .ToDictionary(static group => group.Key, static group => group.First());

        Rows.Clear();
        IEnumerable<Doping> dopings = project.Dopings.IsDefault
            ? Enumerable.Empty<Doping>()
            : project.Dopings.OrderBy(static doping => doping.Priority).ThenBy(static doping => doping.Id.Value);
        foreach (var doping in dopings)
        {
            var primaryDelta = DopingText.Delta(project, doping.PrimaryExchangeId);
            var dependentDelta = DopingText.Delta(project, doping.DependentExchangeId);
            var applied = applications.TryGetValue(doping.Id, out var application)
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"applied {application.AppliedPrimary} primary / {application.AppliedDependent} dependent " +
                    $"(effective {DopingText.EffectiveFractionText(application.EffectiveFraction)})")
                : "not previewed";
            Rows.Add(new DopingSequenceRowViewModel(
                doping.Priority.ToString(CultureInfo.InvariantCulture),
                doping.Name,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{DopingText.ExchangeName(project, doping.PrimaryExchangeId)} " +
                    $"Δq {DopingText.DeltaText(primaryDelta)}"),
                doping.DependentExchangeId is null
                    ? "none"
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"{DopingText.ExchangeName(project, doping.DependentExchangeId)} " +
                        $"Δq {DopingText.DeltaText(dependentDelta)}"),
                doping.ChargeCompensation ? "compensation on" : "compensation off",
                DopingText.RatioText(primaryDelta, dependentDelta, doping.ChargeCompensation),
                applied));
        }
    }
}

/// <summary>
/// One read-only sequence row.
/// </summary>
internal sealed record DopingSequenceRowViewModel(
    string PriorityText,
    string Name,
    string PrimaryText,
    string DependentText,
    string CompensationText,
    string RatioText,
    string AppliedText);
