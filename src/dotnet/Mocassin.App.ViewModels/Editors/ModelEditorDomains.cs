// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Icons;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// The model-editor domains and their descriptors. The names are the model-path domains diagnostics already use.
/// The 24A and 24B descriptor sets are disjoint so each navigation/explorer/command provider claims exactly one
/// set; <see cref="All"/> exists only for lookups.
/// </summary>
internal static class ModelEditorDomains
{
    /// <summary>
    /// The particle domain.
    /// </summary>
    public const string Particle = "particle";

    /// <summary>
    /// The particle-set domain.
    /// </summary>
    public const string ParticleSet = "particleSet";

    /// <summary>
    /// The structure domain. Its diagnostics carry <see cref="Guid.Empty"/> plus a property.
    /// </summary>
    public const string Structure = "structure";

    /// <summary>
    /// The reference-site domain.
    /// </summary>
    public const string CellSite = "cellSite";

    /// <summary>
    /// The visual-only dummy-position domain.
    /// </summary>
    public const string CellDummyPosition = "cellDummyPosition";

    /// <summary>
    /// The state-change domain.
    /// </summary>
    public const string StateChange = "stateChange";

    /// <summary>
    /// The state-change-group domain.
    /// </summary>
    public const string StateChangeGroup = "stateChangeGroup";

    /// <summary>
    /// The kinetic-transition domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string KineticTransition = "kineticTransition";

    /// <summary>
    /// The Metropolis-transition domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string MetropolisTransition = "metropolisTransition";

    /// <summary>
    /// The transition-chain domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string Chain = "chain";

    /// <summary>
    /// The stable-environment domain. Its diagnostics carry <see cref="Guid.Empty"/> plus a property.
    /// </summary>
    public const string StableEnvironment = "stableEnvironment";

    /// <summary>
    /// The unstable-environment domain. It is keyed by the owning reference-site id.
    /// </summary>
    public const string UnstableEnvironment = "unstableEnvironment";

    /// <summary>
    /// The interaction-filter diagnostic domain. It is not a descriptor domain; the energy navigation provider
    /// maps it to the stable or unstable document by the filter's centre site.
    /// </summary>
    public const string InteractionFilter = "interactionFilter";

    /// <summary>
    /// The cluster domain.
    /// </summary>
    public const string Cluster = "cluster";

    /// <summary>
    /// The parameterization domain. Diagnostic paths for template values use this domain; the slice-1
    /// site-energy editor owns the <c>siteEnergies/...</c> paths under it.
    /// </summary>
    public const string Parameterization = "parameterization";

    /// <summary>
    /// The read-only default-building-block domain. It has no diagnostics of its own.
    /// </summary>
    public const string BuildingBlock = "buildingBlock";

    /// <summary>
    /// The occupation-exchange domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string OccupationExchange = "occupationExchange";

    /// <summary>
    /// The doping domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string Doping = "doping";

    /// <summary>
    /// The simulation domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string Simulation = "simulation";

    /// <summary>
    /// The job-template domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string JobTemplate = "jobTemplate";

    /// <summary>
    /// The job-collection diagnostic domain.
    /// </summary>
    public const string JobCollection = "jobCollection";

    /// <summary>
    /// The job-configuration diagnostic domain.
    /// </summary>
    public const string JobConfig = "jobConfig";

    /// <summary>
    /// The build-template and build-workspace domain. The domain string is also the diagnostic and usage domain.
    /// </summary>
    public const string BuildTemplate = "buildTemplate";

    /// <summary>
    /// The project-level model diagnostic domain used by <c>SIM039</c> (<c>model/Guid.Empty/simulations</c>).
    /// It is not a descriptor domain.
    /// </summary>
    public const string Model = "model";

    /// <summary>
    /// Gets the particle editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor Particles { get; } = new(
        Particle,
        DocumentKinds.ModelParticles,
        "Particles",
        "No particles yet — add a particle or open a sample project.",
        "particle")
    {
        IconKey = IconKeys.Particles,
        Description = "Define the particles that occupy sites, their symbols, charges, and vacancy status.",
    };

    /// <summary>
    /// Gets the particle-set editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor ParticleSets { get; } = new(
        ParticleSet,
        DocumentKinds.ModelParticleSets,
        "Particle sets",
        "No particle sets yet — add a set and choose its ordered members.",
        "particle set")
    {
        IconKey = IconKeys.ParticleSets,
        Description = "Edit ordered particle occupations and the default occupation for each set.",
    };

    /// <summary>
    /// Gets the structure editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor StructureEditor { get; } = new(
        Structure,
        DocumentKinds.ModelStructure,
        "Structure",
        "Choose a space group and cell parameters to describe the structure.",
        "structure")
    {
        IconKey = IconKeys.Structure,
        Description = "Choose the space group and cell parameters that describe the crystal structure.",
        Shape = ModelEditorDocumentShape.Form,
    };

    /// <summary>
    /// Gets the site editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor Sites { get; } = new(
        CellSite,
        DocumentKinds.ModelSites,
        "Sites",
        "No sites yet — add a reference site with its particle set and position.",
        "site")
    {
        IconKey = IconKeys.Sites,
        Description = "Manage reference sites, their stability, particle set, and fractional position.",
    };

    /// <summary>
    /// Gets the dummy-position editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor DummyPositions { get; } = new(
        CellDummyPosition,
        DocumentKinds.ModelDummyPositions,
        "Dummy positions",
        "No dummy positions yet — add a visual-only marker.",
        "dummy position")
    {
        IconKey = IconKeys.DummyPositions,
        Description = "Place visual-only marker positions that carry no physics.",
    };

    /// <summary>
    /// Gets the state-change editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor StateChanges { get; } = new(
        StateChange,
        DocumentKinds.ModelStateChanges,
        "State changes",
        "No state changes yet — add a donor/acceptor pair before building groups and chains.",
        "state change")
    {
        IconKey = IconKeys.StateChanges,
        Description = "Define donor/acceptor state-change pairs used to build transition rules.",
    };

    /// <summary>
    /// Gets the state-change-group editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor StateChangeGroups { get; } = new(
        StateChangeGroup,
        DocumentKinds.ModelStateChangeGroups,
        "State-change groups",
        "No state-change groups yet — add a group or make one from selected state changes.",
        "state-change group")
    {
        IconKey = IconKeys.StateChangeGroups,
        Description = "Group ordered state changes that participate in a transition chain.",
    };

    /// <summary>
    /// Gets the stable-environment editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor StableEnvironmentEditor { get; } = new(
        StableEnvironment,
        DocumentKinds.ModelEnergyStable,
        "Stable environment",
        "Set a cutoff and optional filters for stable-site pair sampling.",
        "stable environment")
    {
        IconKey = IconKeys.StableEnvironment,
        Description = "Set the stable-site pair cutoff, interaction filters, and radial shell.",
        Shape = ModelEditorDocumentShape.Form,
    };

    /// <summary>
    /// Gets the unstable-environments editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor UnstableEnvironmentsEditor { get; } = new(
        UnstableEnvironment,
        DocumentKinds.ModelEnergyUnstable,
        "Unstable environments",
        "No unstable sites yet — add an unstable reference site before giving it a custom environment.",
        "custom environment")
    {
        IconKey = IconKeys.UnstableEnvironments,
        Description = "Give unstable reference sites a custom pair environment or inherit stable settings.",
    };

    /// <summary>
    /// Gets every 24A descriptor in explorer order. This is the set the model navigation/explorer/command
    /// providers claim.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllModel { get; } =
    [
        Particles,
        ParticleSets,
        StructureEditor,
        Sites,
        DummyPositions,
    ];

    /// <summary>
    /// Gets the transition-chain editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor Chains { get; } = new(
        Chain,
        DocumentKinds.ModelChains,
        "Transition chains",
        "No transition chains yet — add a chain and choose its pattern and state-change groups.",
        "transition chain")
    {
        IconKey = IconKeys.Chains,
        Description = "Build ordered position-and-linker patterns for kinetic and Metropolis transitions.",
    };

    /// <summary>
    /// Gets the kinetic-transition editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor KineticTransitions { get; } = new(
        KineticTransition,
        DocumentKinds.ModelKmcTransitions,
        "KMC transitions",
        "No kinetic transitions yet — add one after a kinetic-compatible chain exists.",
        "kinetic transition")
    {
        IconKey = IconKeys.KmcTransitions,
        Description = "Edit kinetic transition chains, reference paths, and reverse links.",
    };

    /// <summary>
    /// Gets the Metropolis-transition editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor MetropolisTransitions { get; } = new(
        MetropolisTransition,
        DocumentKinds.ModelMmcTransitions,
        "MMC transitions",
        "No Metropolis transitions yet — add one after a Metropolis-compatible chain exists.",
        "metropolis transition")
    {
        IconKey = IconKeys.MmcTransitions,
        Description = "Edit Metropolis transition chains and the exchanging site pair.",
    };

    /// <summary>
    /// Gets every implemented transition descriptor in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllTransitions { get; } =
    [
        StateChanges,
        StateChangeGroups,
        Chains,
        KineticTransitions,
        MetropolisTransitions,
    ];

    /// <summary>
    /// Gets the cluster editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor ClustersEditor { get; } = new(
        Cluster,
        DocumentKinds.ModelEnergyClusters,
        "Clusters",
        "No clusters yet — add a cluster and choose its centre and offsets.",
        "cluster")
    {
        IconKey = IconKeys.Clusters,
        Description = "Define local clusters of offsets around a centre site for energy sampling.",
    };

    /// <summary>
    /// Gets the parameterization workspace descriptor: template list, lifecycle, compile/signature status,
    /// hosted site-energy/pair/group/frequency editors, quality, rebase, and exchange.
    /// </summary>
    public static ModelEditorDescriptor ParameterizationWorkspaceEditor { get; } = new(
        Parameterization,
        DocumentKinds.ParameterizationWorkspace,
        "Parameterization templates",
        "No parameterization templates yet — compile the model and create a template, or open a parameterization sample.",
        "parameterization template")
    {
        IconKey = IconKeys.Parameterizations,
        Description = "Manage parameterization templates, their values, signature compatibility, and migration.",
    };

    /// <summary>
    /// Gets the implemented energy descriptors in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllEnergy { get; } =
    [
        StableEnvironmentEditor,
        UnstableEnvironmentsEditor,
        ClustersEditor,
    ];

    /// <summary>
    /// Gets the slice-1 parameterization descriptors in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllParameterizations { get; } =
    [
        ParameterizationWorkspaceEditor,
    ];

    /// <summary>
    /// Gets the default-building-block editor descriptor. Its detail is derived and read-only.
    /// </summary>
    public static ModelEditorDescriptor DefaultBuildingBlockEditor { get; } = new(
        BuildingBlock,
        DocumentKinds.ModelLattice,
        "Default building block",
        "No sites yet — add a site and a particle set before the default building block can be shown.",
        "site")
    {
        IconKey = IconKeys.BuildingBlock,
        Description = "Inspect the derived default building block for each reference site.",
    };

    /// <summary>
    /// Gets the occupation-exchange editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor OccupationExchangesEditor { get; } = new(
        OccupationExchange,
        DocumentKinds.ModelOccupationExchanges,
        "Occupation exchanges",
        "No occupation exchanges yet — add one after a stable site has a two-particle set.",
        "occupation exchange")
    {
        IconKey = IconKeys.OccupationExchanges,
        Description = "Define allowed occupation exchanges for stable sites and lattice models.",
    };

    /// <summary>
    /// Gets the doping editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor DopingsEditor { get; } = new(
        Doping,
        DocumentKinds.ModelDopings,
        "Dopings",
        "No dopings yet — add one after an occupation exchange exists.",
        "doping")
    {
        IconKey = IconKeys.Dopings,
        Description = "Order dopings, charge compensation, and their exchange pairs.",
    };

    /// <summary>
    /// Gets the implemented lattice descriptors in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllLattice { get; } =
    [
        DefaultBuildingBlockEditor,
        OccupationExchangesEditor,
        DopingsEditor,
    ];

    /// <summary>
    /// Gets the simulation editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor SimulationsEditor { get; } = new(
        Simulation,
        DocumentKinds.ModelSimulations,
        "Simulations",
        "No simulations yet — add a KMC or MMC simulation, or open a sample project.",
        "simulation")
    {
        IconKey = IconKeys.Simulations,
        Description = "Define KMC/MMC simulations, transition assignments, and run settings.",
    };

    /// <summary>
    /// Gets the implemented simulation descriptors in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllSimulations { get; } =
    [
        SimulationsEditor,
    ];

    /// <summary>
    /// Gets the job-template editor descriptor.
    /// </summary>
    public static ModelEditorDescriptor JobTemplatesEditor { get; } = new(
        JobTemplate,
        DocumentKinds.ModelJobTemplates,
        "Job templates",
        "No job templates yet — add a KMC or MMC job template that selects a simulation and a supercell.",
        "job template")
    {
        IconKey = IconKeys.JobTemplates,
        Description = "Define job collections, configurations, overrides, dopings, optimizers, seeds, and preview job expansion.",
    };

    /// <summary>
    /// Gets the implemented job-template descriptors in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllJobTemplates { get; } =
    [
        JobTemplatesEditor,
    ];

    /// <summary>
    /// Gets the build workspace descriptor: build templates, build/preflight, deploy, and history.
    /// </summary>
    public static ModelEditorDescriptor BuildWorkspaceEditor { get; } = new(
        BuildTemplate,
        DocumentKinds.BuildWorkspace,
        "Build",
        "No build templates yet — add a recipe selecting a job template and parameterization, or build with project defaults.",
        "build template")
    {
        IconKey = IconKeys.Build,
        Description = "Create build recipes, preview and build immutable packages, inspect results, and deploy or generate HPC helpers.",
    };

    /// <summary>
    /// Gets the implemented build-workspace descriptors in explorer order.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> AllBuildTemplates { get; } =
    [
        BuildWorkspaceEditor,
    ];

    /// <summary>
    /// Gets every descriptor for lookups. Providers must claim <see cref="AllModel"/>,
    /// <see cref="AllTransitions"/>, <see cref="AllEnergy"/>, <see cref="AllLattice"/>,
    /// <see cref="AllParameterizations"/>, <see cref="AllSimulations"/>, <see cref="AllJobTemplates"/>, or
    /// <see cref="AllBuildTemplates"/>, never this concatenation, so no domain is claimed twice.
    /// </summary>
    public static IReadOnlyList<ModelEditorDescriptor> All { get; } =
    [
        .. AllModel,
        .. AllTransitions,
        .. AllEnergy,
        .. AllLattice,
        .. AllParameterizations,
        .. AllSimulations,
        .. AllJobTemplates,
        .. AllBuildTemplates,
    ];

    /// <summary>
    /// Finds a descriptor by model-path domain.
    /// </summary>
    /// <param name="domain">The model-path domain.</param>
    /// <returns>The descriptor, or <see langword="null"/>.</returns>
    public static ModelEditorDescriptor? Find(string domain) =>
        All.FirstOrDefault(candidate => string.Equals(candidate.Domain, domain, StringComparison.Ordinal));
}
