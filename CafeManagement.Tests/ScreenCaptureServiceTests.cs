using System;
using System.Threading.Tasks;
using CafeManagement.Client.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CafeManagement.Tests;

public class ScreenCaptureServiceTests
{
    [Fact]
    public async Task CaptureFullDesktopAsync_ReturnsValidJpegBytes()
    {
        var service = new ScreenCaptureService(NullLogger<ScreenCaptureService>.Instance);
        var bytes = await service.CaptureFullDesktopAsync();

        Assert.NotNull(bytes);
        Assert.NotEmpty(bytes);
        // Check JPEG magic numbers: 0xFF, 0xD8
        Assert.True(bytes.Length > 100);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);
    }

    [Fact]
    public async Task CaptureScaledDesktopAsync_ReturnsValidJpegBytes()
    {
        var service = new ScreenCaptureService(NullLogger<ScreenCaptureService>.Instance);
        var bytes = await service.CaptureScaledDesktopAsync(0.75, 60);

        Assert.NotNull(bytes);
        Assert.NotEmpty(bytes);
        Assert.True(bytes.Length > 100);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);
    }
}

