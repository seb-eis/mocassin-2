// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
namespace Mocassin.Rendering.Scenes;
/// <summary>SceneTag.</summary>
public sealed record SceneTag(string Domain, Guid? ObjectId = null, string? StableId = null, string? Detail = null,
    SceneLocation? Location = null);
