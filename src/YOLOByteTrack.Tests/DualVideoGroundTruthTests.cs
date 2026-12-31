using OpenCvSharp;
using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Tracking;

namespace YOLOByteTrack.Tests;

public sealed class DualVideoGroundTruthTests
{
    [Fact]
    public void GroundTruth_ExactOneFullLoop_Equals22ClustersTimes8PlusInitialHalf()
    {
        var gt = new PaintlineGroundTruth();
        GroundTruthSnapshot last = gt.Snapshot();

        // 30 FPS * 55s = 1650 frames per loop.
        // Ở t=0 trong scene.js, rack[11] (COVER_HANDLE_FRONT) nằm đúng vạch x=0 nên 4 linh kiện nửa sau
        // thực sự băng qua vạch ở frame 1..12 -> GT cộng thêm 4 (22*8 + 4 = 180; COVER_HANDLE_FRONT = 20).
        for (long f = 0; f <= 1650; f++)
        {
            last = gt.UpdateForFrame(f, 30.0, 1650);
        }

        Assert.Equal(22, last.Clusters);
        Assert.Equal(22 * 8 + 4, last.GroundTruth);
        Assert.Equal(11, last.ByClass.Count);
        Assert.Equal(20, last.ByClass["COVER_HANDLE_FRONT"]);
        Assert.All(
            last.ByClass.Where(kv => kv.Key != "COVER_HANDLE_FRONT"),
            kv => Assert.Equal(16, kv.Value));
    }

    [Fact]
    public void GroundTruth_AccumulatesAcrossMultipleLoops_AndResetsCleanly()
    {
        var gt = new PaintlineGroundTruth();
        GroundTruthSnapshot last = gt.Snapshot();

        for (long f = 0; f <= 3300; f++)
        {
            last = gt.UpdateForFrame(f, 30.0, 1650);
        }

        Assert.Equal(44, last.Clusters);
        Assert.Equal(44 * 8 + 4, last.GroundTruth); // +4 chỉ xảy ra duy nhất 1 lần ở khởi đầu frame 0
        Assert.Equal(3, last.LoopCount); // frame 3300 starts loop 3

        gt.Reset();
        var resetSnap = gt.Snapshot();
        Assert.Equal(0, resetSnap.GroundTruth);
        Assert.Equal(0, resetSnap.Clusters);
        Assert.Empty(resetSnap.ByClass);
    }

    [Fact]
    public void LineCounter_CountsAllFourPartsOnSameTier_AndSupportsDirectionSwitch()
    {
        var counter = new LineCounter(new CounterSettings
        {
            LineOrientation = "Vertical",
            LinePositionRatio = 0.5,
            Direction = "RightToLeft",
        });

        var tracks = new List<STrack>();
        for (int i = 0; i < 4; i++)
        {
            var t = new STrack(new Rect2f(660 + i * 20, 300, 80, 90), 0.9f, 0, "COVER_MASK");
            t.Activate(i + 1, 1);
            tracks.Add(t);
        }

        // Frame 1: all 4 tracks start right of line (x=640)
        Assert.Empty(counter.Update(tracks, 1280, 720));

        // Frame 2: all 4 move left across x=640 at different X/slightly staggered Y (same tier)
        for (int i = 0; i < 4; i++)
        {
            tracks[i].Update(new Rect2f(540 + i * 10, 260 + i * 30, 80, 90), 0.9f, 0, "COVER_MASK", 2);
        }

        var events = counter.Update(tracks, 1280, 720);
        Assert.Equal(4, events.Count);
        Assert.Equal(4, counter.TotalCount);

        counter.SetDirection("LeftToRight");
        Assert.Equal("LeftToRight", counter.Direction);
    }

    [Fact]
    public void LineCounter_TightSameTierYSpacing_DoesNotDropValidParts_AndUsesVotedClass()
    {
        var counter = new LineCounter(new CounterSettings
        {
            LineOrientation = "Vertical",
            LinePositionRatio = 0.5,
            Direction = "RightToLeft",
        });

        // Mô phỏng lỗi thực tế của Cam 1 cũ: 4 linh kiện cùng tầng trên nằm trong dải Y = 212..221 (cách nhau chỉ 3-9px).
        float[] ys = [212f, 215f, 218f, 221f];
        var tracks = new List<STrack>();
        for (int i = 0; i < 4; i++)
        {
            var t = new STrack(new Rect2f(660 + i * 5, ys[i], 40, 70), 0.92f, 1, "OVER_HEAD_LIGHT");
            t.Activate(i + 1, 1);
            // Xác nhận 3 frame liên tiếp là OVER_HEAD_LIGHT
            t.Update(new Rect2f(655 + i * 5, ys[i], 40, 70), 0.91f, 1, "OVER_HEAD_LIGHT", 2);
            t.Update(new Rect2f(648 + i * 5, ys[i], 40, 70), 0.90f, 1, "OVER_HEAD_LIGHT", 3);
            tracks.Add(t);
        }

        Assert.Empty(counter.Update(tracks, 1280, 720, frameIdx: 3, videoFps: 30.0));

        // Frame 4: cả 4 linh kiện cùng băng qua x=640; giả sử linh kiện #0 nhấp nháy nhầm sang lớp khác đúng 1 frame cắt vạch!
        for (int i = 0; i < 4; i++)
        {
            int clsId = i == 0 ? 0 : 1;
            string clsName = i == 0 ? "COVER_HANDLE_FRONT" : "OVER_HEAD_LIGHT";
            tracks[i].Update(new Rect2f(600 + i * 5, ys[i], 40, 70), i == 0 ? 0.55f : 0.92f, clsId, clsName, 4);
        }

        var events = counter.Update(tracks, 1280, 720, frameIdx: 4, videoFps: 30.0);
        Assert.Equal(4, events.Count);
        Assert.Equal(4, counter.TotalCount);
        Assert.Equal(4, counter.CountsByClass["OVER_HEAD_LIGHT"]);
    }

    [Fact]
    public void DualCamFusionCounter_MaxPerTier_PreventsDoubleCountingAndMajorityVotesClass()
    {
        var fusion = new DualCamFusionCounter(clusterWindowFrames: 38, useConsensus: false);

        // Cluster 1: Cam 1 sees 3 upper + 2 lower (misclassifies 1 as wrong class)
        fusion.AddEvent(1, 100, 0.25f, "COVER_MASK");
        fusion.AddEvent(1, 104, 0.28f, "COVER_MASK");
        fusion.AddEvent(1, 108, 0.30f, "COVER_BODY_RH");
        fusion.AddEvent(1, 102, 0.72f, "COVER_MASK");
        fusion.AddEvent(1, 106, 0.76f, "COVER_MASK");

        // Cam 2 (opposite) sees 4 upper + 4 lower (all COVER_MASK)
        for (int i = 0; i < 4; i++)
        {
            fusion.AddEvent(2, 101 + i * 3, 0.26f, "COVER_MASK");
            fusion.AddEvent(2, 102 + i * 3, 0.74f, "COVER_MASK");
        }

        fusion.Flush();
        var snap = fusion.Snapshot();
        Assert.Equal(5, snap.Cam1Total);
        Assert.Equal(8, snap.Cam2Total);
        Assert.Equal(8, snap.FusionTotal); // max(3,4) + max(2,4) = 8 (no double count!)
        Assert.Equal(1, snap.ClustersFused);
        Assert.Equal(8, snap.FusionByClass["COVER_MASK"]);
    }

    [Fact]
    public void DualCamFusionCounter_ComputeWindowForVideo_ScalesWithVideoDuration()
    {
        Assert.Equal((52, 24), DualCamFusionCounter.ComputeWindowForVideo(1650, 22));
        Assert.Equal((1387, 640), DualCamFusionCounter.ComputeWindowForVideo(44000, 22));
        Assert.Equal(
            (DualCamFusionCounter.DefaultClusterWindowFrames, DualCamFusionCounter.DefaultIdleGapFrames),
            DualCamFusionCounter.ComputeWindowForVideo(0, 22));
        Assert.Equal(
            (DualCamFusionCounter.DefaultClusterWindowFrames, DualCamFusionCounter.DefaultIdleGapFrames),
            DualCamFusionCounter.ComputeWindowForVideo(1650, 0));
    }

    [Fact]
    public void DualCamFusionCounter_SlowVideo_WithIntraClusterGapsAndCamDrift_FusesToExactEight()
    {
        // Mô phỏng paint_conveyor_real (44000 frame / 22 chùm @ 30fps):
        // 1 chùm kéo dài ~19.3s (~580 frames), khoảng nghỉ giữa các hàng trong cùng chùm ~6s (180 frames),
        // và 1 mảng bị Cam 2 đếm trễ hơn Cam 1 đúng 1.8s (54 frames).
        var (win, idle) = DualCamFusionCounter.ComputeWindowForVideo(44000, 22);
        var fusion = new DualCamFusionCounter(win, idle);

        long[] rowFrames = [1000, 1180, 1360, 1540];
        for (int r = 0; r < rowFrames.Length; r++)
        {
            long f = rowFrames[r];
            fusion.AddEvent(1, f, 0.30f, "COVER_BODY_RH");
            fusion.AddEvent(1, f, 0.70f, "COVER_BODY_RH");

            long cam2Offset = r == 1 ? 54 : 0; // lệch 1.8s vượt quá ngưỡng 24/52 cũ
            fusion.AddEvent(2, f + cam2Offset, 0.30f, "COVER_BODY_RH");
            fusion.AddEvent(2, f + cam2Offset, 0.70f, "COVER_BODY_RH");
        }

        // Sau khi chùm kết thúc xa (> idleGap), đóng chùm tự động
        fusion.AdvanceFrame(2500);

        var snap = fusion.Snapshot();
        Assert.Equal(8, snap.Cam1Total);
        Assert.Equal(8, snap.Cam2Total);
        Assert.Equal(8, snap.FusionTotal); // KHÔNG bị xé thành 2 cửa sổ cộng dư thành 9 hoặc 10
        Assert.Equal(1, snap.ClustersFused);
        Assert.Equal(8, snap.FusionByClass["COVER_BODY_RH"]);

        // Đối chiếu ngược: với cửa sổ cố định cũ (52, 24), chính kịch bản này bị xé và đếm dư!
        var legacy = new DualCamFusionCounter(52, 24);
        for (int r = 0; r < rowFrames.Length; r++)
        {
            long f = rowFrames[r];
            legacy.AddEvent(1, f, 0.30f, "COVER_BODY_RH");
            legacy.AddEvent(1, f, 0.70f, "COVER_BODY_RH");

            long cam2Offset = r == 1 ? 54 : 0;
            legacy.AddEvent(2, f + cam2Offset, 0.30f, "COVER_BODY_RH");
            legacy.AddEvent(2, f + cam2Offset, 0.70f, "COVER_BODY_RH");
        }
        legacy.Flush();
        Assert.True(legacy.Snapshot().FusionTotal > 8);
    }

    [Fact]
    public void DualCamFusionCounter_ClusterCommitted_FlagsMismatchesAccurately()
    {
        var fusion = new DualCamFusionCounter(52, 24, useConsensus: false);
        var committed = new List<FusionClusterEvent>();
        fusion.ClusterCommitted += ev => committed.Add(ev);

        // Chùm 1: cân bằng (C1 = C2 mỗi tầng)
        fusion.AddEvent(1, 100, 0.25f, "COVER_MASK");
        fusion.AddEvent(2, 101, 0.25f, "COVER_MASK");
        fusion.AddEvent(1, 102, 0.75f, "COVER_MASK");
        fusion.AddEvent(2, 103, 0.75f, "COVER_MASK");

        // Chùm 2: lệch tầng Upper (C1=2, C2=1)
        fusion.AddEvent(1, 300, 0.25f, "COVER_BODY_RH");
        fusion.AddEvent(1, 301, 0.28f, "COVER_BODY_RH");
        fusion.AddEvent(2, 301, 0.26f, "COVER_BODY_RH");
        fusion.AddEvent(1, 302, 0.75f, "COVER_BODY_RH");
        fusion.AddEvent(2, 302, 0.75f, "COVER_BODY_RH");
        fusion.Flush();

        Assert.Equal(2, committed.Count);
        Assert.False(committed[0].HasMismatch);
        Assert.Equal(2, committed[0].FusedCount);
        Assert.True(committed[1].HasMismatch);
        Assert.Equal(300, committed[1].StartFrame);
        Assert.Equal(302, committed[1].EndFrame);
        Assert.Equal(2, committed[1].UpperCam1);
        Assert.Equal(1, committed[1].UpperCam2);
        Assert.Equal(3, committed[1].FusedCount);
        Assert.Equal("COVER_BODY_RH", committed[1].WinningClass);
    }

    [Fact]
    public void DualCamFusionCounter_ConsensusMode_RejectsSingleCamDuplicateAndGhost_WithFallback()
    {
        var fusion = new DualCamFusionCounter(clusterWindowFrames: 52, idleGapFrames: 24, useConsensus: true);

        // Chùm 1 (giống COVER_FRONT_SHIELD irregular): Cam 1 đếm đúng 1u+1l, Cam 2 đếm thừa duplicate 2u+1l -> min = 1+1 = 2
        fusion.AddEvent(1, 100, 0.72f, "COVER_FRONT_SHIELD");
        fusion.AddEvent(1, 103, 0.30f, "COVER_FRONT_SHIELD");
        fusion.AddEvent(2, 100, 0.74f, "COVER_FRONT_SHIELD");
        fusion.AddEvent(2, 101, 0.28f, "COVER_FRONT_SHIELD"); // duplicate track
        fusion.AddEvent(2, 104, 0.28f, "COVER_FRONT_SHIELD");

        // Chùm 2 (giống COVER_SIDE_UPR_RH irregular): Cam 1 thừa ghost 4u+4l, Cam 2 đúng 3u+4l -> min = 3+4 = 7
        fusion.AddEvent(1, 300, 0.32f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(1, 304, 0.28f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(1, 308, 0.33f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(1, 312, 0.30f, "COVER_SIDE_UPR_RH"); // ghost
        fusion.AddEvent(1, 300, 0.73f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(1, 304, 0.64f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(1, 308, 0.75f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(1, 312, 0.66f, "COVER_SIDE_UPR_RH");

        fusion.AddEvent(2, 300, 0.29f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(2, 304, 0.33f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(2, 308, 0.28f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(2, 300, 0.67f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(2, 304, 0.75f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(2, 308, 0.64f, "COVER_SIDE_UPR_RH");
        fusion.AddEvent(2, 312, 0.73f, "COVER_SIDE_UPR_RH");

        // Chùm 3 (1 cam mất tín hiệu hoàn toàn): chỉ Cam 1 thấy 2u+1l -> fallback sang Cam 1 = 3
        fusion.AddEvent(1, 500, 0.30f, "COVER_MASK");
        fusion.AddEvent(1, 504, 0.32f, "COVER_MASK");
        fusion.AddEvent(1, 502, 0.70f, "COVER_MASK");

        fusion.Flush();
        var snap = fusion.Snapshot();
        Assert.Equal(3, snap.ClustersFused);
        Assert.Equal(2, snap.FusionByClass["COVER_FRONT_SHIELD"]);
        Assert.Equal(7, snap.FusionByClass["COVER_SIDE_UPR_RH"]);
        Assert.Equal(3, snap.FusionByClass["COVER_MASK"]);
        Assert.Equal(12, snap.FusionTotal);
    }

    [Fact]
    public void ByteTracker_Reset_And_ClassAwareCenterDistance()
    {
        var tracker = new ByteTracker(new TrackerSettings
        {
            HighThreshold = 0.5f,
            LowThreshold = 0.1f,
            MatchThreshold = 0.8f,
            MaxTimeLost = 10,
        });

        // Frame 1: class 0 at (100,100)
        var t1 = tracker.Update([new YOLOByteTrack.App.Detection.DetectionResult(new Rect2f(100, 100, 80, 80), 0.9f, 0, "A")]);
        Assert.Single(t1);
        Assert.Equal(1, tracker.TotalIdsCreated);

        // Frame 2: different class 1 nearby (no IoU overlap) must NOT reuse TrackId #1
        var t2 = tracker.Update([new YOLOByteTrack.App.Detection.DetectionResult(new Rect2f(185, 100, 80, 80), 0.9f, 1, "B")]);
        Assert.Single(t2);
        Assert.Equal(2, t2[0].TrackId);
        Assert.Equal(2, tracker.TotalIdsCreated);

        tracker.Reset();
        Assert.Equal(0, tracker.TotalIdsCreated);
    }

    [Fact]
    public void ByteTracker_FrameStepPrediction_MaintainsTrackIdUnderRtSkip()
    {
        var tracker = new ByteTracker(new TrackerSettings
        {
            HighThreshold = 0.5f,
            LowThreshold = 0.1f,
            MatchThreshold = 0.8f,
            MaxTimeLost = 30,
        });

        // 3 frame liên tiếp chạy sang phải 12 px/frame (vật nhỏ rộng 30px)
        var t1 = tracker.Update([new YOLOByteTrack.App.Detection.DetectionResult(new Rect2f(100, 200, 30, 60), 0.9f, 1, "OVER_HEAD_LIGHT")], frameStep: 1);
        var t2 = tracker.Update([new YOLOByteTrack.App.Detection.DetectionResult(new Rect2f(112, 200, 30, 60), 0.9f, 1, "OVER_HEAD_LIGHT")], frameStep: 1);
        var t3 = tracker.Update([new YOLOByteTrack.App.Detection.DetectionResult(new Rect2f(124, 200, 30, 60), 0.9f, 1, "OVER_HEAD_LIGHT")], frameStep: 1);
        Assert.Equal(t1[0].TrackId, t3[0].TrackId);

        // Giả lập RT-skip nhảy 4 frame (124 -> 172, vượt quá chiều rộng box 30px!)
        var tSkip = tracker.Update([new YOLOByteTrack.App.Detection.DetectionResult(new Rect2f(172, 200, 30, 60), 0.9f, 1, "OVER_HEAD_LIGHT")], frameStep: 4);
        Assert.Equal(t1[0].TrackId, tSkip[0].TrackId);
        Assert.Equal(1, tracker.TotalIdsCreated);
    }

    [Fact]
    public void PicoDetDetector_AutoFormat_DetectsObjectsOnBalancedValImage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "models")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var onnxPath = Path.Combine(dir!.FullName, "models", "picodet_s_416_2cam.onnx");
        var valDir = Path.Combine(dir.FullName, "data", "dataset_paintline_2cam_balanced", "images", "val");
        if (!File.Exists(onnxPath) || !Directory.Exists(valDir))
            return;

        var imgPath = Directory.GetFiles(valDir, "*.jpg").OrderBy(p => p).First();
        using var frame = Cv2.ImRead(imgPath);
        Assert.False(frame.Empty());

        using var detector = new YOLOByteTrack.App.Detection.YoloOnnxDetector(new ModelSettings
        {
            OnnxPath = onnxPath,
            Format = "auto",
            InputSize = 416,
            ConfidenceThreshold = 0.3f,
            IouThreshold = 0.45f,
            UseGpu = false,
            OpenVinoDevice = string.Empty,
        });

        Assert.Equal("picodet", detector.FormatName);
        var dets = detector.Detect(frame);
        Assert.NotEmpty(dets);
        Assert.All(dets, d =>
        {
            Assert.True(d.Confidence >= 0.3f);
            Assert.InRange(d.BoundingBox.X, 0, frame.Width);
            Assert.InRange(d.BoundingBox.Y, 0, frame.Height);
            Assert.True(d.BoundingBox.Width > 5 && d.BoundingBox.Height > 5);
        });
    }

    [Theory]
    [InlineData("dfine_n_20e.onnx", "dfine", 640)]
    [InlineData("dfine_s_20e.onnx", "dfine", 640)]
    [InlineData("rfdetr_nano_20e.onnx", "rfdetr", 384)]
    [InlineData("rfdetr_small_20e.onnx", "rfdetr", 512)]
    public void DetrDetectors_AutoFormat_DetectObjectsOnBalancedValImage(string fileName, string expectedFormat, int expectedInput)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "models")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var onnxPath = Path.Combine(dir!.FullName, "models", "bench_20e", fileName);
        var valDir = Path.Combine(dir.FullName, "data", "dataset_paintline_2cam_balanced", "images", "val");
        if (!File.Exists(onnxPath) || !Directory.Exists(valDir))
            return;

        var imgPath = Directory.GetFiles(valDir, "*.jpg").OrderBy(p => p).First();
        using var frame = Cv2.ImRead(imgPath);
        Assert.False(frame.Empty());

        using var detector = new YOLOByteTrack.App.Detection.YoloOnnxDetector(new ModelSettings
        {
            OnnxPath = onnxPath,
            Format = "auto",
            InputSize = expectedInput,
            ConfidenceThreshold = 0.35f,
            IouThreshold = 0.45f,
            UseGpu = false,
            OpenVinoDevice = string.Empty,
        });

        Assert.Equal(expectedFormat, detector.FormatName);
        var dets = detector.Detect(frame);
        Assert.NotEmpty(dets);
        Assert.All(dets, d =>
        {
            Assert.True(d.Confidence >= 0.35f);
            Assert.InRange(d.BoundingBox.X, 0, frame.Width);
            Assert.InRange(d.BoundingBox.Y, 0, frame.Height);
            Assert.True(d.BoundingBox.Width > 5 && d.BoundingBox.Height > 5);
        });
    }
}
