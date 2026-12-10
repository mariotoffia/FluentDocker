using System.Text.Json;
using FluentDocker.Drivers;
using FluentDocker.Drivers.Docker.Cli.Binary;
using FluentDocker.Drivers.Docker.Cli.Components;
using FluentDocker.Model.Common;
using FluentDocker.Model.Drivers;
using Moq;
using Xunit;

namespace FluentDocker.Tests.CoreTests.Driver.Docker
{
  public partial class DockerCliContainerDriverTests
  {
    internal static DockerCliContainerDriver CreateArgvDriver()
    {
      var resolver = new Mock<IBinaryResolver>();
      resolver.Setup(r => r.Resolve("docker")).Returns(new DockerBinary(
          AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "argv.exe" : "argv",
          SudoMechanism.None, null, DockerBinaryType.DockerClient));

      var driver = new DockerCliContainerDriver(resolver.Object);
      driver.Initialize(new DriverContext());

      return driver;
    }

    private static async Task<string[]> CaptureAsync(bool run, ContainerCreateConfig config)
    {
      var driver = CreateArgvDriver();
      var ct = TestContext.Current.CancellationToken;

      if (run)
      {
        var result = await driver.RunAsync(new DriverContext(), config, ct);
        Assert.True(result.Success, result.Error);

        if (!config.Detach)
          Assert.Equal("fixture-id", result.Data.Id);


      return JsonSerializer.Deserialize<string[]>(config.Detach ? result.Data.Id : result.Data.Output)!;
      }

      var created = await driver.CreateAsync(new DriverContext(), config, ct);
      Assert.True(created.Success, created.Error);

      return JsonSerializer.Deserialize<string[]>(created.Data.Id)!;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliArguments_PreserveContainerOptions(bool run)
    {
      var args = await CaptureAsync(run, new ContainerCreateConfig
      {
        Image = "alpine",
        Entrypoint = ["sh", "-c", "echo ready"],
        Command = ["first", "two words"],
        Tty = true,
        Interactive = true,
        Tmpfs = { ["/tmp"] = "rw,noexec,size=64m", ["/data"] = "" },

        Networks = ["front", "back"],
        NetworkAliases = { ["front"] = ["web", "app"], ["back"] = ["db"] },
        PortBindings = { ["80/tcp"] = "8080" },

        MemoryLimit = 0,
        CpuShares = 0,
        CapAdd = ["NET_ADMIN"],
        CapDrop = ["MKNOD"],
        SecurityOpt = ["no-new-privileges"],
        ShmSize = 4096,
        Devices = { ["/dev/a"] = "/dev/b" },
        ReadonlyRootfs = true,
        Platform = "linux/amd64",
        Runtime = "runc",

        Dns = ["1.1.1.1"],
        ExtraHosts = { ["svc"] = "127.0.0.1" },
        StopSignal = "SIGTERM",
        StopTimeout = 12,
        HealthCheck = new()
        {
          Test = ["CMD-SHELL", "test \"$USER\" = root"],
          Interval = "2s",
          Timeout = "1s",
          StartPeriod = "5s",
          Retries = 3
        }
      });

      Assert.Equal(run ? "run" : "create", args[0]);
      Assert.Equal(run, args.Contains("-d"));
      Assert.DoesNotContain("--cidfile", args);
      Assert.DoesNotContain("--network-alias", args);

      foreach (var flag in new[] { "-t", "-i", "--read-only" })
        Assert.Contains(flag, args);

      void Option(string flag, string value) =>
          Assert.Contains((flag, value), args.Zip(args.Skip(1)));

      Option("--tmpfs", "/tmp:rw,noexec,size=64m");
      Option("--tmpfs", "/data");

      Option("--network", "name=front,alias=web,alias=app");
      Option("--network", "name=back,alias=db");
      Option("-p", "8080:80/tcp");

      Option("--memory", "0");
      Option("--cpu-shares", "0");

      Option("--cap-add", "NET_ADMIN");
      Option("--cap-drop", "MKNOD");
      Option("--security-opt", "no-new-privileges");
      Option("--shm-size", "4096");
      Option("--device", "/dev/a:/dev/b");

      Option("--platform", "linux/amd64");
      Option("--runtime", "runc");
      Option("--dns", "1.1.1.1");
      Option("--add-host", "svc:127.0.0.1");

      Option("--stop-signal", "SIGTERM");
      Option("--stop-timeout", "12");

      Option("--health-cmd", "test \"$USER\" = root");
      Option("--health-interval", "2s");
      Option("--health-timeout", "1s");
      Option("--health-start-period", "5s");
      Option("--health-retries", "3");

      Option("--entrypoint", "sh");
      Assert.Equal(["alpine", "-c", "echo ready", "first", "two words"], args[^5..]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliArguments_RoundTripLiteralValues(bool run)
    {
      const string connection = @"Server=.\INSTANCE;Initial Catalog=Db";
      string[] values =
      [
        @"C:\Demo Project\src\Dockerfile",
        @"\\server\my share\src\",
        @"C:\some folder\",
        "a \"quoted\" value",
        "a\\\"b",
        "",
        connection
      ];

      var args = await CaptureAsync(run, new ContainerCreateConfig
      {
        Image = "alpine",
        Command = values,
        Environment = { ["DB"] = connection },
        Networks = ["custom"],
        Ipv4Address = "10.0.0.2",
        Ipv6Address = "fd00::2"
      });

      Assert.Contains(("-e", $"DB={connection}"), args.Zip(args.Skip(1)));
      Assert.Contains(("--network", "custom"), args.Zip(args.Skip(1)));
      Assert.Contains(("--ip", "10.0.0.2"), args.Zip(args.Skip(1)));
      Assert.Contains(("--ip6", "fd00::2"), args.Zip(args.Skip(1)));

      Assert.DoesNotContain("--memory", args);
      Assert.DoesNotContain("--cpu-shares", args);

      Assert.Equal(values, args[^values.Length..]);
    }

    [Fact]
    public async Task CliArguments_AttachedRunReadsAndRemovesCidFile()
    {
      var args = await CaptureAsync(true, new ContainerCreateConfig { Image = "alpine", Detach = false });

      Assert.Equal("run", args[0]);
      Assert.Equal("--cidfile", args[1]);
      Assert.False(File.Exists(args[2]));
      Assert.Equal("alpine", args[3]);
      Assert.DoesNotContain("-d", args);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliArguments_DisableHealthCheck(bool run)
    {
      var args = await CaptureAsync(run, new ContainerCreateConfig
      {
        Image = "alpine",
        HealthCheck = new() { Test = ["NONE"] }
      });

      Assert.Contains("--no-healthcheck", args);
      Assert.DoesNotContain("--health-cmd", args);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliArguments_RejectExecHealthCheck(bool run)
    {
      var config = new ContainerCreateConfig
      {
        Image = "alpine",
        HealthCheck = new() { Test = ["CMD", "echo", "$USER"] }
      };

      var driver = CreateArgvDriver();
      var ct = TestContext.Current.CancellationToken;

      var error = run
          ? (await driver.RunAsync(new DriverContext(), config, ct)).Error
          : (await driver.CreateAsync(new DriverContext(), config, ct)).Error;

      Assert.Contains("--health-cmd", error);
      Assert.Contains("CMD-SHELL", error);
    }
  }
}
