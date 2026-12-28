// SPDX-License-Identifier: MIT

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Optional internal recovery seam used by the per-window session to recreate a shared device/pool once after
/// a backend reports <see cref="IRenderBackend.ContextLost"/>.
/// </summary>
internal interface IRenderBackendRecovery
{
    /// <summary>
    /// Releases per-lease renderer/resource objects on the current device before the shared pool is replaced.
    /// </summary>
    public void PrepareForDeviceRecreation();

    /// <summary>
    /// Acquires the freshly created shared device/pool and recreates per-lease renderer resources.
    /// </summary>
    public void RecreateAfterDeviceLoss();

    /// <summary>
    /// Reports that recovery is unavailable (second failure or recreation failure) so the host can fall back.
    /// </summary>
    public void MarkDeviceLossUnrecoverable(string reason);
}
