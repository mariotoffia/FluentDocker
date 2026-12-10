using System.Threading.Tasks;
using Xunit;

namespace FluentDocker.Tests.Integration.DockerCliDriver
{
  /// <summary>
  /// Integration tests for ISystemDriver operations.
  /// Requires Docker daemon to be running.
  /// </summary>
  [Trait("Category", "Integration")]
  [Collection("DockerDriver")]
  public partial class SystemDriverTests : DockerDriverTestBase
  {
    [Fact]
    [Trait("Category", "WindowsEngineSmoke")]
    public async Task GetVersion_ReturnsDockerVersion()
    {
      // Act
      var result = await SystemDriver.GetVersionAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(result.Success, $"GetVersion failed: {result.Error}");
      Assert.NotNull(result.Data);
      Assert.NotEmpty(result.Data.ClientVersion ?? result.Data.ServerVersion);
    }

    [Fact]
    [Trait("Category", "WindowsEngineSmoke")]
    public async Task GetInfo_ReturnsSystemInfo()
    {
      // Act
      var result = await SystemDriver.GetInfoAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(result.Success, $"GetInfo failed: {result.Error}");
      Assert.NotNull(result.Data);
      Assert.NotEmpty(result.Data.ServerVersion);
    }

    [Fact]
    [Trait("Category", "WindowsEngineSmoke")]
    public async Task Ping_ReturnsSuccess()
    {
      // Act
      var result = await SystemDriver.PingAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(result.Success, $"Ping failed: {result.Error}");
    }

    [Fact]
    public async Task GetDiskUsage_ReturnsDiskInfo()
    {
      // Act
      var result = await SystemDriver.GetDiskUsageAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(result.Success, $"GetDiskUsage failed: {result.Error}");
      Assert.NotNull(result.Data);
    }

    [Fact]
    public async Task IsLinuxEngine_ChecksEngineType()
    {
      // Act
      var result = await SystemDriver.IsLinuxEngineAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(result.Success, $"IsLinuxEngine failed: {result.Error}");
      // Should be true on Linux/Mac, may be true or false on Windows
    }

    [Fact]
    public async Task GetVersion_ContainsOsInfo()
    {
      // Act
      var versionResult = await SystemDriver.GetVersionAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(versionResult.Success);
      Assert.NotNull(versionResult.Data.Os);
    }
    [Fact]
    public async Task Prune_RemovesUnusedResources()
    {
      // Act
      var result = await SystemDriver.PruneAsync(Context, cancellationToken: TestContext.Current.CancellationToken);

      // Assert
      Assert.True(result.Success, $"Prune failed: {result.Error}");
      Assert.NotNull(result.Data);
    }
  }
}

