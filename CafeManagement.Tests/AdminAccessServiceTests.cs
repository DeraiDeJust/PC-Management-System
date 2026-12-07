using CafeManagement.Client.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CafeManagement.Tests;

public class AdminAccessServiceTests
{
    [Fact]
    public void ValidatePin_ReturnsTrue_ForConfiguredPin()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSettings:Pin"] = "2468"
            })
            .Build();

        var service = new AdminAccessService(configuration);

        Assert.True(service.ValidatePin("2468"));
    }

    [Fact]
    public void ValidatePin_ReturnsFalse_ForWrongPin()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminSettings:Pin"] = "2468"
            })
            .Build();

        var service = new AdminAccessService(configuration);

        Assert.False(service.ValidatePin("9999"));
    }
}
