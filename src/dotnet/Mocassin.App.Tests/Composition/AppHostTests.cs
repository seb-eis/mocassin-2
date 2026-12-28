// SPDX-License-Identifier: MIT

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mocassin.App.Composition;
using Mocassin.App.Startup;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Consoles;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Dialog;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Projects.Validation;
using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.Tests.Composition;

/// <summary>
/// Verifies the real dependency-injection composition.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class AppHostTests
{
    [Fact]
    public void EveryRegisteredServiceResolves() => RunOnUiThread(EveryRegisteredServiceResolvesCore);

    private static void EveryRegisteredServiceResolvesCore()
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });

        Assert.NotNull(host.Services.GetRequiredService<AppPaths>());
        Assert.NotNull(host.Services.GetRequiredService<TimeProvider>());
        Assert.NotNull(host.Services.GetRequiredService<IUiDispatcher>());
        Assert.NotNull(host.Services.GetRequiredService<IDialogService>());
        Assert.NotNull(host.Services.GetRequiredService<IStorageService>());
        Assert.NotNull(host.Services.GetRequiredService<IConsoleService>());
        Assert.NotNull(host.Services.GetRequiredService<INotificationService>());
        Assert.NotNull(host.Services.GetRequiredService<ProgressService>());
        Assert.NotNull(host.Services.GetRequiredService<IShellLifetime>());
        Assert.NotNull(host.Services.GetRequiredService<IShellLauncher>());
        Assert.NotNull(host.Services.GetRequiredService<CrashHandler>());
        Assert.NotNull(host.Services.GetRequiredService<GestureFormatter>());
        Assert.NotNull(host.Services.GetRequiredService<ICommandCatalog>());
        Assert.NotNull(host.Services.GetRequiredService<IMenuItemProvider>());
        Assert.NotNull(host.Services.GetRequiredService<INavigationService>());
        Assert.NotNull(host.Services.GetRequiredService<INavigationTargetProvider>());
        Assert.NotNull(host.Services.GetRequiredService<IExplorerNodeProvider>());
        Assert.NotNull(host.Services.GetRequiredService<IConsoleChannelProvider>());
        Assert.NotNull(host.Services.GetRequiredService<DocumentCollectionViewModel>());
        Assert.NotNull(host.Services.GetRequiredService<WorkspaceViewModel>());
        Assert.NotNull(host.Services.GetRequiredService<IProjectWorkspace>());
        Assert.NotNull(host.Services.GetRequiredService<ProjectExplorerViewModel>());
        Assert.NotNull(host.Services.GetRequiredService<IClipboardService>());
        Assert.NotNull(host.Services.GetRequiredService<IAppSettingsStore>());
        Assert.NotNull(host.Services.GetRequiredService<ISettingsService>());
        Assert.NotNull(host.Services.GetRequiredService<ISettingsEnvironment>());
        Assert.NotNull(host.Services.GetRequiredService<IThemeApplier>());
        Assert.NotNull(host.Services.GetRequiredService<SettingsViewModel>());
        Assert.NotNull(host.Services.GetRequiredService<IProjectSessionService>());
        Assert.False(host.Services.GetRequiredService<ProjectStore>().Options.ValidateOnLoad);
        Assert.NotNull(host.Services.GetRequiredService<ProjectValidationPipeline>());
    }

    [Fact]
    public void TheSettingsLogLevelIsAppliedAtStartup() => RunOnUiThread(TheSettingsLogLevelIsAppliedAtStartupCore);

    private static void TheSettingsLogLevelIsAppliedAtStartupCore()
    {
        using var workspace = new TempWorkspace();
        File.WriteAllText(
            workspace.Combine("Mocassin.Settings.json"),
            """{"format":"mocassin.settings","logging":{"level":"error"}}""");
        var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("startup-test");
#pragma warning disable CA1848 // Test-only markers verify the configured file level.
        logger.LogInformation("information-marker");
        logger.LogError("error-marker");
#pragma warning restore CA1848
        host.Dispose();

        var log = File.ReadAllText(Directory.GetFiles(workspace.Combine("logs"), "mocassin-*.log").Single());
        Assert.DoesNotContain("information-marker", log, StringComparison.Ordinal);
        Assert.Contains("error-marker", log, StringComparison.Ordinal);
    }

    [Fact]
    public void TheConsoleServiceAndDialogServiceAreSingletons() =>
        RunOnUiThread(TheConsoleServiceAndDialogServiceAreSingletonsCore);

    private static void TheConsoleServiceAndDialogServiceAreSingletonsCore()
    {
        using var workspace = new TempWorkspace();
        using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });

        Assert.Same(
            host.Services.GetRequiredService<IConsoleService>(),
            host.Services.GetRequiredService<IConsoleService>());
        Assert.Same(
            host.Services.GetRequiredService<IDialogService>(),
            host.Services.GetRequiredService<IDialogService>());
    }

    [Fact]
    public void TheHostWritesALogFileInTheApplicationDataDirectory() =>
        RunOnUiThread(TheHostWritesALogFileInTheApplicationDataDirectoryCore);

    private static void TheHostWritesALogFileInTheApplicationDataDirectoryCore()
    {
        using var workspace = new TempWorkspace();
        var paths = new AppPaths(workspace.Path);
        var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("test");
#pragma warning disable CA1848 // Test-only log entry to flush the real sink.
        logger.LogInformation("hello log");
#pragma warning restore CA1848
        host.Dispose();

        Assert.True(Directory.Exists(paths.LogsDirectory));
        Assert.NotEmpty(Directory.GetFiles(paths.LogsDirectory, "mocassin-*.log"));
    }

    private static void RunOnUiThread(Action action) =>
        HeadlessSession.DispatchAsync(action).GetAwaiter().GetResult();
}
