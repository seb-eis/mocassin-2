// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Structure;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The stable-environment live totals derived from the shared energy preview. Pair images are a presentation
/// count over <see cref="PairInteractionPreview.EquivalentImages"/>; pair geometries are the reduced shell count.
/// </summary>
internal sealed class EnergyStableSummaryViewModel : ObservableObject
{
    private long stableP1Positions;
    private long pairImages;
    private int pairGeometries;
    private long uniquePairTables;
    private long estimatedMemoryBytes;
    private string diagnosticsText = string.Empty;
    private bool hasDiagnostics;

    /// <summary>Gets the stable P1 position count.</summary>
    public long StableP1Positions
    {
        get => stableP1Positions;
        private set => SetProperty(ref stableP1Positions, value);
    }

    /// <summary>Gets the stable pair-image count.</summary>
    public long PairImages
    {
        get => pairImages;
        private set => SetProperty(ref pairImages, value);
    }

    /// <summary>Gets the stable reduced pair-geometry count.</summary>
    public int PairGeometries
    {
        get => pairGeometries;
        private set => SetProperty(ref pairGeometries, value);
    }

    /// <summary>Gets the distinct stable pair-table count.</summary>
    public long UniquePairTables
    {
        get => uniquePairTables;
        private set => SetProperty(ref uniquePairTables, value);
    }

    /// <summary>Gets the estimated stable pair-table memory in bytes.</summary>
    public long EstimatedMemoryBytes
    {
        get => estimatedMemoryBytes;
        private set
        {
            if (SetProperty(ref estimatedMemoryBytes, value))
            {
                OnPropertyChanged(nameof(MemoryText));
            }
        }
    }

    /// <summary>Gets the human-readable memory estimate.</summary>
    public string MemoryText => FormatBytes(EstimatedMemoryBytes);

    /// <summary>Gets the structured diagnostics.</summary>
    public string DiagnosticsText
    {
        get => diagnosticsText;
        private set => SetProperty(ref diagnosticsText, value);
    }

    /// <summary>Gets a value indicating whether diagnostics are present.</summary>
    public bool HasDiagnostics
    {
        get => hasDiagnostics;
        private set => SetProperty(ref hasDiagnostics, value);
    }

    /// <summary>
    /// Replaces the stable totals.
    /// </summary>
    /// <param name="cost">The shared cost preview, or null.</param>
    /// <param name="pairs">The shared pair preview, or null.</param>
    /// <param name="sites">The site lookup.</param>
    /// <param name="diagnostics">The preview diagnostics.</param>
    public void Update(
        EnergyCostPreview? cost,
        ImmutableArray<PairInteractionPreview>? pairs,
        IReadOnlyDictionary<Guid, CellSite> sites,
        ImmutableArray<Diagnostic> diagnostics)
    {
        StableP1Positions = cost?.StableP1PositionCount ?? 0;
        PairInteractionPreview[] stablePairs = pairs is null
            ? []
            : [.. pairs.Value.Where(pair => IsStable(sites, pair.SiteAId) && IsStable(sites, pair.SiteBId))];
        PairGeometries = stablePairs.Length;
        PairImages = stablePairs.Sum(
            static pair => (long)Math.Max(1, pair.EquivalentImages.IsDefault ? 0 : pair.EquivalentImages.Length));
        UniquePairTables = stablePairs.Select(static pair => pair.EnergyId).Distinct(StringComparer.Ordinal).LongCount();
        DiagnosticsText = diagnostics.IsDefaultOrEmpty
            ? string.Empty
            : string.Join(
                Environment.NewLine,
                diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
        HasDiagnostics = !diagnostics.IsDefaultOrEmpty;
    }

    /// <summary>
    /// Sets the memory estimate from the shared model particle count.
    /// </summary>
    /// <param name="particleCount">The authored particle count; the implicit void adds one.</param>
    public void SetParticleCount(int particleCount) =>
        EstimatedMemoryBytes = UniquePairTables * (particleCount + 1L) * (particleCount + 1L) * sizeof(double);

    private static bool IsStable(IReadOnlyDictionary<Guid, CellSite> sites, Mocassin.Core.Ids.CellSiteId siteId) =>
        sites.TryGetValue(siteId.Value, out var site) && site.Stability == SiteStability.Stable;

    internal static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        if (bytes < 1024 * 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d:0.0} KiB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024d):0.0} MiB");
    }
}
