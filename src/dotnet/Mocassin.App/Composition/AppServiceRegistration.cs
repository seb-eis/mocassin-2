// SPDX-License-Identifier: MIT

using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Files;
using Mocassin.App.Recovery;
using Mocassin.App.Scheduling;
using Mocassin.App.Settings;
using Mocassin.App.Startup;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Dummies;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Lattice.Preview;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Editors.Sets;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Structure;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Scheduling;
using Mocassin.App.ViewModels.Recovery;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Settings.Dialog;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Transitions;
using Mocassin.Packages.Energy;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Build;
using Mocassin.Packages.Build.Deploy;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Results.Packages;
using Mocassin.Packages.Transitions;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects.Validation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Viewer;
using Mocassin.App.ViewModels.Viewer.Document;
using Mocassin.App.ViewModels.Viewer.Export;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.App.Views.Dialogs;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Shell;
using Mocassin.App.Views.Theming;
using Mocassin.App.Views.Viewer;
using Mocassin.Symmetry.Structure;

namespace Mocassin.App.Composition;

/// <summary>
/// Explicit, enumerable service registration for the application and shell.
/// </summary>
internal static class AppServiceRegistration
{
    /// <summary>
    /// Registers application-local services and the crash boundary.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddMocassinApp(this IServiceCollection services)
    {
        services.AddSingleton<IShellLifetime, AppShellLifetime>();
        services.AddSingleton<CrashHandler>();
        services.AddSingleton<ISettingsEnvironment, SettingsEnvironment>();
        services.AddSingleton<IProjectFileProbe, ProjectFileProbe>();
        services.AddSingleton(new ProjectStoreOptions { ValidateOnLoad = false });
        services.AddSingleton(provider => new ProjectStore(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ProjectStoreOptions>()));
        services.AddSingleton<ProjectValidationPipeline>();
        services.AddSingleton<IRecoveryStore, RecoveryStore>();
        services.AddSingleton<ICrashRecoveryWriter, CrashRecoveryWriter>();
        services.AddSingleton<AutosaveScheduler>();
        services.AddSingleton<AutosaveTimer>();
        services.AddSingleton<IProjectSessionService, ProjectSessionService>();
        var platform = OperatingSystem.IsMacOS()
            ? GesturePlatform.MacOS
            : OperatingSystem.IsWindows() ? GesturePlatform.Windows : GesturePlatform.Linux;
        services.AddSingleton(typeof(GesturePlatform), platform);
        return services;
    }

    /// <summary>
    /// Registers the view-model services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddMocassinViewModels(this IServiceCollection services)
    {
        services.AddSingleton<IConsoleService, ConsoleService>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<IBuildSettingsService, BuildSettingsService>();
        services.AddSingleton<IBuildDiagnosticsService, BuildDiagnosticsService>();
        services.AddSingleton<IConsoleChannelProvider, ApplicationConsoleChannelProvider>();
        services.AddSingleton<ProblemsChannelViewModel>();
        services.AddSingleton<ProblemsChannelOpener>();
        services.AddSingleton<IConsoleChannelProvider, ProblemsChannelProvider>();
        services.AddSingleton<IStatusBarItemProvider, ValidationStatusItemProvider>();
        services.AddSingleton<IStatusBarItemProvider, AutosaveStatusItemProvider>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<ProgressService>();
        services.AddSingleton<GestureFormatter>();
        services.AddSingleton<ICommandCatalog, CommandCatalog>();
        services.AddSingleton<IMenuItemProvider, ShellMenuProvider>();
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<IProjectWorkspace>(provider => provider.GetRequiredService<WorkspaceViewModel>());
        services.AddSingleton<DocumentCollectionViewModel>();
        services.AddSingleton<INavigationTargetProvider>(
            provider => new ProjectNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetRequiredService<IClipboardService>(),
                provider.GetRequiredService<IStorageService>(),
                provider.GetServices<IProjectNavigationRouteHandler>()));
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IExplorerNodeProvider, ProjectExplorerNodeProvider>();
        services.AddSingleton<IExplorerNodeProvider, ViewerExplorerNodeProvider>();
        services.AddSingleton<IProjectObjectSelection, ProjectObjectSelection>();
        services.AddSingleton(provider => new ViewerSceneService(
            settingsService: provider.GetRequiredService<ISettingsService>()));
        services.AddSingleton<INavigationTargetProvider, ViewerNavigationTargetProvider>();
        services.AddSingleton(provider => new ViewerDocumentFactory(
            provider.GetRequiredService<ViewerSceneService>(),
            provider.GetRequiredService<IProjectObjectSelection>(),
            provider.GetRequiredService<IStorageService>(),
            provider.GetRequiredService<IClipboardService>(),
            provider.GetRequiredService<IConsoleService>(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<IUiDispatcher>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IViewerFrameCapture>()));
        services.AddSingleton(provider => new ViewerCommandRegistrar(
            provider.GetRequiredService<ICommandCatalog>(),
            provider.GetRequiredService<INavigationService>(),
            provider.GetRequiredService<IProjectWorkspace>()));
        services.AddSingleton<ProjectExplorerViewModel>();
        return services;
    }

    /// <summary>
    /// Registers the shared model-editor framework and the 24A editor seams.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddMocassinModelEditors(this IServiceCollection services)
    {
        services.AddSingleton<IStructurePreviewService, StructurePreviewService>();
        services.AddSingleton<IStructureValidator, StructureValidator>();
        services.AddSingleton<IEnergyPreviewService, EnergyPreviewService>();
        services.AddSingleton<IEnergyGeometryPreviewService, EnergyGeometryPreviewService>();
        services.AddSingleton<EnergyGeometryValidator>();
        services.AddSingleton<EnergyCompilePreviewService>();
        services.AddSingleton<ParameterizationWorkspaceService>();
        services.AddSingleton<ParameterizationTemplateExchange>();
        services.AddSingleton<IParameterizationWorkspaceSource, ParameterizationWorkspaceSource>();
        services.AddSingleton<EnergyPreviewController>();
        services.AddSingleton<IEnergyCompilePreviewSource, EnergyCompilePreviewSource>();
        services.AddSingleton<IProjectDocumentHasher, ProjectDocumentHasher>();
        services.AddSingleton<IProjectModelHasher, ProjectModelHasher>();
        services.AddSingleton<ISimulationDependencyHasher, SimulationDependencyHasher>();
        services.AddSingleton<ILatticePreviewService, LatticePreviewService>();
        services.AddSingleton<LatticePreviewHost>();
        services.AddSingleton<ILatticePreviewSource, LatticePreviewSource>();
        services.AddSingleton<ModelStatisticsService>();
        services.AddSingleton<ISimulationPreviewSource, SimulationPreviewSource>();
        services.AddSingleton<IModelEditorFactory, ParticlesEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, ParticleSetsEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, StructureEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, SitesEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, DummiesEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, StateChangeEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, StateChangeGroupEditorViewModelFactory>();
        services.AddSingleton<ITransitionPreviewService, TransitionPreviewService>();
        services.AddSingleton<TransitionPathValidator>();
        services.AddSingleton<TransitionRulePreviewService>();
        services.AddSingleton<ITransitionRulePreviewSource, TransitionRulePreviewSource>();
        services.AddSingleton<IModelEditorFactory, TransitionChainEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, KineticTransitionEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, MetropolisTransitionEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, EnergyStableEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, EnergyUnstableEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, EnergyClustersEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, ParameterizationWorkspaceEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, DefaultBuildingBlockEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, OccupationExchangeEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, DopingEditorViewModelFactory>();
        services.AddSingleton<IModelEditorFactory, SimulationEditorViewModelFactory>();
        services.AddSingleton<JobTemplateWorkspaceService>();
        services.AddSingleton<IJobTemplatePreviewSource, JobTemplatePreviewSource>();
        services.AddSingleton<IBuildPipeline, BuildPipeline>();
        services.AddSingleton<IMslPackageInspector, MslPackageInspector>();
        services.AddSingleton<IPackageVerifier, PackageVerifier>();
        services.AddSingleton<IMslPackageJobReader, MslPackageJobReader>();
        services.AddSingleton<PackageDeploymentService>();
        services.AddSingleton<IBuildWorkspaceSource, BuildWorkspaceSource>();
        services.AddSingleton<IBuildWorkspaceOpener, BuildWorkspaceOpener>();
        services.AddSingleton<IBuildTemplateShortcut, BuildTemplateShortcut>();
        services.AddSingleton<IModelEditorFactory, JobTemplateEditorViewModelFactory>();
        services.AddSingleton<IProjectNavigationRouteHandler, JobTemplateProjectRouteHandler>();
        services.AddSingleton<IProjectNavigationRouteHandler, BuildTemplateProjectRouteHandler>();
        services.AddSingleton(provider => new BuildWorkspaceEditorViewModelFactory(
            provider.GetRequiredService<IBuildWorkspaceSource>(),
            provider.GetRequiredService<IProjectModelHasher>(),
            provider.GetRequiredService<IUiDispatcher>(),
            provider.GetRequiredService<IStorageService>(),
            provider.GetRequiredService<IDialogService>(),
            provider.GetRequiredService<IShellLauncher>(),
            provider.GetRequiredService<IClipboardService>(),
            provider.GetRequiredService<IProjectFileProbe>(),
            provider.GetRequiredService<IBuildSettingsService>(),
            provider.GetRequiredService<IBuildDiagnosticsService>(),
            provider.GetRequiredService<INotificationService>(),
            provider.GetRequiredService<ProblemsChannelOpener>(),
            provider.GetRequiredService<TimeProvider>(),
            Environment.ProcessorCount));
        services.AddSingleton<IModelEditorFactory>(
            provider => provider.GetRequiredService<BuildWorkspaceEditorViewModelFactory>());

        // One navigation provider, explorer root, and command registrar per descriptor set. The sets are disjoint,
        // so NavigationService's duplicate-domain check passes and 24A commands are registered by their own
        // registrar.
        services.AddSingleton<INavigationTargetProvider>(
            provider => new ModelEditorNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>(),
                ModelEditorDomains.AllModel));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new ModelEditorNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>(),
                ModelEditorDomains.AllTransitions));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new EnergyModelEditorNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>()));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new ModelEditorNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>(),
                ModelEditorDomains.AllLattice));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new ModelEditorNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>(),
                ModelEditorDomains.AllParameterizations));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new ModelEditorNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>(),
                ModelEditorDomains.AllSimulations));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new SimulationProjectNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>()));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new JobTemplateNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>()));
        services.AddSingleton<INavigationTargetProvider>(
            provider => new BuildTemplateNavigationTargetProvider(
                provider.GetRequiredService<IProjectWorkspace>(),
                provider.GetRequiredService<DocumentCollectionViewModel>(),
                provider.GetServices<IModelEditorFactory>(),
                provider.GetRequiredService<IEditorPaneLayout>()));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllModel,
                "model",
                "Model",
                "model",
                "Define particles, particle sets, structure parameters, reference sites, and dummy positions."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllTransitions,
                "transitions",
                "Transitions",
                "transitions",
                "Author state changes, groups, chains, and kinetic and Metropolis transition rules."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllEnergy,
                "energy",
                "Energy",
                "energy",
                "Set stable and unstable pair environments and define clusters."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllLattice,
                "lattice",
                "Lattice",
                "lattice",
                "Inspect the default building block and define occupation exchanges and dopings."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllParameterizations,
                "parameterizations",
                "Parameterizations",
                "parameterizations",
                "Edit parameterization templates and their template-owned site energies."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllSimulations,
                "simulations",
                "Simulations",
                "simulations",
                "Define KMC/MMC simulations, transition assignments, and run settings."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllJobTemplates,
                "jobTemplates",
                "Job templates",
                "jobTemplates",
                "Define job templates, collections, configurations, settings, dopings, optimizers, seeds, and previews."));
        services.AddSingleton<IExplorerNodeProvider>(
            _ => new ModelEditorExplorerNodeProvider(
                ModelEditorDomains.AllBuildTemplates,
                "build",
                "Build",
                "build",
                "Create build recipes, build packages, deploy, and review build history."));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllModel));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllTransitions));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllEnergy));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllLattice));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllParameterizations));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllSimulations));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllJobTemplates));
        services.AddSingleton(
            provider => new ModelEditorCommandRegistrar(
                provider.GetRequiredService<ICommandCatalog>(),
                provider.GetRequiredService<INavigationService>(),
                provider.GetRequiredService<IProjectWorkspace>(),
                ModelEditorDomains.AllBuildTemplates));
        services.AddSingleton(provider => new BuildCommandRegistrar(
            provider.GetRequiredService<ICommandCatalog>(),
            provider.GetRequiredService<IProjectWorkspace>(),
            provider.GetRequiredService<IBuildWorkspaceOpener>(),
            provider.GetRequiredService<IDialogService>(),
            provider.GetRequiredService<DocumentCollectionViewModel>()));
        return services;
    }

    /// <summary>
    /// Registers the view-layer services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddMocassinViews(this IServiceCollection services)
    {
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<AvaloniaShellLauncher>();
        services.AddSingleton<IShellLauncher>(provider => provider.GetRequiredService<AvaloniaShellLauncher>());
        services.AddSingleton<AvaloniaStorageService>();
        services.AddSingleton<IStorageService>(provider => provider.GetRequiredService<AvaloniaStorageService>());
        services.AddSingleton<AvaloniaClipboardService>();
        services.AddSingleton<IClipboardService>(provider => provider.GetRequiredService<AvaloniaClipboardService>());
        services.AddSingleton<IViewerFrameCapture, ViewerFrameCaptureService>();
        services.AddSingleton<IThemeApplier, AvaloniaThemeApplier>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<IDialogService>(provider => provider.GetRequiredService<DialogService>());
        return services;
    }

    /// <summary>
    /// Registers the shell view model and window.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddMocassinShell(this IServiceCollection services)
    {
        services.AddSingleton<ShellRegionsViewModel>();
        services.AddSingleton<IEditorPaneLayout>(provider => provider.GetRequiredService<ShellRegionsViewModel>());
        services.AddSingleton(provider => new ShellViewModel(
            provider.GetRequiredService<IConsoleService>(),
            provider.GetServices<IConsoleChannelProvider>(),
            provider.GetRequiredService<ShellRegionsViewModel>(),
            new StatusBarViewModel(GetVersion(), provider.GetServices<IStatusBarItemProvider>()),
            provider.GetRequiredService<ProgressService>(),
            provider.GetRequiredService<IShellLifetime>(),
            provider.GetRequiredService<DocumentCollectionViewModel>(),
            provider.GetRequiredService<WorkspaceViewModel>(),
            provider.GetRequiredService<INavigationService>(),
            provider.GetRequiredService<ProjectExplorerViewModel>(),
            provider.GetRequiredService<ICommandCatalog>(),
            provider.GetRequiredService<IMenuItemProvider>(),
            provider.GetRequiredService<GesturePlatform>(),
            provider.GetRequiredService<ISettingsService>(),
            provider.GetRequiredService<SettingsViewModel>(),
            provider.GetRequiredService<IProjectSessionService>(),
            provider.GetRequiredService<IStorageService>(),
            provider.GetRequiredService<IDialogService>(),
            provider.GetRequiredService<INotificationService>(),
            provider.GetRequiredService<IThemeApplier>(),
            provider.GetRequiredService<ProblemsChannelOpener>(),
            provider.GetRequiredService<AppStartupOptions>().ProjectPath,
            provider.GetRequiredService<IProjectFileProbe>()));
        services.AddSingleton<ShellWindow>();
        return services;
    }

    private static string GetVersion()
    {
        var assembly = typeof(App).Assembly;
        var informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        return informationalVersion ?? assembly.GetName().Version?.ToString() ?? "0.0.0";
    }
}
