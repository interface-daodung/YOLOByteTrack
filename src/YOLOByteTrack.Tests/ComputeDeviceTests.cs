using Xunit;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.Tests;

public sealed class ComputeDeviceTests
{
    private const long GiB = 1024L * 1024L * 1024L;
    private const long MiB = 1024L * 1024L;

    [Fact]
    public void BuildCatalog_DetectsDesktopWithNvidiaVgaAndNoIgpu()
    {
        var adapters = new[]
        {
            new GpuAdapterInfo(0, "NVIDIA GeForce RTX 3060 Ti", ComputeDeviceCatalog.VendorNvidia, 0x2489, 8 * GiB, 8 * GiB, 101, false),
            // Trùng lặp từ Remote Display / mirror phải bị loại, giữ DXGI #0.
            new GpuAdapterInfo(1, "NVIDIA GeForce RTX 3060 Ti", ComputeDeviceCatalog.VendorNvidia, 0x2489, 8 * GiB, 8 * GiB, 202, false),
            new GpuAdapterInfo(2, "Microsoft Basic Render Driver", ComputeDeviceCatalog.VendorMicrosoft, 0x008C, 0, 8 * GiB, 303, true),
        };

        var devices = ComputeDeviceCatalog.BuildCatalog("12th Gen Intel(R) Core(TM) i5-12400F", 12, adapters, "DirectML");

        Assert.Equal(3, devices.Count);

        var cpu = devices.Single(d => d.Id == "cpu");
        Assert.True(cpu.Available);
        Assert.Contains("i5-12400F", cpu.Name);

        var vga = devices.Single(d => d.Id == "vga");
        Assert.True(vga.Available);
        Assert.Equal(0, vga.AdapterIndex);
        Assert.Equal("NVIDIA", vga.Vendor);

        var igpu = devices.Single(d => d.Id == "igpu");
        Assert.False(igpu.Available);
        Assert.NotEmpty(igpu.UnavailableReason);
    }

    [Fact]
    public void BuildCatalog_DetectsLaptopWithIntelIgpuAndNvidiaVga()
    {
        var adapters = new[]
        {
            new GpuAdapterInfo(0, "NVIDIA GeForce RTX 4060 Laptop GPU", ComputeDeviceCatalog.VendorNvidia, 0x28A0, 8 * GiB, 8 * GiB, 11, false),
            new GpuAdapterInfo(1, "Intel(R) Iris(R) Xe Graphics", ComputeDeviceCatalog.VendorIntel, 0x46A6, 128 * MiB, 8 * GiB, 22, false),
        };

        var devices = ComputeDeviceCatalog.BuildCatalog("Intel(R) Core(TM) i7-13700H", 20, adapters, "DirectML");

        var vga = devices.Single(d => d.Id == "vga");
        Assert.True(vga.Available);
        Assert.Equal(0, vga.AdapterIndex);

        var igpu = devices.Single(d => d.Id == "igpu");
        Assert.True(igpu.Available);
        Assert.Equal(1, igpu.AdapterIndex);
        Assert.Equal("Intel", igpu.Vendor);
    }

    [Fact]
    public void BuildCatalog_ClassifiesIntelArcAsVgaAndAmdApuAsIgpu()
    {
        var arc = new GpuAdapterInfo(0, "Intel(R) Arc(TM) A750 Graphics", ComputeDeviceCatalog.VendorIntel, 0x56A1, 8 * GiB, 8 * GiB, 1, false);
        var amdApu = new GpuAdapterInfo(1, "AMD Radeon(TM) Graphics", ComputeDeviceCatalog.VendorAmd, 0x164E, 512 * MiB, 8 * GiB, 2, false);
        var amdDgpu = new GpuAdapterInfo(2, "AMD Radeon RX 6600", ComputeDeviceCatalog.VendorAmd, 0x73FF, 8 * GiB, 8 * GiB, 3, false);

        Assert.True(ComputeDeviceCatalog.IsDiscreteGpu(arc));
        Assert.False(ComputeDeviceCatalog.IsDiscreteGpu(amdApu));
        Assert.True(ComputeDeviceCatalog.IsDiscreteGpu(amdDgpu));
    }

    [Fact]
    public void BuildCatalog_MarksNvidiaUnavailableOnOpenVinoBackend()
    {
        var adapters = new[]
        {
            new GpuAdapterInfo(0, "NVIDIA GeForce RTX 3060 Ti", ComputeDeviceCatalog.VendorNvidia, 0x2489, 8 * GiB, 8 * GiB, 1, false),
            new GpuAdapterInfo(1, "Intel(R) UHD Graphics 730", ComputeDeviceCatalog.VendorIntel, 0x4692, 128 * MiB, 8 * GiB, 2, false),
        };

        var devices = ComputeDeviceCatalog.BuildCatalog("Intel(R) Core(TM) i5-12400", 12, adapters, "OpenVINO");

        Assert.False(devices.Single(d => d.Id == "vga").Available);
        Assert.True(devices.Single(d => d.Id == "igpu").Available);
    }

    [Fact]
    public void ResolveInitial_RespectsPriorityAndFallback()
    {
        var devices = ComputeDeviceCatalog.BuildCatalog(
            "Intel i5-12400F",
            12,
            [new GpuAdapterInfo(0, "NVIDIA GeForce RTX 3060 Ti", ComputeDeviceCatalog.VendorNvidia, 0x2489, 8 * GiB, 8 * GiB, 1, false)],
            "DirectML");

        var settings = new ModelSettings { Device = "cpu" };

        Assert.Equal("vga", ComputeDeviceCatalog.ResolveInitial(devices, "vga", settings).Id);
        // iGPU không tồn tại -> rơi về cấu hình Model:Device (cpu).
        Assert.Equal("cpu", ComputeDeviceCatalog.ResolveInitial(devices, "igpu", settings).Id);
        Assert.Equal("vga", ComputeDeviceCatalog.ResolveInitial(devices, null, new ModelSettings { Device = "auto" }).Id);
        Assert.Equal("vga", ComputeDeviceCatalog.ResolveInitial(devices, null, new ModelSettings { UseGpu = true }).Id);
        Assert.Equal("cpu", ComputeDeviceCatalog.ResolveInitial(devices, null, new ModelSettings { OpenVinoDevice = "CPU" }).Id);
    }

    [Fact]
    public void RuntimeDeviceStore_RoundTripsAndClears()
    {
        var path = Path.Combine(Path.GetTempPath(), "ybt-dev-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.Null(RuntimeDeviceStore.LoadFrom(path));
            RuntimeDeviceStore.SaveTo(path, "vga");
            Assert.Equal("vga", RuntimeDeviceStore.LoadFrom(path));
            RuntimeDeviceStore.ClearFile(path);
            Assert.Null(RuntimeDeviceStore.LoadFrom(path));
        }
        finally
        {
            RuntimeDeviceStore.ClearFile(path);
        }
    }
}
