// SPDX-License-Identifier: MIT

using Mocassin.Contracts.Packages;
using Mocassin.Contracts.State;
using Mocassin.Results.Context;
using Mocassin.Results.Packages;
using Mocassin.Results.State;
using Mocassin.Results.Store;
using Mocassin.Results.Tests.Packages.TestSupport;

namespace Mocassin.Results.Tests.Evaluation.TestSupport;

internal sealed class EvaluationSample : IAsyncDisposable
{
    private EvaluationSample(
        BuiltPackage built,
        ResultPackage package,
        JobContext context,
        string directory)
    {
        Built = built;
        Package = package;
        Context = context;
        Directory = directory;
    }

    public BuiltPackage Built { get; }

    public ResultPackage Package { get; }

    public JobContext Context { get; }

    public ParameterizedModel Model => Context.Model;

    public JobInfo Info => Context.Info;

    public string Directory { get; }

    public static async Task<EvaluationSample> CreateAsync(
        string directory,
        Action<McsDocument, ParameterizedModel, JobInfo>? configure = null,
        ResultStatus status = ResultStatus.Completed,
        bool state = true,
        double temperatureK = 1000.0,
        double electricFieldVm = 1000.0,
        double simulatedTimeS = 2.0,
        Func<ModelPayload, ModelPayload>? configureModel = null)
    {
        var built = await PackageTestSupport.BuildAsync(directory, 1);
        if (configureModel is not null)
        {
            var payload = PackageTestSupport.DecodeModel(await PackageTestSupport.ReadModelPayloadAsync(built.Path));
            await PackageTestSupport.WriteModelPayloadAsync(
                built.Path,
                PackageTestSupport.Encode(configureModel(payload)));
        }

        var contextPath = Path.Combine(directory, "context.msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        var info = jobs[0];
        var resultsPath = Path.Combine(directory, "eval.msr");
        StoreRow row;
        if (state)
        {
            var doc = ResultsTestSupport.MakeKmcState(info, model, configure: doc =>
            {
                doc.Metadata.TemperatureK = temperatureK;
                doc.Metadata.ElectricFieldVm = electricFieldVm;
                doc.Metadata.ElectricFieldDirection = electricFieldVm > 0 ? [1.0, 0.0, 0.0] : [0.0, 0.0, 0.0];
                doc.Metadata.SimulatedTimeS = simulatedTimeS;
                doc.Metadata.WallTimeS = 1.0;
                configure?.Invoke(doc, model, info);
            });
            var bytes = ResultsTestSupport.SerializeDocument(doc);
            row = new StoreRow(
                1,
                status,
                ExitCode: 0,
                RunState: bytes,
                RunStateSha256: ResultsTestSupport.HexSha256(bytes));
        }
        else
        {
            row = new StoreRow(1, status, ExitCode: 0);
        }

        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [row]);
        var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var context = await package.LoadJobAsync(1);
        return new EvaluationSample(built, package, context, directory);
    }

    public static async Task<EvaluationSample> CreateFromBuiltAsync(
        BuiltPackage built,
        string directory,
        Action<McsDocument, ParameterizedModel, JobInfo>? configure = null,
        ResultStatus status = ResultStatus.Completed,
        bool state = true,
        double temperatureK = 1000.0,
        double electricFieldVm = 1000.0,
        double simulatedTimeS = 2.0)
    {
        var contextPath = Path.Combine(directory, "context-" + Guid.NewGuid().ToString("N") + ".msr");
        var (model, jobs) = await ResultsTestSupport.ReadPackageContextAsync(built.Path, contextPath);
        var info = jobs[0];
        var resultsPath = Path.Combine(directory, "eval-" + Guid.NewGuid().ToString("N") + ".msr");
        StoreRow row;
        if (state)
        {
            var doc = ResultsTestSupport.MakeKmcState(info, model, configure: doc =>
            {
                doc.Metadata.TemperatureK = temperatureK;
                doc.Metadata.ElectricFieldVm = electricFieldVm;
                doc.Metadata.ElectricFieldDirection = electricFieldVm > 0 ? [1.0, 0.0, 0.0] : [0.0, 0.0, 0.0];
                doc.Metadata.SimulatedTimeS = simulatedTimeS;
                doc.Metadata.WallTimeS = 1.0;
                configure?.Invoke(doc, model, info);
            });
            var bytes = ResultsTestSupport.SerializeDocument(doc);
            row = new StoreRow(
                1,
                status,
                ExitCode: 0,
                RunState: bytes,
                RunStateSha256: ResultsTestSupport.HexSha256(bytes));
        }
        else
        {
            row = new StoreRow(1, status, ExitCode: 0);
        }

        await ResultsTestSupport.CreateStoreAsync(
            resultsPath,
            ResultsTestSupport.HexSha256(await File.ReadAllBytesAsync(built.Path)),
            rows: [row]);
        var package = await ResultPackage.OpenAsync(built.Path, resultsPath);
        var context = await package.LoadJobAsync(1);
        return new EvaluationSample(built, package, context, directory);
    }

    public static JobContext CreateDirectContext(
        EvaluationSample sample,
        Action<McsDocument, ParameterizedModel, JobInfo>? configure = null,
        bool mmc = false)
    {
        var doc = ResultsTestSupport.MakeKmcState(
            sample.Info,
            sample.Model,
            phase: "run",
            mmc: mmc,
            configure: doc =>
            {
                doc.Metadata.TemperatureK = 1000.0;
                doc.Metadata.ElectricFieldVm = 1000.0;
                doc.Metadata.ElectricFieldDirection = [1.0, 0.0, 0.0];
                doc.Metadata.SimulatedTimeS = mmc ? 0.0 : 2.0;
                doc.Metadata.WallTimeS = 1.0;
                configure?.Invoke(doc, sample.Model, sample.Info);
            });
        var reader = McsReader.FromBytes(ResultsTestSupport.SerializeDocument(doc));
        var info = mmc ? sample.Info with { Kind = Mocassin.Core.Model.Simulations.SimulationKind.Mmc } : sample.Info;
        return new JobContext(
            info,
            sample.Model,
            sample.Context.Simulation,
            sample.Context.Geometry,
            sample.Context.Payload,
            reader,
            preRunState: null);
    }

    public ValueTask DisposeAsync() => DisposeAsyncCore();

    private async ValueTask DisposeAsyncCore()
    {
        await Context.DisposeAsync();
        await Package.DisposeAsync();
    }
}
