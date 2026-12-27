// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.ComponentModel;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed class JobTemplateOptimizerRowViewModel : ObservableObject
{
    private string removedStartOptionsText = "—";

    public JobTemplateOptimizerRowViewModel(SelectionOptimizer optimizer, string siteName, string particleName)
    {
        Optimizer = optimizer;
        SiteName = siteName;
        ParticleName = particleName;
    }

    public SelectionOptimizer Optimizer { get; }
    public CellSiteId SiteId => Optimizer.SiteId;
    public ParticleId ParticleId => Optimizer.ParticleId;
    public string SiteName { get; }
    public string ParticleName { get; }
    public string SiteIdText => SiteId.Value.ToString("D");
    public string ParticleIdText => ParticleId.Value.ToString("D");
    public string StatusText { get; set; } = string.Empty;

    public string RemovedStartOptionsText
    {
        get => removedStartOptionsText;
        set => SetProperty(ref removedStartOptionsText, value);
    }
}

internal sealed record JobTemplateSimulationOption(SimulationId Id, string Name, Core.Model.Simulations.SimulationKind Kind)
{
    public string Label => $"{Name} ({Kind})";
    public override string ToString() => Label;
}

internal sealed record JobTemplateSiteOption(CellSiteId Id, string Name, string ParticleSetName)
{
    public string Label => $"{Name} ({Id.Value:D})";
    public override string ToString() => Label;
}

internal sealed record JobTemplateParticleOption(ParticleId Id, string Name)
{
    public string Label => Name;
    public override string ToString() => Label;
}

internal sealed record JobTemplateIncompatibleConfigRow(JobConfigId Id, string Name, string Fields)
{
    public string Label => $"{Name}: {Fields}";
}

internal sealed record JobTemplateCollectionSummaryRow(
    JobCollectionId Id,
    string Name,
    string SimulationText,
    int ConfigCount,
    int EffectiveJobs,
    int? EffectiveJobCountPerConfig,
    int OptimizerCount,
    string SeedSource,
    string Status)
{
    public string Label =>
        $"{Name}: {SimulationText}, {ConfigCount} config(s), {EffectiveJobs} effective job(s)"
        + (EffectiveJobCountPerConfig is { } perConfig ? $" ({perConfig} per config)" : string.Empty)
        + $", {OptimizerCount} optimizer(s), seed source: {SeedSource}, status: {Status}";

    public string Summary => Label;
}

internal sealed record JobTemplateDopingOption(DopingId Id, string Name)
{
    public string Label => Name;
    public override string ToString() => Label;
}
