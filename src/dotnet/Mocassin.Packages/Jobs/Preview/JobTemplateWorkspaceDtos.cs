// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Packages.Build;

namespace Mocassin.Packages.Jobs.Preview;

/// <summary>
/// One authored collection summary for the job-template editor.
/// </summary>
/// <param name="Id">The collection identity.</param>
/// <param name="Name">The collection name.</param>
/// <param name="SimulationId">The referenced simulation identity.</param>
/// <param name="SimulationName">The referenced simulation name, or null when unknown.</param>
/// <param name="Kind">The simulation kind, or null when the reference is unknown.</param>
/// <param name="EffectiveJobCount">The effective job count per configuration, or null when unknown/invalid.</param>
/// <param name="Configs">The configuration summaries in authored order.</param>
public sealed record JobCollectionSummary(
    JobCollectionId Id,
    string Name,
    SimulationId SimulationId,
    string? SimulationName,
    SimulationKind? Kind,
    int? EffectiveJobCount,
    ImmutableArray<JobConfigSummary> Configs);

/// <summary>
/// One authored configuration summary for the job-template editor.
/// </summary>
/// <param name="Id">The configuration identity.</param>
/// <param name="Name">The configuration name.</param>
/// <param name="Lattice">The authored lattice request.</param>
/// <param name="EffectiveJobCount">The effective job count per configuration, or null when unknown.</param>
public sealed record JobConfigSummary(
    JobConfigId Id,
    string Name,
    LatticeRequest Lattice,
    int? EffectiveJobCount);

/// <summary>
/// The no-compile authored summary of one job template.
/// </summary>
/// <param name="TemplateId">The template identity.</param>
/// <param name="Name">The template name.</param>
/// <param name="CollectionCount">The collection count.</param>
/// <param name="ConfigCount">The configuration count.</param>
/// <param name="TotalJobs">The summed effective job count (0 when unknown).</param>
/// <param name="Collections">The collection summaries in authored order.</param>
/// <param name="Diagnostics">The structural diagnostics owned by the selected template.</param>
public sealed record JobTemplateSummary(
    JobTemplateId TemplateId,
    string Name,
    int CollectionCount,
    int ConfigCount,
    long TotalJobs,
    ImmutableArray<JobCollectionSummary> Collections,
    ImmutableArray<Diagnostic> Diagnostics);

/// <summary>
/// Resolved authored settings hints plus the effective seed source label.
/// </summary>
/// <param name="Kind">The simulation kind.</param>
/// <param name="Effective">The resolved settings values from simulation, base, and overrides.</param>
/// <param name="SeedSource">The effective seed source: <c>collection</c>, <c>simulation</c>, or <c>project</c>.</param>
public sealed record JobTemplateSettingsHints(
    SimulationKind Kind,
    JobSettings Effective,
    string SeedSource);

/// <summary>
/// The full job-id range and count of one configuration in one job-template preview.
/// </summary>
/// <param name="CollectionId">The owning collection.</param>
/// <param name="ConfigId">The configuration.</param>
/// <param name="JobCount">The expanded job count of the configuration.</param>
/// <param name="FirstJobId">The first 1-based job id, or 0 when none.</param>
/// <param name="LastJobId">The last 1-based job id, or 0 when none.</param>
public sealed record JobTemplateConfigRange(
    JobCollectionId CollectionId,
    JobConfigId ConfigId,
    int JobCount,
    int FirstJobId,
    int LastJobId);

/// <summary>
/// The job-template authoring preview over the shared build preview builder.
/// </summary>
/// <param name="TemplateId">The template identity.</param>
/// <param name="Build">The shared typed build preview payload.</param>
/// <param name="ConfigRanges">The per-configuration job-id ranges in authored order.</param>
/// <param name="EstimatedPackageBytes">The advisory variable job/lattice payload estimate.</param>
public sealed record JobTemplatePreview(
    JobTemplateId TemplateId,
    BuildPreview Build,
    ImmutableArray<JobTemplateConfigRange> ConfigRanges,
    long EstimatedPackageBytes);
