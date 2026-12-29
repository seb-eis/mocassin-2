// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.Core.Ids;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// Builds the read-only per-position matrices from one <see cref="TransitionPreview"/>. The builder never computes
/// matrix values itself: it only lays out the preview's dense effective donor/acceptor matrices with
/// <see cref="TransitionPreview.ParticleOrder"/> on both axes.
/// </summary>
internal static class TransitionChainMatrixBuilder
{
    /// <summary>
    /// Tries to build one matrix per preview position.
    /// </summary>
    /// <param name="preview">The shared transition preview.</param>
    /// <param name="project">The project snapshot used for particle display names.</param>
    /// <param name="matrices">The built matrices in position order.</param>
    /// <param name="error">The explanation when the preview shape does not match its particle order.</param>
    /// <returns><see langword="true"/> when every matrix matches the dense shape.</returns>
    public static bool TryBuild(
        TransitionPreview preview,
        ProjectModel project,
        out ImmutableArray<MatrixViewModel> matrices,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(project);
        var particleOrder = preview.ParticleOrder.IsDefault
            ? ImmutableArray<ParticleId>.Empty
            : preview.ParticleOrder;
        var names = ParticleNames(project, particleOrder);
        var particleCount = names.Length;
        var built = ImmutableArray.CreateBuilder<MatrixViewModel>(preview.StateChangeMatrices.Length);
        for (var position = 0; position < preview.StateChangeMatrices.Length; position++)
        {
            var matrix = preview.StateChangeMatrices[position];
            if (matrix.IsDefault || matrix.Length != particleCount * particleCount)
            {
                matrices = [];
                error = string.Create(
                    CultureInfo.InvariantCulture,
                    $"The preview matrix for position {position + 1} does not match ParticleOrder; no matrix is shown.");
                return false;
            }

            var rows = ImmutableArray.CreateBuilder<MatrixRowViewModel>(particleCount);
            for (var donor = 0; donor < particleCount; donor++)
            {
                var cells = ImmutableArray.CreateBuilder<MatrixCellViewModel>(particleCount);
                for (var acceptor = 0; acceptor < particleCount; acceptor++)
                {
                    var value = matrix[(donor * particleCount) + acceptor];
                    var donorName = names[donor];
                    var acceptorName = names[acceptor];
                    cells.Add(new MatrixCellViewModel(
                        value.ToString(CultureInfo.InvariantCulture),
                        value == 0 ? null : $"Position {position + 1}: {donorName} → {acceptorName}",
                        value == 0 ? MatrixCellState.Normal : MatrixCellState.Highlighted,
                        $"Position {position + 1}, donor {donorName}, acceptor {acceptorName}: {value}"));
                }

                rows.Add(new MatrixRowViewModel(names[donor], cells.ToImmutable()));
            }

            var model = new MatrixViewModel();
            model.Set(
                string.Create(CultureInfo.InvariantCulture, $"Position {position + 1}"),
                string.Create(CultureInfo.InvariantCulture, $"Chain position {position + 1} donor/acceptor matrix"),
                "Donor \\ Acceptor",
                names,
                rows.ToImmutable(),
                "Rows are donor particles; columns are acceptor particles. ParticleOrder is never re-sorted; "
                + "the implicit void particle is last.");
            built.Add(model);
        }

        matrices = built.ToImmutable();
        error = null;
        return true;
    }

    private static ImmutableArray<string> ParticleNames(
        ProjectModel project,
        ImmutableArray<ParticleId> particleOrder)
    {
        var particles = project.Model.Particles.IsDefault ? [] : project.Model.Particles;
        var byId = particles.ToDictionary(static particle => particle.Id, static particle => particle.Name);
        return
        [
            .. particleOrder.Select(id => id == ParticleId.Void
                ? "∅"
                : byId.GetValueOrDefault(id, id.Value.ToString("D", CultureInfo.InvariantCulture))),
        ];
    }
}
