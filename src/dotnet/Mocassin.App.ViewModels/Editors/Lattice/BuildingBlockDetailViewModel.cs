// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Lattice;

/// <summary>
/// The read-only default-building-block detail: the derived default, the rule that produced it, and the
/// particle-set/site links. It never writes to the project.
/// </summary>
internal sealed class BuildingBlockDetailViewModel : ModelDetailViewModel
{
    private BuildingBlockRowModel row;
    private ProjectModel project;

    /// <summary>
    /// Initializes the detail for one selected site.
    /// </summary>
    /// <param name="project">The current project snapshot.</param>
    /// <param name="row">The projected building-block row.</param>
    public BuildingBlockDetailViewModel(ProjectModel project, BuildingBlockRowModel row)
        : base(row.SiteId.Value)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        this.row = row ?? throw new ArgumentNullException(nameof(row));
        OpenParticleSetCommand = new RelayCommand(
            OpenParticleSet,
            () => ParticleSetId is not null);
        OpenSiteCommand = new RelayCommand(OpenSite);
        OpenParticleSetsCommand = new RelayCommand(
            () => RequestNavigation(new ModelPath(ModelEditorDomains.ParticleSet, Guid.Empty)));
    }

    /// <summary>
    /// Gets the site name.
    /// </summary>
    public string SiteName => row.SiteName;

    /// <summary>
    /// Gets the stability text.
    /// </summary>
    public string StabilityText => row.StabilityText;

    /// <summary>
    /// Gets the derived default particle text.
    /// </summary>
    public string DefaultText => row.DefaultText;

    /// <summary>
    /// Gets the rule that produced the default.
    /// </summary>
    public string SourceText => row.SourceText;

    /// <summary>
    /// Gets the owning particle-set name.
    /// </summary>
    public string SetName => row.SetName;

    /// <summary>
    /// Gets the derived default particle charge text.
    /// </summary>
    public string ChargeText => row.ChargeText;

    /// <summary>
    /// Gets a value indicating whether the site has an existing particle set.
    /// </summary>
    public bool HasParticleSet => ParticleSetId is not null;

    /// <summary>
    /// Gets the derived default particle id, or <see langword="null"/>.
    /// </summary>
    public ParticleId? DefaultParticleId => row.DefaultParticleId;

    /// <summary>
    /// Gets the owning particle-set id, or <see langword="null"/>.
    /// </summary>
    public ParticleSetId? ParticleSetId => row.ParticleSetId;

    /// <summary>
    /// Gets the explanation of the implicit default and how a doping modifies it.
    /// </summary>
    public string Explanation { get; } =
        "The default building block is derived, not authored: a stable site starts with the first particle of "
        + "its ordered particle set; an unstable site starts with void. A doping replaces its exchange's source "
        + "particle with the target on the current lattice in ascending priority, so this is the starting "
        + "population before any doping. Change the first set member in the particle-set editor to change the "
        + "default; the value is never saved.";

    /// <summary>
    /// Gets the command that opens the selected site's particle set.
    /// </summary>
    public IRelayCommand OpenParticleSetCommand { get; }

    /// <summary>
    /// Gets the command that opens the selected site.
    /// </summary>
    public IRelayCommand OpenSiteCommand { get; }

    /// <summary>
    /// Gets the command that opens the particle-sets document.
    /// </summary>
    public IRelayCommand OpenParticleSetsCommand { get; }

    /// <inheritdoc />
    public override bool CanApply => false;

    /// <inheritdoc />
    protected override string Description => "View default building block";

    /// <inheritdoc />
    protected override ProjectEditResult ApplyCore(ProjectEditor editor, ProjectModel projectSnapshot) =>
        new(projectSnapshot, null, []);

    /// <inheritdoc />
    protected override void RevertCore()
    {
    }

    /// <inheritdoc />
    protected override void RefreshOptionsCore(ProjectModel projectSnapshot)
    {
        project = projectSnapshot;
        var site = project.Find(row.SiteId);
        if (site is null)
        {
            MarkRemoved();
            return;
        }

        row = BuildingBlockRowModel.Create(project, site);
        RaiseRowChanged();
    }

    private void RaiseRowChanged()
    {
        OnPropertyChanged(nameof(SiteName));
        OnPropertyChanged(nameof(StabilityText));
        OnPropertyChanged(nameof(DefaultText));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(SetName));
        OnPropertyChanged(nameof(ChargeText));
        OnPropertyChanged(nameof(HasParticleSet));
        OnPropertyChanged(nameof(DefaultParticleId));
        OnPropertyChanged(nameof(ParticleSetId));
        OpenParticleSetCommand.NotifyCanExecuteChanged();
    }

    private void OpenParticleSet()
    {
        if (ParticleSetId is { } id)
        {
            RequestNavigation(new ModelPath(ModelEditorDomains.ParticleSet, id.Value));
        }
    }

    private void OpenSite() =>
        RequestNavigation(new ModelPath(ModelEditorDomains.CellSite, row.SiteId.Value));
}
