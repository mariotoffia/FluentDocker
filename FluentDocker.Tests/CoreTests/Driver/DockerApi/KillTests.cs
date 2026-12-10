using System.Threading.Tasks;
using FluentDocker.Drivers.Docker.Api.Components;
using FluentDocker.Model.Drivers;
using Xunit;

namespace FluentDocker.Tests.CoreTests.Driver.DockerApi
{
  [Trait("Category", "Unit")]
  public class KillTests
  {
    [Theory]
    [InlineData(204, null)]
    [InlineData(404, "CNT_001")]
    [InlineData(409, "CNT_008")]
    [InlineData(500, "API_500")]
    public async Task Kill_MapsStatus(int status, string? code)
    {
      var mock = new MockDockerApiConnection().SetupPost("/containers/web/kill?signal=SIGTERM",
          status, status == 204 ? "" : "{\"message\":\"kill error\"}");

      var driver = new DockerApiContainerDriver(mock);
      var context = new DriverContext("docker-api-test");
      driver.Initialize(context);

      var result = await driver.KillAsync(context, "web", "SIGTERM", TestContext.Current.CancellationToken);

      Assert.Equal(status == 204, result.Success);

      if (result.Success)
        return;

      Assert.Equal(code, result.ErrorCode);
      Assert.Equal(status, result.ExitCode);
      Assert.Contains("kill error", result.Error);
      Assert.Contains("kill error", result.ErrorContext.StdOut);
      Assert.Equal(status, result.ErrorContext.ExitCode);
    }
  }
}
