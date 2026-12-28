// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Project;
using Mocassin.Packages.Build.Internal;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;
using Mocassin.Packages.SimulationPackage;

namespace Mocassin.Packages.Build;

public sealed partial class BuildPipeline
{
    private sealed class BuildRun
    {
        private readonly HashSet<(string Code, ModelPath? Path, string Message)> seen = [];

        public BuildRun(BuildRequest request)
        {
            Request = request;
            Clock = request.Options.TimeProvider;
            Started = Clock.GetTimestamp();
            CreatedUtc = request.CreatedUtc ?? Clock.GetUtcNow();
        }

        public BuildRequest Request { get; }

        public TimeProvider Clock { get; }

        public long Started { get; }

        public DateTimeOffset CreatedUtc { get; }

        public BuildIdentity Identity { get; set; } = BuildIdentity.Empty;

        public ProjectLoadResult? Load { get; set; }

        public Project? Project { get; set; }

        public CompiledModel? Model { get; set; }

        public ParameterizedModel? Parameterized { get; set; }

        public string? TargetPath { get; set; }

        public BuildSelection? Selection { get; set; }

        public JobSelectionResult? JobSelection { get; set; }

        public BuildPreview? Preview { get; set; }

        public PackageWriteResult? Package { get; set; }

        public List<Diagnostic> Diagnostics { get; } = [];

        public List<BuildStageTiming> Timings { get; } = [];

        public ImmutableArray<Diagnostic> AddDiagnostics(IEnumerable<Diagnostic>? diagnostics)
        {
            if (diagnostics is null)
            {
                return [];
            }

            var added = ImmutableArray.CreateBuilder<Diagnostic>();
            foreach (var diagnostic in diagnostics)
            {
                if (seen.Add((diagnostic.Code, diagnostic.Path, diagnostic.Message)))
                {
                    Diagnostics.Add(diagnostic);
                    added.Add(diagnostic);
                }
            }

            return added.ToImmutable();
        }

        public BuildResult Build(BuildStatus status, BuildFailureKind failure) =>
            new(
                status,
                failure,
                Identity,
                BuildDiagnosticMerger.Merge(Diagnostics),
                Selection,
                JobSelection,
                Preview,
                Package,
                [.. Timings],
                Clock.GetElapsedTime(Started));
    }
}
