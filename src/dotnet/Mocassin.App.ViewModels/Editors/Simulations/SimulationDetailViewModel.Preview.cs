// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Globalization;
using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;

namespace Mocassin.App.ViewModels.Editors.Simulations;

internal sealed partial class SimulationDetailViewModel
{
    /// <summary>
    /// Creates the minimal single-collection, single-config job template through the additive Core operation.
    /// </summary>
    public async Task CreateJobTemplateAsync()
    {
        if (Coordinator is null || !CanCreateJobTemplate)
        {
            return;
        }

        var simulation = CurrentCommittedSimulation();
        if (simulation is null)
        {
            return;
        }

        var template = new JobTemplate(JobTemplateId.New(), NextTemplateName(simulation.Name + " jobs"))
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    "Default",
                    simulation.Id,
                    BaseSettings: null,
                    JobCountPerConfig: null,
                    RngSeed: null,
                    Optimizers: [],
                    Configs:
                    [
                        new JobConfig(
                            JobConfigId.New(),
                            "Default",
                            new LatticeRequest(10, 10, 10),
                            Overrides: null,
                            Dopings: []),
                    ]),
            ],
        };
        var result = Coordinator.Apply(
            "Create job template",
            (editor, project) => editor.AddJobTemplate(project, template));
        if (result.Outcome == EditApplyOutcome.Applied && result.HasChange)
        {
            Preview.ClearShortcutMessage();
            Preview.RefreshProject(Coordinator.Document.Project);
            Preview.SelectTemplateById(template.Id);
            RequestNavigation(new Mocassin.Core.Diagnostics.ModelPath(
                Mocassin.App.ViewModels.Editors.ModelEditorDomains.JobTemplate,
                template.Id.Value));
        }
        else
        {
            Preview.ShowShortcutFailure(
                result.Edit?.Diagnostics ?? ImmutableArray<Diagnostic>.Empty,
                result.Message is null
                    ? "The job template was refused."
                    : $"The job template was refused: {result.Message}");
        }

        await Task.CompletedTask;
    }

    private Simulation? CurrentCommittedSimulation()
    {
        if (!isNew && loadedSimulation is { } loaded && loaded.Id.Value == ObjectId)
        {
            return loaded;
        }

        return project.Model.Simulations.IsDefault
            ? null
            : project.Model.Simulations.FirstOrDefault(candidate => candidate.Id.Value == ObjectId);
    }

    private void RefreshPreviewCanCreate()
    {
        if (Preview is null)
        {
            return;
        }

        Preview.SetCanCreateTemplate(!isNew && CanEditForm && CurrentCommittedSimulation() is not null);
        OnPropertyChanged(nameof(CanCreateJobTemplate));
        CreateJobTemplateCommand.NotifyCanExecuteChanged();
    }

    private string NextTemplateName(string baseName)
    {
        var names = project.JobTemplates.IsDefault
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : project.JobTemplates.Select(static template => template.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(baseName))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} {suffix}");
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }
}
