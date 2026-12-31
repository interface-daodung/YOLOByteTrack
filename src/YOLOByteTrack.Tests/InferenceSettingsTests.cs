using Xunit;
using YOLOByteTrack.App.Configuration;
using YOLOByteTrack.App.Diagnostics;

namespace YOLOByteTrack.Tests;

public sealed class InferenceSettingsTests
{
    [Fact]
    public void Resolve_UsesAutoThreadsWhenNotConfigured()
    {
        var effective = InferenceSettings.Resolve(new ModelSettings(), new InferenceSettings(), logicalCores: 16);

        Assert.True(effective.UsesAutoThreads);
        Assert.Equal("auto", effective.ThreadSource);
        Assert.Equal(11, effective.IntraOpThreads);
        Assert.Equal(11, effective.AutoIntraOpThreads);
        Assert.Equal(16, effective.LogicalCores);
        Assert.Equal("all", effective.GraphOptimization);
    }

    [Fact]
    public void Resolve_InferenceOverridesLegacyModelFieldsAndClamps()
    {
        var model = new ModelSettings { Device = "cpu", OpenVinoDevice = "CPU" };
        var inference = new InferenceSettings
        {
            Device = "igpu",
            OpenVinoDevice = "GPU",
            IntraOpThreads = 99,
            InterOpThreads = 0,
            GraphOptimization = "unknown",
            EnableCpuMemArena = false,
            EnableMemoryPattern = false,
        };

        var effective = InferenceSettings.Resolve(model, inference, logicalCores: 16);

        Assert.Equal("igpu", effective.Device);
        Assert.Equal("GPU", effective.OpenVinoDevice);
        Assert.Equal(99, effective.ConfiguredIntraOpThreads);
        Assert.Equal(16, effective.IntraOpThreads);
        Assert.Equal(1, effective.InterOpThreads);
        Assert.Equal("all", effective.GraphOptimization);
        Assert.False(effective.EnableCpuMemArena);
        Assert.False(effective.EnableMemoryPattern);
        Assert.False(effective.UsesAutoThreads);
        Assert.Equal("config", effective.ThreadSource);
    }

    [Fact]
    public void Resolve_FallsBackToLegacyModelDeviceAndUseGpu()
    {
        var legacyDevice = InferenceSettings.Resolve(
            new ModelSettings { Device = "gpu" }, new InferenceSettings(), logicalCores: 8);
        Assert.Equal("vga", legacyDevice.Device);

        var legacyUseGpu = InferenceSettings.Resolve(
            new ModelSettings { UseGpu = true }, new InferenceSettings(), logicalCores: 8);
        Assert.Equal("auto", legacyUseGpu.Device);

        var legacyOpenVino = InferenceSettings.Resolve(
            new ModelSettings { OpenVinoDevice = "CPU" }, new InferenceSettings(), logicalCores: 8);
        Assert.Equal("CPU", legacyOpenVino.OpenVinoDevice);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(8, 5)]
    [InlineData(16, 11)]
    [InlineData(1, 1)]
    public void ComputeOptimalCpuThreads_LeavesHeadroom(int logicalCores, int expected)
    {
        Assert.Equal(expected, InferenceSettings.ComputeOptimalCpuThreads(logicalCores));
    }

    [Fact]
    public void MachineInspector_ReportsHardwareAndRecommendations()
    {
        var devices = ComputeDeviceCatalog.BuildCatalog(
            "Intel(R) Core(TM) i7-11800H",
            16,
            [new GpuAdapterInfo(0, "Intel(R) UHD Graphics", ComputeDeviceCatalog.VendorIntel, 0x9A60, 128L * 1024 * 1024, 8L * 1024 * 1024 * 1024, 1, false)],
            "DirectML");
        var settings = new AppSettings
        {
            Inference = new InferenceSettings { IntraOpThreads = 14 },
        };

        var report = MachineInspector.Inspect(settings, devices, "cpu", "ORT CPU", logicalCores: 16);

        Assert.Equal("DirectML", report.Backend);
        Assert.Equal(16, report.LogicalCores);
        Assert.Equal(14, report.Inference.IntraOpThreads);
        Assert.Contains(report.Devices, d => d.Id == "igpu" && d.Available);
        Assert.NotEmpty(report.Recommendations);
        Assert.Contains(report.Recommendations, tip => tip.Contains("--probe"));
    }
}
