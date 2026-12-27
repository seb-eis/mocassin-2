// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

/// <summary>
/// The 26C build-request seam. 26B registers the unavailable default; 26C replaces it.
/// </summary>
internal interface IBuildTemplateShortcut
{
    public bool IsAvailable { get; }

    public Task<bool> RequestAsync(JobTemplateId templateId);
}

/// <summary>
/// 26B default that keeps the Build this template action visible but disabled with the 26C explanation.
/// </summary>
internal sealed class UnavailableBuildTemplateShortcut : IBuildTemplateShortcut
{
    public bool IsAvailable => false;

    public Task<bool> RequestAsync(JobTemplateId templateId) => Task.FromResult(false);
}
