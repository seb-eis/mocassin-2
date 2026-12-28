// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Transitions;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Scene;

/// <summary>
/// Transition preview source using the editor's already-computed preview.
/// </summary>
/// <param name="Project">The immutable snapshot used to compute the preview.</param>
/// <param name="Structure">The supplied structure preview.</param>
/// <param name="Preview">The already-computed transition preview.</param>
/// <param name="Transition">The transition reference.</param>
/// <param name="Mode">The path expansion mode.</param>
/// <param name="SelectedPathIndices">The selected path indices, if any.</param>
internal sealed record TransitionSceneSource(
    ProjectModel Project,
    StructurePreview Structure,
    TransitionPreview Preview,
    TransitionRef Transition,
    TransitionPathMode Mode,
    IReadOnlyList<int>? SelectedPathIndices) : ViewerSceneSource;
