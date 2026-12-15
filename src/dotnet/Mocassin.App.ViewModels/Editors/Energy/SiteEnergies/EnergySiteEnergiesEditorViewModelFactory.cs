// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;

internal sealed class EnergySiteEnergiesEditorViewModelFactory : IModelEditorFactory
{
    private readonly IClipboardService clipboard;
    private readonly IStorageService storage;
    private readonly ParameterizationTemplateCreationService templateCreator;

    public EnergySiteEnergiesEditorViewModelFactory(
        IClipboardService clipboard,
        IStorageService storage,
        ParameterizationTemplateCreationService? templateCreator = null)
    {
        this.clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.templateCreator = templateCreator ?? new ParameterizationTemplateCreationService();
    }

    public ModelEditorDescriptor Descriptor => ModelEditorDomains.SiteEnergiesEditor;

    public ModelEditorViewModel Create(ProjectSession session, IEditorPaneLayout layout) =>
        new EnergySiteEnergiesEditorViewModel(session, layout, clipboard, storage, templateCreator);
}
