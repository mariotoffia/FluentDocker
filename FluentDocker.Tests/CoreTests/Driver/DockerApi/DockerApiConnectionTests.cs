using System;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FluentDocker.Drivers.Docker.Api.Connection;
using Xunit;

namespace FluentDocker.Tests.CoreTests.Driver.DockerApi
{
  /// <summary>Tests for DockerApiConnection and DockerApiConnectionConfig.</summary>
  [Trait("Category", "Unit")]
  public class DockerApiConnectionTests
  {
    #region GetDefaultHost

    [Fact]
    public void GetDefaultHost_OnCurrentPlatform_ReturnsExpectedScheme()
    {
      // GetDefaultHost is internal static, invoke via reflection
      var method = typeof(DockerApiConnection).GetMethod(
          "GetDefaultHost",
          BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
      Assert.NotNull(method);

      var result = (string)method.Invoke(null, null);
      Assert.NotNull(result);

      if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        Assert.StartsWith("npipe:", result);
      else
        Assert.Equal("unix:///var/run/docker.sock", result);
    }

    #endregion

    #region Config Defaults

    [Fact]
    public void Config_DefaultValues_AreCorrect()
    {
      var config = new DockerApiConnectionConfig();

      Assert.Equal(TimeSpan.FromSeconds(30), config.ConnectionTimeout);
      Assert.Equal(TimeSpan.FromMinutes(5), config.RequestTimeout);
      Assert.True(config.VerifyTls);
      Assert.Null(config.ApiVersion);
      Assert.Null(config.Host);
      Assert.Null(config.CertificatePath);
    }

    [Fact]
    public void Config_CustomValues_AreRetained()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://remote:2375",
        CertificatePath = "/certs",
        VerifyTls = false,
        ConnectionTimeout = TimeSpan.FromSeconds(10),
        RequestTimeout = TimeSpan.FromMinutes(2),
        ApiVersion = "1.43"
      };

      Assert.Equal("tcp://remote:2375", config.Host);
      Assert.Equal("/certs", config.CertificatePath);
      Assert.False(config.VerifyTls);
      Assert.Equal(TimeSpan.FromSeconds(10), config.ConnectionTimeout);
      Assert.Equal(TimeSpan.FromMinutes(2), config.RequestTimeout);
      Assert.Equal("1.43", config.ApiVersion);
    }

    #endregion

    #region Constructor - Transport Selection

    [Fact]
    public async Task Constructor_UnixScheme_CreatesHandler()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "unix:///var/run/docker.sock",
        ApiVersion = "1.45"
      };

      await using var conn = new DockerApiConnection(config);
      Assert.NotNull(conn);
    }

    [Fact]
    public async Task Constructor_TcpScheme_CreatesHandler()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:2375",
        ApiVersion = "1.45"
      };

      await using var conn = new DockerApiConnection(config);
      Assert.NotNull(conn);
    }

    [Fact]
    public async Task Constructor_HttpsScheme_CreatesHandler()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "https://localhost:2376",
        VerifyTls = false,
        ApiVersion = "1.45"
      };

      await using var conn = new DockerApiConnection(config);
      Assert.NotNull(conn);
    }

    [Fact]
    public void Constructor_InvalidScheme_ThrowsArgumentException()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "ftp://localhost",
        ApiVersion = "1.45"
      };

      Assert.Throws<ArgumentException>(() => new DockerApiConnection(config));
    }

    #endregion

    [Theory]
    [InlineData("npipe:////./pipe/docker_engine", "docker_engine")]
    [InlineData("npipe:////./pipe/dockerDesktopLinuxEngine", "dockerDesktopLinuxEngine")]
    [InlineData("npipe://./pipe/dockerDesktopLinuxEngine", "dockerDesktopLinuxEngine")]
    [InlineData("npipe://./dockerDesktopLinuxEngine", "dockerDesktopLinuxEngine")]
    [InlineData("npipe://localhost/pipe/docker_engine", "docker_engine")]
    [InlineData("npipe:///pipe/local%20pipe", "local pipe")]
    public void NamedPipeEndpoint_NormalizesLocalUris(string host, string name)
    {
      var method = typeof(DockerApiConnection).GetMethod("ParseNamedPipeEndpoint",
          BindingFlags.NonPublic | BindingFlags.Static);

      Assert.NotNull(method);
      Assert.Equal((".", name), Assert.IsType<(string, string)>(method.Invoke(null, [new Uri(host)])));
    }

    [Theory]
    [InlineData("npipe:////./pipe/")]
    [InlineData("npipe://./pipe/")]
    [InlineData("npipe://./pipe/%20")]
    [InlineData("npipe://./pipe/a%2Fb")]
    [InlineData("npipe:////server/pipe/docker_engine")]
    [InlineData("npipe://server/pipe/docker_engine")]
    public void NamedPipeEndpoint_RejectsMissingOrAmbiguousName(string host)
    {
      var error = Assert.Throws<ArgumentException>(() =>
          new DockerApiConnection(new DockerApiConnectionConfig { Host = host }));

      Assert.Contains("pipe", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PingAsync_CanonicalNamedPipe_ReachesLocalServer()
    {
      if (!OperatingSystem.IsWindows())
        return;

      var name = $"fd-{Guid.NewGuid():N}";
      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
      timeout.CancelAfter(TimeSpan.FromSeconds(5));
      var ct = timeout.Token;

      await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
          PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

      await using var connection = new DockerApiConnection(new DockerApiConnectionConfig
      {
        Host = $"npipe:////./pipe/{name}",
        ConnectionTimeout = TimeSpan.FromSeconds(2)
      });

      var ping = connection.PingAsync(ct);
      await server.WaitForConnectionAsync(ct);

      using var reader = new StreamReader(server, leaveOpen: true);
      Assert.StartsWith("GET /_ping HTTP/", await reader.ReadLineAsync(ct));

      while (await reader.ReadLineAsync(ct) is { Length: > 0 })
      {
      }

      await server.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK"u8.ToArray(), ct);

      Assert.True(await ping);
    }

    #region PingAsync

    [Fact]
    public async Task PingAsync_WhenNoDockerRunning_ReturnsFalse()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:1",
        ApiVersion = "1.45",
        ConnectionTimeout = TimeSpan.FromSeconds(1),
        RequestTimeout = TimeSpan.FromSeconds(2)
      };

      await using var conn = new DockerApiConnection(config);
      var result = await conn.PingAsync(TestContext.Current.CancellationToken);

      Assert.False(result);
    }

    #endregion

    #region ApiVersion

    [Fact]
    public async Task ApiVersion_WhenSetInConfig_ReturnsConfigValue()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:2375",
        ApiVersion = "1.43"
      };

      await using var conn = new DockerApiConnection(config);
      Assert.Equal("1.43", conn.ApiVersion);
    }

    [Fact]
    public async Task ApiVersion_WhenNotSetInConfig_IsNull()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:2375"
      };

      await using var conn = new DockerApiConnection(config);
      Assert.Null(conn.ApiVersion);
    }

    #endregion

    #region Version Negotiation State

    [Fact]
    public async Task ApiVersion_WhenSetInConfig_SkipsNegotiation()
    {
      // When ApiVersion is pre-set, the negotiation state object should
      // reflect it immediately without needing a network call.
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:2375",
        ApiVersion = "1.45"
      };

      await using var conn = new DockerApiConnection(config);

      // The negotiation state should hold the configured version atomically.
      Assert.Equal("1.45", conn.ApiVersion);
      Assert.True(conn.IsVersionNegotiated);
    }

    [Fact]
    public async Task ApiVersion_WhenNotSetInConfig_NegotiationNotCompleted()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:2375"
      };

      await using var conn = new DockerApiConnection(config);

      // No version set and no negotiation yet
      Assert.Null(conn.ApiVersion);
      Assert.False(conn.IsVersionNegotiated);
    }

    #endregion

    #region DisposeAsync

    [Fact]
    public async Task DisposeAsync_CompletesWithoutError()
    {
      var config = new DockerApiConnectionConfig
      {
        Host = "tcp://localhost:2375",
        ApiVersion = "1.45"
      };

      var conn = new DockerApiConnection(config);
      await conn.DisposeAsync();
      // No exception means success
    }

    #endregion
  }
}
