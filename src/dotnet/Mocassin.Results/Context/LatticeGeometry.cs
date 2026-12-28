// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Contracts.Results;
using Mocassin.Core.Geometry;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Evaluation;

namespace Mocassin.Results.Context;

/// <summary>
/// Supercell geometry and linear-index mapping for a job's model.
/// </summary>
public sealed class LatticeGeometry
{
    private readonly ParameterizedModel model;
    private readonly double[][]? inverse;

    internal LatticeGeometry(ParameterizedModel model, int a, int b, int c)
    {
        this.model = model;
        LatticeSize = [a, b, c];
        PositionCount = model.PositionCount;
        CellVectorsAngstrom = model.CellVectorsAngstrom;
        var determinant = Determinant(CellVectorsAngstrom);
        if (double.IsFinite(determinant) && determinant != 0.0)
        {
            UnitCellVolumeAngstrom3 = Math.Abs(determinant);
            UnitCellVolumeM3 = UnitCellVolumeAngstrom3 * 1e-30;
            SupercellVolumeM3 = UnitCellVolumeM3 * checked((double)a * b * c);
            inverse = Invert(CellVectorsAngstrom, determinant);
        }
    }

    /// <summary>Gets the supercell dimensions [A, B, C].</summary>
    public ImmutableArray<int> LatticeSize { get; }

    /// <summary>Gets the P1 position count per unit cell.</summary>
    public int PositionCount { get; }

    /// <summary>Gets the unit-cell vectors in ångström.</summary>
    public ImmutableArray<Vector3D> CellVectorsAngstrom { get; }

    /// <summary>Gets the unit-cell volume in cubic ångström.</summary>
    public double? UnitCellVolumeAngstrom3 { get; }

    /// <summary>Gets the unit-cell volume in cubic metres.</summary>
    public double? UnitCellVolumeM3 { get; }

    /// <summary>Gets the supercell volume in cubic metres.</summary>
    public double? SupercellVolumeM3 { get; }

    /// <summary>Gets whether every P1 position carries fractional coordinates.</summary>
    public bool HasFractionalPositions => model.HasFractionalPositions;

    /// <summary>Gets the inverse of the row-vector cell matrix when finite.</summary>
    internal double[][]? InverseMatrix => inverse;

    /// <summary>Gets a canonical P1 fractional position; requires the additive fractional field.</summary>
    /// <exception cref="ResultsException">Thrown with <c>RES012</c> when the model has no fractional geometry.</exception>
    public Fractional3 PositionFractional(int position)
    {
        if ((uint)position >= (uint)PositionCount)
        {
            throw new ArgumentOutOfRangeException(nameof(position));
        }

        if (!HasFractionalPositions)
        {
            throw new ResultsException(
                ResultsDiagnosticCodes.MmcfeData,
                "P1 fractional geometry is absent from the model payload; rebuild the package.",
                path: null);
        }

        var value = model.Positions[position].Fractional!.Value;
        return new Fractional3(value.X, value.Y, value.Z);
    }

    /// <summary>Converts a fractional vector to Cartesian ångström.</summary>
    public Vector3D ToCartesianAngstrom(Fractional3 fractional) =>
        new(
            fractional.A * CellVectorsAngstrom[0].X + fractional.B * CellVectorsAngstrom[1].X + fractional.C * CellVectorsAngstrom[2].X,
            fractional.A * CellVectorsAngstrom[0].Y + fractional.B * CellVectorsAngstrom[1].Y + fractional.C * CellVectorsAngstrom[2].Y,
            fractional.A * CellVectorsAngstrom[0].Z + fractional.B * CellVectorsAngstrom[1].Z + fractional.C * CellVectorsAngstrom[2].Z);

    /// <summary>Converts a fractional vector to Cartesian metres.</summary>
    public Vector3D ToCartesianMeters(Fractional3 fractional)
    {
        var result = ToCartesianAngstrom(fractional);
        return new Vector3D(result.X * 1e-10, result.Y * 1e-10, result.Z * 1e-10);
    }

    /// <summary>Gets the linear lattice index for a cell and P1 position.</summary>
    public int LinearIndex(int cellA, int cellB, int cellC, int position)
    {
        var a = LatticeSize[0];
        var b = LatticeSize[1];
        var c = LatticeSize[2];
        if (cellA < 0 || cellA >= a || cellB < 0 || cellB >= b || cellC < 0 || cellC >= c ||
            position < 0 || position >= PositionCount)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "Cell/position index is out of range.");
        }

        var index = checked(((long)cellA * b + cellB) * c + cellC);
        index = checked(index * PositionCount + position);
        if (index > int.MaxValue)
        {
            throw new InvalidOperationException("The linear lattice index exceeds the signed 32-bit limit.");
        }

        return (int)index;
    }

    /// <summary>Decomposes a linear lattice index into a cell and P1 position.</summary>
    public (int CellA, int CellB, int CellC, int Position) DecomposeLinearIndex(int index)
    {
        if (index < 0 || index >= checked(LatticeSize[0] * LatticeSize[1] * LatticeSize[2] * PositionCount))
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var position = index % PositionCount;
        var cellIndex = index / PositionCount;
        var b = LatticeSize[1];
        var c = LatticeSize[2];
        var cellC = cellIndex % c;
        cellIndex /= c;
        var cellB = cellIndex % b;
        var cellA = cellIndex / b;
        return (cellA, cellB, cellC, position);
    }

    private static double Determinant(ImmutableArray<Vector3D> vectors)
    {
        var a = vectors[0];
        var b = vectors[1];
        var c = vectors[2];
        return a.X * (b.Y * c.Z - b.Z * c.Y) -
               a.Y * (b.X * c.Z - b.Z * c.X) +
               a.Z * (b.X * c.Y - b.Y * c.X);
    }

    private static double[][] Invert(ImmutableArray<Vector3D> vectors, double determinant)
    {
        var a = vectors[0];
        var b = vectors[1];
        var c = vectors[2];
        var invDet = 1.0 / determinant;
        return
        [
            [(b.Y * c.Z - b.Z * c.Y) * invDet, (a.Z * c.Y - a.Y * c.Z) * invDet, (a.Y * b.Z - a.Z * b.Y) * invDet],
            [(b.Z * c.X - b.X * c.Z) * invDet, (a.X * c.Z - a.Z * c.X) * invDet, (a.Z * b.X - a.X * b.Z) * invDet],
            [(b.X * c.Y - b.Y * c.X) * invDet, (a.Y * c.X - a.X * c.Y) * invDet, (a.X * b.Y - a.Y * b.X) * invDet],
        ];
    }
}
