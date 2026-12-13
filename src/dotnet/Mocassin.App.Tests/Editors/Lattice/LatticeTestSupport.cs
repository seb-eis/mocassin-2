// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model.Lattice;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Model.Structure;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Shared lattice fixtures: the populated ceria-reduction sample and standalone invalid snapshots used to prove
/// loaded-diagnostic evidence without committing through the editor.
/// </summary>
internal static class LatticeTestSupport
{
    /// <summary>
    /// Loads the populated ceria-reduction sample.
    /// </summary>
    public static Task<ProjectWorkspaceEntry> LoadCeriaReductionAsync() =>
        ProjectFixtures.LoadAsync("samples", "lattice", "ceria-reduction.mocprj");

    /// <summary>
    /// Creates a standalone session over one snapshot.
    /// </summary>
    public static ProjectSession Session(ProjectModel project, string path) =>
        ProjectSession.CreateStandalone(project, path);

    /// <summary>
    /// Creates and revalidates a standalone session over one snapshot.
    /// </summary>
    public static async Task<ProjectSession> RevalidatedSessionAsync(ProjectModel project, string path)
    {
        var session = Session(project, path);
        await session.ValidationCoordinator.RevalidateAsync();
        return session;
    }

    /// <summary>
    /// Replaces the exchange collection on a snapshot.
    /// </summary>
    public static ProjectModel WithExchanges(
        ProjectModel project,
        IEnumerable<OccupationExchange> exchanges) =>
        project with
        {
            Model = project.Model with
            {
                OccupationExchanges = [.. exchanges],
            },
        };

    /// <summary>
    /// Replaces the doping collection on a snapshot.
    /// </summary>
    public static ProjectModel WithDopings(
        ProjectModel project,
        IEnumerable<Doping> dopings) =>
        project with
        {
            Model = project.Model with { Dopings = [.. dopings] },
        };

    /// <summary>
    /// Replaces one exchange on a snapshot.
    /// </summary>
    public static ProjectModel WithExchange(ProjectModel project, OccupationExchange exchange) =>
        WithExchanges(
            project,
            project.OccupationExchanges.Select(candidate =>
                candidate.Id == exchange.Id ? exchange : candidate));

    /// <summary>
    /// Gets the Ce exchange from the sample.
    /// </summary>
    public static OccupationExchange CeriumExchange(ProjectModel project) =>
        project.OccupationExchanges.Single(exchange => exchange.Name == "Ce4+ -> Ce3+");

    /// <summary>
    /// Gets the O exchange from the sample.
    /// </summary>
    public static OccupationExchange OxygenExchange(ProjectModel project) =>
        project.OccupationExchanges.Single(exchange => exchange.Name == "O2- -> VO");

    /// <summary>
    /// Gets a stable site by name.
    /// </summary>
    public static CellSite Site(ProjectModel project, string name) =>
        project.Structure.Sites.Single(site => site.Name == name);

    /// <summary>
    /// Gets a particle by name.
    /// </summary>
    public static Particle Particle(ProjectModel project, string name) =>
        project.Particles.Single(particle => particle.Name == name);

    /// <summary>
    /// Gets all exchange diagnostics for the current project.
    /// </summary>
    public static ImmutableArray<Diagnostic> ExchangeDiagnostics(
        ProjectSession session,
        Guid exchangeId) =>
        [
            .. session.ValidationCoordinator.Diagnostics.Where(diagnostic =>
                diagnostic.Path is { } path
                && path.Domain == ModelEditorDomains.OccupationExchange
                && path.ObjectId == exchangeId),
        ];
}
