using OpenCvSharp;
using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Counting;
using YOLOByteTrack.App.Tracking;
using YOLOByteTrack.App.Visualization;

namespace YOLOByteTrack.Tests;

public sealed class TrailTests
{
    private static STrack CreateTrack(int trackId, Rect2f box)
    {
        var track = new STrack(box, 0.9f, 0, "product");
        track.Activate(trackId, 1);
        return track;
    }

    [Fact]
    public void TrailStore_Records_Centers_And_Accumulates_Distance()
    {
        var store = new TrackTrailStore(new TrailSettings { MaxPoints = 60, KeepLostFrames = 30 });
        var track = CreateTrack(1, new Rect2f(0, 0, 40, 40)); // tâm (20, 20)

        store.Update([track]);
        track.Update(new Rect2f(30, 0, 40, 40), 0.9f, 0, "product", 2);  // tâm (50, 20): +30px
        store.Update([track]);
        track.Update(new Rect2f(30, 40, 40, 40), 0.9f, 0, "product", 3); // tâm (50, 60): +40px
        store.Update([track]);

        var trail = Assert.Single(store.Snapshot());
        Assert.Equal(1, trail.TrackId);
        Assert.Equal("product", trail.ClassName);
        Assert.Equal(3, trail.Points.Count);
        Assert.Equal(70, trail.Distance, 3);
        Assert.Equal(20, trail.Points[0].X, 3);
        Assert.Equal(60, trail.Points[^1].Y, 3);
    }

    [Fact]
    public void TrailStore_Ignores_Duplicate_Positions_And_Trims_To_MaxPoints()
    {
        var store = new TrackTrailStore(new TrailSettings { MaxPoints = 3, KeepLostFrames = 30 });
        var track = CreateTrack(2, new Rect2f(0, 0, 40, 40));

        store.Update([track]);
        store.Update([track]); // tâm không đổi => không thêm điểm, không cộng quãng đường
        var first = Assert.Single(store.Snapshot());
        Assert.Single(first.Points);
        Assert.Equal(0, first.Distance, 3);

        // 5 bước, mỗi bước 10px => tổng 50px nhưng chỉ giữ 3 điểm gần nhất
        for (int i = 1; i <= 5; i++)
        {
            track.Update(new Rect2f(i * 10, 0, 40, 40), 0.9f, 0, "product", i + 1);
            store.Update([track]);
        }

        var trail = Assert.Single(store.Snapshot());
        Assert.Equal(3, trail.Points.Count);
        Assert.Equal(50, trail.Distance, 3);
        Assert.Equal(50, trail.Points[0].X, 3);
        Assert.Equal(70, trail.Points[^1].X, 3);
    }

    [Fact]
    public void TrailStore_Removes_Stale_Trails_After_KeepLostFrames()
    {
        var store = new TrackTrailStore(new TrailSettings { MaxPoints = 10, KeepLostFrames = 2 });
        var track = CreateTrack(1, new Rect2f(0, 0, 40, 40));

        store.Update([track]); // frame 1
        store.Update([]);      // frame 2
        store.Update([]);      // frame 3: 3 - 1 = 2 <= 2 => còn giữ
        Assert.Single(store.Snapshot());

        store.Update([]);      // frame 4: 4 - 1 = 3 > 2 => xoá
        Assert.Empty(store.Snapshot());
    }

    [Fact]
    public void FrameRenderer_Draws_Trail_Pixels_Only_When_Enabled()
    {
        var trailSettings = new TrailSettings { Enabled = true, MaxPoints = 60, Thickness = 2, ShowDistance = true };
        var store = new TrackTrailStore(trailSettings);
        var track = CreateTrack(1, new Rect2f(20, 130, 40, 40)); // tâm (40, 150)
        store.Update([track]);
        track.Update(new Rect2f(120, 130, 40, 40), 0.9f, 0, "product", 2); // tâm (140, 150)
        store.Update([track]);

        var counter = new LineCounter(new CounterSettings { LinePositionRatio = 0.95 });
        var counterSettings = new CounterSettings { LinePositionRatio = 0.95 };

        using var withTrail = new Mat(240, 320, MatType.CV_8UC3, new Scalar(0, 0, 0));
        FrameRenderer.Draw(withTrail, [track], counter, counterSettings, 10, store, trailSettings);
        var pixel = withTrail.At<Vec3b>(150, 80);
        Assert.True(pixel.Item0 > 0 || pixel.Item1 > 0 || pixel.Item2 > 0, "Vệt phải được vẽ tại điểm giữa đường đi của tâm.");

        using var withoutTrail = new Mat(240, 320, MatType.CV_8UC3, new Scalar(0, 0, 0));
        var disabled = new TrailSettings { Enabled = false };
        FrameRenderer.Draw(withoutTrail, [track], counter, counterSettings, 10, store, disabled);
        var darkPixel = withoutTrail.At<Vec3b>(150, 80);
        Assert.Equal(0, darkPixel.Item0);
        Assert.Equal(0, darkPixel.Item1);
        Assert.Equal(0, darkPixel.Item2);
    }
}
