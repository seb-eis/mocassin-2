// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Lattice.Preview;

/// <summary>
/// One editable doping fraction in the preview panel. The row owns its text; the panel parses it and schedules the
/// preview. The 25B2 panel never computes a count from the fraction.
/// </summary>
internal sealed partial class DopingFractionRowViewModel : ObservableObject
{
    private readonly Action changeCallback;
    private string name;
    private string fractionText;

    /// <summary>
    /// Initializes a fraction row.
    /// </summary>
    /// <param name="dopingId">The doping id.</param>
    /// <param name="name">The doping name.</param>
    /// <param name="fraction">The initial fraction.</param>
    /// <param name="changed">The callback invoked after a text change.</param>
    public DopingFractionRowViewModel(
        DopingId dopingId,
        string name,
        double fraction,
        Action changed)
    {
        DopingId = dopingId;
        this.name = name;
        fractionText = fraction.ToString("R", CultureInfo.InvariantCulture);
        changeCallback = changed ?? throw new ArgumentNullException(nameof(changed));
    }

    /// <summary>Gets the doping id.</summary>
    public DopingId DopingId { get; }

    /// <summary>Gets the doping name.</summary>
    public string Name
    {
        get => name;
        private set => SetProperty(ref name, value);
    }

    /// <summary>Updates the visible doping name after a model edit.</summary>
    /// <param name="value">The new name.</param>
    public void UpdateName(string value) => Name = value ?? string.Empty;

    /// <summary>Gets or sets the invariant fraction text.</summary>
    public string FractionText
    {
        get => fractionText;
        set
        {
            if (SetProperty(ref fractionText, value ?? string.Empty))
            {
                changeCallback();
            }
        }
    }

    /// <summary>
    /// Tries to parse the row's fraction as a finite value in [0,1].
    /// </summary>
    /// <param name="fraction">The parsed fraction.</param>
    /// <returns><see langword="true"/> when the text is valid.</returns>
    public bool TryGetFraction(out double fraction) =>
        double.TryParse(
            FractionText,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out fraction)
        && double.IsFinite(fraction)
        && fraction is >= 0.0 and <= 1.0;
}

/// <summary>
/// One requested/applied doping row projected from <c>DopingReport.Applications</c>.
/// </summary>
internal sealed record DopingApplicationRowViewModel(
    string DopingName,
    int Priority,
    string RequestedFractionText,
    int AvailablePrimary,
    int RequestedPrimary,
    int AppliedPrimary,
    int AppliedDependent,
    string EffectiveFractionText);

/// <summary>
/// One remaining-population row projected from <c>LatticePreview.RemainingPopulations</c>.
/// </summary>
internal sealed record RemainingPopulationRowViewModel(
    string SiteName,
    string ParticleName,
    int Count);

/// <summary>
/// One diagnostic row from the preview service.
/// </summary>
internal sealed record DiagnosticRowViewModel(
    string Code,
    string SeverityText,
    string Message,
    bool IsError)
{
    /// <summary>
    /// Creates a row from a diagnostic.
    /// </summary>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <returns>The row.</returns>
    public static DiagnosticRowViewModel From(Diagnostic diagnostic) =>
        new(
            diagnostic.Code,
            diagnostic.Severity.ToString(),
            diagnostic.Message,
            diagnostic.Severity == DiagnosticSeverity.Error);
}

/// <summary>
/// One simulation choice in the job-count section.
/// </summary>
internal sealed record SimulationChoiceViewModel(SimulationId Id, string Name);
