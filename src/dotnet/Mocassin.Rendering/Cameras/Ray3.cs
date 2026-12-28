// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
using System.Numerics;

namespace Mocassin.Rendering.Cameras;
/// <summary>Ray3.</summary>
public readonly record struct Ray3(Vector3 Origin, Vector3 Direction);
