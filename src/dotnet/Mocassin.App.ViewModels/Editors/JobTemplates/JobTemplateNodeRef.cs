// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal enum JobTemplateNodeKind
{
    Template,
    Collection,
    Config,
}

internal readonly record struct JobTemplateNodeRef(JobTemplateNodeKind Kind, Guid Id)
{
    public static JobTemplateNodeRef Template(JobTemplateId id) => new(JobTemplateNodeKind.Template, id.Value);

    public static JobTemplateNodeRef Collection(JobCollectionId id) => new(JobTemplateNodeKind.Collection, id.Value);

    public static JobTemplateNodeRef Config(JobConfigId id) => new(JobTemplateNodeKind.Config, id.Value);
}
