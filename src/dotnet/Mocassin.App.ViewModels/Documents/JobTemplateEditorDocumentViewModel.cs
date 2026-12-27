// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;

namespace Mocassin.App.ViewModels.Documents;

internal sealed class JobTemplateEditorDocumentViewModel : ModelEditorDocumentViewModel
{
    public JobTemplateEditorDocumentViewModel(ModelEditorDescriptor descriptor, ModelEditorViewModel editor)
        : base(descriptor, editor)
    {
    }

    public JobTemplateEditorViewModel JobTemplates => (JobTemplateEditorViewModel)Editor;
}
