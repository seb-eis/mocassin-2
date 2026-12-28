// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mocassin.Results.Context;
using Mocassin.Results.Diagnostics;
using Mocassin.Results.Packages;

namespace Mocassin.Results.Evaluation;

/// <summary>One per-job evaluation failure.</summary>
public sealed record EvaluationFailure(int JobId, ResultsException Error);

/// <summary>One ordered evaluation item (success or failure).</summary>
public sealed record EvaluationItem<TResult>(int JobId, TResult? Result, EvaluationFailure? Failure)
    where TResult : class
{
    /// <summary>Gets whether the item is a successful result.</summary>
    public bool IsSuccess => Failure is null;
}

/// <summary>The outcome of evaluating every selected job.</summary>
public sealed record EvaluationRun<TResult>(
    int SelectedCount,
    ImmutableArray<TResult> Results,
    ImmutableArray<EvaluationFailure> Failures)
    where TResult : class;

/// <summary>
/// Base class for pure per-job evaluations over a <see cref="ResultPackage"/> and <see cref="JobQuery"/>.
/// </summary>
public abstract class JobEvaluation<TResult> where TResult : class
{
    private bool prepared;

    /// <summary>Initializes an evaluation.</summary>
    protected JobEvaluation(ResultPackage package, JobQuery query, EvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(query);
        Package = package;
        Query = query;
        Options = options ?? new EvaluationOptions();
        Options.Validate();
        Result = [];
        Failures = [];
    }

    /// <summary>Gets the shared package/results access.</summary>
    protected ResultPackage Package { get; }

    /// <summary>Gets the job selection/filter query.</summary>
    protected JobQuery Query { get; }

    /// <summary>Gets the evaluation options.</summary>
    protected EvaluationOptions Options { get; }

    /// <summary>
    /// Gets the successful results of the most recent <see cref="RunWithOutcomesAsync"/> or
    /// <see cref="RunAsync"/> call in job order. <see cref="EvaluateJobsAsync"/> streams items without
    /// populating or clearing this property.
    /// </summary>
    public IReadOnlyList<TResult> Result { get; private set; }

    /// <summary>
    /// Gets the failures of the most recent <see cref="RunWithOutcomesAsync"/> or
    /// <see cref="RunAsync"/> call in job order. <see cref="EvaluateJobsAsync"/> streams items without
    /// populating or clearing this property.
    /// </summary>
    public IReadOnlyList<EvaluationFailure> Failures { get; private set; }

    /// <summary>Evaluates every selected job and returns successful results and failures.</summary>
    public async Task<EvaluationRun<TResult>> RunWithOutcomesAsync(CancellationToken cancellationToken = default)
    {
        if (!prepared)
        {
            Prepare();
            prepared = true;
        }

        var jobs = new List<JobInfo>();
        await foreach (var job in Package.QueryJobsAsync(Query, cancellationToken).ConfigureAwait(false))
        {
            jobs.Add(job);
        }

        var slots = new (TResult? Result, EvaluationFailure? Failure)[jobs.Count];
        var parallel = ResolveParallelism(jobs.Count);
        if (jobs.Count > 0)
        {
            await Parallel.ForEachAsync(
                Enumerable.Range(0, jobs.Count),
                new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = cancellationToken },
                async (index, token) =>
                {
                    slots[index] = await EvaluateSlotAsync(jobs[index], token).ConfigureAwait(false);
                }).ConfigureAwait(false);
        }

        var results = ImmutableArray.CreateBuilder<TResult>();
        var failures = ImmutableArray.CreateBuilder<EvaluationFailure>();
        foreach (var slot in slots)
        {
            if (slot.Failure is not null)
            {
                failures.Add(slot.Failure);
            }
            else if (slot.Result is not null)
            {
                results.Add(slot.Result);
            }
        }

        var run = new EvaluationRun<TResult>(jobs.Count, results.ToImmutable(), failures.ToImmutable());
        Result = run.Results;
        Failures = run.Failures;
        return run;
    }

    /// <summary>Evaluates every selected job and throws the first failure after all jobs complete.</summary>
    public async Task<IReadOnlyList<TResult>> RunAsync(CancellationToken cancellationToken = default)
    {
        var run = await RunWithOutcomesAsync(cancellationToken).ConfigureAwait(false);
        if (run.Failures.Length > 0)
        {
            throw run.Failures[0].Error;
        }

        return run.Results;
    }

    /// <summary>Yields successful results and failures in ascending job order with a bounded ordered buffer.</summary>
    public async IAsyncEnumerable<EvaluationItem<TResult>> EvaluateJobsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!prepared)
        {
            Prepare();
            prepared = true;
        }

        var jobs = new List<JobInfo>();
        await foreach (var job in Package.QueryJobsAsync(Query, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            jobs.Add(job);
        }

        var parallel = ResolveParallelism(jobs.Count);
        var windowSize = checked(parallel * 2);
        for (var offset = 0; offset < jobs.Count; offset += windowSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(windowSize, jobs.Count - offset);
            var slots = new (TResult? Result, EvaluationFailure? Failure)[count];
            await Parallel.ForEachAsync(
                Enumerable.Range(0, count),
                new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = cancellationToken },
                async (localIndex, token) =>
                {
                    slots[localIndex] = await EvaluateSlotAsync(jobs[offset + localIndex], token).ConfigureAwait(false);
                }).ConfigureAwait(false);
            for (var index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var slot = slots[index];
                yield return new EvaluationItem<TResult>(
                    jobs[offset + index].JobId,
                    slot.Result,
                    slot.Failure);
            }
        }
    }

    private int ResolveParallelism(int jobCount)
    {
        var requested = Options.MaxDegreeOfParallelism == 0
            ? Math.Min(Environment.ProcessorCount, Math.Max(1, jobCount))
            : Options.MaxDegreeOfParallelism;
        return Math.Clamp(requested, 1, 256);
    }

    private async Task<(TResult? Result, EvaluationFailure? Failure)> EvaluateSlotAsync(
        JobInfo job,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        JobContext? context = null;
        try
        {
            context = await Package.LoadJobAsync(job.JobId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var result = Evaluate(context);
            cancellationToken.ThrowIfCancellationRequested();
            return (result, null);
        }
        catch (ResultsException exception)
        {
            var failure = exception.JobId is null
                ? new ResultsException(exception.Code, exception.Message, job.JobId, exception.Path, exception)
                : exception;
            return (null, new EvaluationFailure(job.JobId, failure));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        finally
        {
            if (context is not null)
            {
                await context.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Evaluates one job context; must be pure and not mutate the context.</summary>
    protected abstract TResult Evaluate(JobContext job);

    /// <summary>One-time preparation before job evaluation.</summary>
    protected virtual void Prepare()
    {
    }
}
