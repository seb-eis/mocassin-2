// SPDX-License-Identifier: MIT

#pragma warning disable CS1591 // Public rendering contracts are documented in the design and XML summaries.
#pragma warning disable CA1031 // Backend initialization/recovery failures are converted into a neutral lease result.
namespace Mocassin.Rendering.Backend.Sessions;

internal sealed class RenderWindowSession : IRenderWindowSession
{
    private const long maxPoolBytes = 800L * 1024 * 1024;
    private const int maxLeases = 4;
    private readonly object sync = new();
    private readonly Dictionary<Guid, RenderBackendLease> leases = [];
    private readonly Dictionary<string, IDisposable> states = new(StringComparer.Ordinal);
    private int disposed;
    private int recoveryAttempted;

    /// <summary>RenderWindowSession.</summary>
    public RenderWindowSession(RenderWindowDescriptor descriptor)
    { WindowId = descriptor.WindowId; Platform = descriptor.Platform; }

    /// <summary>WindowId.</summary>
    public RenderWindowId WindowId { get; }

    /// <summary>Platform.</summary>
    public RenderSurfacePlatform Platform { get; }

    /// <summary>ActiveLeaseCount.</summary>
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

    /// <summary>EstimatedGpuBytes.</summary>
    public long EstimatedGpuBytes
    {
        get
        {
            lock (sync)
            {
                return leases.Values.Sum(lease => (long)lease.BudgetBytes);
            }
        }
    }

    /// <summary>StatusChanged.</summary>
    public event EventHandler<RenderBackendStatusChangedEventArgs>? StatusChanged;

    /// <summary>AcquireLease.</summary>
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

        lock (sync)
        {
            if (leases.Count >= maxLeases)
            {
                return new RenderLeaseResult(false, null, "LeaseLimitExceeded", "At most four visible GPU leases are allowed per window.");
            }
        }

        if (EstimatedGpuBytes + budgetBytes > maxPoolBytes)
        {
            return new RenderLeaseResult(false, null, "PoolBudgetExceeded", "The per-window GPU budget would be exceeded.");
        }

        IRenderBackend? backend = null;
        try
        {
            backend = factory.Create(new BackendCreateContext(this, WindowId, Platform, budgetBytes));
            backend.Initialize(surface);
            backend.StatusChanged += OnBackendStatus;
            backend.ContextLost += OnBackendContextLost;
            var lease = new RenderBackendLease(this, backend, budgetBytes);
            lock (sync)
            {
                if (Volatile.Read(ref disposed) != 0)
                {
                    backend.StatusChanged -= OnBackendStatus;
                    backend.ContextLost -= OnBackendContextLost;
                    backend.Dispose();
                    return new RenderLeaseResult(false, null, "SessionDisposed", "The render window session is disposed.");
                }

                leases.Add(lease.LeaseId, lease);
            }

            return new RenderLeaseResult(true, lease, "Acquired", null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (backend is not null)
            {
                try { backend.StatusChanged -= OnBackendStatus; backend.ContextLost -= OnBackendContextLost; backend.Dispose(); }
                catch { /* Dispose is best effort after a failed initialization. */ }
            }
            StatusChanged?.Invoke(this, new RenderBackendStatusChangedEventArgs(RenderBackendStatus.Failed, "BackendCreateFailed", exception.Message, true));
            return new RenderLeaseResult(false, null, "BackendCreateFailed", exception.Message);
        }
    }

    /// <summary>GetOrCreateStateT.</summary>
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

    internal void Release(RenderBackendLease lease)
    {
        bool disposeStates;
        lock (sync)
        {
            if (!leases.Remove(lease.LeaseId))
            {
                return;
            }

            lease.Backend.StatusChanged -= OnBackendStatus;
            lease.Backend.ContextLost -= OnBackendContextLost;
            disposeStates = leases.Count == 0;
        }

        if (disposeStates)
        {
            DisposeStates();
        }
    }

    /// <summary>Dispose.</summary>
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
