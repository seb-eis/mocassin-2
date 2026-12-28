// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.

using Mocassin.Rendering.Backend.Sessions;

namespace Mocassin.Rendering.Backend.Software;

/// <summary>
/// Factory for the always-available deterministic software 2D projection backend.
/// </summary>
public sealed class Software2DRenderBackendFactory : IRenderBackendFactory
{
    /// <inheritdoc />
    public string BackendId => "software2d";

    /// <inheritdoc />
    public RenderBackendKind Kind => RenderBackendKind.Software2D;

    /// <inheritdoc />
    public int Priority => -1000;

    /// <inheritdoc />
    public RenderBackendProbe Probe(RenderEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return new RenderBackendProbe(true, "Software2D", "Deterministic CPU 2D projection is always available.");
    }

    /// <inheritdoc />
    public IRenderBackend Create(IRenderBackendCreateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new Software2DRenderBackend();
    }
}
