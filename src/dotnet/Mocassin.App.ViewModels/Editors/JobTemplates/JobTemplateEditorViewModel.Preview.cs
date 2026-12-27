// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs.Preview;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

internal sealed partial class JobTemplateEditorViewModel : ModelEditorViewModel
{
    public async Task CompileAsync()
    {
        if (IsRecoveryMode)
        {
            ExpansionPreview.SetStale("Recovery mode — Apply recovery to preview.");
            CompileCommand.NotifyCanExecuteChanged();
            return;
        }

        compileCts?.Cancel();
        compileCts?.Dispose();
        compileCts = new CancellationTokenSource();
        var token = compileCts.Token;
        var version = Interlocked.Increment(ref compileVersion);
        var snapshot = Project;
        isCompiling = true;
        ExpansionPreview.IsCompiling = true;
        OnPropertyChanged(nameof(IsCompiling));
        CompileCommand.NotifyCanExecuteChanged();
        CancelCompileCommand.NotifyCanExecuteChanged();
        LatticePreviewCompilation result;
        var canceled = false;
        try
        {
            result = await Task.Run(() => source.Compile(snapshot, token), token);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
            result = LatticePreviewCompilation.Failed([]);
        }

        if (disposed || version != Interlocked.Read(ref compileVersion))
        {
            return;
        }

        isCompiling = false;
        ExpansionPreview.IsCompiling = false;
        if (canceled)
        {
            compilation = null;
            ExpansionPreview.Clear();
            ExpansionPreview.StatusText = "Cancelled.";
        }
        else
        {
            compilation = result.IsSuccess ? result : null;
            ExpansionPreview.SetCompiled(result);
        }

        OnPropertyChanged(nameof(IsCompiling));
        OnPropertyChanged(nameof(Compilation));
        CompileCommand.NotifyCanExecuteChanged();
        CancelCompileCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        if (!canceled && result.IsSuccess)
        {
            await RefreshPreviewNowAsync();
        }
    }

    private void CancelCompile()
    {
        compileCts?.Cancel();
        isCompiling = false;
        OnPropertyChanged(nameof(IsCompiling));
        CompileCommand.NotifyCanExecuteChanged();
        CancelCompileCommand.NotifyCanExecuteChanged();
        ExpansionPreview.StatusText = "Cancelled.";
    }

    private static string CurrentPreviewKey(JobTemplate template, LatticePreviewCompilation active) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{template.Id.Value:D}|{active.ProjectModelHash}|{template.Name}|{JobTemplateEditBuilder.Collections(template).Length}|{JobTemplateEditBuilder.Collections(template).Sum(static c => c?.Configs?.Length ?? 0)}");

    private void SelectPreviewTemplate(JobTemplate? template) =>
        ExpansionPreview.SetSelectedTemplate(template?.Id);

    private void SchedulePreview()
    {
        if (IsRecoveryMode)
        {
            ExpansionPreview.SetStale("Recovery mode — Apply recovery to preview.");
            return;
        }

        if (compilation is not { IsSuccess: true } active)
        {
            ExpansionPreview.SetSelectedTemplate(null);
            ExpansionPreview.ApplyPreview(null, []);
            return;
        }

        var snapshot = CurrentProject;
        var selected = SelectedNode is { Kind: JobTemplateNodeKind.Template } node
            ? FindCurrentTemplate(JobTemplateId.Create(node.Id))
            : JobTemplateEditBuilder.Templates(snapshot).FirstOrDefault();
        if (selected is null)
        {
            ExpansionPreview.SetSelectedTemplate(null);
            ExpansionPreview.ApplyPreview(null, []);
            return;
        }

        var key = CurrentPreviewKey(selected, active);
        ExpansionPreview.SetSelectedTemplate(selected.Id);
        ExpansionPreview.SetContextProject(snapshot, key);
        ExpansionPreview.SchedulePreview(snapshot, active, selected, key);
    }

    public async Task RefreshPreviewNowAsync()
    {
        if (IsRecoveryMode)
        {
            ExpansionPreview.SetStale("Recovery mode — Apply recovery to preview.");
            return;
        }

        if (compilation is not { IsSuccess: true } active)
        {
            ExpansionPreview.SetSelectedTemplate(null);
            ExpansionPreview.ApplyPreview(null, []);
            return;
        }

        var snapshot = CurrentProject;
        var selected = SelectedNode is { Kind: JobTemplateNodeKind.Template } node
            ? FindCurrentTemplate(JobTemplateId.Create(node.Id))
            : JobTemplateEditBuilder.Templates(snapshot).FirstOrDefault();
        if (selected is null)
        {
            ExpansionPreview.SetSelectedTemplate(null);
            ExpansionPreview.ApplyPreview(null, []);
            return;
        }

        var key = CurrentPreviewKey(selected, active);
        ExpansionPreview.SetSelectedTemplate(selected.Id);
        ExpansionPreview.SetContextProject(snapshot, key);
        await ExpansionPreview.RefreshPreviewAsync(snapshot, active, selected, key);
    }

    private void ExpandPreviewEffects()
    {
        if (Detail is JobTemplateCollectionDetailViewModel collectionDetail)
        {
            collectionDetail.RefreshOptimizerEffects();
        }
    }

    private static JobTemplate? FindTemplateIn(ProjectModel project, Guid id) =>
        JobTemplateEditBuilder.Templates(project).FirstOrDefault(template => template.Id.Value == id);

    public JobTemplate? FindCurrentTemplate(JobTemplateId id) => JobTemplateEditBuilder.FindTemplate(CurrentProject, id);

    public JobTemplate? FindCommittedTemplate(JobTemplateId id) => JobTemplateEditBuilder.FindTemplate(Project, id);

    public JobTemplate? FindCurrentTemplateForCollection(JobCollectionId id) =>
        JobTemplateEditBuilder.Templates(CurrentProject).FirstOrDefault(template =>
            JobTemplateEditBuilder.FindCollection(template, id) is not null);

    public JobCollectionId? FindCollectionIdForConfig(JobConfigId id)
    {
        foreach (var template in JobTemplateEditBuilder.Templates(CurrentProject))
        {
            foreach (var collection in JobTemplateEditBuilder.Collections(template).Where(static c => c is not null))
            {
                if (JobTemplateEditBuilder.Configs(collection).Any(c => c is not null && c.Id == id))
                {
                    return collection.Id;
                }
            }
        }

        return null;
    }

    public JobConfig? FindCurrentConfig(JobCollectionId collectionId, JobConfigId id) =>
        FindCurrentTemplateForCollection(collectionId) is { } template
            ? JobTemplateEditBuilder.FindConfig(template, collectionId, id)
            : null;

    public Simulation? FindSimulation(SimulationId id) =>
        Project.Model.Simulations.IsDefault
            ? null
            : Project.Model.Simulations.FirstOrDefault(candidate => candidate is not null && candidate.Id == id);

    public Mocassin.Core.Model.Lattice.Doping? FindDoping(DopingId id) =>
        Project.Model.Dopings.IsDefault
            ? null
            : Project.Model.Dopings.FirstOrDefault(candidate => candidate is not null && candidate.Id == id);

    public int DopingPriority(DopingId id) => FindDoping(id)?.Priority ?? int.MaxValue;

    public string FindSiteName(CellSiteId id) =>
        Project.Structure.Sites.IsDefault
            ? id.Value.ToString("D")
            : Project.Structure.Sites.FirstOrDefault(site => site is not null && site.Id == id)?.Name ?? id.Value.ToString("D");

    public string FindParticleName(ParticleId id) =>
        Project.Model.Particles.IsDefault
            ? id.Value.ToString("D")
            : Project.Model.Particles.FirstOrDefault(particle => particle is not null && particle.Id == id)?.Name ?? id.Value.ToString("D");

    public ObservableCollection<JobTemplateSimulationOption> BuildSimulationOptions()
    {
        var options = new ObservableCollection<JobTemplateSimulationOption>();
        if (!Project.Model.Simulations.IsDefault)
        {
            foreach (var simulation in Project.Model.Simulations
                         .Where(static s => s is not null)
                         .OrderBy(static s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                options.Add(new JobTemplateSimulationOption(simulation.Id, simulation.Name, simulation.Kind));
            }
        }

        return options;
    }

    public IEnumerable<string> ExistingTemplateNames() =>
        JobTemplateEditBuilder.Templates(Project).Select(static template => template.Name);

    public ImmutableArray<ModelUsageEntry> UsageEntriesForTemplate(JobTemplateId id) =>
        Usages.GetDependents(ModelObjectRef.JobTemplate(id))
            .Where(static entry => entry.Kind == ModelUsageKind.BuildTemplate)
            .ToImmutableArray();
}
