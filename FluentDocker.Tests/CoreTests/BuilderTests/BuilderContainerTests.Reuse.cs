using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentDocker.Builders;
using FluentDocker.Common;
using FluentDocker.Drivers;
using FluentDocker.Model.Containers;
using FluentDocker.Model.Drivers;
using FluentDocker.Services;
using Moq;
using Xunit;

namespace FluentDocker.Tests.CoreTests.BuilderTests
{
  public partial class BuilderContainerTests
  {
    private Builder ExistingContainer(bool running)
    {
      MockPack.SetupContainerList(new Container { Id = "existing", Name = "/web" })
          .SetupContainerInspect("existing", running)
          .SetupContainerStart()
          .SetupContainerStop()
          .SetupContainerRemove();

      return new Builder().WithinDriver(DriverId, Kernel);
    }

    [Fact]
    public async Task Reuse_RepeatedBuildRunsReadinessForEachLinkedContainer()
    {
      var builder = ExistingContainer(true);
      var ready = new List<string>();

      builder.UseContainer(c => c
          .UseImage("nginx")
          .WithLink("database")
          .Wait((service, _) =>
          {
            ready.Add(service.Id);
            return -1;
          }));

      foreach (var id in new[] { "first", "second" })
      {
        MockPack.SetupContainerCreate(id);
        await using var results = await builder.BuildAsync(cancellationToken: TestContext.Current.CancellationToken);
      }

      Assert.Equal(new[] { "first", "second" }, ready);
    }

    [Fact]
    public async Task Reuse_RetryDoesNotRunDeferredWaitForRolledBackContainer()
    {
      var builder = ExistingContainer(true);
      var ready = new List<string>();
      var firstAttempt = true;

      MockPack.SetupContainerList().SetupContainerCreate("rolled-back");

      builder
          .UseContainer(c => c
              .UseImage("nginx")
              .WithName("web")
              .WithLink("database")
              .ReuseIfExists()
              .Wait((service, _) =>
              {
                ready.Add(service.Id);
                return -1;
              }))
          .UseContainer(c => c
              .UseImage("helper")
              .Wait((_, _) =>
              {
                if (firstAttempt)
                  throw new InvalidOperationException("first build failed");

                return -1;
              }));

      var ct = TestContext.Current.CancellationToken;
      await Assert.ThrowsAsync<InvalidOperationException>(() => builder.BuildAsync(cancellationToken: ct));

      firstAttempt = false;
      MockPack.SetupContainerList(new Container { Id = "existing", Name = "/web" })
          .SetupContainerCreate("helper");

      await using var results = await builder.BuildAsync(cancellationToken: ct);

      Assert.Equal(new[] { "existing" }, ready);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reuse_RollbackRemovesKeptContainerAfterWaitFailure(bool failOnLinkedContainer)
    {
      var builder = ExistingContainer(true);
      MockPack.SetupContainerCreate("new");

      int Fail(IContainerService _, int iteration) => throw new InvalidOperationException("wait failed");

      builder.UseContainer(c =>
      {
        c.UseImage("nginx")
            .KeepContainer()
            .KeepRunning();

        if (failOnLinkedContainer)
          c.WithLink("database").Wait(Fail);
      });

      if (!failOnLinkedContainer)
        builder.UseContainer(c => c
            .UseImage("nginx")
            .WithName("web")
            .ReuseIfExists()
            .Wait(Fail));

      await Assert.ThrowsAsync<InvalidOperationException>(() =>
          builder.BuildAsync(cancellationToken: TestContext.Current.CancellationToken));

      MockPack.ContainerDriver.Verify(d => d.RemoveAsync(It.IsAny<DriverContext>(), "new", true, false,
          It.IsAny<CancellationToken>()), Times.Once());
      Assert.DoesNotContain(MockPack.ContainerDriver.Invocations, i =>
          i.Method.Name == "RemoveAsync" && Equals(i.Arguments[1], "existing"));
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public async Task Reuse_RunsHooksAndWaitOnce(bool reuse, bool running, bool linked)
    {
      var id = reuse ? "existing" : "new";
      var builder = ExistingContainer(running);
      MockPack.SetupContainerCreate("new");
      var order = new List<string>();

      MockPack.ContainerDriver.Setup(d => d.CopyToAsync(It.IsAny<DriverContext>(), id,
          It.IsAny<string>(), "/file", It.IsAny<CancellationToken>()))
          .Callback(() => order.Add("copy"))
          .ReturnsAsync(CommandResponse<Unit>.Ok(Unit.Default));

      MockPack.ContainerDriver.Setup(d => d.ExecAsync(It.IsAny<DriverContext>(), id,
          It.IsAny<ExecConfig>(), It.IsAny<CancellationToken>()))
          .Callback(() => order.Add("exec"))
          .ReturnsAsync(CommandResponse<ExecResult>.Ok(new ExecResult()));

      var file = Path.ChangeExtension(typeof(BuilderContainerTests).Assembly.Location, ".runtimeconfig.json");

      var results = await builder
          .UseContainer(c =>
          {
            c.UseImage("nginx")
                .WithName("web")
                .CopyToOnStart(file, "/file")
                .ExecuteOnRunning("setup")
                .Wait((service, _) =>
                {
                  Assert.Equal(ServiceRunningState.Running, service.State);
                  order.Add("wait");
                  return -1;
                });

            if (reuse)
              c.ReuseIfExists();

            if (linked)
              c.WithLink("database");
          })
          .BuildAsync(cancellationToken: TestContext.Current.CancellationToken);

      var container = Assert.Single(results.Containers);
      Assert.Equal(id, container.Id);
      Assert.Equal(ServiceRunningState.Running, container.State);
      Assert.Equal(new[] { "copy", "wait", "exec" }, order);

      MockPack.ContainerDriver.Verify(d => d.StartAsync(It.IsAny<DriverContext>(), id,
          It.IsAny<CancellationToken>()), reuse && running ? Times.Never() : Times.Once());
      Assert.Equal(!reuse, MockPack.ContainerDriver.Invocations.Any(call => call.Method.Name == "CreateAsync"));

      await results.DisposeAllAsync();

      Assert.Contains(MockPack.ContainerDriver.Invocations, i => i.Method.Name == "RemoveAsync");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Reuse_ManualStartAndDisposalHonorConfiguration(bool keepContainer, bool keepRunning)
    {
      var waits = 0;

      var results = await ExistingContainer(true)
          .UseContainer(c =>
          {
            c.UseImage("nginx")
                .WithName("web")
                .ReuseIfExists()
                .Wait((_, _) =>
                {
                  waits++;
                  return -1;
                });

            if (keepContainer)
              c.KeepContainer();

            if (keepRunning)
              c.KeepRunning();
          })
          .BuildAsync(cancellationToken: TestContext.Current.CancellationToken);

      var service = Assert.Single(results.Containers);

      await service.StopAsync(TestContext.Current.CancellationToken);
      await service.StartAsync(TestContext.Current.CancellationToken);

      Assert.Equal(1, waits);

      MockPack.ContainerDriver.Invocations.Clear();

      await results.DisposeAllAsync();

      Assert.Equal(!keepRunning, MockPack.ContainerDriver.Invocations.Any(i => i.Method.Name == "StopAsync"));
      Assert.Equal(!keepContainer, MockPack.ContainerDriver.Invocations.Any(i => i.Method.Name == "RemoveAsync"));
    }

    [Fact]
    public async Task Reuse_InspectFailurePreservesDiagnostics()
    {
      var builder = ExistingContainer(true);
      var context = new ErrorContext();

      MockPack.ContainerDriver.Setup(d => d.InspectAsync(It.IsAny<DriverContext>(), "existing",
          It.IsAny<CancellationToken>()))
          .ReturnsAsync(CommandResponse<Container>.Fail("offline", "CNT_007", context));

      var error = await Assert.ThrowsAsync<DriverException>(() => builder
          .UseContainer(c => c.UseImage("nginx").WithName("web").ReuseIfExists())
          .BuildAsync(cancellationToken: TestContext.Current.CancellationToken));

      Assert.Same(context, error.Context);
      Assert.Equal("CNT_007", error.ErrorCode);
      Assert.Contains("offline", error.Message);
      Assert.DoesNotContain(MockPack.ContainerDriver.Invocations, i => i.Method.Name == "StartAsync");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Reuse_RollbackOnlyRemovesNewContainer(bool failOnReuse, bool cancel)
    {
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

      int Fail(IContainerService service, int iteration)
      {
        if (cancel)
          cts.Cancel();

        cts.Token.ThrowIfCancellationRequested();
        throw new InvalidOperationException("wait failed");
      }

      var builder = ExistingContainer(true);
      MockPack.SetupContainerCreate("new");

      if (failOnReuse)
        builder.UseContainer(c => c.UseImage("nginx"))
            .UseContainer(c => c
                .UseImage("nginx")
                .WithName("web")
                .ReuseIfExists()
                .Wait(Fail));
      else
        builder.UseContainer(c => c
                .UseImage("nginx")
                .WithName("web")
                .ReuseIfExists())
            .UseContainer(c => c.UseImage("nginx").Wait(Fail));

      var error = await Record.ExceptionAsync(() => builder.BuildAsync(cancellationToken: cts.Token));

      if (cancel)
        Assert.IsAssignableFrom<OperationCanceledException>(error);
      else
        Assert.IsType<InvalidOperationException>(error);

      var cleanup = MockPack.ContainerDriver.Invocations.Where(i => i.Method.Name is "StopAsync" or "RemoveAsync");
      Assert.DoesNotContain(cleanup, i => Equals(i.Arguments[1], "existing"));
      Assert.Contains(cleanup, i => i.Method.Name == "RemoveAsync" && Equals(i.Arguments[1], "new"));
    }
  }
}
