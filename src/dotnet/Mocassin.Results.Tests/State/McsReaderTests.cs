// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using MessagePack;
using Mocassin.Contracts.State;
using Mocassin.Results.State;

namespace Mocassin.Results.Tests.State;

/// <summary>
/// Verifies the safe <c>.mcs</c> reader, DTO wire mapping, and semantic validation.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class McsReaderTests
{
    private static readonly MessagePackSerializerOptions options =
        MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);

    [Theory]
    [InlineData("state-v1.mcs", "state-v1.json")]
    [InlineData("state-v1-mmc.mcs", "state-v1-mmc.json")]
    public void ReadsFixtureAndMatchesCanonicalSummary(string stateFile, string summaryFile)
    {
        using var reader = McsReader.Open(RepositoryPaths.Combine("tests", "contracts", stateFile));
        using var summary = JsonDocument.Parse(File.ReadAllText(RepositoryPaths.Combine("tests", "contracts", summaryFile)));
        AssertSummaryMatches(summary.RootElement, reader);
    }

    [Fact]
    public void VectorWireFormIsAThreeElementArray()
    {
        var bytes = MessagePackSerializer.Serialize(new McsVector3(1.0, -2.5, 3.25), options);
        var reader = new MessagePackReader(bytes);
        Assert.Equal(3, reader.ReadArrayHeader());
        Assert.Equal(1.0, reader.ReadDouble());
        Assert.Equal(-2.5, reader.ReadDouble());
        Assert.Equal(3.25, reader.ReadDouble());
        Assert.Equal(bytes.Length, reader.Consumed);

        var roundTrip = MessagePackSerializer.Deserialize<McsVector3>(bytes, options);
        Assert.Equal(new McsVector3(1.0, -2.5, 3.25), roundTrip);
    }

    [Fact]
    public void RoundTripsFixtureDocument()
    {
        var bytes = File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "state-v1.mcs"));
        var document = MessagePackSerializer.Deserialize<McsDocument>(bytes, options);
        Assert.NotNull(document);
        var encoded = MessagePackSerializer.Serialize(document, options);
        using var reader = McsReader.FromBytes(encoded);
        Assert.Equal("mocassin.mcs", reader.State.Format);
        Assert.Equal(1u, reader.State.FormatVersion);
        Assert.Equal("kmc", reader.Metadata.Kind);
        Assert.Equal("run", reader.Metadata.Phase);
        Assert.Equal("completed", reader.Metadata.AbortReason);
        Assert.Equal(2, reader.GlobalTrackers.Count);
        Assert.Equal(2, reader.MobileTrackers.Count);
        Assert.Equal(9, reader.StaticTrackers.Count);
        Assert.Equal(2, reader.MobileMapping.Count);
        Assert.Equal(2, reader.JumpStatistics.Count);
    }

    [Fact]
    public void AcceptsMobileMappingSubsetOfNonVoidEnvironments()
    {
        var document = DecodeFixture();
        document.Lattice = [2, 1, 1];
        var bytes = MessagePackSerializer.Serialize(document, options);
        using var reader = McsReader.FromBytes(bytes);
        Assert.Equal(2, reader.MobileMapping.Count);
        Assert.Equal(new uint[] { 0, 2 }, reader.MobileMapping);
    }

    [Fact]
    public void UnknownKeysAreIgnored()
    {
        var bytes = File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "state-v1.mcs"));
        Assert.True((bytes[0] & 0xF0) == 0x80);
        var key = Encoding.ASCII.GetBytes("x");
        var extended = new byte[bytes.Length + 1 + key.Length + 1];
        bytes.CopyTo(extended, 0);
        extended[0] = (byte)(bytes[0] + 1);
        extended[bytes.Length] = (byte)(0xA0 | key.Length);
        key.CopyTo(extended, bytes.Length + 1);
        extended[^1] = 0x07;
        using var reader = McsReader.FromBytes(extended);
        Assert.Equal(1u, reader.Metadata.JobId);
    }

    [Fact]
    public void RejectsDuplicateKeysForFixstrAndStr32()
    {
        var duplicateFixstr = new byte[] { 0x82, 0xA1, (byte)'x', 0xC0, 0xA1, (byte)'x', 0xC0 };
        var fixstr = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(duplicateFixstr));
        Assert.Equal(McsErrorKind.Decode, fixstr.Kind);
        Assert.Contains("duplicate map key", fixstr.Message, StringComparison.Ordinal);

        var key = Encoding.ASCII.GetBytes("format");
        var bytes = new List<byte> { 0xDE, 0x00, 0x02 };
        for (var entry = 0; entry < 2; entry++)
        {
            bytes.Add(0xDB);
            bytes.AddRange(BitConverter.GetBytes((uint)key.Length).Reverse());
            bytes.AddRange(key);
            bytes.Add(0xC0);
        }

        var str32 = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(bytes.ToArray()));
        Assert.Equal(McsErrorKind.Decode, str32.Kind);
        Assert.Contains("duplicate map key", str32.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsNestingBeyondMaxDepth()
    {
        var nested = new byte[] { 0x81, 0xA1, (byte)'x', 0x91, 0x91, 0xC0 };
        var exception = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(
            nested,
            new McsReaderOptions { MaxDepth = 1 }));
        Assert.Equal(McsErrorKind.Decode, exception.Kind);
        Assert.Contains("depth", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AcceptsNegativeZeroFiniteValues()
    {
        var document = DecodeFixture();
        document.Metadata.ElectricFieldVm = -0.0;
        document.Metadata.SimulatedTimeS = -0.0;
        document.GlobalTrackers![0] = new McsVector3(-0.0, -0.0, -0.0);
        using var reader = McsReader.FromBytes(MessagePackSerializer.Serialize(document, options));
        Assert.Equal(0.0, reader.Metadata.ElectricFieldVm);
        Assert.Equal(0.0, reader.Metadata.SimulatedTimeS);
        Assert.Equal(0.0, reader.GlobalTrackers[0].X);
    }

    [Fact]
    public void RejectsMalformedTopLevelAndTrailingBytes()
    {
        Assert.True(Throws(bytes => McsReader.FromBytes(bytes), [0x91, 0x01], McsErrorKind.Format));
        Assert.True(Throws(bytes => McsReader.FromBytes(bytes), [0xC1], McsErrorKind.Format));
        var valid = MinimalValidDocumentBytes();
        Assert.True(Throws(bytes => McsReader.FromBytes(bytes), [.. valid, 0x01], McsErrorKind.Decode));
        Assert.True(Throws(bytes => McsReader.FromBytes(bytes), valid[..^1], McsErrorKind.Decode));
        Assert.True(Throws(bytes => McsReader.FromBytes(bytes), [], McsErrorKind.Decode));
    }

    [Fact]
    public void RejectsUnsupportedFormatAndVersion()
    {
        var document = DecodeFixture();
        document.Format = "not-mocassin";
        AssertValidationFailure(document, McsErrorKind.Format, "RES001");
        document = DecodeFixture();
        document.FormatVersion = 2;
        AssertValidationFailure(document, McsErrorKind.Version, "RES001");
    }

    [Fact]
    public void RejectsEveryDocumentedValidationViolation()
    {
        var mutations = new List<Action<McsDocument>>
        {
            doc => doc.Metadata.TemperatureK = double.NaN,
            doc => doc.Metadata.TemperatureK = 0,
            doc => doc.Metadata.ElectricFieldVm = -1,
            doc => { doc.Metadata.ElectricFieldVm = 1.0; doc.Metadata.ElectricFieldDirection = [0.0, 0.0, 0.0]; },
            doc => doc.Metadata.LatticeSize = [1, 1, 0],
            doc => doc.Metadata.PositionCount = 0,
            doc => doc.Metadata.ParticleCount = 0,
            doc => doc.Metadata.CellVectorsAngstrom = [[1, 0, 0], [0, 1, 0], [0, 0, 0]],
            doc => doc.Metadata.ParticleCharges = [0, 0],
            doc => doc.Metadata.ParticleCharges = [0, double.PositiveInfinity, 0, 1],
            doc => doc.Lattice = [0],
            doc => doc.Lattice = [0, 5, 2],
            doc => doc.Counters = [doc.Counters[0]],
            doc => doc.Counters[1].ParticleIndex = 3,
            doc => doc.Metadata.McsCount = 101,
            doc => doc.Metadata.SimulatedTimeS = -1,
            doc => doc.Metadata.WallTimeS = null,
            doc => doc.Metadata.NormalizationFactor = 0,
            doc => doc.Metadata.FixedNormalizationFactor = -1,
            doc => doc.Metadata.RawMaxJumpProbability = -1,
            doc => doc.Metadata.LatticeEnergyEv = double.NaN,
            doc => doc.Metadata.Units = new McsUnits { Energy = "J", Time = "s", Length = "angstrom", Tracker = "fractional" },
            doc => doc.Metadata.RngAlgorithm = "other",
            doc => doc.Metadata.RngState = [.. doc.Metadata.RngState[..63]],
            doc => doc.Metadata.RngState[0] = 0,
            doc => doc.Metadata.RngState[4] = 2,
            doc => doc.Metadata.RngState[31] = 16,
            doc => doc.Metadata.AbortReason = "unknown",
            doc => doc.Metadata.CreatedUtc = "2026-11-15 12:00:00Z",
            doc => doc.Metadata.Runner = new McsRunner { Os = "", Arch = "x64" },
            doc => doc.Metadata.PrerunGoal = 101,
            doc => doc.GlobalTrackers = [doc.GlobalTrackers![0]],
            doc => doc.MobileMapping = [doc.MobileMapping![0], doc.MobileMapping![0]],
            doc => doc.MobileMapping = [999, doc.MobileMapping![1]],
            doc => doc.JumpStatistics = [doc.JumpStatistics![0]],
            doc => doc.JumpStatistics![0].GlobalTrackerIndex = 5,
            doc => doc.JumpStatistics![0].ParticleIndex = 4,
            doc => doc.JumpStatistics![0].Edge.Bins = [.. doc.JumpStatistics![0].Edge.Bins[..999]],
            doc => { doc.JumpStatistics![0].Edge.MinEv = 2; doc.JumpStatistics![0].Edge.MaxEv = 2; },
            doc => doc.EnergySamples = [new McsEnergySample { Mcs = 50, LatticeEnergyEv = 0, AcceptedDeltaEv = 0 },
                new McsEnergySample { Mcs = 50, LatticeEnergyEv = 0, AcceptedDeltaEv = 0 }],
            doc => doc.ParticlePositions = [0],
        };

        foreach (var mutate in mutations)
        {
            var doc = DecodeFixture();
            mutate(doc);
            var bytes = MessagePackSerializer.Serialize(doc, options);
            var exception = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(bytes));
            Assert.Equal(McsErrorKind.Validation, exception.Kind);
            Assert.Equal("RES002", exception.Code);
        }
    }

    [Fact]
    public void RejectsHugeLatticeDimensionsAsValidationError()
    {
        var mutations = new List<(string Name, Action<McsDocument> Mutate)>
        {
            ("overflowing product", doc => doc.Metadata.LatticeSize = [uint.MaxValue, uint.MaxValue, uint.MaxValue]),
            ("oversized axis", doc => doc.Metadata.LatticeSize = [uint.MaxValue, 1, 1]),
            ("just above array limit", doc => doc.Metadata.LatticeSize = [46341, 46341, 1]),
            ("oversized position count", doc => doc.Metadata.PositionCount = uint.MaxValue),
        };
        foreach (var (name, mutate) in mutations)
        {
            var document = DecodeFixture();
            mutate(document);
            var exception = Assert.Throws<McsReaderException>(() =>
                McsReader.FromBytes(MessagePackSerializer.Serialize(document, options)));
            Assert.True(
                exception.Kind == McsErrorKind.Validation && exception.Code == "RES002",
                $"{name}: expected Validation/RES002 but got {exception.Kind}/{exception.Code}: {exception.Message}");
        }
    }

    [Fact]
    public void RejectsNullElementsAndMalformedVectorsAndListsAsValidationError()
    {
        var mutations = new List<(string Name, Action<McsDocument> Mutate)>
        {
            ("null counters list", doc => doc.Counters = null!),
            ("null global trackers list", doc => doc.GlobalTrackers = null),
            ("null jump statistics list", doc => doc.JumpStatistics = null),
            ("null counter", doc => doc.Counters[0] = null!),
            ("null global tracker", doc => doc.GlobalTrackers![0] = null!),
            ("null mobile tracker", doc => doc.MobileTrackers![0] = null!),
            ("null static tracker", doc => doc.StaticTrackers![0] = null!),
            ("null jump entry", doc => doc.JumpStatistics![0] = null!),
            ("null jump edge", doc => doc.JumpStatistics![0].Edge = null!),
            ("null jump positiveConfiguration", doc => doc.JumpStatistics![0].PositiveConfiguration = null!),
            ("null jump negativeConfiguration", doc => doc.JumpStatistics![0].NegativeConfiguration = null!),
            ("null jump total", doc => doc.JumpStatistics![0].Total = null!),
            ("null energy sample", doc => doc.EnergySamples = [null!]),
            ("null particle symbol", doc => doc.Metadata.ParticleSymbols[0] = null!),
            ("NaN tracker", doc => doc.GlobalTrackers![0] = new McsVector3(double.NaN, 0, 0)),
            ("infinite tracker", doc => doc.MobileTrackers![0] = new McsVector3(0, double.PositiveInfinity, 0)),
            ("null histogram bins", doc => doc.JumpStatistics![0].Edge.Bins = null!),
        };

        foreach (var (name, mutate) in mutations)
        {
            var document = DecodeFixture();
            mutate(document);
            var exception = Assert.Throws<McsReaderException>(() =>
                McsReader.FromBytes(MessagePackSerializer.Serialize(document, options)));
            Assert.True(
                exception.Kind == McsErrorKind.Validation && exception.Code == "RES002",
                $"{name}: expected Validation/RES002 but got {exception.Kind}/{exception.Code}: {exception.Message}");
        }
    }

    [Fact]
    public void RejectsTruncatedMapEntryAsDecodeError()
    {
        var bytes = new byte[] { 0x82, 0xA1, (byte)'a', 0xA1, (byte)'b' };
        var exception = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(bytes));
        Assert.Equal(McsErrorKind.Decode, exception.Kind);
        Assert.Equal("RES001", exception.Code);
    }

    [Fact]
    public void RejectsOtherMalformedPreScanStructuresAsMcsReaderExceptions()
    {
        var cases = new List<(string Name, byte[] Bytes, McsErrorKind ExpectedKind)>
        {
            ("missing second map value", [0x82, 0xA1, (byte)'a', 0xA1, (byte)'b', 0xC0], McsErrorKind.Decode),
            ("map16 header truncated", [0xDE, 0x00], McsErrorKind.Decode),
            ("map32 header truncated", [0xDF, 0x00, 0x00, 0x00], McsErrorKind.Decode),
            ("map key string8 truncated header", [0x82, 0xA1, (byte)'a', 0xA1, (byte)'b', 0xD9], McsErrorKind.Decode),
            ("non-string map key truncated value", [0x81, 0x91, 0xC0], McsErrorKind.Decode),
            ("string8 header truncated value", [0x81, 0xA1, (byte)'a', 0xD9], McsErrorKind.Decode),
            ("string16 header truncated value", [0x81, 0xA1, (byte)'a', 0xDA, 0x00], McsErrorKind.Decode),
            ("string32 header truncated value", [0x81, 0xA1, (byte)'a', 0xDB, 0x00, 0x00, 0x00], McsErrorKind.Decode),
            ("string body truncated", [0x81, 0xA1, (byte)'a', 0xA5, (byte)'b', (byte)'c'], McsErrorKind.SizeCap),
            ("string32 key length overflow", [0x81, 0xDB, 0xFF, 0xFF, 0xFF, 0xFF], McsErrorKind.SizeCap),
            ("array16 header truncated value", [0x81, 0xA1, (byte)'a', 0xDC, 0x00], McsErrorKind.Decode),
            ("array32 header truncated value", [0x81, 0xA1, (byte)'a', 0xDD, 0x00, 0x00, 0x00], McsErrorKind.Decode),
            ("array declared count exceeds remaining", [0x81, 0xA1, (byte)'a', 0x92, 0xC0], McsErrorKind.SizeCap),
            ("bin32 header truncated value", [0x81, 0xA1, (byte)'a', 0xC6, 0x00, 0x00, 0x00], McsErrorKind.Decode),
            ("ext32 header truncated value", [0x81, 0xA1, (byte)'a', 0xC9, 0x00, 0x00, 0x00], McsErrorKind.Decode),
        };

        foreach (var (name, bytes, expectedKind) in cases)
        {
            var exception = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(bytes));
            Assert.True(
                exception.Kind == expectedKind && exception.Code == "RES001",
                $"{name}: expected {expectedKind}/RES001 but got {exception.Kind}/{exception.Code}: {exception.Message}");
        }
    }

    [Fact]
    public void RejectsMmcSpecificViolations()
    {
        var mutations = new List<Action<McsDocument>>
        {
            doc => doc.Metadata.Phase = "prerun",
            doc => doc.GlobalTrackers = [new McsVector3(0, 0, 0)],
            doc => doc.MobileMapping = [0],
            doc => doc.Metadata.PrerunGoal = 1,
            doc => doc.Metadata.SimulatedTimeS = 1,
            doc => doc.Metadata.NormalizationFactor = 2,
            doc => doc.Metadata.FixedNormalizationFactor = 2,
            doc => doc.Metadata.RawMaxJumpProbability = 1,
        };

        foreach (var mutate in mutations)
        {
            var doc = DecodeMmcFixture();
            mutate(doc);
            var exception = Assert.Throws<McsReaderException>(() =>
                McsReader.FromBytes(MessagePackSerializer.Serialize(doc, options)));
            Assert.Equal(McsErrorKind.Validation, exception.Kind);
            Assert.Equal("RES002", exception.Code);
        }
    }

    [Fact]
    public void FromBytesAndOpenReturnEqualOwnedDocuments()
    {
        var source = RepositoryPaths.Combine("tests", "contracts", "state-v1.mcs");
        var bytes = File.ReadAllBytes(source);
        using var fromBytes = McsReader.FromBytes(bytes);
        using var opened = McsReader.Open(source);
        Assert.Equal(fromBytes.Metadata.JobId, opened.Metadata.JobId);
        Assert.Equal(fromBytes.Metadata.ModelSignature, opened.Metadata.ModelSignature);
        Assert.Equal(fromBytes.Metadata.SeedHash, opened.Metadata.SeedHash);
        Assert.Equal(fromBytes.Lattice.ToArray(), opened.Lattice.ToArray());
        Assert.Equal(fromBytes.GlobalTrackers.Count, opened.GlobalTrackers.Count);
        Assert.Equal(fromBytes.JumpStatistics.Count, opened.JumpStatistics.Count);
        Assert.Empty(fromBytes.EnergySamples);
    }

    [Fact]
    public void OpenClosesFileAndDisposeIsIdempotent()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"mocassin-state-{Guid.NewGuid():N}.mcs");
        try
        {
            File.Copy(RepositoryPaths.Combine("tests", "contracts", "state-v1.mcs"), temp);
            var reader = McsReader.Open(temp);
            File.Delete(temp);
            var metadata = reader.Metadata;
            Assert.Equal(1u, metadata.JobId);
            reader.Dispose();
            reader.Dispose();
            Assert.Throws<ObjectDisposedException>(() => _ = reader.State);
            Assert.Throws<ObjectDisposedException>(() => _ = reader.Metadata);
            Assert.Throws<ObjectDisposedException>(() => _ = reader.Lattice);
            Assert.Throws<ObjectDisposedException>(() => _ = reader.Counters);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    [Fact]
    public void RejectsCancelledOptionsAndMissingFile()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => McsReader.FromBytes(
            MinimalValidDocumentBytes(),
            new McsReaderOptions { MaxDepth = 0 }));
        var missing = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mcs");
        var exception = Assert.Throws<McsReaderException>(() => McsReader.Open(missing));
        Assert.Equal(McsErrorKind.Io, exception.Kind);
        Assert.Equal("RES001", exception.Code);
    }

    [Fact]
    public void EnforcesEncodedAndArrayCapsWithoutLargeAllocation()
    {
        var fixture = File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "state-v1.mcs"));
        var encodedCap = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(
            fixture,
            new McsReaderOptions { MaxEncodedBytes = fixture.Length - 1 }));
        Assert.Equal(McsErrorKind.SizeCap, encodedCap.Kind);

        var effective = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(
            fixture,
            new McsReaderOptions { MaxSingleArrayBytes = 64 }));
        Assert.Equal(McsErrorKind.SizeCap, effective.Kind);

        var declared = new byte[] { 0x81, 0xA1, (byte)'x', 0xDD, 0x7F, 0xFF, 0xFF, 0xFF };
        var arrayCap = Assert.Throws<McsReaderException>(() => McsReader.FromBytes(declared));
        Assert.Equal(McsErrorKind.SizeCap, arrayCap.Kind);

        var temp = Path.Combine(Path.GetTempPath(), $"mocassin-cap-{Guid.NewGuid():N}.mcs");
        try
        {
            File.WriteAllBytes(temp, fixture);
            var openCap = Assert.Throws<McsReaderException>(() => McsReader.Open(
                temp,
                new McsReaderOptions { MaxEncodedBytes = fixture.Length - 1 }));
            Assert.Equal(McsErrorKind.SizeCap, openCap.Kind);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static void AssertSummaryMatches(JsonElement root, McsReader reader)
    {
        Assert.Equal("mocassin.mcs.summary", root.GetProperty("format").GetString());
        Assert.Equal(1u, root.GetProperty("formatVersion").GetUInt32());
        var metadata = root.GetProperty("metadata");
        Assert.Equal(metadata.GetProperty("modelSignature").GetString(), reader.Metadata.ModelSignature);
        Assert.Equal(metadata.GetProperty("jobId").GetUInt32(), reader.Metadata.JobId);
        Assert.Equal(metadata.GetProperty("kind").GetString(), reader.Metadata.Kind);
        Assert.Equal(metadata.GetProperty("phase").GetString(), reader.Metadata.Phase);
        Assert.Equal(ReadUIntArray(metadata.GetProperty("latticeSize")), reader.Metadata.LatticeSize);
        Assert.Equal(metadata.GetProperty("positionCount").GetUInt32(), reader.Metadata.PositionCount);
        Assert.Equal(metadata.GetProperty("particleCount").GetUInt32(), reader.Metadata.ParticleCount);
        Assert.Equal(ReadDoubleMatrix(metadata.GetProperty("cellVectorsAngstrom")), reader.Metadata.CellVectorsAngstrom);
        Assert.Equal(ReadDoubleArray(metadata.GetProperty("particleCharges")), reader.Metadata.ParticleCharges);
        Assert.Equal(ReadStringArray(metadata.GetProperty("particleSymbols")), reader.Metadata.ParticleSymbols);
        Assert.Equal(ReadBoolArray(metadata.GetProperty("particleVacancyFlags")), reader.Metadata.ParticleVacancyFlags);
        Assert.Equal(metadata.GetProperty("temperatureK").GetDouble(), reader.Metadata.TemperatureK);
        Assert.Equal(metadata.GetProperty("electricFieldVm").GetDouble(), reader.Metadata.ElectricFieldVm);
        Assert.Equal(ReadDoubleArray(metadata.GetProperty("electricFieldDirection")), reader.Metadata.ElectricFieldDirection);
        Assert.Equal(metadata.GetProperty("cycleCount").GetUInt64(), reader.Metadata.CycleCount);
        Assert.Equal(metadata.GetProperty("mcsCount").GetUInt64(), reader.Metadata.McsCount);
        Assert.Equal(metadata.GetProperty("targetMcsp").GetUInt64(), reader.Metadata.TargetMcsp);
        Assert.Equal(metadata.GetProperty("simulatedTimeS").GetDouble(), reader.Metadata.SimulatedTimeS);
        Assert.Equal(metadata.GetProperty("normalizationFactor").GetDouble(), reader.Metadata.NormalizationFactor);
        Assert.Equal(metadata.GetProperty("fixedNormalizationFactor").GetDouble(), reader.Metadata.FixedNormalizationFactor);
        Assert.Equal(metadata.GetProperty("rawMaxJumpProbability").GetDouble(), reader.Metadata.RawMaxJumpProbability);
        Assert.Equal(metadata.GetProperty("prerunGoal").GetUInt64(), reader.Metadata.PrerunGoal);
        Assert.Equal(metadata.GetProperty("totalGoal").GetUInt64(), reader.Metadata.TotalGoal);
        Assert.Equal(metadata.GetProperty("latticeEnergyEv").GetDouble(), reader.Metadata.LatticeEnergyEv);
        Assert.Equal(metadata.GetProperty("flags").GetUInt64(), reader.Metadata.Flags);
        Assert.Equal(metadata.GetProperty("rngAlgorithm").GetString(), reader.Metadata.RngAlgorithm);
        Assert.Equal(metadata.GetProperty("abortReason").GetString(), reader.Metadata.AbortReason);
        Assert.Equal(metadata.GetProperty("seedHash").GetString(), reader.Metadata.SeedHash);
        var units = metadata.GetProperty("units");
        Assert.Equal(units.GetProperty("energy").GetString(), reader.Metadata.Units.Energy);
        Assert.Equal(units.GetProperty("time").GetString(), reader.Metadata.Units.Time);
        Assert.Equal(units.GetProperty("length").GetString(), reader.Metadata.Units.Length);
        Assert.Equal(units.GetProperty("tracker").GetString(), reader.Metadata.Units.Tracker);
        Assert.NotEmpty(reader.Metadata.SolverVersion);
        Assert.NotNull(reader.Metadata.WallTimeS);
        Assert.NotEmpty(reader.Metadata.CreatedUtc);
        Assert.Equal(64, reader.Metadata.RngState.Length);

        var counters = root.GetProperty("counters");
        Assert.Equal(counters.GetArrayLength(), reader.Counters.Count);
        for (var index = 0; index < reader.Counters.Count; index++)
        {
            var expected = counters[index];
            var actual = reader.Counters[index];
            Assert.Equal(expected.GetProperty("particleIndex").GetUInt32(), actual.ParticleIndex);
            Assert.Equal(expected.GetProperty("skip").GetUInt64(), actual.Skip);
            Assert.Equal(expected.GetProperty("success").GetUInt64(), actual.Success);
            Assert.Equal(expected.GetProperty("rejected").GetUInt64(), actual.Rejected);
            Assert.Equal(expected.GetProperty("blocked").GetUInt64(), actual.Blocked);
            Assert.Equal(expected.GetProperty("startUnstable").GetUInt64(), actual.StartUnstable);
            Assert.Equal(expected.GetProperty("endUnstable").GetUInt64(), actual.EndUnstable);
        }

        var trackerCounts = root.GetProperty("trackerCounts");
        Assert.Equal(trackerCounts.GetProperty("global").GetUInt32(), reader.Metadata.TrackerCounts.Global);
        Assert.Equal(trackerCounts.GetProperty("mobile").GetUInt32(), reader.Metadata.TrackerCounts.Mobile);
        Assert.Equal(trackerCounts.GetProperty("static").GetUInt32(), reader.Metadata.TrackerCounts.Static);

        var sums = root.GetProperty("histogramTotals");
        Assert.Equal(sums.GetArrayLength(), reader.JumpStatistics.Count);
        foreach (var expected in sums.EnumerateArray())
        {
            var actual = reader.JumpStatistics.Single(item =>
                item.GlobalTrackerIndex == expected.GetProperty("globalTrackerIndex").GetUInt32());
            Assert.Equal(expected.GetProperty("acceptedCount").GetUInt64(), actual.AcceptedCount);
            Assert.Equal(expected.GetProperty("edgeTotal").GetUInt64(), HistogramTotal(actual.Edge));
            Assert.Equal(expected.GetProperty("positiveConfigurationTotal").GetUInt64(), HistogramTotal(actual.PositiveConfiguration));
            Assert.Equal(expected.GetProperty("negativeConfigurationTotal").GetUInt64(), HistogramTotal(actual.NegativeConfiguration));
            Assert.Equal(expected.GetProperty("totalTotal").GetUInt64(), HistogramTotal(actual.Total));
        }
    }

    private static ulong HistogramTotal(McsHistogram histogram)
    {
        var total = histogram.Underflow + histogram.Overflow;
        checked
        {
            foreach (var count in histogram.Bins)
            {
                total += count;
            }
        }

        return total;
    }

    private static uint[] ReadUIntArray(JsonElement element) =>
        [.. element.EnumerateArray().Select(static item => item.GetUInt32())];

    private static double[] ReadDoubleArray(JsonElement element) =>
        [.. element.EnumerateArray().Select(static item => item.GetDouble())];

    private static string[] ReadStringArray(JsonElement element) =>
        [.. element.EnumerateArray().Select(static item => item.GetString()!)];

    private static bool[] ReadBoolArray(JsonElement element) =>
        [.. element.EnumerateArray().Select(static item => item.GetBoolean())];

    private static double[][] ReadDoubleMatrix(JsonElement element)
    {
        var rows = new List<double[]>();
        foreach (var row in element.EnumerateArray())
        {
            rows.Add(ReadDoubleArray(row));
        }

        return [.. rows];
    }

    private static McsDocument DecodeFixture() =>
        MessagePackSerializer.Deserialize<McsDocument>(
            File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "state-v1.mcs")),
            options)!;

    private static McsDocument DecodeMmcFixture()
    {
        var document = MessagePackSerializer.Deserialize<McsDocument>(
            File.ReadAllBytes(RepositoryPaths.Combine("tests", "contracts", "state-v1-mmc.mcs")),
            options)!;
        document.GlobalTrackers = null;
        document.MobileTrackers = null;
        document.StaticTrackers = null;
        document.MobileMapping = null;
        document.JumpStatistics = null;
        return document;
    }

    private static byte[] MinimalValidDocumentBytes() =>
        MessagePackSerializer.Serialize(DecodeMmcFixture(), options);

    private static bool Throws(Action<byte[]> action, byte[] bytes, McsErrorKind expectedKind)
    {
        var exception = Assert.Throws<McsReaderException>(() => action(bytes));
        Assert.Equal(expectedKind, exception.Kind);
        Assert.Equal("RES001", exception.Code);
        return true;
    }

    private static void AssertValidationFailure(McsDocument document, McsErrorKind kind, string code)
    {
        var exception = Assert.Throws<McsReaderException>(() =>
            McsReader.FromBytes(MessagePackSerializer.Serialize(document, options)));
        Assert.Equal(kind, exception.Kind);
        Assert.Equal(code, exception.Code);
    }
}
