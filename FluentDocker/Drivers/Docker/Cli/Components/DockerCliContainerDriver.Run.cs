using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FluentDocker.Common;
using FluentDocker.Model.Drivers;

namespace FluentDocker.Drivers.Docker.Cli.Components
{
  /// <summary>
  /// Docker CLI container driver - run and wait operations.
  /// </summary>
  public partial class DockerCliContainerDriver
  {
    #region Run and Wait Operations

    /// <inheritdoc />
    public async Task<CommandResponse<ContainerRunResult>> RunAsync(
        DriverContext context,
        ContainerCreateConfig config,
        CancellationToken cancellationToken = default)
    {
      // Use --cidfile for race-free container ID discovery in non-detached mode.
      string cidFile = null;
      try
      {
        var args = new List<string> { "run" };

        if (config.Detach)
          args.Add("-d");

        if (!config.Detach)
        {
          cidFile = Path.Combine(Path.GetTempPath(), $"docker-cid-{Guid.NewGuid():N}");
          args.Add($"--cidfile {QuoteArgumentIfNeeded(cidFile)}");
        }

        args.Add(BuildContainerArguments(config));

        var result = await ExecuteCommandAsync(string.Join(" ", args), cancellationToken).ConfigureAwait(false);

        if (!result.Success)
        {
          return CommandResponse<ContainerRunResult>.Fail(
              result.Error ?? "Container run failed",
              ErrorCodes.Container.CreateFailed,
              CreateErrorContext(context, "RunContainer", result),
              result.ExitCode);
        }

        var runResult = new ContainerRunResult();

        if (config.Detach)
        {
          // When detached, output is the container ID
          runResult.Id = result.Output.Trim();
        }
        else
        {
          // When not detached, output is the container's stdout/stderr
          runResult.Output = result.Output;

          // Read container ID from --cidfile (race-free, set earlier in args).
          if (cidFile != null && File.Exists(cidFile))
          {
            runResult.Id = (await File.ReadAllTextAsync(cidFile, cancellationToken)).Trim();
          }
        }

        return CommandResponse<ContainerRunResult>.Ok(runResult);
      }
      catch (Exception ex)
      {
        return CommandResponse<ContainerRunResult>.Fail(ex.Message, ErrorCodes.Container.CreateFailed);
      }
      finally
      {
        if (cidFile != null && File.Exists(cidFile))
        {
          try
          { File.Delete(cidFile); }
          catch { /* best effort cleanup */ }
        }
      }
    }

    /// <inheritdoc />
    public async Task<CommandResponse<ContainerWaitResult>> WaitAsync(
        DriverContext context,
        string containerId,
        CancellationToken cancellationToken = default)
    {
      try
      {
        var result = await ExecuteCommandAsync($"wait {QuoteArgumentIfNeeded(containerId)}", cancellationToken).ConfigureAwait(false);

        if (!result.Success)
        {
          return CommandResponse<ContainerWaitResult>.Fail(
              result.Error ?? "Container wait failed",
              ErrorCodes.Container.WaitFailed,
              CreateErrorContext(context, "WaitContainer", result),
              result.ExitCode);
        }

        _ = int.TryParse(result.Output.Trim(), out var exitCode);

        return CommandResponse<ContainerWaitResult>.Ok(
            new ContainerWaitResult { ExitCode = exitCode });
      }
      catch (Exception ex)
      {
        return CommandResponse<ContainerWaitResult>.Fail(ex.Message, ErrorCodes.Container.WaitFailed);
      }
    }

    #endregion
  }
}
