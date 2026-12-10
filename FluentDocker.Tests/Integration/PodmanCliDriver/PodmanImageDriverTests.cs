using System.Diagnostics;
using System.Threading.Tasks;
using FluentDocker.Builders;
using Xunit;

namespace FluentDocker.Tests.Integration.PodmanCliDriver
{
  /// <summary>
  /// Integration tests for Podman image driver.
  /// Requires Podman to be installed.
  /// </summary>
  [Collection("PodmanDriver")]
  [Trait("Category", "PodmanIntegration")]
  public class PodmanImageDriverTests : PodmanDriverTestBase
  {
    [Fact]
    public async Task Build_InPlaceNestedDockerfile_UsesRootContextAndBuildArgument()
    {
      var ct = TestContext.Current.CancellationToken;
      var root = Directory.CreateTempSubdirectory("fd podman build ").FullName;
      var tag = $"localhost/fd-inplace-{Guid.NewGuid():N}:latest";
      var marker = Guid.NewGuid().ToString("N");

      try
      {
        var folder = Directory.CreateDirectory(Path.Combine(root, "build files"));
        var file = Path.Combine(folder.FullName, "Custom Dockerfile");

        await File.WriteAllTextAsync(Path.Combine(root, "payload"), marker, ct);
        await File.WriteAllTextAsync(file,
            "FROM scratch\nCOPY payload /payload\nARG MARKER\nLABEL fd.marker=$MARKER\n", ct);

        var builder = new ImageBuilder(Kernel, DriverId, tag);
        builder.BuildArguments($"MARKER={marker}");
        await builder.FromFile(file)
            .WithBuildContext(root)
            .BuildAsync();

        Assert.False(File.Exists(Path.Combine(root, "Dockerfile")));

        var inspect = new ProcessStartInfo("podman")
        {
          UseShellExecute = false,
          RedirectStandardOutput = true,
          ArgumentList = { "image", "inspect", "--format", "{{index .Config.Labels \"fd.marker\"}}", tag }
        };

        using var process = Process.Start(inspect)!;
        var label = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);

        Assert.Equal(0, process.ExitCode);
        Assert.Equal(marker, label.Trim());
      }
      finally
      {
        try
        {
          await ImageDriver.RemoveAsync(Context, tag, force: true);
        }
        finally
        {
          Directory.Delete(root, recursive: true);
        }
      }
    }

    [Fact]
    public async Task Pull_Succeeds()
    {
      var result = await ImageDriver.PullAsync(Context, "docker.io/library/alpine", "latest", cancellationToken: TestContext.Current.CancellationToken);
      Assert.True(result.Success, $"Pull failed: {result.Error}");
    }

    [Fact]
    public async Task ListImages_ReturnsResults()
    {
      await EnsureImageAsync(TestImage);

      var result = await ImageDriver.ListAsync(Context, cancellationToken: TestContext.Current.CancellationToken);
      Assert.True(result.Success, $"List failed: {result.Error}");
      Assert.NotEmpty(result.Data);
    }

    [Fact]
    public async Task InspectImage_ReturnsDetails()
    {
      await EnsureImageAsync(TestImage);

      var result = await ImageDriver.InspectAsync(Context, TestImage, cancellationToken: TestContext.Current.CancellationToken);
      Assert.True(result.Success, $"Inspect failed: {result.Error}");
      Assert.NotNull(result.Data.Id);
    }

    [Fact]
    public async Task HistoryImage_ReturnsLayers()
    {
      await EnsureImageAsync(TestImage);

      var result = await ImageDriver.HistoryAsync(Context, TestImage, cancellationToken: TestContext.Current.CancellationToken);
      Assert.True(result.Success, $"History failed: {result.Error}");
      Assert.NotEmpty(result.Data);
    }
  }
}
