// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Scenes;

/// <summary>
/// Style overrides keyed by node category and stable object identifier.
/// </summary>
/// <param name="ByCategory">Overrides applied to nodes whose category matches.</param>
/// <param name="ByObjectId">Overrides applied to nodes whose tag object identifier matches; these take precedence over category overrides.</param>
public sealed record ViewerStyleOverrides(IReadOnlyDictionary<string, ViewerObjectStyle> ByCategory,
    IReadOnlyDictionary<Guid, ViewerObjectStyle> ByObjectId)
{
    /// <summary>
    /// Gets an override set that changes nothing.
    /// </summary>
    public static ViewerStyleOverrides Empty { get; } = new(new Dictionary<string, ViewerObjectStyle>(), new Dictionary<Guid, ViewerObjectStyle>());
}
