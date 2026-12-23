using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.VideoSources;

namespace YOLOByteTrack.Tests;

public sealed class BenchmarkTests
{
    [Fact]
    public void BenchmarkStore_PersistsNewFields_BackwardCompatible_AndExportsCsv()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"ytb_bench_{Guid.NewGuid():N}.json");
        try
        {
            // Simulate legacy JSON record without the new fields.
            File.WriteAllText(tempPath, """
                [
                  {
                    "ModelId": "legacy",
                    "ModelName": "Legacy Model",
                    "Fps": 12.5,
                    "Counted": 80,
                    "GroundTruth": 88,
                    "AccuracyPct": 90.91,
                    "Notes": "old",
                    "Timestamp": "2026-01-01T00:00:00+00:00"
                  }
                ]
                """);

            var store = new BenchmarkStore(tempPath);
            var legacy = store.LoadAll();
            Assert.Single(legacy);
            Assert.Equal("ok", legacy[0].Status);
            Assert.Equal(0, legacy[0].SkipPct);

            store.Add(new BenchmarkRecord(
                "moto-s416",
                "YOLOX-S 416",
                14.2,
                160,
                176,
                90.91,
                "batch · RT-skip",
                DateTimeOffset.UtcNow,
                Cam1Count: 110,
                Cam2Count: 120,
                TotalTrackIds: 210,
                PerClassAccuracyPct: 88.5,
                Mode: "video",
                DurationSec: 120,
                ProcessedFrames: 1700,
                SkippedFrames: 1900,
                SkipPct: 52.78,
                AvgInferMs: 68.4,
                TotalDetections: 8500,
                RealTimePacing: true,
                Status: "ok",
                RunId: "20261223-160000",
                FusionByClass: new Dictionary<string, int> { ["COVER_MASK"] = 16 },
                GroundTruthByClass: new Dictionary<string, int> { ["COVER_MASK"] = 16 }));

            var all = store.LoadAll();
            Assert.Equal(2, all.Count);
            Assert.Equal(52.78, all[0].SkipPct);
            Assert.Equal(16, all[0].FusionByClass?["COVER_MASK"]);

            var csv = store.ExportCsv();
            Assert.Contains("SkipPct", csv);
            Assert.Contains("YOLOX-S 416", csv);
            Assert.Contains("COVER_MASK", csv);

            store.Clear();
            Assert.Empty(store.LoadAll());
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void BenchmarkBatchRunner_PickBest_And_BuildRecord_WorkAccurately()
    {
        var entry = new ModelCatalogEntry { Id = "m1", Name = "Model 1", Path = "m1.onnx" };
        var rec1 = BenchmarkBatchRunner.BuildRecord(
            entry,
            new BenchmarkMetricsSnapshot(
                WallElapsedSec: 60,
                ConveyorElapsedSec: 60,
                ProcessedFrames: 600,
                SkippedFrames: 1200,
                AvgInferMs: 95.2,
                TotalDetections: 2000,
                Cam1Count: 70,
                Cam2Count: 75,
                FusionCount: 80,
                TotalTrackIds: 120,
                GroundTruth: 100,
                Cam1ByClass: new Dictionary<string, int> { ["A"] = 35, ["B"] = 35 },
                Cam2ByClass: new Dictionary<string, int> { ["A"] = 35, ["B"] = 40 },
                FusionByClass: new Dictionary<string, int> { ["A"] = 40, ["B"] = 40 },
                GroundTruthByClass: new Dictionary<string, int> { ["A"] = 50, ["B"] = 50 }),
            targetDurationSec: 60,
            realTimePacing: true,
            runId: "r1");

        Assert.Equal(10.0, rec1.Fps);
        Assert.Equal(66.67, rec1.SkipPct);
        Assert.Equal(80.0, rec1.AccuracyPct);
        Assert.Equal(80.0, rec1.PerClassAccuracyPct);
        Assert.True(rec1.RealTimePacing);

        var rec2 = rec1 with { ModelId = "m2", ModelName = "Model 2", PerClassAccuracyPct = 92.0, AccuracyPct = 94.0 };
        var errRec = rec1 with { ModelId = "m3", ModelName = "Model 3", Status = "error", PerClassAccuracyPct = 100.0 };

        var best = BenchmarkBatchRunner.PickBest([rec1, errRec, rec2]);
        Assert.NotNull(best);
        Assert.Equal("m2", best!.ModelId);
    }

    [Fact]
    public void BenchmarkBatchRunner_SelectModels_RespectsFilterAndDefaultAll()
    {
        var catalog = new List<ModelCatalogEntry>
        {
            new() { Id = "a", Name = "A", Path = "a.onnx" },
            new() { Id = "b", Name = "B", Path = "b.onnx" },
            new() { Id = "c", Name = "C", Path = "c.onnx" },
        };

        Assert.Equal(3, BenchmarkBatchRunner.SelectModels(catalog, null).Count);
        var filtered = BenchmarkBatchRunner.SelectModels(catalog, ["c", "a"]);
        Assert.Equal(["a", "c"], filtered.Select(m => m.Id));
    }

    [Fact]
    public void DualVideoFileSource_TryReadPairAtFrame_SkipsForwardAndWaitsWhenAhead()
    {
        var (cam1, cam2) = DualVideoFileSource.FindDefaultVideos(AppContext.BaseDirectory);
        if (cam1 is null || cam2 is null)
        {
            return;
        }

        using var src = new DualVideoFileSource(cam1, cam2);
        Assert.True(src.Open());

        // Frame 0 reads cleanly with 0 skipped.
        Assert.True(src.TryReadPairAtFrame(0, out var f1, out var f2, out var actual, out var loop, out var skipped));
        using (f1)
        using (f2)
        {
            Assert.Equal(0, actual);
            Assert.Equal(1, loop);
            Assert.Equal(0, skipped);
        }

        // Requesting frame 0 again returns false (ahead of schedule).
        Assert.False(src.TryReadPairAtFrame(0, out _, out _, out _, out _, out _));

        // Jumping to frame 10 skips frames 1..9 (9 skipped).
        Assert.True(src.TryReadPairAtFrame(10, out var f1b, out var f2b, out var actualB, out var loopB, out var skippedB));
        using (f1b)
        using (f2b)
        {
            Assert.Equal(10, actualB);
            Assert.Equal(1, loopB);
            Assert.Equal(9, skippedB);
        }

        // Jumping across the video end wraps cleanly into loop 2.
        long wrapTarget = src.TotalFrames + 3;
        Assert.True(src.TryReadPairAtFrame(wrapTarget, out var f1c, out var f2c, out var actualC, out var loopC, out var skippedC));
        using (f1c)
        using (f2c)
        {
            Assert.Equal(wrapTarget, actualC);
            Assert.Equal(2, loopC);
            Assert.Equal(wrapTarget - 11, skippedC);
        }
    }

    [Fact]
    public void GroundTruth_HandlesSkippedFrames_MatchesSequentialTotal()
    {
        var seqGt = new PaintlineGroundTruth();
        var skipGt = new PaintlineGroundTruth();

        GroundTruthSnapshot seqSnap = seqGt.Snapshot();
        GroundTruthSnapshot skipSnap = skipGt.Snapshot();

        for (long f = 0; f <= 1650; f++)
        {
            seqSnap = seqGt.UpdateForFrame(f, 30.0, 1650);
            if (f % 6 == 0 || f == 1650) // simulate ~5 FPS on 30 FPS conveyor
            {
                skipSnap = skipGt.UpdateForFrame(f, 30.0, 1650);
            }
        }

        Assert.Equal(seqSnap.GroundTruth, skipSnap.GroundTruth);
        Assert.Equal(seqSnap.Clusters, skipSnap.Clusters);
        Assert.Equal(seqSnap.ByClass.Count, skipSnap.ByClass.Count);
        foreach (var (cls, expected) in seqSnap.ByClass)
        {
            Assert.Equal(expected, skipSnap.ByClass[cls]);
        }
    }
}
