// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Semantic kind of a scene node.
/// </summary>
public enum SceneNodeKind
{
    /// <summary>Cell frame or unit-cell edge geometry.</summary>
    Cell,

    /// <summary>Atomic site or species marker.</summary>
    Atom,

    /// <summary>Bond, pair, or interaction cylinder/polygon.</summary>
    Bond,

    /// <summary>Directed transition arrow.</summary>
    Arrow,

    /// <summary>Filled polygon or marker primitive.</summary>
    Polygon,

    /// <summary>Non-pickable label marker always excluded from picking.</summary>
    Label,
}
