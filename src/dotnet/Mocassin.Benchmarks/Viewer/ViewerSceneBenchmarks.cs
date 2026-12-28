// SPDX-License-Identifier: MIT

using System.Numerics;
using BenchmarkDotNet.Attributes;
using Mocassin.App.ViewModels.Viewer.Scene;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Visualization;
using Mocassin.Rendering.Cameras;
using Mocassin.Rendering.Picking;
using Mocassin.Rendering.Scenes;

namespace Mocassin.Benchmarks.Viewer;

/// <summary>
/// CPU-side viewer scene build, style-update, and picking benchmarks. No GPU or hardware claim is made here.
/// </summary>
[MemoryDiagnoser]
public class ViewerSceneBenchmarks
{
    private Project project = null!;
    private ProjectSceneSource source = null!;
    private ViewerScenePresentation presentation = null!;
    private ViewerSceneResult built = null!;
    private Picker picker = null!;
    private Camera camera = null!;

    /// <summary>
    /// Loads the ceria sample and builds the immutable scene used by the update and pick benchmarks.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        var path = FindCeriaProject();
        var loaded = new ProjectStore(
            options: new ProjectStoreOptions { ValidateOnLoad = false }).LoadAsync(path).GetAwaiter().GetResult();
        project = loaded.Project ?? throw new InvalidOperationException(
            $"The ceria benchmark fixture could not be loaded from {path}.");
        var template = project.Parameterizations.FirstOrDefault();
        var overlay = new ViewerEnergyOverlayOptions(
            template is not null,
            template?.Id.Value,
            template?.Name);
        source = new ProjectSceneSource(
            project,
            new ViewerOccupancyRequest.Default(),
            template?.Id.Value,
            overlay);
        presentation = new ViewerScenePresentation(
            ShowTransitions: true,
            ShowPairs: true,
            ShowClusters: true,
            Overlay: overlay,
            RenderBox: project.ViewSettings.RenderBox,
            StyleOverrides: Mocassin.App.ViewModels.Viewer.Settings.ViewerStyleResolver.FromProject(project));
        built = ViewerTestSceneFactory.Build(new ViewerSceneRequest(source, presentation));
        if (built.Scene is null)
        {
            throw new InvalidOperationException("The ceria viewer benchmark scene did not build.");
        }

        picker = new Picker(built.Scene);
        camera = new Camera(new Vector3(8, 6, 8), Vector3.Zero, Vector3.UnitY, ProjectionMode.Perspective);
    }

    /// <summary>
    /// Builds the ceria scene on the CPU without GPU work.
    /// </summary>
    /// <returns>A checksum that prevents elimination.</returns>
    [Benchmark]
    public int BuildCeriaScene()
    {
        var result = ViewerTestSceneFactory.Build(new ViewerSceneRequest(source, presentation));
        return result.Statistics.Atoms + result.Statistics.Nodes;
    }

    /// <summary>
    /// Applies style overrides to an already built immutable scene.
    /// </summary>
    /// <returns>A checksum that prevents elimination.</returns>
    [Benchmark]
    public int ApplyStyleOverrides()
    {
        var category = new Dictionary<string, ViewerObjectStyle>(StringComparer.Ordinal)
        {
            ["Atom"] = new ViewerObjectStyle(Opacity: 0.75f, Roughness: 0.35f),
        };
        var styled = built.Scene!.WithStyleOverrides(new ViewerStyleOverrides(category, new Dictionary<Guid, ViewerObjectStyle>()));
        return styled.Nodes.Length;
    }

    /// <summary>
    /// Picks the centre of the viewport against the cached scene.
    /// </summary>
    /// <returns>The hit distance, or a large sentinel when nothing is hit.</returns>
    [Benchmark]
    public float PickCentre()
    {
        var hit = picker.Pick(camera, 0f, 0f, 1.5f);
        return hit?.Distance ?? 1000f;
    }

    private static string FindCeriaProject()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "ceria", "ceria.mocprj");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("Run the viewer benchmark from inside the repository checkout.");
    }
}

/// <summary>
/// Calls the internal scene builder for the benchmark fixture.
/// </summary>
internal static class ViewerTestSceneFactory
{
    public static ViewerSceneResult Build(ViewerSceneRequest request) =>
        new ViewerSceneBuilder().Build(request);
}
