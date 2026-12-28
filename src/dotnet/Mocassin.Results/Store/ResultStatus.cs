// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Store;

/// <summary>
/// The lifecycle status of one result row in a <c>.msr</c> store.
/// </summary>
public enum ResultStatus
{
    /// <summary>The job has not started.</summary>
    Pending,

    /// <summary>The job is marked running.</summary>
    Running,

    /// <summary>The job completed or was already completed.</summary>
    Completed,

    /// <summary>The job failed.</summary>
    Failed,

    /// <summary>The job was cancelled.</summary>
    Cancelled,

    /// <summary>The job aborted because of a configured limit.</summary>
    Aborted,
}

/// <summary>
/// Maps <see cref="ResultStatus"/> to the exact <c>.msr</c> wire strings.
/// </summary>
public static class ResultStatusValues
{
    /// <summary>Returns the exact lowercase wire string.</summary>
    public static string ToWire(ResultStatus status) => status switch
    {
        ResultStatus.Pending => "pending",
        ResultStatus.Running => "running",
        ResultStatus.Completed => "completed",
        ResultStatus.Failed => "failed",
        ResultStatus.Cancelled => "cancelled",
        ResultStatus.Aborted => "aborted",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown result status."),
    };

    /// <summary>Parses an exact lowercase wire string.</summary>
    public static bool TryParse(string? value, out ResultStatus status)
    {
        status = value switch
        {
            "pending" => ResultStatus.Pending,
            "running" => ResultStatus.Running,
            "completed" => ResultStatus.Completed,
            "failed" => ResultStatus.Failed,
            "cancelled" => ResultStatus.Cancelled,
            "aborted" => ResultStatus.Aborted,
            _ => (ResultStatus)(-1),
        };
        return (int)status >= 0;
    }

    /// <summary>Parses an exact lowercase wire string or throws.</summary>
    public static ResultStatus Parse(string value) =>
        TryParse(value, out var status)
            ? status
            : throw new InvalidDataException($"Unknown result status '{value}'.");
}
