// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// Creates the read-only default-building-block editor for a project session.
/// </summary>
internal sealed class DefaultBuildingBlockEditorViewModelFactory : IModelEditorFactory
{
    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.DefaultBuildingBlockEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new DefaultBuildingBlockEditorViewModel(session, layout);
}
