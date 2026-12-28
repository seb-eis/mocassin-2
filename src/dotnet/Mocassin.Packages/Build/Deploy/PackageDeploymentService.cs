// SPDX-License-Identifier: MIT

using System.Security.Cryptography;
using System.Text;

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// Copies immutable packages to a chosen destination and writes sibling HPC helper scripts without mutating the
/// source.
/// </summary>
public sealed class PackageDeploymentService
{
    private static readonly UTF8Encoding utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Validates a local deploy request.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The validation result.</returns>
    public static PackageDeployValidationResult ValidateRequest(PackageDeployRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SourcePackagePath))
        {
            return new PackageDeployValidationResult(false, "The source package path is required.", null);
        }

        string sourceFullPath;
        try
        {
            sourceFullPath = Path.GetFullPath(request.SourcePackagePath);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            return new PackageDeployValidationResult(false, $"The source package path is not valid: {exception.Message}", null);
        }

        if (!File.Exists(sourceFullPath))
        {
            return new PackageDeployValidationResult(false, "The source package does not exist.", null);
        }

        sourceFullPath = CanonicalizeExistingPath(sourceFullPath);

        if (string.IsNullOrWhiteSpace(request.DestinationDirectory))
        {
            return new PackageDeployValidationResult(false, "The destination folder is required.", null);
        }

        string destinationRoot;
        try
        {
            destinationRoot = Path.GetFullPath(request.DestinationDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            return new PackageDeployValidationResult(false, $"The destination folder is not valid: {exception.Message}", null);
        }

        if (!Directory.Exists(destinationRoot))
        {
            return new PackageDeployValidationResult(false, "The destination folder does not exist.", null);
        }

        destinationRoot = CanonicalizeExistingPath(destinationRoot);

        if (!TryNormalizePackageFileName(request.FileName, sourceFullPath, out var fileName, out var fileNameError))
        {
            return new PackageDeployValidationResult(false, fileNameError, null);
        }

        if (!TryResolveContainedPath(destinationRoot, fileName, out var packagePath, out var containmentError))
        {
            return new PackageDeployValidationResult(false, containmentError, null);
        }

        if (PathsEqual(sourceFullPath, packagePath))
        {
            return new PackageDeployValidationResult(false, "The destination package must differ from the source package.", packagePath);
        }

        if (IsReparseOrSymlink(packagePath))
        {
            return new PackageDeployValidationResult(false, "The destination package is a symbolic link or reparse point.", packagePath);
        }

        if (!request.Overwrite && File.Exists(packagePath))
        {
            return new PackageDeployValidationResult(
                false,
                $"The package '{packagePath}' already exists; enable overwrite to replace it.",
                packagePath);
        }

        var stem = Path.GetFileNameWithoutExtension(packagePath);
        if (!TryValidateHelperName(stem, out var stemError))
        {
            return new PackageDeployValidationResult(false, stemError, packagePath);
        }

        if (request.WriteSlurmScript || request.WritePbsScript)
        {
            try
            {
                _ = HpcScriptGenerator.NormalizeJobIds(request.JobIds.IsDefault ? [] : request.JobIds);
            }
            catch (ArgumentException exception)
            {
                return new PackageDeployValidationResult(false, exception.Message, packagePath);
            }

            foreach (var helperName in HelperFileNames(stem, request.WriteSlurmScript, request.WritePbsScript))
            {
                if (!TryResolveContainedPath(destinationRoot, helperName, out var helperPath, out var helperError))
                {
                    return new PackageDeployValidationResult(false, helperError, packagePath);
                }

                if (IsReparseOrSymlink(helperPath))
                {
                    return new PackageDeployValidationResult(false, $"The helper target '{helperPath}' is a symbolic link or reparse point.", packagePath);
                }

                if (!request.Overwrite && File.Exists(helperPath))
                {
                    return new PackageDeployValidationResult(
                        false,
                        $"The helper file '{helperPath}' already exists; enable overwrite to replace it.",
                        packagePath);
                }
            }
        }

        if (request.PrepareJobsDirectory)
        {
            if (!TryResolveContainedPath(destinationRoot, "jobs", out var jobsPath, out var jobsError))
            {
                return new PackageDeployValidationResult(false, jobsError, packagePath);
            }

            if (File.Exists(jobsPath) || IsReparseOrSymlink(jobsPath))
            {
                return new PackageDeployValidationResult(false, "The jobs path is a file or symbolic link and cannot be prepared.", packagePath);
            }
        }

        return new PackageDeployValidationResult(true, null, packagePath);
    }

    /// <summary>
    /// Copies the package to the chosen destination and writes the selected helper files.
    /// </summary>
    /// <param name="request">The local deploy request.</param>
    /// <param name="cancellationToken">Cancels the operation and cleans staged temporary files.</param>
    /// <returns>The deployed paths and package metadata.</returns>
    /// <exception cref="InvalidOperationException">The request failed validation.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Registered instance service seam for injection and tests.")]
    public async Task<PackageDeployResult> DeployAsync(
        PackageDeployRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = ValidateRequest(request);
        if (!validation.IsValid || validation.PackagePath is null)
        {
            throw new InvalidOperationException(validation.Message ?? "The deploy request is invalid.");
        }

        var sourceFullPath = CanonicalizeExistingPath(Path.GetFullPath(request.SourcePackagePath));
        var destinationRoot = CanonicalizeExistingPath(Path.GetFullPath(request.DestinationDirectory));
        var packagePath = validation.PackagePath;
        var packageFileName = Path.GetFileName(packagePath);
        var stem = Path.GetFileNameWithoutExtension(packagePath);
        var jobIds = (request.WriteSlurmScript || request.WritePbsScript)
            ? HpcScriptGenerator.NormalizeJobIds(request.JobIds.IsDefault ? [] : request.JobIds)
            : [];
        var jobsDirectory = request.PrepareJobsDirectory
            ? Path.Combine(destinationRoot, "jobs")
            : null;
        var slurmPath = request.WriteSlurmScript
            ? Path.Combine(destinationRoot, SlurmScriptName(stem))
            : null;
        var pbsPath = request.WritePbsScript
            ? Path.Combine(destinationRoot, PbsScriptName(stem))
            : null;
        var jobListPath = request.WriteSlurmScript || request.WritePbsScript
            ? Path.Combine(destinationRoot, JobListName(stem))
            : null;
        var staged = new List<string>();
        string? packageTemp = null;
        var createdJobsDirectory = false;
        try
        {
            if (jobsDirectory is not null)
            {
                if (!Directory.Exists(jobsDirectory))
                {
                    Directory.CreateDirectory(jobsDirectory);
                    createdJobsDirectory = true;
                }
            }

            packageTemp = await StagePackageAsync(sourceFullPath, destinationRoot, cancellationToken)
                .ConfigureAwait(false);
            staged.Add(packageTemp);
            var scriptContents = new Dictionary<string, string>(StringComparer.Ordinal);
            if (jobListPath is not null)
            {
                var jobsDirName = request.PrepareJobsDirectory ? "jobs" : null;
                scriptContents[jobListPath] = HpcScriptGenerator.GenerateJobList(jobIds);
                if (slurmPath is not null)
                {
                    scriptContents[slurmPath] = HpcScriptGenerator.GenerateScript(
                        HpcScriptKind.Slurm,
                        packageFileName,
                        Path.GetFileName(jobListPath),
                        jobsDirName);
                }

                if (pbsPath is not null)
                {
                    scriptContents[pbsPath] = HpcScriptGenerator.GenerateScript(
                        HpcScriptKind.Pbs,
                        packageFileName,
                        Path.GetFileName(jobListPath),
                        jobsDirName);
                }
            }

            var helperTemps = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (target, content) in scriptContents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var temp = await StageTextAsync(target, content, cancellationToken).ConfigureAwait(false);
                staged.Add(temp);
                helperTemps[target] = temp;
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(packageTemp, packagePath, overwrite: true);
            staged.Remove(packageTemp);
            packageTemp = null;
            foreach (var (target, temp) in helperTemps)
            {
                File.Move(temp, target, overwrite: true);
                staged.Remove(temp);
            }

            var sourceHash = await HashFileAsync(sourceFullPath, cancellationToken).ConfigureAwait(false);
            var size = new FileInfo(packagePath).Length;
            await VerifyCopiedPackageAsync(sourceFullPath, packagePath, cancellationToken).ConfigureAwait(false);
            return new PackageDeployResult(
                packagePath,
                sourceHash,
                size,
                slurmPath,
                pbsPath,
                jobListPath,
                jobsDirectory);
        }
        catch
        {
            foreach (var temp in staged)
            {
                TryDeleteFile(temp);
            }

            if (createdJobsDirectory && jobsDirectory is not null)
            {
                TryDeleteEmptyDirectory(jobsDirectory);
            }

            throw;
        }
        finally
        {
            if (packageTemp is not null)
            {
                TryDeleteFile(packageTemp);
            }
        }
    }

    /// <summary>
    /// Writes a scheduler script and its sorted job list next to a package (or into an explicit output directory).
    /// </summary>
    /// <param name="request">The helper request.</param>
    /// <param name="cancellationToken">Cancels the operation and cleans temporary files.</param>
    /// <returns>The generated paths.</returns>
    /// <exception cref="InvalidOperationException">The request failed validation.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Registered instance service seam for injection and tests.")]
    public async Task<HpcScriptResult> WriteHpcScriptsAsync(
        HpcScriptRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.PackagePath))
        {
            throw new InvalidOperationException("The package path is required.");
        }

        string packageFullPath;
        try
        {
            packageFullPath = Path.GetFullPath(request.PackagePath);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            throw new InvalidOperationException($"The package path is not valid: {exception.Message}", exception);
        }

        if (!File.Exists(packageFullPath))
        {
            throw new InvalidOperationException("The package does not exist.");
        }

        packageFullPath = CanonicalizeExistingPath(packageFullPath);
        var packageFileName = Path.GetFileName(packageFullPath);
        HpcScriptGenerator.RequireBareName(packageFileName, nameof(request.PackagePath));
        var stem = Path.GetFileNameWithoutExtension(packageFullPath);
        HpcScriptGenerator.RequireBareName(stem, nameof(request.PackagePath));
        var outputDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(request.OutputDirectory)
                ? Path.GetDirectoryName(packageFullPath)!
                : request.OutputDirectory);
        if (!Directory.Exists(outputDirectory))
        {
            throw new InvalidOperationException("The output directory does not exist.");
        }

        outputDirectory = CanonicalizeExistingPath(outputDirectory);

        if (request.JobsDirectoryName is not null)
        {
            HpcScriptGenerator.RequireBareName(request.JobsDirectoryName, nameof(request.JobsDirectoryName));
        }

        var jobIds = HpcScriptGenerator.NormalizeJobIds(request.JobIds.IsDefault ? [] : request.JobIds);
        var scriptName = request.Kind == HpcScriptKind.Slurm ? SlurmScriptName(stem) : PbsScriptName(stem);
        var jobListName = JobListName(stem);
        var scriptOk = TryResolveContainedPath(outputDirectory, scriptName, out var scriptPath, out var scriptError);
        var listOk = TryResolveContainedPath(outputDirectory, jobListName, out var jobListPath, out var listError);
        if (!scriptOk || !listOk)
        {
            throw new InvalidOperationException(scriptError ?? listError ?? "The helper paths are invalid.");
        }

        string? jobsPath = null;
        if (request.JobsDirectoryName is not null
            && !TryResolveContainedPath(outputDirectory, request.JobsDirectoryName, out jobsPath, out var jobsError))
        {
            throw new InvalidOperationException(jobsError ?? "The jobs directory name is invalid.");
        }

        foreach (var target in new[] { scriptPath, jobListPath })
        {
            if (IsReparseOrSymlink(target))
            {
                throw new InvalidOperationException($"The helper target '{target}' is a symbolic link or reparse point.");
            }

            if (!request.Overwrite && File.Exists(target))
            {
                throw new InvalidOperationException(
                    $"The helper file '{target}' already exists; enable overwrite to replace it.");
            }
        }

        var script = HpcScriptGenerator.GenerateScript(
            request.Kind,
            packageFileName,
            jobListName,
            request.JobsDirectoryName);
        var list = HpcScriptGenerator.GenerateJobList(jobIds);
        var staged = new List<string>();
        try
        {
            var scriptTemp = await StageTextAsync(scriptPath, script, cancellationToken).ConfigureAwait(false);
            staged.Add(scriptTemp);
            var listTemp = await StageTextAsync(jobListPath, list, cancellationToken).ConfigureAwait(false);
            staged.Add(listTemp);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(scriptTemp, scriptPath, overwrite: true);
            staged.Remove(scriptTemp);
            File.Move(listTemp, jobListPath, overwrite: true);
            staged.Remove(listTemp);
            return new HpcScriptResult(scriptPath, jobListPath, jobsPath);
        }
        finally
        {
            foreach (var temp in staged)
            {
                TryDeleteFile(temp);
            }
        }
    }

    private static string CanonicalizeExistingPath(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return fullPath;
        }

        var current = root;
        var segments = fullPath[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            var info = Directory.Exists(current)
                ? (FileSystemInfo)new DirectoryInfo(current)
                : new FileInfo(current);
            FileSystemInfo? target;
            try
            {
                target = info.ResolveLinkTarget(returnFinalTarget: true);
            }
            catch (IOException)
            {
                return current;
            }
            catch (UnauthorizedAccessException)
            {
                return current;
            }

            if (target is not null)
            {
                var targetPath = target.FullName;
                if (!Path.IsPathRooted(targetPath))
                {
                    targetPath = Path.Combine(Path.GetDirectoryName(current) ?? root, targetPath);
                }

                current = Path.GetFullPath(targetPath);
            }
        }

        return current;
    }

    private static bool TryNormalizePackageFileName(
        string? requested,
        string sourceFullPath,
        out string fileName,
        out string? error)
    {
        fileName = string.Empty;
        error = null;
        var candidate = requested is null ? Path.GetFileName(sourceFullPath) : requested;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            error = "The deployed package file name must not be empty.";
            return false;
        }

        if (Path.IsPathRooted(candidate)
            || candidate.Contains('/', StringComparison.Ordinal)
            || candidate.Contains('\\', StringComparison.Ordinal)
            || candidate is "." or ".."
            || candidate.Contains("..", StringComparison.Ordinal)
            || candidate.Any(HpcScriptGenerator.IsControl))
        {
            error = "The deployed package file name must be a bare file name without path separators, '..', or control characters.";
            return false;
        }

        if (!candidate.EndsWith(".msl", StringComparison.OrdinalIgnoreCase))
        {
            candidate += ".msl";
        }

        var stem = Path.GetFileNameWithoutExtension(candidate);
        if (string.IsNullOrWhiteSpace(stem) || stem is "." or "..")
        {
            error = "The deployed package file name must have a non-empty stem.";
            return false;
        }

        fileName = candidate;
        return true;
    }

    private static bool TryValidateHelperName(string stem, out string? error)
    {
        error = null;
        try
        {
            HpcScriptGenerator.RequireBareName(stem, nameof(stem));
            return true;
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    private static IEnumerable<string> HelperFileNames(string stem, bool slurm, bool pbs)
    {
        if (slurm)
        {
            yield return SlurmScriptName(stem);
        }

        if (pbs)
        {
            yield return PbsScriptName(stem);
        }

        if (slurm || pbs)
        {
            yield return JobListName(stem);
        }
    }

    private static string SlurmScriptName(string stem) => stem + "-slurm.sbatch";

    private static string PbsScriptName(string stem) => stem + "-pbs.pbs";

    private static string JobListName(string stem) => stem + ".jobs.txt";

    private static bool TryResolveContainedPath(
        string canonicalRoot,
        string bareName,
        out string path,
        out string? error)
    {
        path = string.Empty;
        error = null;
        try
        {
            var combined = Path.GetFullPath(Path.Combine(canonicalRoot, bareName));
            var parent = Path.GetDirectoryName(combined);
            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!string.Equals(parent, canonicalRoot, comparison))
            {
                error = "The target path resolves outside the chosen destination.";
                return false;
            }

            path = combined;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            error = $"The target path is not valid: {exception.Message}";
            return false;
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
    }

    private static bool IsReparseOrSymlink(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null)
            {
                return true;
            }

            return (File.Exists(path) || Directory.Exists(path))
                && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<string> StagePackageAsync(
        string sourceFullPath,
        string destinationRoot,
        CancellationToken cancellationToken)
    {
        var tempPath = Path.Combine(destinationRoot, $".{Guid.NewGuid():N}.mocassin-staging");
        var buffer = new byte[81920];
        try
        {
            await using (var source = new FileStream(
                             sourceFullPath,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             buffer.Length,
                             useAsync: true))
            await using (var target = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             buffer.Length,
                             useAsync: true))
            {
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                await target.FlushAsync(cancellationToken).ConfigureAwait(false);
                target.Flush(flushToDisk: true);
            }

            await VerifyCopiedPackageAsync(sourceFullPath, tempPath, cancellationToken).ConfigureAwait(false);
            return tempPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static async Task<string> StageTextAsync(
        string targetPath,
        string content,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        var tempPath = Path.Combine(directory, $".{Guid.NewGuid():N}.mocassin-staging");
        try
        {
            var bytes = utf8NoBom.GetBytes(content);
            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 4096,
                             useAsync: true))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            return tempPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static async Task VerifyCopiedPackageAsync(
        string sourcePath,
        string copyPath,
        CancellationToken cancellationToken)
    {
        var sourceLength = new FileInfo(sourcePath).Length;
        var copyLength = new FileInfo(copyPath).Length;
        if (sourceLength != copyLength)
        {
            throw new IOException("The copied package length does not match the source package.");
        }

        var sourceHash = await HashFileAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        var copyHash = await HashFileAsync(copyPath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(sourceHash, copyHash, StringComparison.Ordinal))
        {
            throw new IOException("The copied package SHA-256 does not match the source package.");
        }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
