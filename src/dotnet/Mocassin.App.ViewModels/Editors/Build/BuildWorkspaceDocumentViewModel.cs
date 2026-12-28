// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// The Build workspace document; ViewLocator maps this type by convention to
/// <c>Mocassin.App.Views.Editors.Build.BuildWorkspaceDocumentView</c>.
/// </summary>
internal sealed class BuildWorkspaceDocumentViewModel : ModelEditorDocumentViewModel
{
    public BuildWorkspaceDocumentViewModel(ModelEditorDescriptor descriptor, ModelEditorViewModel editor)
        : base(descriptor, editor)
    {
    }

    /// <summary>Gets the Build workspace editor.</summary>
    public BuildWorkspaceEditorViewModel Build => (BuildWorkspaceEditorViewModel)Editor;

    /// <summary>Gets the Build workspace editor.</summary>
    public BuildWorkspaceEditorViewModel Workspace => Build;
}
