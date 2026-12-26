using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamLearningTests
{
    private static readonly CamLearningScope Scope = CamLearningScope.Create("laser 1", "SS400", 3, "tech:0:1");
    private static CamObservation[] Rows() => Enumerable.Range(0, 24).Select(i =>
    {
        var metrics = new CamRouteMetrics(1000 + i * 300, 5000 + i % 5 * 600, 10 + i % 4);
        return new CamObservation($"layout-{i}", Scope, metrics,
            10 + .08 * metrics.Travel + .03 * metrics.Cutting + 2 * metrics.Pierces, DateTimeOffset.UnixEpoch);
    }).ToArray();

    [Fact]
    public void LearnsFromHeldOutLayoutsAndOnlySuggestsSupportedImprovements()
    {
        var rows = Rows();
        var assessment = CamLearning.Assess(Scope, rows);
        Assert.NotNull(assessment.Model);
        Assert.True(assessment.ModelMae < assessment.BaselineMae);
        Assert.True(CamLearning.IsWorthSuggesting(assessment, rows[20].Metrics, rows[3].Metrics,
            out double before, out double after));
        Assert.True(before > after);
        Assert.False(CamLearning.IsWorthSuggesting(assessment, rows[3].Metrics,
            rows[3].Metrics with { Travel = 100000 }, out _, out _));
        Assert.False(CamLearning.IsWorthSuggesting(assessment, rows[3].Metrics, rows[3].Metrics, out _, out _));
    }

    [Fact]
    public void RejectsInsufficientRepeatedOrUnrelatedData()
    {
        var rows = Rows();
        Assert.Null(CamLearning.Assess(Scope, rows.Take(5)).Model);
        Assert.Null(CamLearning.Assess(Scope, rows.Select(r => r with { Layout = "same" })).Model);
        Assert.Null(CamLearning.Assess(Scope with { Machine = "OTHER" }, rows).Model);
        Assert.Null(CamLearning.Assess(Scope, rows.Select(r => r with { Seconds = 60 })).Model);
    }

    [Fact]
    public void InvalidMeasurementsAreExcludedAndScopeIsNormalized()
    {
        Assert.Equal(Scope, CamLearningScope.Create(" Laser 1 ", " ss400 ", 3, "tech:0:1"));
        var rows = Rows();
        var invalid = rows[0] with { Seconds = double.NaN };
        var assessment = CamLearning.Assess(Scope, rows.Append(invalid));
        Assert.Equal(rows.Length, assessment.Samples);
        Assert.False((rows[0] with { Metrics = new(-1, 0, 0) }).IsValid);
    }

    [Fact]
    public void StoreRoundTripsAndPreservesDamagedHistory()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "history.json");
        try
        {
            var row = Rows()[0];
            Assert.Empty(CamLearningStore.Read(path));
            CamLearningStore.Append(path, row);
            Assert.Equal(row, Assert.Single(CamLearningStore.Read(path)));
            File.WriteAllText(path, "{broken");
            Assert.Throws<InvalidDataException>(() => CamLearningStore.Append(path, row));
            Assert.Equal("{broken", File.ReadAllText(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ClearOnlyReplacesTheReviewedHistoryAndAllowsNewMeasurements()
    {
        var directory = Directory.CreateTempSubdirectory("CycloneLearning-");
        string path = Path.Combine(directory.FullName, "history.json");
        try
        {
            var measurements = Rows();
            CamLearningStore.Clear(path, []);
            Assert.False(File.Exists(path));
            CamLearningStore.Append(path, measurements[0]);
            var previous = CamLearningStore.Read(path);
            CamLearningStore.Append(path, measurements[1]);
            var current = CamLearningStore.Read(path);
            Assert.Throws<InvalidOperationException>(() => CamLearningStore.Clear(path, previous));
            Assert.Throws<InvalidOperationException>(() => CamLearningStore.Clear(path, [measurements[0], measurements[2]]));
            Assert.Equal(current, CamLearningStore.Read(path));
            using (File.Open(path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<IOException>(() => CamLearningStore.Clear(path, current));
            Assert.Equal(current, CamLearningStore.Read(path));
            CamLearningStore.Clear(path, current);
            Assert.Empty(CamLearningStore.Read(path));
            CamLearningStore.Append(path, measurements[2]);
            Assert.Equal(measurements[2], Assert.Single(CamLearningStore.Read(path)));
            File.WriteAllText(path, "{broken");
            Assert.Throws<InvalidDataException>(() => CamLearningStore.Clear(path, current));
            Assert.Equal("{broken", File.ReadAllText(path));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void StoreRejectsInvalidObservationBeforeWriting()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "history.json");
        Assert.Throws<InvalidDataException>(() => CamLearningStore.Append(path, Rows()[0] with { Seconds = 0 }));
        Assert.False(File.Exists(path));
    }
}
