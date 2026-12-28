// SPDX-License-Identifier: MIT

using Mocassin.Contracts.Results;
using Mocassin.Results.Diagnostics;

namespace Mocassin.Results.Collection;

/// <summary>
/// Resolves an ADR 0019 job prefix, shard name, and accepted job-folder form.
/// </summary>
internal static class JobFolderLayout
{
    public static int Width(int packageMaxJobId) =>
        Math.Max(4, Math.Abs(packageMaxJobId).ToString(System.Globalization.CultureInfo.InvariantCulture).Length);

    public static string ShardName(int jobId, int packageMaxJobId)
    {
        var width = Width(packageMaxJobId);
        var bucket = jobId / 1000;
        var start = bucket * 1000;
        var end = start + 999;
        return $"{start.ToString($"D{width}", System.Globalization.CultureInfo.InvariantCulture)}-" +
               $"{end.ToString($"D{width}", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    public static string JobPrefix(int jobId, int packageMaxJobId) =>
        jobId.ToString($"D{Width(packageMaxJobId)}", System.Globalization.CultureInfo.InvariantCulture);

    public static string[] RecognizedSuffixes { get; } =
    [
        "-solver.json", "-run.mcs", "-prerun.mcs", "-stdout.log", "-stderr.log", "-mmcfe.db",
    ];

    public static bool HasAnyRecognizedFile(string directory, string prefix)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        return RecognizedSuffixes.Any(suffix => File.Exists(Path.Combine(directory, prefix + suffix)));
    }

    public static ResolvedJobFolder? Resolve(
        string root,
        int jobId,
        int packageMaxJobId,
        out string? ambiguityError)
    {
        ambiguityError = null;
        var prefix = JobPrefix(jobId, packageMaxJobId);
        var shardName = ShardName(jobId, packageMaxJobId);
        var directAny = HasAnyRecognizedFile(root, prefix);
        var shardDirectory = Path.Combine(root, shardName);
        var shardAny = HasAnyRecognizedFile(shardDirectory, prefix);
        if (directAny && shardAny)
        {
            ambiguityError =
                $"Job {jobId} has both an explicit-shard file set under '{root}' and a jobs-root shard under '{shardDirectory}'.";
            return null;
        }

        if (directAny)
        {
            return new ResolvedJobFolder(jobId, prefix, shardName, root);
        }

        if (shardAny)
        {
            return new ResolvedJobFolder(jobId, prefix, shardName, shardDirectory);
        }

        return null;
    }

    public static string ExpectedFile(ResolvedJobFolder folder, string suffix) =>
        Path.Combine(folder.Directory, folder.Prefix + suffix);

    public static bool HasLegacyFolder(string root, int jobId) =>
        Directory.Exists(Path.Combine(root, $"Job{jobId:D5}"));
}

internal sealed record ResolvedJobFolder(int JobId, string Prefix, string ShardName, string Directory);
