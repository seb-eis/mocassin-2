// SPDX-License-Identifier: MIT

#pragma warning disable CA1031 // Backend initialization/recovery failures are converted into a neutral lease result.

namespace Mocassin.Rendering.Backend.Sessions;

/// <summary>
/// Per-window session that shares disposable device state across leases, enforces the four-GPU-lease and 800 MB
/// GPU-pool budgets, admits software leases independently, and performs one shared device-pool recovery attempt
/// after context loss.
/// </summary>
/// <remarks>
/// All lease, budget, and shared-state mutations are serialized by an internal lock. The four-lease cap and
/// 800 MB pool budget apply only to GPU leases; software leases neither consume GPU slots nor charge the GPU pool.
/// Shared device state is released when the last GPU-counting lease is released, even while software leases remain.
/// A backend context loss disposes shared states and asks every lease to recreate its device resources once; a
/// second loss or a failed recreation marks the backend unrecoverable so the host switches to software fallback.
/// </remarks>
internal sealed class RenderWindowSession : IRenderWindowSession
{
    private const long maxPoolBytes = 800L * 1024 * 1024;
    private const int maxGpuLeases = 4;
    private readonly object sync = new();
    private readonly Dictionary<Guid, RenderBackendLease> leases = [];
    private readonly Dictionary<string, IDisposable> states = new(StringComparer.Ordinal);
    private int disposed;
    private int recoveryAttempted;
    private int pendingGpuLeases;

    /// <summary>
    /// Initializes a render-window session from its descriptor.
    /// </summary>
    /// <param name="descriptor">The window identifier and platform for the session.</param>
    public RenderWindowSession(RenderWindowDescriptor descriptor)
    {
        WindowId = descriptor.WindowId;
        Platform = descriptor.Platform;
    }

    /// <inheritdoc />
    public RenderWindowId WindowId { get; }

    /// <inheritdoc />
    public RenderSurfacePlatform Platform { get; }

    /// <inheritdoc />
    public int ActiveLeaseCount
    {
        get
        {
            lock (sync)
            {
                return leases.Count;
            }
        }
    }

    /// <inheritdoc />
    public long EstimatedGpuBytes
    {
        get
        {
            lock (sync)
            {
                return leases.Values
                    .Where(static lease => lease.CountsTowardGpuLimit)
                    .Sum(static lease => (long)lease.BudgetBytes);
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;

    /// <inheritdoc />
    public RenderLeaseResult AcquireLease(IRenderBackendFactory factory, RenderSurface surface, int budgetBytes)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(surface);
        if (Volatile.Read(ref disposed) != 0)
        {
            return new RenderLeaseResult(false, null, "SessionDisposed", "The render window session is disposed.");
        }

        if (surface.Platform != Platform)
        {
            return new RenderLeaseResult(false, null, "PlatformMismatch", "The render surface platform does not match the session.");
        }

        if (budgetBytes <= 0)
        {
            return new RenderLeaseResult(false, null, "InvalidBudget", "The render lease budget must be positive.");
        }

        var countsTowardGpu = factory.Kind != RenderBackendKind.Software2D;
        lock (sync)
        {
            if (countsTowardGpu)
            {
                var gpuLeaseCount = 0;
                long gpuBytes = 0;
                foreach (var active in leases.Values)
                {
                    if (!active.CountsTowardGpuLimit)
                    {
                        continue;
                    }

                    gpuLeaseCount++;
                    gpuBytes += active.BudgetBytes;
                }

                if (gpuLeaseCount >= maxGpuLeases)
                {
                    return new RenderLeaseResult(false, null, "LeaseLimitExceeded", "At most four visible GPU leases are allowed per window.");
                }

                if (gpuBytes + budgetBytes > maxPoolBytes)
                {
                    return new RenderLeaseResult(false, null, "PoolBudgetExceeded", "The per-window GPU budget would be exceeded.");
                }

                pendingGpuLeases++;
            }
        }

        IRenderBackend? backend = null;
        var backendOwned = false;
        var leaseAdded = false;
        var pendingReserved = countsTowardGpu;
        var cleanupCompleted = false;
        IDisposable[]? statesToDispose = null;

        void DisposeCapturedStates()
        {
            var snapshot = statesToDispose;
            statesToDispose = null;
            DisposeStateSnapshot(snapshot);
        }

        void CleanupUnregisteredAcquisition()
        {
            if (cleanupCompleted)
            {
                return;
            }

            if (backendOwned && backend is not null)
            {
                backendOwned = false;
                try
                {
                    backend.StatusChanged -= OnBackendStatus;
                    backend.ContextLost -= OnBackendContextLost;
                    backend.Dispose();
                }
                catch
                {
                    // Dispose is best effort after a failed initialization or disposal.
                }
            }

            lock (sync)
            {
                if (pendingReserved)
                {
                    pendingReserved = false;
                    pendingGpuLeases--;
                }

                if (countsTowardGpu && !leaseAdded)
                {
                    statesToDispose ??= TakeStatesIfNoGpuOwnersLocked();
                }
            }

            DisposeCapturedStates();
            cleanupCompleted = true;
        }

        try
        {
            backend = factory.Create(new BackendCreateContext(this, WindowId, Platform, budgetBytes));
            backendOwned = true;
            backend.Initialize(surface);
            backend.StatusChanged += OnBackendStatus;
            backend.ContextLost += OnBackendContextLost;
            var lease = new RenderBackendLease(this, backend, budgetBytes, countsTowardGpu);
            var disposedBeforeAdd = false;
            lock (sync)
            {
                if (pendingReserved)
                {
                    pendingReserved = false;
                    pendingGpuLeases--;
                }

                if (Volatile.Read(ref disposed) != 0)
                {
                    disposedBeforeAdd = true;
                }
                else
                {
                    leases.Add(lease.LeaseId, lease);
                    leaseAdded = true;
                    backendOwned = false;
                }
            }

            if (disposedBeforeAdd)
            {
                CleanupUnregisteredAcquisition();
                return new RenderLeaseResult(false, null, "SessionDisposed", "The render window session is disposed.");
            }

            return new RenderLeaseResult(true, lease, "Acquired", null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            CleanupUnregisteredAcquisition();
            StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(RenderBackendStatus.Failed, "BackendCreateFailed", exception.Message, true));
            return new RenderLeaseResult(false, null, "BackendCreateFailed", exception.Message);
        }
        finally
        {
            if (!leaseAdded)
            {
                CleanupUnregisteredAcquisition();
            }
            else
            {
                DisposeCapturedStates();
            }
        }
    }

    /// <summary>
    /// Gets or creates disposable state shared by every lease in this window session.
    /// </summary>
    /// <typeparam name="T">The disposable state type.</typeparam>
    /// <param name="key">The stable state key within the session.</param>
    /// <param name="factory">The factory invoked when no compatible state is stored under the key.</param>
    /// <returns>
    /// The shared state instance, owned by the session until the last GPU-counting lease is released or the session
    /// is disposed.
    /// </returns>
    public T GetOrCreateState<T>(string key, Func<T> factory) where T : class, IDisposable
    {
        lock (sync)
        {
            if (states.TryGetValue(key, out var existing) && existing is T typed)
            {
                return typed;
            }

            var created = factory();
            states[key] = created;
            return created;
        }
    }

    /// <summary>
    /// Removes one disposed lease from the session and disposes shared state when the last GPU-counting lease is
    /// released, even if software leases remain.
    /// </summary>
    /// <param name="lease">The lease being released.</param>
    internal void Release(RenderBackendLease lease)
    {
        IDisposable[]? statesToDispose;
        lock (sync)
        {
            if (!leases.Remove(lease.LeaseId))
            {
                return;
            }

            lease.Backend.StatusChanged -= OnBackendStatus;
            lease.Backend.ContextLost -= OnBackendContextLost;
            statesToDispose = TakeStatesIfNoGpuOwnersLocked();
        }

        DisposeStateSnapshot(statesToDispose);
    }

    /// <summary>
    /// Disposes all active leases and shared state. Repeated calls are no-ops.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        RenderBackendLease[] snapshot;
        lock (sync)
        {
            snapshot = [.. leases.Values];
            leases.Clear();
        }

        foreach (var lease in snapshot)
        {
            lease.Dispose();
        }

        DisposeStates();
    }

    private void DisposeStates()
    {
        IDisposable[] snapshot;
        lock (sync)
        {
            snapshot = [.. states.Values];
            states.Clear();
        }

        DisposeStateSnapshot(snapshot);
    }

    private bool HasGpuLeaseOwnersLocked() =>
        pendingGpuLeases > 0 ||
        leases.Values.Any(static lease => lease.CountsTowardGpuLimit);

    private IDisposable[]? TakeStatesIfNoGpuOwnersLocked()
    {
        if (HasGpuLeaseOwnersLocked() || states.Count == 0)
        {
            return null;
        }

        var snapshot = states.Values.ToArray();
        states.Clear();
        return snapshot;
    }

    private static void DisposeStateSnapshot(IDisposable[]? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        foreach (var state in snapshot)
        {
            try
            {
                state.Dispose();
            }
            catch
            {
                // Disposal continues so one failed native object cannot strand the rest.
            }
        }
    }

    private void OnBackendStatus(object? sender, RenderBackendStatusChangedEventArgs args) => StatusChanged?.Invoke(this, args);

    private void OnBackendContextLost(object? sender, RenderBackendLostEventArgs args)
    {
        if (Volatile.Read(ref disposed) != 0 || sender is not IRenderBackend backend)
        {
            return;
        }

        var firstAttempt = Interlocked.CompareExchange(ref recoveryAttempted, 1, 0) == 0;
        if (!firstAttempt)
        {
            (backend as IRenderBackendRecovery)?.MarkDeviceLossUnrecoverable(
                "A second device loss occurred; the software renderer is now used.");
            return;
        }

        RenderBackendLease[] activeLeases;
        lock (sync)
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            if (!leases.Values.Any(lease => ReferenceEquals(lease.Backend, backend)))
            {
                return;
            }

            activeLeases = [.. leases.Values];
        }

        var recoverable = activeLeases
            .Select(static lease => lease.Backend as IRenderBackendRecovery)
            .Where(static recovery => recovery is not null)
            .Cast<IRenderBackendRecovery>()
            .ToArray();
        if (recoverable.Length == 0)
        {
            (backend as IRenderBackendRecovery)?.MarkDeviceLossUnrecoverable(
                "The backend reported context loss and cannot be recreated.");
            return;
        }

        try
        {
            foreach (var recovery in recoverable)
            {
                recovery.PrepareForDeviceRecreation();
            }

            DisposeStates();
            foreach (var recovery in recoverable)
            {
                recovery.RecreateAfterDeviceLoss();
            }

            StatusChanged?.Invoke(
                this,
                new RenderBackendStatusChangedEventArgs(
                    RenderBackendStatus.Ready,
                    "DeviceRecreated",
                    args.Reason ?? "The shared render device was recreated after context loss.",
                    false));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            foreach (var recovery in recoverable)
            {
                try
                {
                    recovery.MarkDeviceLossUnrecoverable(
                        "Device recreation failed: " + exception.Message);
                }
                catch
                {
                    // Best effort notification; the host still releases the failed lease.
                }
            }
        }
    }
}
