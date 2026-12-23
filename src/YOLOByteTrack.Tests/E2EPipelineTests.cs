using OpenCvSharp;
using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.Tracking;
using YOLOByteTrack.App.VideoSources;

namespace YOLOByteTrack.Tests;

public sealed class E2EPipelineTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "models")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Không tìm thấy thư mục gốc YOLOByteTrack.");
    }

    private static string CreateTempConveyorVideo(string path, int frameCount = 20, int width = 640, int height = 480)
    {
        using var writer = new VideoWriter(path, FourCC.MP4V, 15, new Size(width, height));
        Assert.True(writer.IsOpened(), "Không thể khởi tạo VideoWriter để tạo video test.");

        for (int i = 0; i < frameCount; i++)
        {
            using var frame = new Mat(height, width, MatType.CV_8UC3, new Scalar(40, 40, 40));
            int x = 50 + i * 25;
            Cv2.Rectangle(frame, new Rect(x, 180, 80, 100), new Scalar(0, 200, 255), -1);
            writer.Write(frame);
        }

        return path;
    }

    [Fact]
    public void VideoSourceFactory_Should_Read_And_Loop_VideoFile()
    {
        string tempVideo = Path.Combine(Path.GetTempPath(), $"conveyor_test_{Guid.NewGuid():N}.mp4");
        try
        {
            CreateTempConveyorVideo(tempVideo, frameCount: 5);

            var settings = new VideoSourceSettings
            {
                Type = "VideoFile",
                FilePath = tempVideo,
                LoopVideo = true
            };

            using var source = VideoSourceFactory.Create(settings);
            Assert.True(source.Open(), "VideoFileSource phải mở được file test.");
            Assert.True(source.IsOpened);

            // Đọc 8 frame (vượt quá 5 frame gốc để kiểm tra tính năng LoopVideo)
            for (int i = 0; i < 8; i++)
            {
                Assert.True(source.TryReadFrame(out var frame), $"Phải đọc được frame thứ {i}.");
                using (frame)
                {
                    Assert.False(frame.Empty());
                    Assert.Equal(640, frame.Width);
                    Assert.Equal(480, frame.Height);
                }
            }
        }
        finally
        {
            if (File.Exists(tempVideo))
            {
                File.Delete(tempVideo);
            }
        }
    }

    [Fact]
    public void ByteTracker_And_LineCounter_Should_Count_Moving_Products_Once_In_Direction()
    {
        string tempCsv = Path.Combine(Path.GetTempPath(), $"counts_test_{Guid.NewGuid():N}.csv");
        try
        {
            var tracker = new ByteTracker(new TrackerSettings
            {
                HighThreshold = 0.5f,
                LowThreshold = 0.1f,
                MatchThreshold = 0.8f,
                MaxTimeLost = 10
            });

            var counter = new LineCounter(new CounterSettings
            {
                LineOrientation = "Vertical",
                LinePositionRatio = 0.5, // x = 320 trên khung 640x480
                Direction = "LeftToRight",
                LogCsvPath = tempCsv
            });

            var logger = new ProductLogService(tempCsv);

            // Giả lập 15 frame:
            // - Sản phẩm A đi từ trái sang phải (x: 160 -> 440) => ĐƯỢC ĐẾM 1 LẦN
            // - Sản phẩm B đi từ trái sang phải (x: 180 -> 460) => ĐƯỢC ĐẾM 1 LẦN
            // - Sản phẩm C đi ngược chiều từ phải sang trái (x: 450 -> 170) => KHÔNG ĐẾM
            for (int frameIdx = 0; frameIdx < 15; frameIdx++)
            {
                float ax = 160 + frameIdx * 20;
                float bx = 180 + frameIdx * 20;
                float cx = 450 - frameIdx * 20;

                var detections = new List<DetectionResult>
                {
                    new(new Rect2f(ax, 100, 60, 60), 0.92f, 0, "product"),
                    new(new Rect2f(bx, 250, 60, 60), 0.88f, 0, "product"),
                    new(new Rect2f(cx, 360, 60, 60), 0.90f, 0, "product")
                };

                var tracks = tracker.Update(detections);
                var events = counter.Update(tracks, 640, 480);
                if (events.Count > 0)
                {
                    logger.LogEvents(events);
                }
            }

            Assert.Equal(2, counter.TotalCount);
            Assert.Equal(2, counter.CountsByClass["product"]);

            var csvLines = File.ReadAllLines(tempCsv);
            Assert.Equal(3, csvLines.Length); // 1 header + 2 count events
        }
        finally
        {
            if (File.Exists(tempCsv))
            {
                File.Delete(tempCsv);
            }
        }
    }

    private static readonly string[] MotoClassNames =
    [
        "COVER_HANDLE_FRONT", "OVER_HEAD_LIGHT", "COVER_MASK", "COVER_FRONT_SHIELD", "FENDER_FRONT",
        "COVER_SIDE_UPR_LH", "COVER_SIDE_UPR_RH", "COVER_BODY_LH", "COVER_BODY_RH", "COVER_CENTER", "COVER_TAIL_LIGHT"
    ];

    [Fact]
    public void FullPipeline_VideoFile_OnnxInference_ByteTrack_LineCounter_Should_RunEndToEnd()
    {
        string repoRoot = FindRepoRoot();
        string onnxPath = Path.Combine(repoRoot, "models", "yoloSmoto.onnx");
        Assert.True(File.Exists(onnxPath), $"Cần có model ONNX tại '{onnxPath}' để chạy E2E test.");

        string tempVideo = Path.Combine(Path.GetTempPath(), $"e2e_video_{Guid.NewGuid():N}.mp4");
        string tempCsv = Path.Combine(Path.GetTempPath(), $"e2e_counts_{Guid.NewGuid():N}.csv");

        try
        {
            CreateTempConveyorVideo(tempVideo, frameCount: 10);

            using var videoSource = VideoSourceFactory.Create(new VideoSourceSettings
            {
                Type = "VideoFile",
                FilePath = tempVideo,
                LoopVideo = false
            });
            Assert.True(videoSource.Open());

            using var detector = new YoloOnnxDetector(new ModelSettings
            {
                OnnxPath = onnxPath,
                InputSize = 640,
                ConfidenceThreshold = 0.25f,
                IouThreshold = 0.45f,
                UseGpu = false,
                ClassNames = MotoClassNames
            });

            var tracker = new ByteTracker(new TrackerSettings());
            var counter = new LineCounter(new CounterSettings
            {
                LineOrientation = "Vertical",
                LinePositionRatio = 0.5,
                Direction = "LeftToRight",
                LogCsvPath = tempCsv
            });
            var logger = new ProductLogService(tempCsv);

            int processedFrames = 0;
            while (videoSource.TryReadFrame(out var frame))
            {
                using (frame)
                {
                    var detections = detector.Detect(frame);
                    var tracks = tracker.Update(detections);
                    var events = counter.Update(tracks, frame.Width, frame.Height);
                    if (events.Count > 0)
                    {
                        logger.LogEvents(events);
                    }
                    processedFrames++;
                }
            }

            Assert.Equal(10, processedFrames);
            Assert.True(File.Exists(tempCsv));
        }
        finally
        {
            if (File.Exists(tempVideo))
            {
                File.Delete(tempVideo);
            }
            if (File.Exists(tempCsv))
            {
                File.Delete(tempCsv);
            }
        }
    }

    [Fact]
    public void YoloxDetector_AutoFormat_Should_Load_Base_YoloxS_On_PaintLineVideo()
    {
        string repoRoot = FindRepoRoot();
        string onnxPath = Path.Combine(repoRoot, "models", "yolox_s.onnx");
        string videoPath = Path.Combine(repoRoot, "data", "paint_conveyor.mp4");
        if (!File.Exists(onnxPath) || !File.Exists(videoPath))
        {
            return;
        }

        using var videoSource = VideoSourceFactory.Create(new VideoSourceSettings
        {
            Type = "VideoFile",
            FilePath = videoPath,
            LoopVideo = false
        });
        Assert.True(videoSource.Open());

        Mat? frame = null;
        for (int i = 0; i <= 30; i++)
        {
            frame?.Dispose();
            Assert.True(videoSource.TryReadFrame(out frame), $"Phải đọc được frame {i}.");
        }

        using var frame30 = frame!;

        using var detector = new YoloOnnxDetector(new ModelSettings
        {
            OnnxPath = onnxPath,
            ConfidenceThreshold = 0.3f,
            IouThreshold = 0.45f,
            UseGpu = false,
            Format = "auto",
            ClassNames = MotoClassNames
        });

        Assert.Equal("yolox", detector.FormatName);
        var detections = detector.Detect(frame30);
        Assert.NotNull(detections);
    }

    [Fact]
    public void YoloxMotoDetector_Should_Detect_Part_On_Frame30()
    {
        string repoRoot = FindRepoRoot();
        string onnxPath = Path.Combine(repoRoot, "models", "yoloSmoto.onnx");
        string videoPath = Path.Combine(repoRoot, "data", "paint_conveyor.mp4");
        if (!File.Exists(onnxPath) || !File.Exists(videoPath))
        {
            return;
        }

        using var videoSource = VideoSourceFactory.Create(new VideoSourceSettings
        {
            Type = "VideoFile",
            FilePath = videoPath,
            LoopVideo = false
        });
        Assert.True(videoSource.Open());

        Mat? frame = null;
        for (int i = 0; i <= 30; i++)
        {
            frame?.Dispose();
            Assert.True(videoSource.TryReadFrame(out frame), $"Phải đọc được frame {i}.");
        }

        using var frame30 = frame!;
        using var detector = new YoloOnnxDetector(new ModelSettings
        {
            OnnxPath = onnxPath,
            ConfidenceThreshold = 0.3f,
            IouThreshold = 0.45f,
            UseGpu = false,
            Format = "auto",
            ClassNames = MotoClassNames
        });

        Assert.Equal("yolox", detector.FormatName);
        Assert.Equal(640, detector.InputSize);
        var detections = detector.Detect(frame30);
        Assert.NotEmpty(detections);
        Assert.Contains(detections, d => d.ClassId >= 0 && d.ClassId < MotoClassNames.Length && d.Confidence >= 0.3f);
    }

    [Fact]
    public void ConveyorDetector_Should_Not_Emit_OutOfFrame_Letterbox_Boxes()
    {
        string repoRoot = FindRepoRoot();
        string onnxPath = Path.Combine(repoRoot, "models", "yoloSmoto.onnx");
        string videoPath = Path.Combine(repoRoot, "data", "paint_conveyor.mp4");
        if (!File.Exists(onnxPath) || !File.Exists(videoPath))
        {
            return;
        }

        using var videoSource = VideoSourceFactory.Create(new VideoSourceSettings
        {
            Type = "VideoFile",
            FilePath = videoPath,
            LoopVideo = false
        });
        Assert.True(videoSource.Open());

        using var detector = new YoloOnnxDetector(new ModelSettings
        {
            OnnxPath = onnxPath,
            ConfidenceThreshold = 0.3f,
            IouThreshold = 0.45f,
            UseGpu = false,
            ClassNames = MotoClassNames,
            MinAspectRatio = 0.0f,
            MaxAreaRatio = 0.2f,
            ContainmentSuppressionRatio = 0.85f,
            ContainmentMinGrowth = 1.5f
        });

        for (int i = 0; i < 15; i++)
        {
            Assert.True(videoSource.TryReadFrame(out var frame));
            using (frame)
            {
                var detections = detector.Detect(frame);
                Assert.DoesNotContain(detections, d => d.BoundingBox.Y < 50 && d.BoundingBox.X > frame.Width * 0.5f);
            }
        }
    }
}
