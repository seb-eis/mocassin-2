// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Deterministic scene counts used by summaries and tests.
/// </summary>
/// <param name="Nodes">The total scene node count.</param>
/// <param name="Atoms">The number of atom instances.</param>
/// <param name="Sites">The number of site descriptors represented.</param>
/// <param name="Transitions">The number of transition paths/segments.</param>
/// <param name="Pairs">The number of pair geometries.</param>
/// <param name="Clusters">The number of clusters.</param>
/// <param name="Labels">The number of label anchors.</param>
/// <param name="EstimatedGpuBytes">The deterministic GPU byte estimate.</param>
internal sealed record ViewerSceneStatistics(
    int Nodes,
    int Atoms,
    int Sites,
    int Transitions,
    int Pairs,
    int Clusters,
    int Labels,
    long EstimatedGpuBytes);
