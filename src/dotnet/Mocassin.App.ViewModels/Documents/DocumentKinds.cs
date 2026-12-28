// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Documents;

/// <summary>
/// Stable document kind strings. Later steps add model document kinds without changing the key shape.
/// </summary>
internal static class DocumentKinds
{
    /// <summary>
    /// The welcome document.
    /// </summary>
    public const string Welcome = "welcome";

    /// <summary>
    /// The read-only project overview.
    /// </summary>
    public const string ProjectOverview = "project.overview";

    /// <summary>
    /// The read-only canonical project JSON.
    /// </summary>
    public const string ProjectJson = "project.json";

    /// <summary>
    /// The particle editor document.
    /// </summary>
    public const string ModelParticles = "model.particles";

    /// <summary>
    /// The particle-set editor document.
    /// </summary>
    public const string ModelParticleSets = "model.particleSets";

    /// <summary>
    /// The structure form document.
    /// </summary>
    public const string ModelStructure = "model.structure";

    /// <summary>
    /// The reference-site editor document.
    /// </summary>
    public const string ModelSites = "model.sites";

    /// <summary>
    /// The dummy-position editor document.
    /// </summary>
    public const string ModelDummyPositions = "model.dummyPositions";

    /// <summary>
    /// The state-change editor document.
    /// </summary>
    public const string ModelStateChanges = "model.stateChanges";

    /// <summary>
    /// The state-change-group editor document.
    /// </summary>
    public const string ModelStateChangeGroups = "model.stateChangeGroups";

    /// <summary>
    /// The transition-chain editor document.
    /// </summary>
    public const string ModelChains = "model.chains";

    /// <summary>
    /// The kinetic-transition (KMC) editor document.
    /// </summary>
    public const string ModelKmcTransitions = "model.kmcTransitions";

    /// <summary>
    /// The Metropolis-transition (MMC) editor document.
    /// </summary>
    public const string ModelMmcTransitions = "model.mmcTransitions";

    /// <summary>
    /// The stable-environment form document.
    /// </summary>
    public const string ModelEnergyStable = "model.energyStable";

    /// <summary>
    /// The unstable-environments editor document.
    /// </summary>
    public const string ModelEnergyUnstable = "model.energyUnstable";

    /// <summary>
    /// The cluster editor document.
    /// </summary>
    public const string ModelEnergyClusters = "model.energyClusters";

    /// <summary>
    /// The parameterization workspace document.
    /// </summary>
    public const string ParameterizationWorkspace = "parameterization.workspace";

    /// <summary>
    /// The read-only default-building-block document.
    /// </summary>
    public const string ModelLattice = "model.lattice";

    /// <summary>
    /// The occupation-exchange editor document.
    /// </summary>
    public const string ModelOccupationExchanges = "model.occupationExchanges";

    /// <summary>
    /// The doping editor document.
    /// </summary>
    public const string ModelDopings = "model.dopings";

    /// <summary>
    /// The simulation editor document.
    /// </summary>
    public const string ModelSimulations = "model.simulations";

    /// <summary>
    /// The job-template editor document.
    /// </summary>
    public const string ModelJobTemplates = "model.jobTemplates";

    /// <summary>
    /// The build-template, build, deploy, and history workspace document.
    /// </summary>
    public const string BuildWorkspace = "build.workspace";

    /// <summary>
    /// The project 3D viewer document.
    /// </summary>
    public const string ModelViewer = "model.viewer";
}
