using System.Threading.Tasks;
using FluentDocker.Model.Drivers;
using Xunit;

namespace FluentDocker.Tests.CoreTests.Driver.Docker
{
  public partial class DockerCliContainerDriverTests
  {
    [Theory]
    [InlineData("success", null, null)]
    [InlineData("missing", "CNT_001", "No such container: missing")]
    [InlineData("wrapped", "CNT_001", "cannot kill container: wrapped: No such container: wrapped")]
    [InlineData("stopped", "CNT_008", "container abc is not running")]
    [InlineData("invalid", "CNT_014", "invalid signal: BAD")]
    [InlineData("unavailable", "CNT_014", "Cannot connect to the Docker daemon")]
    public async Task Kill_MapsOnlyKnownDiagnostics(string id, string? code, string? message)
    {
      var result = await CreateArgvDriver().KillAsync(new DriverContext("docker"), id,
          id == "invalid" ? "BAD" : "SIGTERM", TestContext.Current.CancellationToken);

      Assert.Equal(code == null, result.Success);

      if (result.Success)
        return;

      Assert.Equal(code, result.ErrorCode);
      Assert.Equal(1, result.ExitCode);
      Assert.Contains(message!, result.Error);
      Assert.Equal(result.Error, result.ErrorContext.StdErr);
      Assert.Equal(1, result.ErrorContext.ExitCode);
    }
  }
}
