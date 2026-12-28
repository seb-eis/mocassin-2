// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>ViewerStyleOverrides.</summary>
public sealed record ViewerStyleOverrides(IReadOnlyDictionary<string, ViewerObjectStyle> ByCategory,
    IReadOnlyDictionary<Guid, ViewerObjectStyle> ByObjectId)
{
    /// <summary>Empty.</summary>
    public static ViewerStyleOverrides Empty { get; } = new(new Dictionary<string, ViewerObjectStyle>(), new Dictionary<Guid, ViewerObjectStyle>());
}
