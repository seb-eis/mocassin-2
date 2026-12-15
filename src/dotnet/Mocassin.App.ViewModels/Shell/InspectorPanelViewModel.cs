// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Shell;

/// <summary>
/// Help shown in the inspector for the selected explorer node.
/// </summary>
/// <param name="Title">The selected node label.</param>
/// <param name="HelpText">The node description.</param>
/// <param name="OpenHint">The activation hint when the node opens a document.</param>
internal sealed record InspectorExplorerHelpViewModel(string Title, string HelpText, string? OpenHint);

/// <summary>
/// Composed inspector content: selected explorer-node help plus the active document's contributor summary.
/// </summary>
/// <param name="ExplorerHelp">The selected explorer help, or null.</param>
/// <param name="DocumentContent">The active document inspector content, or null.</param>
internal sealed record InspectorPanelViewModel(
    InspectorExplorerHelpViewModel? ExplorerHelp,
    object? DocumentContent)
{
    /// <summary>Gets a value indicating whether explorer help is present.</summary>
    public bool HasExplorerHelp => ExplorerHelp is not null;

    /// <summary>Gets a value indicating whether document inspector content is present.</summary>
    public bool HasDocumentContent => DocumentContent is not null;

    /// <summary>Gets a value indicating whether anything is selected for the inspector.</summary>
    public bool HasContent => HasExplorerHelp || HasDocumentContent;
}
