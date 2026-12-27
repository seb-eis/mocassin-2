// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// A typed reference to one authored model object, used as the usage-index key.
/// </summary>
/// <param name="Domain">The model-path domain, for example <c>particle</c> or <c>cellSite</c>.</param>
/// <param name="ObjectId">The stable object id.</param>
internal readonly record struct ModelObjectRef(string Domain, Guid ObjectId)
{
    /// <summary>
    /// Creates a particle reference.
    /// </summary>
    /// <param name="id">The particle id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef Particle(ParticleId id) => new(ModelEditorDomains.Particle, id.Value);

    /// <summary>
    /// Creates a particle-set reference.
    /// </summary>
    /// <param name="id">The set id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef ParticleSet(ParticleSetId id) => new(ModelEditorDomains.ParticleSet, id.Value);

    /// <summary>
    /// Creates a reference-site reference.
    /// </summary>
    /// <param name="id">The site id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef CellSite(CellSiteId id) => new(ModelEditorDomains.CellSite, id.Value);

    /// <summary>
    /// Creates a state-change reference.
    /// </summary>
    /// <param name="id">The state-change id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef StateChange(StateChangeId id) => new(ModelEditorDomains.StateChange, id.Value);

    /// <summary>
    /// Creates a state-change-group reference.
    /// </summary>
    /// <param name="id">The group id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef StateChangeGroup(StateChangeGroupId id) =>
        new(ModelEditorDomains.StateChangeGroup, id.Value);

    /// <summary>
    /// Creates a transition-chain reference.
    /// </summary>
    /// <param name="id">The chain id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef TransitionChain(TransitionChainId id) =>
        new(ModelEditorDomains.Chain, id.Value);

    /// <summary>
    /// Creates a kinetic-transition reference.
    /// </summary>
    /// <param name="id">The kinetic-transition id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef KineticTransition(KineticTransitionId id) =>
        new(ModelEditorDomains.KineticTransition, id.Value);

    /// <summary>
    /// Creates a Metropolis-transition reference.
    /// </summary>
    /// <param name="id">The Metropolis-transition id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef MetropolisTransition(MetropolisTransitionId id) =>
        new(ModelEditorDomains.MetropolisTransition, id.Value);

    /// <summary>
    /// Creates an occupation-exchange reference.
    /// </summary>
    /// <param name="id">The exchange id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef OccupationExchange(OccupationExchangeId id) =>
        new(ModelEditorDomains.OccupationExchange, id.Value);

    /// <summary>
    /// Creates a doping reference.
    /// </summary>
    /// <param name="id">The doping id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef Doping(DopingId id) => new(ModelEditorDomains.Doping, id.Value);

    /// <summary>
    /// Creates a simulation reference.
    /// </summary>
    /// <param name="id">The simulation id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef Simulation(SimulationId id) => new(ModelEditorDomains.Simulation, id.Value);

    /// <summary>
    /// Creates a job-template reference. Job templates have no editor in 25B1; the reference is usage-only.
    /// </summary>
    /// <param name="id">The job-template id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef JobTemplate(JobTemplateId id) => new("jobTemplate", id.Value);

    /// <summary>
    /// Creates a cluster reference.
    /// </summary>
    /// <param name="id">The cluster id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef Cluster(ClusterId id) => new(ModelEditorDomains.Cluster, id.Value);

    /// <summary>
    /// Creates a parameterization-template reference.
    /// </summary>
    /// <param name="id">The template id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef ParameterizationTemplate(ParameterizationId id) =>
        new(ModelEditorDomains.Parameterization, id.Value);

    /// <summary>
    /// Creates a build-template reference.
    /// </summary>
    /// <param name="id">The build-template id.</param>
    /// <returns>The reference.</returns>
    public static ModelObjectRef BuildTemplate(BuildTemplateId id) =>
        new("buildTemplate", id.Value);

    /// <summary>
    /// Creates an anonymous energy-reference marker. Energy objects have no stable navigation id in 24A.
    /// </summary>
    /// <returns>The reference.</returns>
    public static ModelObjectRef Energy() => new("energy", Guid.Empty);

    /// <summary>
    /// Gets the navigation path to this object.
    /// </summary>
    /// <param name="property">The optional property name.</param>
    /// <returns>The model path.</returns>
    public ModelPath ToPath(string? property = null) => new(Domain, ObjectId, property);
}
