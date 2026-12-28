// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Editors.Build.Preflight;
using Mocassin.App.ViewModels.Editors.Expressions;
using Mocassin.Core.Model;
using Mocassin.Packages.Build;
using Mocassin.Packages.Build.Deploy;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    private string outputPath = string.Empty;
    private bool overwrite;
    private bool compact;
    private string jobRange = "all";
    private string parallelismText = "1";
    private string jobRangeError = string.Empty;
    private string parallelismError = string.Empty;
    private string effectiveTargetPathText = "—";
    private string effectiveTargetErrorText = string.Empty;
    private string effectiveSelectionKey = string.Empty;
    private bool initializingWorkspace;
    private bool projectDefaultsSelected;

    /// <summary>Gets the output path field; blank uses the resolver default.</summary>
    public string OutputPath
    {
        get => outputPath;
        set
        {
            if (SetProperty(ref outputPath, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(OutputPathText));
                OnPropertyChanged(nameof(OutputPathField));
                UpdateTargetPathState();
            }
        }
    }

    /// <summary>Alias for tests/bindings using the field-oriented name.</summary>
    public string OutputPathText
    {
        get => OutputPath;
        set => OutputPath = value;
    }

    /// <summary>Alias for tests/bindings using the field-oriented name.</summary>
    public string OutputPathField
    {
        get => OutputPath;
        set => OutputPath = value;
    }

    /// <summary>Gets or sets whether an existing target may be atomically replaced.</summary>
    public bool Overwrite
    {
        get => overwrite;
        set
        {
            if (SetProperty(ref overwrite, value))
            {
                OnPropertyChanged(nameof(OverwriteExisting));
                UpdateTargetPathState();
            }
        }
    }

    /// <summary>Alias for the overwrite checkbox.</summary>
    public bool OverwriteExisting
    {
        get => Overwrite;
        set => Overwrite = value;
    }

    /// <summary>Gets or sets whether compact Zstd quality 9 plus vacuum is requested.</summary>
    public bool Compact
    {
        get => compact;
        set
        {
            if (SetProperty(ref compact, value))
            {
                OnPropertyChanged(nameof(CompactZstd));
            }
        }
    }

    /// <summary>Alias for the compact Zstd checkbox.</summary>
    public bool CompactZstd
    {
        get => Compact;
        set => Compact = value;
    }

    /// <summary>Gets or sets the partial job-range expression.</summary>
    public string JobRange
    {
        get => jobRange;
        set
        {
            if (SetProperty(ref jobRange, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(JobRangeText));
                jobRangeError = JobSelection.ValidateSyntax(jobRange) ?? string.Empty;
                OnPropertyChanged(nameof(JobRangeError));
                OnPropertyChanged(nameof(HasJobRangeError));
                if (string.IsNullOrEmpty(jobRangeError) && !initializingWorkspace && !IsRecoveryMode)
                {
                    Preflight.ScheduleAutoRun();
                }

                NotifyBuildCommands();
            }
        }
    }

    /// <summary>Alias for the job-range field.</summary>
    public string JobRangeText
    {
        get => JobRange;
        set => JobRange = value;
    }

    public string JobRangeError => jobRangeError;
    public bool HasJobRangeError => !string.IsNullOrWhiteSpace(JobRangeError);

    /// <summary>Gets or sets the parallelism integer-expression text.</summary>
    public string ParallelismText
    {
        get => parallelismText;
        set
        {
            if (SetProperty(ref parallelismText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(Parallelism));
                ValidateParallelism();
                NotifyBuildCommands();
            }
        }
    }

    /// <summary>Alias for the parallelism field.</summary>
    public string Parallelism
    {
        get => ParallelismText;
        set => ParallelismText = value;
    }

    public string ParallelismError => parallelismError;
    public bool HasParallelismError => !string.IsNullOrWhiteSpace(ParallelismError);

    /// <summary>Gets the parsed parallelism value, clamped to the default on invalid input.</summary>
    public int ParallelismValue => TryParseParallelism(out var value) ? value : defaultParallelism;

    /// <summary>Gets the resolved effective target path display text.</summary>
    public string EffectiveTargetPathText => effectiveTargetPathText;

    /// <summary>Gets the target check error text, if any.</summary>
    public string EffectiveTargetErrorText => effectiveTargetErrorText;

    public string TargetPathText => effectiveTargetPathText;
    public string TargetErrorText => effectiveTargetErrorText;
    public bool HasTargetError => !string.IsNullOrWhiteSpace(effectiveTargetErrorText);
    public string TargetMessage => HasTargetError
        ? effectiveTargetErrorText
        : $"Target for build: {effectiveTargetPathText}";

    /// <summary>Gets the explicitly selected build-template row, if any.</summary>
    public BuildTemplate? ExplicitlySelectedBuildTemplate =>
        Table.SelectedRow is { } row ? FindCurrentTemplate(row.ObjectId) : null;

    /// <summary>Gets the effective build template (explicit row, valid default, or single template).</summary>
    public BuildTemplate? EffectiveBuildTemplate
    {
        get
        {
            var project = CurrentProject;
            if (projectDefaultsSelected)
            {
                return null;
            }

            if (ExplicitlySelectedBuildTemplate is { } explicitTemplate)
            {
                return explicitTemplate;
            }

            if (defaultBuildTemplateId is { } defaultId
                && BuildEditBuilder.FindTemplate(project, defaultId) is { } marked)
            {
                return marked;
            }

            var templates = BuildEditBuilder.Templates(project);
            return templates.Length == 1 ? templates[0] : null;
        }
    }

    /// <summary>Gets a value indicating whether multiple templates have no explicit selection or valid default.</summary>
    public bool HasBuildTemplateAmbiguity
    {
        get
        {
            if (projectDefaultsSelected)
            {
                return false;
            }

            var templates = BuildEditBuilder.Templates(CurrentProject);
            return templates.Length > 1
                && ExplicitlySelectedBuildTemplate is null
                && (defaultBuildTemplateId is not { } id || BuildEditBuilder.FindTemplate(CurrentProject, id) is null);
        }
    }

    /// <summary>Gets the selection/blocking message for build and preflight.</summary>
    public string SelectionMessage
    {
        get
        {
            if (IsRecoveryMode)
            {
                return "Apply recovery to build.";
            }

            return HasBuildTemplateAmbiguity
                ? "Select a build template or set a default before building."
                : string.Empty;
        }
    }

    public bool HasSelectionMessage => !string.IsNullOrWhiteSpace(SelectionMessage);

    /// <summary>Gets the effective selection display summary.</summary>
    public string EffectiveSelectionDisplay =>
        EffectiveBuildTemplate is { } template
            ? $"{template.Name} ({template.Id.Value:D})"
            : IsEmpty ? "Project defaults (no build template)" : $"Project defaults (build templates present: {BuildEditBuilder.Templates(CurrentProject).Length})";

    private async Task BrowseOutputPathAsync()
    {
        var suggested = effectiveTargetPathText is not "—" and not ""
            ? BuildEditBuilder.FileName(effectiveTargetPathText)
            : BuildEditBuilder.FileStem(Session.Path) + ".msl";
        var picked = await storage.PickSavePackageAsync(suggested).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            OutputPath = picked;
        }
    }

    internal BuildPreflightContext CapturePreflightContext()
    {
        var snapshot = Project;
        var template = EffectiveBuildTemplate;
        var request = BuildRequestFor(snapshot, preview: true, targetPath: null, template);
        return new BuildPreflightContext(snapshot, request, template?.Name);
    }

    internal BuildRequest BuildRequestFor(
        ProjectModel snapshot,
        bool preview,
        string? targetPath,
        BuildTemplate? template)
    {
        return new BuildRequest
        {
            ProjectPath = Session.Path,
            TargetPath = targetPath,
            BuildTemplateId = template?.Id,
            JobSelection = JobRange,
            Preview = preview,
            Overwrite = preview ? false : Overwrite,
            Compact = preview ? false : Compact,
            MaxDegreeOfParallelism = ParallelismValue,
            WarningsAsErrors = false,
            Options = new BuildOptions { TimeProvider = clock },
        };
    }

    private bool TryParseParallelism(out int value)
    {
        value = 0;
        if (!NumericExpression.TryParse(ParallelismText, out var parsed, out _)
            || parsed != Math.Truncate(parsed)
            || parsed is < 1 or > 256)
        {
            return false;
        }

        value = (int)parsed;
        return true;
    }

    private void ValidateParallelism()
    {
        if (!NumericExpression.TryParse(ParallelismText, out var parsed, out var error))
        {
            parallelismError = error ?? "Parallelism must be an integer between 1 and 256.";
        }
        else if (parsed != Math.Truncate(parsed) || parsed is < 1 or > 256)
        {
            parallelismError = "Parallelism must be an integer between 1 and 256.";
        }
        else
        {
            parallelismError = string.Empty;
        }

        OnPropertyChanged(nameof(ParallelismError));
        OnPropertyChanged(nameof(HasParallelismError));
        OnPropertyChanged(nameof(ParallelismValue));
    }

    /// <summary>
    /// Computes and validates the effective target path from the shared resolver and target validator.
    /// </summary>
    internal void UpdateTargetPathState()
    {
        var project = CurrentProject;
        var template = EffectiveBuildTemplate;
        if (!BuildPathResolver.TryResolve(Session.Path, OutputPath, template, out var resolved, out var resolverError)
            || resolved is null)
        {
            effectiveTargetPathText = "—";
            effectiveTargetErrorText = resolverError ?? "The output path is not valid.";
        }
        else
        {
            var request = BuildRequestFor(project, preview: false, targetPath: resolved, template);
            var check = source.CheckTarget(project, request, template, Overwrite);
            effectiveTargetPathText = check.Path ?? resolved;
            effectiveTargetErrorText = check.IsReady
                ? string.Empty
                : check.Message ?? "The output path is not available.";
        }

        OnPropertyChanged(nameof(EffectiveTargetPathText));
        OnPropertyChanged(nameof(EffectiveTargetErrorText));
        OnPropertyChanged(nameof(TargetPathText));
        OnPropertyChanged(nameof(TargetErrorText));
        OnPropertyChanged(nameof(HasTargetError));
        OnPropertyChanged(nameof(TargetMessage));
        Preflight.NotifyTargetChanged();
        NotifyBuildCommands();
    }

    private void OnEffectiveSelectionChanged() => RefreshEffectiveSelectionCore(allowPreflightSchedule: true);

    private void RefreshEffectiveSelectionAfterProjectRefresh() => RefreshEffectiveSelectionCore(allowPreflightSchedule: false);

    private void RefreshEffectiveSelectionCore(bool allowPreflightSchedule)
    {
        var template = EffectiveBuildTemplate;
        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"{projectDefaultsSelected}|{template?.Id.Value:D}|{template?.Name}|{template?.JobTemplateId.Value:D}|{template?.ParameterizationId.Value:D}|{template?.OutputName}|{HasBuildTemplateAmbiguity}");
        var changed = !string.Equals(key, effectiveSelectionKey, StringComparison.Ordinal);
        effectiveSelectionKey = key;
        OnPropertyChanged(nameof(EffectiveBuildTemplate));
        OnPropertyChanged(nameof(ExplicitlySelectedBuildTemplate));
        OnPropertyChanged(nameof(HasBuildTemplateAmbiguity));
        OnPropertyChanged(nameof(SelectionMessage));
        OnPropertyChanged(nameof(HasSelectionMessage));
        OnPropertyChanged(nameof(EffectiveSelectionDisplay));
        UpdateTargetPathState();
        if (changed && allowPreflightSchedule && !IsRecoveryMode && !initializingWorkspace && !disposed)
        {
            Preflight.ScheduleAutoRun();
        }
    }
}
