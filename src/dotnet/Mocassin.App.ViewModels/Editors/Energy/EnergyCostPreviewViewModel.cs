// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Diagnostics;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The advisory energy-cost panel foundation. 25A1 shows the shared preview counts only; the explicit compile
/// preview belongs to 25A2.
/// </summary>
internal sealed class EnergyCostPreviewViewModel : ObservableObject
{
    private long stableP1Positions;
    private long pairImages;
    private int pairGeometries;
    private long uniquePairTables;
    private int clusters;
    private long uniquePermutations;
    private long estimatedMemoryBytes;
    private string diagnosticsText = string.Empty;
    private bool hasDiagnostics;
    private bool isAvailable;

    /// <summary>Gets the stable P1 position count.</summary>
    public long StableP1Positions
    {
        get => stableP1Positions;
        private set => SetProperty(ref stableP1Positions, value);
    }

    /// <summary>Gets the all-environment sampled pair-image count.</summary>
    public long PairImages
    {
        get => pairImages;
        private set => SetProperty(ref pairImages, value);
    }

    /// <summary>Gets the all-environment reduced pair-geometry count.</summary>
    public int PairGeometries
    {
        get => pairGeometries;
        private set => SetProperty(ref pairGeometries, value);
    }

    /// <summary>Gets the distinct pair-table count.</summary>
    public long UniquePairTables
    {
        get => uniquePairTables;
        private set => SetProperty(ref uniquePairTables, value);
    }

    /// <summary>Gets the authored cluster count.</summary>
    public int Clusters
    {
        get => clusters;
        private set => SetProperty(ref clusters, value);
    }

    /// <summary>Gets the total unique cluster permutation count.</summary>
    public long UniquePermutations
    {
        get => uniquePermutations;
        private set => SetProperty(ref uniquePermutations, value);
    }

    /// <summary>Gets the estimated energy-table memory in bytes.</summary>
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
    public string MemoryText => EnergyStableSummaryViewModel.FormatBytes(EstimatedMemoryBytes);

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

    /// <summary>Gets a value indicating whether a preview is available.</summary>
    public bool IsAvailable
    {
        get => isAvailable;
        private set => SetProperty(ref isAvailable, value);
    }

    private readonly string compilePreviewNote = "Compile preview arrives with 25A2; this panel is advisory.";
    private readonly string estimatedRulesText = "— (transition preview/25C)";

    /// <summary>Gets the advisory/unavailable label.</summary>
    public string AvailabilityText => IsAvailable
        ? "Advisory, per unit cell (1,1,1)"
        : "Preview unavailable";

    /// <summary>Gets the compile-preview deferral text.</summary>
    public string CompilePreviewNote => compilePreviewNote;

    /// <summary>Gets the estimated-rule-count deferral text.</summary>
    public string EstimatedRulesText => estimatedRulesText;

    /// <summary>
    /// Replaces the advisory counts.
    /// </summary>
    /// <param name="cost">The shared cost preview, or null.</param>
    /// <param name="pairs">The shared pair preview, or null.</param>
    /// <param name="diagnostics">The preview diagnostics.</param>
    public void Update(
        EnergyCostPreview? cost,
        ImmutableArray<PairInteractionPreview>? pairs,
        ImmutableArray<Diagnostic> diagnostics)
    {
        if (cost is null)
        {
            IsAvailable = false;
            StableP1Positions = 0;
            PairImages = 0;
            PairGeometries = 0;
            UniquePairTables = 0;
            Clusters = 0;
            UniquePermutations = 0;
            EstimatedMemoryBytes = 0;
        }
        else
        {
            IsAvailable = true;
            StableP1Positions = cost.StableP1PositionCount;
            PairImages = cost.PairImageCount;
            PairGeometries = pairs is null ? 0 : pairs.Value.Length;
            UniquePairTables = cost.UniquePairInteractionCount;
            Clusters = cost.ClusterCosts.IsDefault ? 0 : cost.ClusterCosts.Length;
            UniquePermutations = cost.ClusterCosts.IsDefault
                ? 0
                : cost.ClusterCosts.Sum(static cluster => cluster.UniquePermutationCount);
            EstimatedMemoryBytes = cost.EstimatedMemoryBytes;
        }

        DiagnosticsText = diagnostics.IsDefaultOrEmpty
            ? string.Empty
            : string.Join(
                "\n",
                diagnostics.Select(static diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
        HasDiagnostics = !diagnostics.IsDefaultOrEmpty;
        OnPropertyChanged(nameof(MemoryText));
        OnPropertyChanged(nameof(AvailabilityText));
    }
}
