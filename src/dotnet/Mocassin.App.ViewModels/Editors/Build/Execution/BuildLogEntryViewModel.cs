// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Mocassin.App.ViewModels.Editors.Build.Execution;

/// <summary>
/// One timestamped build log line.
/// </summary>
/// <param name="TimestampUtc">The UTC timestamp.</param>
/// <param name="Level">The level name (<c>info</c>, <c>warning</c>, <c>error</c>).</param>
/// <param name="Text">The log text.</param>
internal sealed record BuildLogEntryViewModel(DateTimeOffset TimestampUtc, string Level, string Text)
{
    /// <summary>Gets the timestamp display text.</summary>
    public string TimestampText => TimestampUtc.ToUniversalTime().ToString(
        "HH:mm:ss.fff",
        CultureInfo.InvariantCulture);

    /// <summary>Gets the full formatted line.</summary>
    public string DisplayText => $"{TimestampText} {Level.ToUpperInvariant()} {Text}";

    /// <summary>Gets the accessible announcement.</summary>
    public string AccessibleText => DisplayText;
}
