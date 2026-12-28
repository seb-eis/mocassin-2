// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mocassin.Results.Collection.Internal;

/// <summary>
/// Parses and validates a solver.json summary with ADR 0013 version support.
/// </summary>
internal static partial class SolverSummaryReader
{
    public const string Format = "mocassin.solver";
    public const int SupportedMajor = 1;

    private static readonly string[] AbortReasons =
    [
        "running", "prerun", "completed", "equilibrium", "timeLimit", "rateLimit", "cancelled", "error",
    ];

    public static SolverSummaryReadResult Read(string path, int jobId, string prefix)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !TryGetString(root, "format", out var format) || format != Format ||
                !TryGetInt(root, "formatVersion", out var version) ||
                version <= 0 || version / 1_000_000_000 > 0 && version / 1_000_000_000 != SupportedMajor ||
                version != SupportedMajor)
            {
                return Invalid("solver.json has an unsupported format/formatVersion.");
            }

            if (!TryGetInt(root, "jobId", out var summaryJob) || summaryJob != jobId ||
                !TryGetInt(root, "exitCode", out var exitCode) ||
                !TryGetString(root, "abortReason", out var abortReason) ||
                !AbortReasons.Contains(abortReason, StringComparer.Ordinal) ||
                !TryGetDouble(root, "wallTimeS", out var wallTime) || wallTime < 0 || !double.IsFinite(wallTime) ||
                !TryGetDouble(root, "simulatedTimeS", out var simulatedTime) || simulatedTime < 0 || !double.IsFinite(simulatedTime) ||
                !TryGetString(root, "seedHash", out var seedHash) || !IsLowerHex64(seedHash) ||
                !TryGetString(root, "createdUtc", out var createdUtc) || !TryParseUtc(createdUtc, out var completedUtc))
            {
                return Invalid("solver.json contains missing or invalid required fields.");
            }

            string? error = null;
            if (root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind != JsonValueKind.Null)
            {
                if (errorElement.ValueKind != JsonValueKind.String)
                {
                    return Invalid("solver.json.error must be a string or null.");
                }

                error = errorElement.GetString();
            }

            if (root.TryGetProperty("counters", out var counters) && counters.ValueKind != JsonValueKind.Null)
            {
                if (counters.ValueKind != JsonValueKind.Object)
                {
                    return Invalid("solver.json.counters must be an object.");
                }

                foreach (var name in new[] { "cycles", "mcs", "success", "rejected", "blocked" })
                {
                    if (counters.TryGetProperty(name, out var value) &&
                        (value.ValueKind != JsonValueKind.Number ||
                         !value.TryGetInt64(out var number) ||
                         number < 0))
                    {
                        return Invalid($"solver.json.counters.{name} must be a non-negative integer.");
                    }
                }
            }

            if (!root.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.Object ||
                !state.TryGetProperty("run", out var runElement) ||
                !state.TryGetProperty("prerun", out var prerunElement))
            {
                return Invalid("solver.json.state must contain run and prerun entries.");
            }

            var run = ParseStatePath(runElement, prefix + "-run.mcs", "run");
            var prerun = ParseStatePath(prerunElement, prefix + "-prerun.mcs", "prerun");
            if (!run.Valid || !prerun.Valid)
            {
                return Invalid(run.Error ?? prerun.Error ?? "solver.json.state has an invalid path.");
            }

            return SolverSummaryReadResult.Success(new SolverSummary(
                jobId,
                exitCode,
                abortReason,
                wallTime,
                simulatedTime,
                run.Path,
                prerun.Path,
                seedHash,
                error,
                completedUtc));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return Invalid($"solver.json could not be read: {exception.Message}");
        }
    }

    public static (int? ExitCode, string? AbortReason) ParseLastFinalSummary(string stdoutText)
    {
        int? exitCode = null;
        string? abortReason = null;
        foreach (var line in stdoutText.Split('\n'))
        {
            if (!line.Contains("Final => Summary", StringComparison.Ordinal))
            {
                continue;
            }

            var code = ErrorCodePattern().Match(line);
            exitCode = code.Success && int.TryParse(code.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
            var reason = AbortReasonPattern().Match(line);
            abortReason = reason.Success ? reason.Groups[1].Value : null;
        }

        return (exitCode, abortReason);
    }

    private static (bool Valid, string? Path, string? Error) ParseStatePath(
        JsonElement element,
        string expected,
        string name)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return (true, null, null);
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return (false, null, $"solver.json.state.{name} must be a string or null.");
        }

        var value = element.GetString();
        if (string.IsNullOrEmpty(value) || Path.IsPathRooted(value) || value != expected ||
            value.Contains('/') || value.Contains('\\') || value is "." or "..")
        {
            return (false, null, $"solver.json.state.{name} must name the expected bare file '{expected}'.");
        }

        return (true, value, null);
    }

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        if (root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString()!;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetInt(JsonElement root, string name, out int value)
    {
        if (root.TryGetProperty(name, out var element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryGetDouble(JsonElement root, string name, out double value)
    {
        if (root.TryGetProperty(name, out var element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetDouble(out value) &&
            double.IsFinite(value))
        {
            return true;
        }

        value = double.NaN;
        return false;
    }

    private static bool TryParseUtc(string text, out DateTimeOffset value) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out value);

    private static bool IsLowerHex64(string value) =>
        value.Length == 64 && value.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static SolverSummaryReadResult Invalid(string error) => SolverSummaryReadResult.Failure(error);

    [GeneratedRegex(@"ERR_CODE=([^ \r\n]+)")]
    private static partial Regex ErrorCodePattern();

    [GeneratedRegex(@"ABORT_REASON=([^ \r\n]+)")]
    private static partial Regex AbortReasonPattern();
}

internal sealed record SolverSummary(
    int JobId,
    int ExitCode,
    string AbortReason,
    double WallTimeS,
    double SimulatedTimeS,
    string? RunStatePath,
    string? PreRunStatePath,
    string SeedHash,
    string? Error,
    DateTimeOffset CompletedUtc);

internal sealed record SolverSummaryReadResult(SolverSummary? Summary, string? Error)
{
    public bool IsSuccess => Summary is not null;

    public static SolverSummaryReadResult Success(SolverSummary summary) => new(summary, null);

    public static SolverSummaryReadResult Failure(string error) => new(null, error);
}
