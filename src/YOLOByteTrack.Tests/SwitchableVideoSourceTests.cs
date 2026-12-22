using OpenCvSharp;
using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.VideoSources;

namespace YOLOByteTrack.Tests;

public sealed class SwitchableVideoSourceTests
{
    private static string CreateTempVideo(string path, int width, int height)
    {
        using var writer = new VideoWriter(path, FourCC.MP4V, 15, new Size(width, height));
        Assert.True(writer.IsOpened(), "Không thể khởi tạo VideoWriter để tạo video test.");
        using var frame = new Mat(height, width, MatType.CV_8UC3, new Scalar(40, 40, 40));
        for (int i = 0; i < 5; i++)
        {
            writer.Write(frame);
        }

        return path;
    }

    [Fact]
    public async Task SwitchableVideoSource_Should_Switch_And_Keep_Old_Source_When_New_Source_Fails()
    {
        string videoA = Path.Combine(Path.GetTempPath(), $"switch_a_{Guid.NewGuid():N}.mp4");
        string videoB = Path.Combine(Path.GetTempPath(), $"switch_b_{Guid.NewGuid():N}.mp4");
        string missing = Path.Combine(Path.GetTempPath(), $"switch_missing_{Guid.NewGuid():N}.mp4");
        try
        {
            CreateTempVideo(videoA, 320, 240);
            CreateTempVideo(videoB, 640, 480);

            var settingsA = new VideoSourceSettings { Type = "VideoFile", FilePath = videoA, LoopVideo = true };
            var initial = VideoSourceFactory.Create(settingsA);
            Assert.True(initial.Open());

            using var source = new SwitchableVideoSource(initial, settingsA);

            Assert.True(source.TryReadFrame(out var frameA));
            using (frameA)
            {
                Assert.Equal(320, frameA.Width);
            }

            // Nguồn mới không mở được: nguồn cũ phải được giữ nguyên.
            var failed = await source.SwitchAsync(new VideoSourceSettings { Type = "VideoFile", FilePath = missing });
            Assert.False(failed.Ok);
            Assert.False(string.IsNullOrWhiteSpace(failed.Error));
            Assert.True(source.TryReadFrame(out var stillA));
            using (stillA)
            {
                Assert.Equal(320, stillA.Width);
            }

            // Nguồn mới hợp lệ: phải chuyển sang đọc khung hình của nguồn mới.
            var switched = await source.SwitchAsync(new VideoSourceSettings { Type = "VideoFile", FilePath = videoB, LoopVideo = true });
            Assert.True(switched.Ok);
            Assert.Equal("VideoFile", source.CurrentSettings.Type);
            Assert.Equal(Path.GetFullPath(videoB), Path.GetFullPath(source.CurrentSettings.FilePath));
            Assert.True(source.TryReadFrame(out var frameB));
            using (frameB)
            {
                Assert.Equal(640, frameB.Width);
            }
        }
        finally
        {
            foreach (var path in new[] { videoA, videoB, missing })
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
