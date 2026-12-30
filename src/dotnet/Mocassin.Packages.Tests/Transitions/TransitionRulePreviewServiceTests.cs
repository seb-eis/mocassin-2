// SPDX-License-Identifier: MIT

using System.Reflection;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;
using Mocassin.Packages.Transitions;

namespace Mocassin.Packages.Tests.Transitions;

/// <summary>
/// Pins the real-compiler transition rule preview, its filtering data, failure shape, cancellation, and the
/// no-Compilation public boundary.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class TransitionRulePreviewServiceTests
{
    [Fact]
    public async Task CeriaKmcCompilesTheReferencedCollectionAndDecodesRules()
    {
        var project = await LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var kinetic = project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var preview = new TransitionRulePreviewService().Create(project);

        Assert.NotNull(preview.ModelSignature);
        var collection = Assert.Single(
            preview.Collections,
            candidate => candidate.Transition == TransitionRef.From(kinetic.Id));
        Assert.Equal(Core.Model.Simulations.SimulationKind.Kmc, collection.Kind);
        Assert.Equal(2, collection.DirectionCount);
        var rules = preview.Rules.Where(rule => rule.CollectionIndex == collection.Index).ToArray();
        Assert.Equal(2, rules.Length);
        Assert.Equal(collection.RuleCount, rules.Length);
        // This sample authors both stable directions explicitly, so every rule comes from forward
        // enumeration and none is attributed to the automatic inverse orientation.
        Assert.DoesNotContain(rules, static rule => rule.IsInverse);
        Assert.DoesNotContain(preview.Diagnostics, static diagnostic => diagnostic.Code == "CMP004");
        Assert.All(
            rules,
            rule =>
            {
                Assert.NotEmpty(rule.Nodes);
                Assert.All(rule.Nodes, node => Assert.NotEqual(Guid.Empty, node.State0Particle.Value));
                Assert.All(rule.Nodes, node => Assert.NotEqual(Guid.Empty, node.State1Particle.Value));
                Assert.All(rule.Nodes, node => Assert.NotEqual(Guid.Empty, node.State2Particle.Value));
            });

        var unused = project.MetropolisTransitions.Single();
        Assert.Contains(
            preview.Diagnostics,
            diagnostic => diagnostic.Code == "CMP009" &&
                          diagnostic.Path?.ObjectId == unused.Id.Value);
    }

    [Fact]
    public async Task ProjectWithoutSimulationsReturnsNoRulesAndNoCmp009()
    {
        var project = await LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var preview = new TransitionRulePreviewService().Create(project);

        Assert.NotNull(preview.ModelSignature);
        Assert.Empty(preview.Collections);
        Assert.Empty(preview.Rules);
        Assert.DoesNotContain(preview.Diagnostics, static diagnostic => diagnostic.Code == "CMP009");
    }

    [Fact]
    public async Task ValidationFailureReturnsNullSignatureWithDiagnostics()
    {
        var project = await LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var invalid = project with
        {
            Model = project.Model with
            {
                Chains =
                [
                    .. project.Model.Chains,
                    new TransitionChain(
                        TransitionChainId.New(),
                        "Invalid chain",
                        TransitionPattern.Metropolis2,
                        [],
                        [],
                        true),
                ],
            },
        };

        var preview = new TransitionRulePreviewService().Create(invalid);

        Assert.Null(preview.ModelSignature);
        Assert.NotEmpty(preview.Diagnostics);
        Assert.Empty(preview.Collections);
        Assert.Empty(preview.Rules);
    }

    [Fact]
    public async Task PreCancelledTokenThrows()
    {
        var project = await LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => new TransitionRulePreviewService().Create(project, source.Token));
    }


    [Fact]
    public async Task PreviewIsDeterministicAndWritesNothing()
    {
        var path = RepositoryPaths.Combine("samples", "simulations", "ceria-kmc.mocprj");
        var before = Directory.GetFiles(Path.GetDirectoryName(path)!, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => File.GetLastWriteTimeUtc(file), StringComparer.Ordinal);
        var project = await LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var service = new TransitionRulePreviewService();

        var first = service.Create(project);
        var second = service.Create(project);

        Assert.Equal(first.ModelSignature, second.ModelSignature);
        Assert.Equal(first.Collections.Length, second.Collections.Length);
        Assert.Equal(first.Rules.Length, second.Rules.Length);
        Assert.Equal(
            first.Rules.Select(static rule => (rule.Index, rule.RuleGeometryId, rule.IsInverse)),
            second.Rules.Select(static rule => (rule.Index, rule.RuleGeometryId, rule.IsInverse)));
        Assert.Equal(first.ProjectRejectedByMass, second.ProjectRejectedByMass);
        Assert.Equal(first.ProjectRejectedByCharge, second.ProjectRejectedByCharge);
        Assert.Equal(first.ProjectRejectedByInvalidState, second.ProjectRejectedByInvalidState);

        var after = Directory.GetFiles(Path.GetDirectoryName(path)!, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => File.GetLastWriteTimeUtc(file), StringComparer.Ordinal);
        Assert.Equal(before, after);
    }

    [Fact]
    public void PublicTransitionSurfaceMentionsNoCompilationType()
    {
        var assembly = typeof(TransitionRulePreviewService).Assembly;
        var types = assembly.GetTypes()
            .Where(type => type.IsPublic && type.Namespace == "Mocassin.Packages.Transitions")
            .ToArray();
        Assert.NotEmpty(types);
        foreach (var type in types)
        {
            AssertNoCompilation(type);
        }
    }

    private static void AssertNoCompilation(Type type)
    {
        Assert.DoesNotContain("Mocassin.Compilation", TypeText(type), StringComparison.Ordinal);
        foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (member is MethodBase method)
            {
                if (method is MethodInfo methodInfo)
                {
                    Assert.DoesNotContain("Mocassin.Compilation", TypeText(methodInfo.ReturnType), StringComparison.Ordinal);
                }

                foreach (var parameter in method.GetParameters())
                {
                    Assert.DoesNotContain("Mocassin.Compilation", TypeText(parameter.ParameterType), StringComparison.Ordinal);
                }
            }
            else if (member is PropertyInfo property)
            {
                Assert.DoesNotContain("Mocassin.Compilation", TypeText(property.PropertyType), StringComparison.Ordinal);
            }
            else if (member is FieldInfo field)
            {
                Assert.DoesNotContain("Mocassin.Compilation", TypeText(field.FieldType), StringComparison.Ordinal);
            }
        }
    }

    private static string TypeText(Type type) =>
        type.IsGenericType
            ? $"{type.FullName}<{string.Join(",", type.GetGenericArguments().Select(TypeText))}>"
            : type.FullName ?? type.Name;

    private static async Task<Project> LoadAsync(params string[] parts)
    {
        var path = RepositoryPaths.Combine(parts);
        var result = await new ProjectStore(
            options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(path);
        Assert.NotNull(result.Project);
        return result.Project;
    }
}
