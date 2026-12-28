// SPDX-License-Identifier: MIT

using System.CommandLine;
using Mocassin.Cli.Build;
using Mocassin.Cli.Clean;
using Mocassin.Cli.Collect;
using Mocassin.Cli.Compile;
using Mocassin.Cli.Diagnostics;
using Mocassin.Cli.Doctor;
using Mocassin.Cli.Evaluate;
using Mocassin.Cli.Inspect;
using Mocassin.Cli.NewProject;
using Mocassin.Cli.Verify;
using Mocassin.Cli.Validation;

namespace Mocassin.Cli.CommandLine;

/// <summary>
/// The test entry point of the CLI: expands response files, parses once, maps usage errors, dispatches a typed
/// request, and maps the handler result to the documented exit code.
/// </summary>
internal sealed class CliApplication
{
    private static readonly ParserConfiguration parserConfiguration = new()
    {
        EnablePosixBundling = false,
        ResponseFileTokenReplacer = null,
    };

    private readonly CliCommandGraph graph;
    private readonly BuildCommand buildCommand;
    private readonly NewProjectCommand newProjectCommand;
    private readonly CompileCommand compileCommand;
    private readonly InspectCommand inspectCommand;
    private readonly VerifyCommand verifyCommand;
    private readonly DoctorCommand doctorCommand;
    private readonly CleanCommand cleanCommand;
    private readonly CollectCommand collectCommand;
    private readonly EvaluateCommand evaluateCommand;

    /// <summary>
    /// Initializes the application with the complete command graph.
    /// </summary>
    public CliApplication()
        : this(new CliCommandGraph())
    {
    }

    /// <summary>
    /// Initializes the application with a graph supplied by a test.
    /// </summary>
    /// <param name="graph">The command graph.</param>
    public CliApplication(CliCommandGraph graph)
        : this(graph, new BuildCommand())
    {
    }

    /// <summary>
    /// Initializes the application with explicit command seams for tests.
    /// </summary>
    /// <param name="graph">The command graph.</param>
    /// <param name="buildCommand">The build command.</param>
    internal CliApplication(
        CliCommandGraph graph,
        BuildCommand buildCommand,
        NewProjectCommand? newProjectCommand = null,
        CompileCommand? compileCommand = null,
        InspectCommand? inspectCommand = null,
        VerifyCommand? verifyCommand = null,
        DoctorCommand? doctorCommand = null,
        CleanCommand? cleanCommand = null,
        CollectCommand? collectCommand = null,
        EvaluateCommand? evaluateCommand = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(buildCommand);
        this.graph = graph;
        this.buildCommand = buildCommand;
        this.newProjectCommand = newProjectCommand ?? new NewProjectCommand();
        this.compileCommand = compileCommand ?? new CompileCommand();
        this.inspectCommand = inspectCommand ?? new InspectCommand();
        this.verifyCommand = verifyCommand ?? new VerifyCommand();
        this.doctorCommand = doctorCommand ?? new DoctorCommand();
        this.cleanCommand = cleanCommand ?? new CleanCommand();
        this.collectCommand = collectCommand ?? new CollectCommand();
        this.evaluateCommand = evaluateCommand ?? new EvaluateCommand();
    }

    /// <summary>
    /// Runs one command line.
    /// </summary>
    /// <param name="args">The raw process arguments.</param>
    /// <param name="stdout">The standard-output writer.</param>
    /// <param name="stderr">The standard-error writer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The process exit code.</returns>
    public async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        var expansion = CliResponseFiles.Expand(args);
        if (!expansion.IsSuccess)
        {
            return WriteExpansionError(args, expansion, stdout, stderr);
        }

        var parseResult = graph.Root.Parse(expansion.Tokens, parserConfiguration);
        if (parseResult.Errors.Count > 0)
        {
            return WriteParseErrors(parseResult, expansion.Tokens, stdout, stderr);
        }

        if (parseResult.Action is not null)
        {
            var configuration = new InvocationConfiguration { Output = stdout, Error = stderr };
            return await parseResult.InvokeAsync(configuration, cancellationToken).ConfigureAwait(false);
        }

        var command = parseResult.CommandResult.Command;
        if (ReferenceEquals(command, graph.Root))
        {
            stderr.WriteLine("CLI001: A command is required.");
            CliParseErrors.WriteRootHelp(graph, stderr);
            return CliExitCode.Usage;
        }

        try
        {
            return await DispatchAsync(command, parseResult, stdout, stderr, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            var diagnostic = CliDiagnosticFactory.Cancelled("The command was cancelled.");
            stderr.WriteLine($"{diagnostic.Code}: {diagnostic.Message}");
            return CliExitCode.Cancelled;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var diagnostic = CliDiagnosticFactory.Internal(
                $"Unexpected internal error: {exception.GetType().Name}: {exception.Message}");
            stderr.WriteLine($"{diagnostic.Code}: {diagnostic.Message}");
            if (string.Equals(
                    Environment.GetEnvironmentVariable("MOCASSIN_DEBUG"),
                    "1",
                    StringComparison.Ordinal))
            {
                stderr.WriteLine(exception);
            }

            return CliExitCode.Internal;
        }
    }

    private Task<int> DispatchAsync(
        Command command,
        ParseResult parseResult,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        if (ReferenceEquals(command, graph.ValidateCommand))
        {
            return ValidateCommand.RunAsync(
                CliBinding.BindValidate(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.BuildCommand))
        {
            return buildCommand.RunAsync(
                CliBinding.BindBuild(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.NewCommand))
        {
            return newProjectCommand.RunAsync(
                CliBinding.BindNewProject(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.CompileCommand))
        {
            return compileCommand.RunAsync(
                CliBinding.BindCompile(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.InspectCommand))
        {
            return inspectCommand.RunAsync(
                CliBinding.BindInspect(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.VerifyCommand))
        {
            return verifyCommand.RunAsync(
                CliBinding.BindVerify(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.DoctorCommand))
        {
            return doctorCommand.RunAsync(
                CliBinding.BindDoctor(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.CleanCommand))
        {
            return cleanCommand.RunAsync(
                CliBinding.BindClean(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.CollectCommand))
        {
            return collectCommand.RunAsync(
                CliBinding.BindCollect(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        if (ReferenceEquals(command, graph.EvaluateCommand))
        {
            return evaluateCommand.RunAsync(
                CliBinding.BindEvaluate(parseResult, graph),
                stdout,
                stderr,
                cancellationToken);
        }

        var owner = command.Name switch
        {
            CliCommandNames.Simulate => "Step 19/27",
            CliCommandNames.Collect => "Step 20",
            CliCommandNames.Evaluate => "Step 21",
            _ => "Step 21",
        };
        WriteReserved(command, stderr, owner);
        return Task.FromResult(CliExitCode.Usage);
    }

    private int WriteParseErrors(
        ParseResult parseResult,
        IReadOnlyList<string> tokens,
        TextWriter stdout,
        TextWriter stderr)
    {
        var command = parseResult.CommandResult.Command;
        if (WantsJson(tokens) && graph.IsReportBacked(command))
        {
            var diagnostics = CliParseErrors.ToDiagnostics(parseResult);
            if (ReferenceEquals(command, graph.ValidateCommand))
            {
                ValidationReportWriter.WriteJson(stdout, ValidationReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.BuildCommand))
            {
                BuildReportWriter.WriteJson(
                    stdout,
                    BuildReportFactory.UsageError(WantsPreview(tokens), diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.NewCommand))
            {
                NewProjectReportWriter.WriteJson(stdout, NewProjectReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.CompileCommand))
            {
                CompileReportWriter.WriteJson(stdout, CompileReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.InspectCommand))
            {
                InspectReportWriter.WriteJson(stdout, InspectReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.VerifyCommand))
            {
                VerifyReportWriter.WriteJson(stdout, VerifyReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.DoctorCommand))
            {
                DoctorReportWriter.WriteJson(stdout, DoctorReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.CleanCommand))
            {
                CleanReportWriter.WriteJson(stdout, CleanReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (ReferenceEquals(command, graph.CollectCommand))
            {
                CollectReportWriter.WriteJson(stdout, CollectReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }
        }

        CliParseErrors.WriteHuman(parseResult, graph, stderr);
        return CliExitCode.Usage;
    }

    private int WriteExpansionError(
        IReadOnlyList<string> rawArgs,
        ResponseFileExpansion expansion,
        TextWriter stdout,
        TextWriter stderr)
    {
        var diagnostics = new[] { CliDiagnosticFactory.Usage(expansion.Error!) };
        var candidates = rawArgs
            .Where(static token => !token.StartsWith('@'))
            .TakeWhile(static token => token != "--")
            .Concat(expansion.Tokens.TakeWhile(static token => token != "--"))
            .ToArray();
        var command = RecogniseCommand(candidates);

        if (candidates.Contains("--json", StringComparer.Ordinal))
        {
            if (string.Equals(command, CliCommandNames.Validate, StringComparison.Ordinal))
            {
                ValidationReportWriter.WriteJson(stdout, ValidationReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Build, StringComparison.Ordinal))
            {
                BuildReportWriter.WriteJson(
                    stdout,
                    BuildReportFactory.UsageError(
                        candidates.Contains("--preview", StringComparer.Ordinal),
                        diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.New, StringComparison.Ordinal))
            {
                NewProjectReportWriter.WriteJson(stdout, NewProjectReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Compile, StringComparison.Ordinal))
            {
                CompileReportWriter.WriteJson(stdout, CompileReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Inspect, StringComparison.Ordinal))
            {
                InspectReportWriter.WriteJson(stdout, InspectReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Verify, StringComparison.Ordinal))
            {
                VerifyReportWriter.WriteJson(stdout, VerifyReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Doctor, StringComparison.Ordinal))
            {
                DoctorReportWriter.WriteJson(stdout, DoctorReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Clean, StringComparison.Ordinal))
            {
                CleanReportWriter.WriteJson(stdout, CleanReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }

            if (string.Equals(command, CliCommandNames.Collect, StringComparison.Ordinal))
            {
                CollectReportWriter.WriteJson(stdout, CollectReportWriter.UsageError(diagnostics));
                return CliExitCode.Usage;
            }
        }

        stderr.WriteLine($"{diagnostics[0].Code}: {diagnostics[0].Message}");
        CliParseErrors.WriteRootHelp(graph, stderr);
        return CliExitCode.Usage;
    }

    private static string? RecogniseCommand(IEnumerable<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (token is CliCommandNames.New or CliCommandNames.Validate or CliCommandNames.Compile
                or CliCommandNames.Build or CliCommandNames.Inspect or CliCommandNames.Verify
                or CliCommandNames.Doctor or CliCommandNames.Clean or CliCommandNames.Simulate
                or CliCommandNames.Collect or CliCommandNames.Evaluate or CliCommandNames.Export)
            {
                return token;
            }
        }

        return null;
    }

    private static bool WantsJson(IReadOnlyList<string> tokens) =>
        tokens.TakeWhile(static token => token != "--").Contains("--json", StringComparer.Ordinal);

    private static bool WantsPreview(IReadOnlyList<string> tokens) =>
        tokens.TakeWhile(static token => token != "--").Contains("--preview", StringComparer.Ordinal);

    private static void WriteReserved(Command command, TextWriter stderr, string owner) =>
        WriteUnavailable(stderr, "CLI008", $"The '{command.Name}' command is reserved for {owner}.");

    private static void WriteUnavailable(TextWriter stderr, string code, string message) =>
        stderr.WriteLine($"{code}: {message}");
}
