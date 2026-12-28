// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Typed identity attached to a scene node or instance for picking, selection, navigation, and summaries.
/// </summary>
/// <param name="Domain">The non-empty domain that identifies the kind of project object, for example an atom, pair, or transition.</param>
/// <param name="ObjectId">The optional stable project object identifier.</param>
/// <param name="StableId">The optional stable non-GUID identifier used by summaries and diagnostics.</param>
/// <param name="Detail">An optional human-readable detail line shown in selection and hover overlays.</param>
/// <param name="Location">The optional cell, position, and instance location for lattice objects.</param>
/// <remarks>
/// Unknown domains are inspector-only and never throw in the viewer. Tags are value records and can be compared
/// with value equality.
/// </remarks>
public sealed record SceneTag(string Domain, Guid? ObjectId = null, string? StableId = null, string? Detail = null,
    SceneLocation? Location = null);
