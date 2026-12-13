// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

/// <summary>Creates the site-energy form editor.</summary>
internal sealed class EnergySiteEnergiesEditorViewModelFactory : IModelEditorFactory
{
    private readonly IClipboardService clipboard;
    private readonly IStorageService storage;

    /// <summary>Initializes the factory.</summary>
    public EnergySiteEnergiesEditorViewModelFactory(IClipboardService clipboard, IStorageService storage)
    {
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
    }

    /// <inheritdoc />
    public ModelEditorDescriptor Descriptor => ModelEditorDomains.SiteEnergiesEditor;

    /// <inheritdoc />
    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new EnergySiteEnergiesEditorViewModel(session, layout, clipboard, storage);
}
