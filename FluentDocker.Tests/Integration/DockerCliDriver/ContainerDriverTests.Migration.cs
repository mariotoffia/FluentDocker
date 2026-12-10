using System.Diagnostics;
using System.Text.Json;
using FluentDocker.Builders;
using FluentDocker.Drivers;
using Xunit;

namespace FluentDocker.Tests.Integration.DockerCliDriver
{
  public partial class ContainerDriverTests
  {
    [Fact]
    [Trait("Category", "WindowsEngineSmoke")]
    public async Task Kill_MissingContainerReturnsNotFound()
    {
      var name = $"fd-missing-{Guid.NewGuid():N}";

      var result = await ContainerDriver.KillAsync(Context, name, cancellationToken: TestContext.Current.CancellationToken);

      Assert.False(result.Success);
      Assert.Equal("CNT_001", result.ErrorCode);
      Assert.Contains(name, result.Error);
      Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public async Task Create_ContainerRemainsCreatedUntilStart()
    {
      var ct = TestContext.Current.CancellationToken;

      var result = await ContainerDriver.CreateAsync(Context, new ContainerCreateConfig
      {
        Name = UniqueName("fd-created"),
        Image = TestImage,
        Command = ["sleep", "120"]
      }, ct);
      Assert.True(result.Success, result.Error);

      try
      {
        var inspect = await ContainerDriver.InspectAsync(Context, result.Data.Id, ct);

        Assert.True(inspect.Success, inspect.Error);
        Assert.Equal("created", inspect.Data.State.Status);
        Assert.False(inspect.Data.State.Running);
      }
      finally
      {
        await RemoveContainerAsync(result.Data.Id);
      }
    }

    [Fact]
    public async Task Builder_CreateOptionsReachDockerInspect()
    {
      var ct = TestContext.Current.CancellationToken;
      var front = UniqueName("fd-front");
      var back = UniqueName("fd-back");

      var frontId = await CreateNetworkAsync(front);
      string? backId = null;

      try
      {
        backId = await CreateNetworkAsync(back);

        await using var results = await new Builder()
            .WithinDriver(DriverId, Kernel)
            .UseContainer(c => c
                .UseImage(TestImage)
                .WithName(UniqueName("fd-options"))
                .WithTty()
                .WithInteractive()
                .WithTmpfs("/tmp", "rw,noexec,size=64m")
                .WithTmpfs("/scratch")
                .WithNetworkAlias(front, "web")
                .WithNetworkAlias(back, "db")
                .WithEnvironment("DB", @"Server=.\INSTANCE;Initial Catalog=Db")
                .WithEnvironment(@"ALT_DB=Server=.\INSTANCE;Initial Catalog=Db")
                .WithEntrypoint("sh", "-c", "exec sleep 120")
                .WithCommand("tail argument"))
            .BuildAsync(cancellationToken: ct);

        var id = Assert.Single(results.Containers).Id;

        // Inspect the engine's raw fields, including HostConfig.Tmpfs and Path.
        using var process = Process.Start(new ProcessStartInfo("docker")
        {
          ArgumentList = { "container", "inspect", id },
          UseShellExecute = false,
          RedirectStandardOutput = true
        })!;

        var json = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        Assert.Equal(0, process.ExitCode);

        using var doc = JsonDocument.Parse(json);
        var container = doc.RootElement[0];
        Assert.Equal("sh", container.GetProperty("Path").GetString());
        Assert.Equal(["-c", "exec sleep 120", "tail argument"], container.GetProperty("Args").Deserialize<string[]>());

        var config = container.GetProperty("Config");
        Assert.True(config.GetProperty("Tty").GetBoolean());
        Assert.True(config.GetProperty("OpenStdin").GetBoolean());

        var env = config.GetProperty("Env").Deserialize<string[]>()!;
        Assert.Contains(@"DB=Server=.\INSTANCE;Initial Catalog=Db", env);
        Assert.Contains(@"ALT_DB=Server=.\INSTANCE;Initial Catalog=Db", env);

        var mounts = container.GetProperty("HostConfig").GetProperty("Tmpfs");
        Assert.Equal("rw,noexec,size=64m", mounts.GetProperty("/tmp").GetString());
        Assert.Equal("", mounts.GetProperty("/scratch").GetString());

        var networks = container.GetProperty("NetworkSettings").GetProperty("Networks");
        var web = networks.GetProperty(front).GetProperty("Aliases").Deserialize<string[]>()!;
        var db = networks.GetProperty(back).GetProperty("Aliases").Deserialize<string[]>()!;

        Assert.Contains("web", web);
        Assert.DoesNotContain("db", web);
        Assert.Contains("db", db);
        Assert.DoesNotContain("web", db);
      }
      finally
      {
        if (backId != null)
        {
          await RemoveNetworkAsync(backId);
        }

        await RemoveNetworkAsync(frontId);
      }
    }
  }
}
