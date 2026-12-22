using OpenCvSharp;
using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Detection;
using YOLOByteTrack.App.Tracking;
using YOLOByteTrack.App.Visualization;

namespace YOLOByteTrack.Tests;

public sealed class DemoControlsTests
{
    [Fact]
    public void RuntimeSettings_Apply_PartialUpdate_ClampsAndKeepsOthers_ThenReset()
    {
        var runtime = new RuntimeSettings(
            new ModelSettings { ConfidenceThreshold = 0.45f, IouThreshold = 0.4f },
            new TrailSettings { Enabled = true, MaxPoints = 60 });
        runtime.ShowFiltered = false;

        var next = runtime.Apply(new RuntimeConfigUpdate(
            ConfidenceThreshold: 5f,
            TrailLength: 1,
            ShowFiltered: true,
            TrailsEnabled: false));

        Assert.Equal(RuntimeSettings.MaxConfidence, next.ConfidenceThreshold);
        Assert.Equal(0.4f, next.IouThreshold);
        Assert.Equal(RuntimeSettings.MinTrailLength, next.TrailLength);
        Assert.True(next.ShowFiltered);
        Assert.False(next.TrailsEnabled);
        Assert.True(next.ShowBoxes);

        var reset = runtime.Reset();
        Assert.Equal(0.45f, reset.ConfidenceThreshold);
        Assert.Equal(0.4f, reset.IouThreshold);
        Assert.Equal(60, reset.TrailLength);
        Assert.True(reset.TrailsEnabled);
        Assert.False(reset.ShowFiltered);
    }

    [Fact]
    public void TrailStore_MaxPoints_CanBeChangedAtRuntime_AndTrimsExistingTrail()
    {
        var store = new TrackTrailStore(new TrailSettings { MaxPoints = 10, KeepLostFrames = 30 });
        var track = new STrack(new Rect2f(0, 0, 40, 40), 0.9f, 0, "product");
        track.Activate(1, 1);

        store.Update([track]); // tâm (20, 20)
        for (int i = 1; i <= 5; i++)
        {
            track.Update(new Rect2f(i * 10, 0, 40, 40), 0.9f, 0, "product", i + 1);
            store.Update([track]);
        }

        Assert.Equal(6, Assert.Single(store.Snapshot()).Points.Count);

        store.MaxPoints = 3;
        var trail = Assert.Single(store.Snapshot());
        Assert.Equal(3, trail.Points.Count);
        Assert.Equal(70, trail.Points[^1].X, 3); // vẫn giữ các điểm mới nhất
        Assert.Equal(50, trail.Points[0].X, 3);
    }

    [Fact]
    public void FrameRenderer_Respects_ShowBoxes_And_ShowFiltered()
    {
        var track = new STrack(new Rect2f(100, 100, 40, 40), 0.9f, 0, "product");
        track.Activate(1, 1);
        var counter = new LineCounter(new CounterSettings { LinePositionRatio = 0.95 });
        var counterSettings = new CounterSettings { LinePositionRatio = 0.95 };
        var trailSettings = new TrailSettings { Enabled = false };
        var filtered = new[] { new DetectionResult(new Rect2f(30, 30, 30, 30), 0.5f, 0, "product") };

        using var noBoxes = new Mat(240, 320, MatType.CV_8UC3, new Scalar(0, 0, 0));
        FrameRenderer.Draw(noBoxes, [track], counter, counterSettings, 10, null, trailSettings, new RenderOptions
        {
            ShowBoxes = false,
            ShowLine = false,
            ShowHud = false,
            ShowFiltered = false,
            FilteredDetections = filtered,
        });
        Assert.Equal(0, noBoxes.At<Vec3b>(120, 100).Item1);

        using var boxes = new Mat(240, 320, MatType.CV_8UC3, new Scalar(0, 0, 0));
        FrameRenderer.Draw(boxes, [track], counter, counterSettings, 10, null, trailSettings, new RenderOptions
        {
            ShowBoxes = true,
            ShowLine = false,
            ShowHud = false,
        });
        Assert.True(boxes.At<Vec3b>(120, 100).Item1 > 0);

        using var withFiltered = new Mat(240, 320, MatType.CV_8UC3, new Scalar(0, 0, 0));
        FrameRenderer.Draw(withFiltered, [track], counter, counterSettings, 10, null, trailSettings, new RenderOptions
        {
            ShowBoxes = false,
            ShowLine = false,
            ShowHud = false,
            ShowFiltered = true,
            FilteredDetections = filtered,
        });
        bool foundOrange = false;
        for (int y = 30; y <= 60 && !foundOrange; y++)
        {
            for (int x = 28; x <= 33; x++)
            {
                var p = withFiltered.At<Vec3b>(y, x);
                if (p.Item2 > 60 && p.Item1 > 40)
                {
                    foundOrange = true;
                    break;
                }
            }
        }

        Assert.True(foundOrange, "Box bị lọc phải được vẽ màu cam khi bật ShowFiltered.");
    }
}
