// SPDX-License-Identifier: MIT

using Mocassin.Results.Context;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>Reports lattice/ensemble metadata using A*B*C unit cells.</summary>
public sealed class LatticeMetaEvaluation : JobEvaluation<LatticeMetaResult>
{
    /// <summary>Initializes the lattice-meta evaluation.</summary>
    public LatticeMetaEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
        : base(package, query, options)
    {
    }

    /// <inheritdoc />
    protected override LatticeMetaResult Evaluate(JobContext job)
    {
        var info = job.Info;
        var a = info.LatticeA;
        var b = info.LatticeB;
        var c = info.LatticeC;
        var unitCellCount = checked(a * b * c);
        var simulated = job.PrimaryState?.Metadata.SimulatedTimeS;
        Vector3D direction;
        if (job.PrimaryState is { } state &&
            state.Metadata.ElectricFieldDirection is { Length: 3 } raw &&
            raw.All(double.IsFinite))
        {
            direction = new Vector3D(raw[0], raw[1], raw[2]);
        }
        else if (job.Payload.ElectricFieldDirection is { Length: 3 } payloadDirection &&
                 payloadDirection.All(double.IsFinite))
        {
            direction = new Vector3D(payloadDirection[0], payloadDirection[1], payloadDirection[2]);
        }
        else
        {
            direction = new Vector3D(1.0, 0.0, 0.0);
        }

        if (job.Payload.ElectricFieldVm <= 0)
        {
            direction = new Vector3D(0.0, 0.0, 0.0);
        }

        return new LatticeMetaResult(
            info.JobId,
            a,
            b,
            c,
            job.Model.PositionCount,
            unitCellCount,
            job.Geometry.UnitCellVolumeM3,
            job.Geometry.SupercellVolumeM3,
            job.Geometry.UnitCellVolumeAngstrom3,
            info.TemperatureK,
            info.ElectricFieldVm,
            EvaluationPhysics.NormalizeZero(direction) ?? default,
            EvaluationPhysics.NormalizeZero(simulated),
            info.Kind);
    }
}
