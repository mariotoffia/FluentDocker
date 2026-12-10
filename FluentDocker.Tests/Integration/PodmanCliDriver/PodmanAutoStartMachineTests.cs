using System;
using System.Linq;
using System.Threading.Tasks;
using FluentDocker.Common;
using FluentDocker.Kernel;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FluentDocker.Tests.Integration.PodmanCliDriver
{
  /// <summary>
  /// Integration tests for WithAutoStartMachine feature.
  /// Requires Podman to be installed with a running machine.
  /// </summary>
  [Collection("PodmanDriver")]
  [Trait("Category", "LongRunning")]
  public class PodmanAutoStartMachineTests : PodmanDriverTestBase
  {
    protected override bool AutoStartMachine => false;

    [Fact]
    public async Task WithAutoStartMachine_WhenMachineRunning_Succeeds()
    {
      await RequireRunningMachineAsync();

      FluentDockerKernel kernel = null;
      try
      {
        kernel = await FluentDockerKernel.Create(NullLoggerFactory.Instance)
            .WithPodmanCli("podman", d => d
                .WithAutoStartMachine()
                .AsDefault())
            .BuildAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(kernel);

        // Verify the kernel is functional by checking health
        var pack = kernel.GetDriverPack("podman");
        Assert.NotNull(pack);
        var healthy = await pack.IsHealthyAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(healthy, "Podman driver should be healthy after auto-start");
      }
      finally
      {
        kernel?.Dispose();
      }
    }

    [Fact]
    public async Task WithAutoStartMachine_WithConfig_Succeeds()
    {
      await RequireRunningMachineAsync();

      FluentDockerKernel kernel = null;
      try
      {
        kernel = await FluentDockerKernel.Create(NullLoggerFactory.Instance)
            .WithPodmanCli("podman", d => d
                .WithAutoStartMachine(c =>
                {
                  // Don't set MachineName — use default
                  // Don't set CreateIfNotExists — just start existing
                })
                .AsDefault())
            .BuildAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(kernel);
      }
      finally
      {
        kernel?.Dispose();
      }
    }

    [Fact]
    public async Task WithAutoStartMachine_NonExistentMachine_ThrowsWhenNoCreate()
    {
      var ex = await Assert.ThrowsAsync<PodmanMachineNotRunningException>(async () =>
      {
        await FluentDockerKernel.Create(NullLoggerFactory.Instance)
                  .WithPodmanCli("podman", d => d
                      .WithAutoStartMachine(c =>
                      {
                        c.MachineName = "nonexistent-fd-test-" +
                            Guid.NewGuid().ToString("N")[..8];
                        c.CreateIfNotExists = false;
                      })
                      .AsDefault())
                  .BuildAsync(cancellationToken: TestContext.Current.CancellationToken);
      });

      Assert.Contains("No Podman machine found", ex.Message);
    }

    private async Task RequireRunningMachineAsync()
    {
      var machines = await MachineDriver.ListAsync(Context, TestContext.Current.CancellationToken);
      Assert.True(machines.Success, machines.Error);

      if (!machines.Data.Any(machine => machine.Running))
        throw new SkipException("This test requires a running Podman machine.");
    }
  }
}
