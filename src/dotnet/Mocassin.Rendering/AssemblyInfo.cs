// SPDX-License-Identifier: MIT

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Mocassin.Rendering.Tests")]

[assembly: SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The render event-argument records are part of the stable rendering contract.",
    Scope = "type",
    Target = "~T:Mocassin.Rendering.Backend.RenderBackendLostEventArgs")]
[assembly: SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The render event-argument records are part of the stable rendering contract.",
    Scope = "type",
    Target = "~T:Mocassin.Rendering.Backend.RenderBackendStatusChangedEventArgs")]
[assembly: SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The render event-argument records are part of the stable rendering contract.",
    Scope = "type",
    Target = "~T:Mocassin.Rendering.Backend.Frames.RenderFrameCompletedEventArgs")]
