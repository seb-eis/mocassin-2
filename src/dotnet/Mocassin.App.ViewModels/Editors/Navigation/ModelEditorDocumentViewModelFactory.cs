// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Creates the document class declared by an editor descriptor's shape.
/// </summary>
internal static class ModelEditorDocumentViewModelFactory
{
    /// <summary>
    /// Creates the document for one editor.
    /// </summary>
    /// <param name="descriptor">The domain descriptor.</param>
    /// <param name="editor">The editor view model.</param>
    /// <returns>The matching document.</returns>
    public static ModelEditorDocumentViewModel Create(
        ModelEditorDescriptor descriptor,
        ModelEditorViewModel editor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(editor);
        if (descriptor.Shape == ModelEditorDocumentShape.Form)
        {
            return descriptor.DocumentKind switch
            {
                DocumentKinds.ModelStructure => new StructureEditorDocumentViewModel(descriptor, editor),
                DocumentKinds.ModelEnergyStable => new EnergyStableEditorDocumentViewModel(descriptor, editor),
                DocumentKinds.ParameterizationSiteEnergies => new EnergySiteEnergiesEditorDocumentViewModel(
                    descriptor,
                    editor),
                _ => new ModelEditorDocumentViewModel(descriptor, editor),
            };
        }

        return new ModelEditorDocumentViewModel(descriptor, editor);
    }
}
