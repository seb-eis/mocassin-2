// SPDX-License-Identifier: MIT

using Mocassin.Contracts.Packages;
using Mocassin.Results.State;

namespace Mocassin.Results.Context;

/// <summary>
/// Read-only context for one package job and its optional collected states.
/// </summary>
public sealed class JobContext : IAsyncDisposable, IDisposable
{
    private readonly Packages.JobInfo info;
    private readonly ParameterizedModel model;
    private readonly SimulationModel simulation;
    private readonly LatticeGeometry geometry;
    private McsReader? primaryState;
    private McsReader? preRunState;
    private bool disposed;

    internal JobContext(
        Packages.JobInfo info,
        ParameterizedModel model,
        SimulationModel simulation,
        LatticeGeometry geometry,
        JobPayload payload,
        McsReader? primaryState,
        McsReader? preRunState)
    {
        this.info = info;
        this.model = model;
        this.simulation = simulation;
        this.geometry = geometry;
        Payload = payload;
        this.primaryState = primaryState;
        this.preRunState = preRunState;
    }

    /// <summary>Gets the job metadata and scalar result metadata.</summary>
    public Packages.JobInfo Info => EnsureAlive(info);

    /// <summary>Gets the shared parameterized model view.</summary>
    public ParameterizedModel Model => EnsureAlive(model);

    /// <summary>Gets the selected compiled simulation with resolved job settings.</summary>
    public SimulationModel Simulation => EnsureAlive(simulation);

    /// <summary>Gets the supercell geometry and index mapping.</summary>
    public LatticeGeometry Geometry => EnsureAlive(geometry);

    /// <summary>Gets the primary run state, or null for a state-less collected result.</summary>
    public McsReader? PrimaryState
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return primaryState;
        }
    }

    /// <summary>Gets the optional KMC pre-run state.</summary>
    public McsReader? PreRunState
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return preRunState;
        }
    }

    internal JobPayload Payload { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        primaryState?.Dispose();
        preRunState?.Dispose();
        primaryState = null;
        preRunState = null;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private T EnsureAlive<T>(T value)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return value;
    }
}
