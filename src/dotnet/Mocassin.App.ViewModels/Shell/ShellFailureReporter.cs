// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;

namespace Mocassin.App.ViewModels.Shell;

/// <summary>
/// Writes every shell project failure to the durable Application console and a transient notification.
/// </summary>
internal sealed class ShellFailureReporter
{
    private readonly IConsoleService console;
    private readonly INotificationService notifications;

    /// <summary>
    /// Initializes a failure reporter.
    /// </summary>
    /// <param name="console">The Application console.</param>
    /// <param name="notifications">The transient notification service.</param>
    public ShellFailureReporter(IConsoleService console, INotificationService notifications)
    {
        this.console = console ?? throw new ArgumentNullException(nameof(console));
        this.notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
    }

    /// <summary>
    /// Reports a failed project-session result.
    /// </summary>
    /// <param name="result">The failed result.</param>
    public void Report(ProjectSessionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Report(result.Message ?? $"The project operation ended with {result.Outcome}.", result.Outcome);
    }

    /// <summary>
    /// Reports one failure message.
    /// </summary>
    /// <param name="message">The user-facing message.</param>
    /// <param name="outcome">The optional project-session outcome.</param>
    public void Report(string message, ProjectSessionOutcome? outcome = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        console.Write(ConsoleSeverity.Warning, "project", message);
        notifications.Show(new NotificationRequest(message, SeverityFor(outcome)));
    }

    private static NotificationSeverity SeverityFor(ProjectSessionOutcome? outcome) =>
        outcome is ProjectSessionOutcome.SaveFailed
            or ProjectSessionOutcome.InvalidContent
            or ProjectSessionOutcome.TooLarge
            or ProjectSessionOutcome.Io
            ? NotificationSeverity.Error
            : NotificationSeverity.Warning;
}
