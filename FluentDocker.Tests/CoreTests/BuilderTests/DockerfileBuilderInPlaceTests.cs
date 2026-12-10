using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentDocker.Builders;
using FluentDocker.Common;
using FluentDocker.Drivers;
using FluentDocker.Drivers.Docker.Cli.Components;
using FluentDocker.Drivers.Podman.Cli.Components;
using FluentDocker.Model.Drivers;
using FluentDocker.Tests.Mocks;
using Moq;
using Xunit;

namespace FluentDocker.Tests.CoreTests.BuilderTests
{
  /// <summary>
  /// Tests for in-place builds via <c>FromFile(...).WithBuildContext(...)</c> (issue #280):
  /// an existing Dockerfile must be used in place (passed via <c>--file</c>) without rendering
  /// or copying a generated Dockerfile into the user's working directory.
  /// </summary>
  [Trait("Category", "Unit")]
  public sealed class DockerfileBuilderInPlaceTests : MockKernelTestBase, IAsyncLifetime
  {
    public ValueTask InitializeAsync() => new(InitializeMockKernelAsync());

    private static string NewTempDir()
    {
      var dir = Path.Combine(Path.GetTempPath(), "fd280 context " + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      return dir;
    }

    private static void SafeDelete(string dir)
    {
      try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
      catch (IOException) { /* best effort */ }
    }

    [Fact]
    public async Task WithBuildContext_DoesNotLeaveGeneratedDockerfileInContext()
    {
      var root = NewTempDir();
      try
      {
        // Dockerfile lives in a sub-directory; build context is the parent (the #280 scenario).
        var sub = Path.Combine(root, "app");
        Directory.CreateDirectory(sub);
        var dockerfile = Path.Combine(sub, "Dockerfile");
        await File.WriteAllTextAsync(dockerfile, "FROM alpine:3.20\nCMD [\"true\"]\n",
            TestContext.Current.CancellationToken);

        var contents = await new DockerfileBuilder()
            .FromFile(dockerfile)
            .WithBuildContext(root)
            .ToDockerfileStringAsync();

        // The existing file's contents are returned…
        Assert.Contains("FROM alpine:3.20", contents);
        // …and NO generated Dockerfile is written into the build context root.
        Assert.False(File.Exists(Path.Combine(root, "Dockerfile")),
            "in-place build must not render a Dockerfile into the build context");
      }
      finally { SafeDelete(root); }
    }

    [Theory]
    [InlineData("nested folder")]
    [InlineData("..assets")]
    public async Task WithBuildContext_PassesRelativeDockerfileNameAndContextToDriver(string folder)
    {
      var root = NewTempDir();
      try
      {
        var sub = Path.Combine(root, folder);
        Directory.CreateDirectory(sub);
        var dockerfile = Path.Combine(sub, "My Dockerfile");
        await File.WriteAllTextAsync(dockerfile, "FROM alpine:3.20\n",
            TestContext.Current.CancellationToken);

        ImageBuildConfig captured = null;
        CaptureBuildConfig(cfg => captured = cfg);

        await new Builder()
            .WithinDriver(DriverId, Kernel)
            .UseImage("inplace-img:latest", df => df
                .FromFile(dockerfile)
                .WithBuildContext(root))
            .BuildAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(captured);
        Assert.Equal(Path.GetFullPath(root), captured.BuildContext);
        Assert.Equal($"{folder}/My Dockerfile", captured.DockerfileName);

        Assert.Equal(["build", "--file", dockerfile, "--tag", "inplace-img:latest", root],
            await ReadArgumentsAsync(DockerCliImageDriver.BuildBuildArgs(captured, null)));
        Assert.Equal(["build", "-t", "inplace-img:latest", "-f", dockerfile, root],
            await ReadArgumentsAsync(PodmanCliImageDriver.BuildBuildArgs(captured, null)));
      }
      finally { SafeDelete(root); }
    }

    private void CaptureBuildConfig(Action<ImageBuildConfig> capture)
    {
      MockPack.ImageDriver
          .Setup(d => d.BuildAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<ImageBuildConfig>(),
              It.IsAny<IProgress<ImageBuildProgress>>(),
              It.IsAny<CancellationToken>()))
          .Callback<DriverContext, ImageBuildConfig, IProgress<ImageBuildProgress>, CancellationToken>(
              (_, cfg, _, _) => capture(cfg))
          .ReturnsAsync(CommandResponse<ImageBuildResult>.Ok(
              new ImageBuildResult { ImageId = "sha256:deadbeef" }));
    }

    [Fact]
    public async Task ReusedBuilder_RenderedBuildUsesGeneratedDockerfile()
    {
      var root = NewTempDir();
      try
      {
        var source = Path.Combine(root, "Original file");
        var output = Path.Combine(root, "generated");
        await File.WriteAllTextAsync(source, "FROM scratch", TestContext.Current.CancellationToken);

        var builder = new ImageBuilder(Kernel, DriverId, "reuse:latest")
            .FromFile(source)
            .WithBuildContext(root)
            .WorkingFolder(output);

        ImageBuildConfig captured = null;
        CaptureBuildConfig(cfg => captured = cfg);

        await builder.BuildAsync();
        Assert.Equal("Original file", captured.DockerfileName);

        await builder.WithBuildContext(null).BuildAsync();

        Assert.True(File.Exists(Path.Combine(output, "Dockerfile")));
        Assert.Equal(output, captured.BuildContext);
        Assert.Null(captured.DockerfileName);
        Assert.DoesNotContain("--file", await ReadArgumentsAsync(DockerCliImageDriver.BuildBuildArgs(captured, null)));
        Assert.DoesNotContain("-f", await ReadArgumentsAsync(PodmanCliImageDriver.BuildBuildArgs(captured, null)));
      }
      finally
      {
        SafeDelete(root);
      }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildOptions_SurviveProcessArgumentParsing(bool podman)
    {
      const string context = @"C:\Demo Project\src";
      const string value = @"C:\some folder\a\""quoted"" argument\";
      const string iid = @"C:\Demo Project\image id\";

      var config = new ImageBuildConfig
      {
        BuildContext = context,
        Tags = { value },
        Target = value,
        Platform = value,
        NetworkMode = value,
        BuildArgs = { ["K"] = value },
        Labels = { ["L"] = value },
        Rm = false
      };

      var args = await ReadArgumentsAsync(podman
          ? PodmanCliImageDriver.BuildBuildArgs(config, iid)
          : DockerCliImageDriver.BuildBuildArgs(config, iid));

      Assert.Equal("build", args[0]);
      Assert.Equal(context, args[^1]);

      var pairs = args[1..^1].Chunk(2).ToDictionary(pair => pair[0], pair => pair[1]);
      Assert.Equal(7, pairs.Count);
      Assert.Equal(iid, pairs["--iidfile"]);
      Assert.Equal(value, pairs[podman ? "-t" : "--tag"]);
      Assert.Equal(value, pairs["--target"]);
      Assert.Equal(value, pairs["--platform"]);
      Assert.Equal(value, pairs["--network"]);
      Assert.Equal("K=" + value, pairs["--build-arg"]);
      Assert.Equal("L=" + value, pairs["--label"]);
    }

    private static async Task<string[]> ReadArgumentsAsync(string arguments)
    {
      var binary = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "argv.exe" : "argv");
      using var process = Process.Start(new ProcessStartInfo(binary, arguments)
      {
        UseShellExecute = false,
        RedirectStandardOutput = true
      })!;

      var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
      await process.WaitForExitAsync(TestContext.Current.CancellationToken);

      Assert.Equal(0, process.ExitCode);
      return JsonSerializer.Deserialize<string[]>(output)!;
    }

    [Theory]
    [InlineData("/app", "Dockerfile.prod")]
    [InlineData("/app", "/other/Dockerfile.prod")]
    [InlineData("https://example.org/repo.git", "Dockerfile.prod")]
    [InlineData("-", "Dockerfile.prod")]
    [InlineData("/app", "-")]
    public async Task DirectConfig_PreservesCliPaths(string context, string file)
    {
      var config = new ImageBuildConfig { BuildContext = context, DockerfileName = file };

      Assert.Equal(["build", "--file", file, context],
          await ReadArgumentsAsync(DockerCliImageDriver.BuildBuildArgs(config, null)));
      Assert.Equal(["build", "-f", file, "--rm", context],
          await ReadArgumentsAsync(PodmanCliImageDriver.BuildBuildArgs(config, null)));
    }

    [Fact]
    public async Task WithBuildContext_DockerfileOutsideContext_Throws()
    {
      var root = NewTempDir();
      try
      {
        var dockerfile = Path.Combine(root, "Dockerfile");
        await File.WriteAllTextAsync(dockerfile, "FROM alpine\n", TestContext.Current.CancellationToken);
        var otherContext = Path.Combine(root, "elsewhere");
        Directory.CreateDirectory(otherContext);

        var builder = new DockerfileBuilder()
            .FromFile(dockerfile)
            .WithBuildContext(otherContext);

        await Assert.ThrowsAsync<FluentDockerException>(() => builder.ToDockerfileStringAsync());
      }
      finally { SafeDelete(root); }
    }

    [Fact]
    public async Task WithoutBuildContext_NormalRenderPath_StillProducesDockerfile()
    {
      // Regression guard: the default (non-in-place) path is unaffected.
      var contents = await new DockerfileBuilder()
          .UseParent("alpine:3.20")
          .Run("echo hi")
          .ToDockerfileStringAsync();

      Assert.Contains("FROM alpine:3.20", contents);
      Assert.Contains("RUN echo hi", contents);
    }
  }
}
