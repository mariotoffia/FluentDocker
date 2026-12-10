using FluentDocker.Drivers;
using FluentDocker.Drivers.Docker.Cli.Binary;
using FluentDocker.Drivers.Docker.Cli.Components;
using FluentDocker.Model.Common;
using FluentDocker.Model.Drivers;
using Moq;
using Xunit;

namespace FluentDocker.Tests.CoreTests.Driver.Docker
{
  [Trait("Category", "Unit")]
  public class DockerCliListAndInfoTests
  {
    private static IBinaryResolver FixtureResolver()
    {
      var resolver = new Mock<IBinaryResolver>();
      resolver.Setup(r => r.Resolve("docker")).Returns(new DockerBinary(
          AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "argv.exe" : "argv",
          SudoMechanism.None, null, DockerBinaryType.DockerClient));
      return resolver.Object;
    }

    [Fact]
    public async Task ListServices_ReadsRowsWithAndWithoutPublishedPorts()
    {
      var driver = new DockerCliServiceDriver(FixtureResolver());
      var context = new DriverContext();
      driver.Initialize(context);

      var response = await driver.ListAsync(context, cancellationToken: TestContext.Current.CancellationToken);

      Assert.True(response.Success, response.Error);
      Assert.Collection(response.Data,
          web =>
          {
            Assert.Equal("one", web.Id);
            Assert.Equal("1/1", web.Replicas);
            Assert.Empty(web.Ports);
          },
          proxy =>
          {
            Assert.Equal("two", proxy.Id);
            Assert.Equal(["*:80->80/tcp", "*:443->443/tcp"], proxy.Ports);
          });
    }

    [Fact]
    public async Task GetInfo_ReadsServerVersionAndRuntimeDetails()
    {
      var driver = new DockerCliSystemDriver(FixtureResolver());
      var context = new DriverContext();
      driver.Initialize(context);

      var response = await driver.GetInfoAsync(context, TestContext.Current.CancellationToken);

      Assert.True(response.Success, response.Error);
      var info = Assert.IsType<DockerSystemInfo>(response.Data);
      Assert.Equal("29.0", info.EngineVersion);
      Assert.Equal(info.EngineVersion, info.ServerVersion);
      Assert.Equal(info.EngineVersion, info.DockerEngineVersion);
      Assert.Equal("runner", info.Hostname);
      Assert.True(info.SwarmActive);
      Assert.Equal("runc", info.DockerRuntimes["runc"].Path);
      Assert.Same(info.DockerRuntimes["runc"], response.Data.Runtimes["runc"]);
      Assert.Equal("runc", info.MetaInfo[SystemInfoMetaKeys.Runtimes]);
    }
  }
}
