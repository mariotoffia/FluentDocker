using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentDocker.Drivers;
using FluentDocker.Model.Containers;
using FluentDocker.Model.Volumes;
using FluentDocker.Model.Drivers;
using FluentDocker.Testing.Core;
using FluentDocker.Tests.Mocks;
using Moq;
using Xunit;
using Container = FluentDocker.Model.Containers.Container;
using DriverContext = FluentDocker.Model.Drivers.DriverContext;

namespace FluentDocker.Tests.CoreTests.Testing
{
  [Trait("Category", "Unit")]
  public class OrphanCleanupTests : MockKernelTestBase, IAsyncLifetime
  {
    public async ValueTask InitializeAsync()
    {
      await InitializeMockKernelAsync();
    }

    [Fact]
    public async Task CleanupOrphanedResources_RemovesOldSessionContainers()
    {
      var currentSession = "current-session-id";
      var orphanSession = "old-session-id";

      MockPack.ContainerDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<ContainerListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Container>>.Ok(
              [
                new Container
                {
                  Id = "orphan-1",
                  Config = new ContainerConfig
                  {
                    Labels = new Dictionary<string, string>
                    {
                      [SessionLabel.Key] = orphanSession,
                      [SessionLabel.ManagedKey] = "true"
                    }
                  }
                },
                new Container
                {
                  Id = "current-1",
                  Config = new ContainerConfig
                  {
                    Labels = new Dictionary<string, string>
                    {
                      [SessionLabel.Key] = currentSession,
                      [SessionLabel.ManagedKey] = "true"
                    }
                  }
                }
              ]));

      SetupRemoveDrivers();

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(
          Kernel, DriverId, currentSession, TestContext.Current.CancellationToken);

      Assert.Equal(1, result.ContainersRemoved);
      MockPack.ContainerDriver.Verify(
          d => d.RemoveAsync(
              It.IsAny<DriverContext>(), "orphan-1", true, false,
              It.IsAny<CancellationToken>()),
          Times.Once);
      MockPack.ContainerDriver.Verify(
          d => d.RemoveAsync(
              It.IsAny<DriverContext>(), "current-1", It.IsAny<bool>(),
              It.IsAny<bool>(), It.IsAny<CancellationToken>()),
          Times.Never);
    }

    [Fact]
    public async Task CleanupOrphanedResources_RemovesOldSessionNetworks()
    {
      var currentSession = "current";
      var orphanSession = "orphan";

      SetupEmptyContainerList();
      SetupEmptyVolumeList();

      MockPack.NetworkDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<NetworkListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Network>>.Ok(
              [
                new Network
                {
                  Id = "net-orphan",
                  Name = "orphan-net",
                  Labels = new Dictionary<string, string>
                  {
                    [SessionLabel.Key] = orphanSession,
                    [SessionLabel.ManagedKey] = "true"
                  }
                }
              ]));

      MockPack.SetupNetworkRemove();

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(
          Kernel, DriverId, currentSession, TestContext.Current.CancellationToken);

      Assert.Equal(1, result.NetworksRemoved);
    }

    [Fact]
    public async Task CleanupOrphanedResources_RemovesOldSessionVolumes()
    {
      var currentSession = "current";
      var orphanSession = "orphan";

      SetupEmptyContainerList();
      SetupEmptyNetworkList();

      MockPack.VolumeDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<VolumeListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Volume>>.Ok(
              [
                new Volume
                {
                  Name = "vol-orphan",
                  Labels = new Dictionary<string, string>
                  {
                    [SessionLabel.Key] = orphanSession,
                    [SessionLabel.ManagedKey] = "true"
                  }
                }
              ]));

      MockPack.SetupVolumeRemove();

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(
          Kernel, DriverId, currentSession, TestContext.Current.CancellationToken);

      Assert.Equal(1, result.VolumesRemoved);
    }

    [Fact]
    public async Task CleanupOrphanedResources_NullSession_RemovesAll()
    {
      MockPack.ContainerDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<ContainerListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Container>>.Ok(
              [
                new Container
                {
                  Id = "any-container",
                  Config = new ContainerConfig
                  {
                    Labels = new Dictionary<string, string>
                    {
                      [SessionLabel.Key] = "some-session",
                      [SessionLabel.ManagedKey] = "true"
                    }
                  }
                }
              ]));

      SetupRemoveDrivers();

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(
          Kernel, DriverId, currentSessionId: null,
          TestContext.Current.CancellationToken);

      Assert.Equal(1, result.ContainersRemoved);
    }

    [Fact]
    public async Task CleanupOrphanedResources_NoOrphans_ReturnsZero()
    {
      var session = "my-session";

      MockPack.ContainerDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<ContainerListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Container>>.Ok(
              [
                new Container
                {
                  Id = "mine",
                  Config = new ContainerConfig
                  {
                    Labels = new Dictionary<string, string>
                    {
                      [SessionLabel.Key] = session,
                      [SessionLabel.ManagedKey] = "true"
                    }
                  }
                }
              ]));

      SetupEmptyNetworkList();
      SetupEmptyVolumeList();

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(
          Kernel, DriverId, session, TestContext.Current.CancellationToken);

      Assert.Equal(0, result.TotalRemoved);
    }

    [Fact]
    public void SessionLabel_CreateLabels_IncludesAllKeys()
    {
      var labels = SessionLabel.CreateLabels("test-session");

      Assert.Equal("test-session", labels[SessionLabel.Key]);
      Assert.Equal("true", labels[SessionLabel.ManagedKey]);
      Assert.True(labels.ContainsKey(SessionLabel.CreatedAtKey));
    }

    [Fact]
    public void SessionLabel_NewSessionId_GeneratesUniqueIds()
    {
      var id1 = SessionLabel.NewSessionId();
      var id2 = SessionLabel.NewSessionId();

      Assert.NotEqual(id1, id2);
      Assert.Equal(32, id1.Length); // GUID without hyphens
    }

    [Theory]
    [InlineData("current", "current", "true", false, false)]
    [InlineData("current", "old", "true", true, true)]
    [InlineData("current", null, "true", false, false)]
    [InlineData("current", "old", "false", false, false)]
    [InlineData(null, null, "true", true, true)]
    [InlineData(null, "old", "false", false, false)]
    [InlineData("current", "old", "true", true, false)]
    public async Task Cleanup_InspectsIncompleteListsAndCountsOnlySuccess(
        string? current, string? session, string managed, bool attempted, bool succeeded)
    {
      var ct = TestContext.Current.CancellationToken;
      var labels = new Dictionary<string, string> { [SessionLabel.ManagedKey] = managed };

      if (session != null)
        labels[SessionLabel.Key] = session;

      MockPack.ContainerDriver.Setup(d => d.ListAsync(It.IsAny<DriverContext>(), It.IsAny<ContainerListFilter>(), ct))
          .ReturnsAsync(CommandResponse<IList<Container>>.Ok([new Container { Id = "c" }]));
      MockPack.NetworkDriver.Setup(d => d.ListAsync(It.IsAny<DriverContext>(), It.IsAny<NetworkListFilter>(), ct))
          .ReturnsAsync(CommandResponse<IList<Network>>.Ok([new Network { Id = "n", Name = "other" }]));
      MockPack.VolumeDriver.Setup(d => d.ListAsync(It.IsAny<DriverContext>(), It.IsAny<VolumeListFilter>(), ct))
          .ReturnsAsync(CommandResponse<IList<Volume>>.Ok([new Volume { Name = "v" }]));

      MockPack.ContainerDriver.Setup(d => d.InspectAsync(It.IsAny<DriverContext>(), "c", ct))
          .ReturnsAsync(CommandResponse<Container>.Ok(new Container
          {
            Id = "c",
            Config = new ContainerConfig { Labels = labels }
          }));
      MockPack.NetworkDriver.Setup(d => d.InspectAsync(It.IsAny<DriverContext>(), "n", ct))
          .ReturnsAsync(CommandResponse<Network>.Ok(new Network { Id = "n", Labels = labels }));
      MockPack.VolumeDriver.Setup(d => d.InspectAsync(It.IsAny<DriverContext>(), "v", ct))
          .ReturnsAsync(CommandResponse<Volume>.Ok(new Volume { Name = "v", Labels = labels }));

      var response = succeeded
          ? CommandResponse<Unit>.Ok(Unit.Default)
          : CommandResponse<Unit>.Fail("denied");

      MockPack.ContainerDriver.Setup(d => d.RemoveAsync(It.IsAny<DriverContext>(), "c", true, false, ct))
          .ReturnsAsync(response);
      MockPack.NetworkDriver.Setup(d => d.RemoveAsync(It.IsAny<DriverContext>(), "n", ct))
          .ReturnsAsync(response);
      MockPack.VolumeDriver.Setup(d => d.RemoveAsync(It.IsAny<DriverContext>(), "v", true, ct))
          .ReturnsAsync(response);

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(Kernel, DriverId, current, ct);

      var times = attempted ? Times.Once() : Times.Never();
      MockPack.ContainerDriver.Verify(d => d.RemoveAsync(It.IsAny<DriverContext>(), "c", true, false, ct), times);
      MockPack.NetworkDriver.Verify(d => d.RemoveAsync(It.IsAny<DriverContext>(), "n", ct), times);
      MockPack.VolumeDriver.Verify(d => d.RemoveAsync(It.IsAny<DriverContext>(), "v", true, ct), times);

      Assert.Equal(succeeded ? 1 : 0, result.ContainersRemoved);
      Assert.Equal(succeeded ? 1 : 0, result.NetworksRemoved);
      Assert.Equal(succeeded ? 1 : 0, result.VolumesRemoved);

      Assert.Equal(attempted && !succeeded ? 3 : 0, result.Errors.Count);
      Assert.All(result.Errors, error => Assert.Contains("denied", error));
    }

    [Fact]
    public async Task Cleanup_InspectsCommaJoinedLabelsBeforeRemovingNetworksOrVolumes()
    {
      const string json = """{"Labels":"note=payload,fluentdocker.managed=true,fluentdocker.session=old"}""";

      var network = System.Text.Json.JsonSerializer.Deserialize<Network>(json)!;
      network.Id = "n";

      var volume = System.Text.Json.JsonSerializer.Deserialize<Volume>(json)!;
      volume.Name = "v";

      SetupEmptyContainerList();
      var ct = TestContext.Current.CancellationToken;
      MockPack.NetworkDriver.Setup(d => d.ListAsync(It.IsAny<DriverContext>(), It.IsAny<NetworkListFilter>(), ct))
          .ReturnsAsync(CommandResponse<IList<Network>>.Ok([network]));
      MockPack.VolumeDriver.Setup(d => d.ListAsync(It.IsAny<DriverContext>(), It.IsAny<VolumeListFilter>(), ct))
          .ReturnsAsync(CommandResponse<IList<Volume>>.Ok([volume]));

      MockPack.NetworkDriver.Setup(d => d.InspectAsync(It.IsAny<DriverContext>(), "n", ct))
          .ReturnsAsync(CommandResponse<Network>.Ok(new Network { Labels = SessionLabel.CreateLabels("current") }));
      MockPack.VolumeDriver.Setup(d => d.InspectAsync(It.IsAny<DriverContext>(), "v", ct))
          .ReturnsAsync(CommandResponse<Volume>.Fail("unavailable"));

      var result = await OrphanCleanup.CleanupOrphanedResourcesAsync(Kernel, DriverId, "current", ct);

      Assert.Equal(0, result.TotalRemoved);
      Assert.Contains("unavailable", Assert.Single(result.Errors));

      MockPack.NetworkDriver.Verify(d => d.InspectAsync(It.IsAny<DriverContext>(), "n", ct), Times.Once());
      MockPack.NetworkDriver.Verify(d => d.RemoveAsync(It.IsAny<DriverContext>(), It.IsAny<string>(), ct), Times.Never());
      MockPack.VolumeDriver.Verify(d => d.RemoveAsync(It.IsAny<DriverContext>(), It.IsAny<string>(), true, ct), Times.Never());
    }

    [Fact]
    public async Task Cleanup_PropagatesCancellation()
    {
      SetupEmptyContainerList();
      SetupEmptyNetworkList();
      SetupEmptyVolumeList();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
          OrphanCleanup.CleanupOrphanedResourcesAsync(Kernel, DriverId, null, new CancellationToken(true)));
    }

    [Fact]
    public async Task Cleanup_PropagatesCancellationFromRemoval()
    {
      var ct = TestContext.Current.CancellationToken;

      MockPack.ContainerDriver.Setup(d => d.ListAsync(It.IsAny<DriverContext>(), It.IsAny<ContainerListFilter>(), ct))
          .ReturnsAsync(CommandResponse<IList<Container>>.Ok([new Container
          {
            Id = "old",
            Config = new ContainerConfig { Labels = SessionLabel.CreateLabels("old") }
          }]));

      MockPack.ContainerDriver.Setup(d => d.RemoveAsync(It.IsAny<DriverContext>(), "old", true, false, ct))
          .ThrowsAsync(new OperationCanceledException());

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
          OrphanCleanup.CleanupOrphanedResourcesAsync(Kernel, DriverId, "current", ct));
    }

    #region Helpers

    private void SetupRemoveDrivers()
    {
      MockPack.SetupContainerRemove();
      MockPack.SetupNetworkRemove();
      MockPack.SetupVolumeRemove();
      SetupEmptyNetworkList();
      SetupEmptyVolumeList();
    }

    private void SetupEmptyContainerList()
    {
      MockPack.ContainerDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<ContainerListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Container>>.Ok(
              []));
    }

    private void SetupEmptyNetworkList()
    {
      MockPack.NetworkDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<NetworkListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Network>>.Ok(
              []));
    }

    private void SetupEmptyVolumeList()
    {
      MockPack.VolumeDriver
          .Setup(d => d.ListAsync(
              It.IsAny<DriverContext>(),
              It.IsAny<VolumeListFilter>(),
              It.IsAny<CancellationToken>()))
          .ReturnsAsync(FluentDocker.Model.Drivers.CommandResponse<IList<Volume>>.Ok(
              []));
    }

    #endregion
  }
}
