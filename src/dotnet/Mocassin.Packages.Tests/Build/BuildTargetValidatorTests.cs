// SPDX-License-Identifier: MIT

using Mocassin.Packages.Build;

namespace Mocassin.Packages.Tests.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildTargetValidatorTests
{
    [Fact]
    public async Task ResolvesDefaultTemplateAndProjectStemTargets()
    {
        using var test = await TestProject.CreateAsync();
        var template = new Mocassin.Core.Model.BuildTemplate(
            Mocassin.Core.Ids.BuildTemplateId.New(),
            "Named",
            Mocassin.Core.Ids.JobTemplateId.New(),
            Mocassin.Core.Ids.ParameterizationId.New(),
            "named-output");

        var defaultResult = BuildTargetValidator.Inspect(test.Path, null, null, overwrite: false);
        var templateResult = BuildTargetValidator.Inspect(test.Path, null, template, overwrite: false);

        Assert.Equal(BuildTargetOutcome.Ready, defaultResult.Outcome);
        Assert.Equal(Path.Combine(test.Directory, "project.msl"), defaultResult.Path);
        Assert.Equal(BuildTargetOutcome.Ready, templateResult.Outcome);
        Assert.Equal(Path.Combine(test.Directory, "named-output.msl"), templateResult.Path);
    }

    [Fact]
    public async Task RejectsMissingParentDirectoryAndDirectoryTarget()
    {
        using var test = await TestProject.CreateAsync();
        var missingParent = Path.Combine(test.Directory, "missing", "out.msl");
        var directoryTarget = Path.Combine(test.Directory, "folder.msl");
        Directory.CreateDirectory(directoryTarget);

        var missing = BuildTargetValidator.Inspect(test.Path, missingParent, null, overwrite: true);
        var directory = BuildTargetValidator.Inspect(test.Path, directoryTarget, null, overwrite: true);

        Assert.Equal(BuildTargetOutcome.MissingParentDirectory, missing.Outcome);
        Assert.Equal(BuildTargetOutcome.DirectoryTarget, directory.Outcome);
        Assert.False(Directory.Exists(Path.GetDirectoryName(missingParent)!));
    }

    [Fact]
    public async Task ReportsExistingTargetWithoutOverwriteAndAllowsWithOverwrite()
    {
        using var test = await TestProject.CreateAsync();
        var target = Path.Combine(test.Directory, "existing.msl");
        await File.WriteAllBytesAsync(target, [1]);

        var blocked = BuildTargetValidator.Inspect(test.Path, target, null, overwrite: false);
        var allowed = BuildTargetValidator.Inspect(test.Path, target, null, overwrite: true);

        Assert.Equal(BuildTargetOutcome.Exists, blocked.Outcome);
        Assert.Equal("existing.msl", Path.GetFileName(blocked.Path));
        Assert.Equal(BuildTargetOutcome.Ready, allowed.Outcome);
    }

    [Fact]
    public void RejectsInvalidPathAndTemplateStemTraversal()
    {
        var template = new Mocassin.Core.Model.BuildTemplate(
            Mocassin.Core.Ids.BuildTemplateId.New(),
            "Bad",
            Mocassin.Core.Ids.JobTemplateId.New(),
            Mocassin.Core.Ids.ParameterizationId.New(),
            "../escape");

        var invalid = BuildTargetValidator.Inspect("/tmp/project.mocprj", "bad\0path.msl", null, overwrite: false);
        var traversal = BuildTargetValidator.Inspect("/tmp/project.mocprj", null, template, overwrite: false);

        Assert.Equal(BuildTargetOutcome.InvalidPath, invalid.Outcome);
        Assert.Equal(BuildTargetOutcome.InvalidPath, traversal.Outcome);
        Assert.NotEmpty(traversal.Message!);
    }
}
