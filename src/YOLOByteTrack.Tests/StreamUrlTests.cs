using Xunit;
using YOLOByteTrack.App.Web;

namespace YOLOByteTrack.Tests;

public sealed class StreamUrlTests
{
    [Theory]
    [InlineData("rtsp://admin:123456@192.168.1.100:554/stream")]
    [InlineData("rtsps://camera.local/live")]
    [InlineData("http://127.0.0.1:8080/video.mjpg")]
    [InlineData("https://example.com/live/index.m3u8")]
    [InlineData("  rtsp://127.0.0.1:554/stream  ")]
    public void Accepts_Network_Stream_Schemes(string input)
    {
        Assert.True(StreamUrl.TryNormalize(input, out var url, out var error));
        Assert.Equal(input.Trim(), url);
        Assert.Empty(error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("rtsp://192.168.1.10:554 /stream")]
    [InlineData("không phải link")]
    [InlineData("ftp://example.com/video.mp4")]
    [InlineData("file:///C:/video.mp4")]
    [InlineData(@"C:\video.mp4")]
    public void Rejects_Invalid_Or_Local_Input(string input)
    {
        Assert.False(StreamUrl.TryNormalize(input, out var url, out var error));
        Assert.Empty(url);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
