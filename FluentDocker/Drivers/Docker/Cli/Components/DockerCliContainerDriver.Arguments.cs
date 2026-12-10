using System;
using System.Collections.Generic;
using System.Linq;

namespace FluentDocker.Drivers.Docker.Cli.Components
{
  public partial class DockerCliContainerDriver
  {
    private static string BuildContainerArguments(ContainerCreateConfig config)
    {
      var args = new List<string>();

      void Option(string flag, string value)
      {
        if (!string.IsNullOrEmpty(value))
        {
          args.Add(flag);
          args.Add(value);
        }
      }

      void Options(string flag, IEnumerable<string> values)
      {
        if (values != null)
        {
          foreach (var value in values)
            Option(flag, value);
        }
      }

      Option("--name", config.Name);
      Options("-e", config.Environment?.Select(e => $"{e.Key}={e.Value}"));
      Options("-p", config.PortBindings?.Select(p => $"{p.Value}:{p.Key}"));
      Options("-v", config.Volumes?.Select(v => $"{v.Key}:{v.Value}"));

      Options("--network", NetworkArguments(config));
      Option("--ip", config.Ipv4Address);
      Option("--ip6", config.Ipv6Address);

      Options("--label", config.Labels?.Select(l => $"{l.Key}={l.Value}"));
      Option("-w", config.WorkingDirectory);
      Option("-u", config.User);
      Option("--restart", config.RestartPolicy);
      Option("--hostname", config.Hostname);

      Option("--memory", config.MemoryLimit?.ToString());
      Option("--cpu-shares", config.CpuShares?.ToString());

      Options("--link", config.Links);
      Options("--cap-add", config.CapAdd);
      Options("--cap-drop", config.CapDrop);
      Options("--security-opt", config.SecurityOpt);

      Option("--shm-size", config.ShmSize?.ToString());
      Option("--platform", config.Platform);
      Option("--runtime", config.Runtime);

      Options("--tmpfs", config.Tmpfs?.Select(t => string.IsNullOrEmpty(t.Value) ? t.Key : $"{t.Key}:{t.Value}"));
      Options("--device", config.Devices?.Select(d => d.Key == d.Value ? d.Key : $"{d.Key}:{d.Value}"));

      Options("--dns", config.Dns);
      Options("--add-host", config.ExtraHosts?.Select(h => $"{h.Key}:{h.Value}"));

      Option("--stop-signal", config.StopSignal);
      Option("--stop-timeout", config.StopTimeout?.ToString());

      if (config.Privileged)
        args.Add("--privileged");

      if (config.AutoRemove)
        args.Add("--rm");

      if (config.ReadonlyRootfs)
        args.Add("--read-only");

      if (config.Tty)
        args.Add("-t");

      if (config.Interactive)
        args.Add("-i");

      if (config.HealthCheck is { } health)
      {
        switch (health.Test)
        {
          case ["NONE"]:
            args.Add("--no-healthcheck");
            break;

          case ["CMD-SHELL", var command]:
            args.Add("--health-cmd");
            args.Add(command);
            break;

          case ["CMD", ..]:
            throw new ArgumentException(
                "Docker CLI --health-cmd only supports CMD-SHELL. Use the Docker API for an exec-form CMD health check.");

          case ["NONE" or "CMD-SHELL", ..]:
            throw new ArgumentException(
                "Expected [NONE] or [CMD-SHELL, command] for the Docker CLI health check.");

          case { Length: > 0 }:
            // Preserve the existing shorthand for a shell command.
            Option("--health-cmd", string.Join(" ", health.Test));
            break;
        }

        Option("--health-interval", health.Interval);
        Option("--health-timeout", health.Timeout);
        Option("--health-start-period", health.StartPeriod);

        if (health.Retries > 0)
          Option("--health-retries", health.Retries.ToString());
      }

      if (config.Entrypoint is { Length: > 0 })
      {
        args.Add("--entrypoint");
        args.Add(config.Entrypoint[0]);
      }

      args.Add(config.Image);

      if (config.Entrypoint is { Length: > 1 })
        args.AddRange(config.Entrypoint.Skip(1));

      if (config.Command != null)
        args.AddRange(config.Command);

      return string.Join(" ", args.Select(QuoteArgumentIfNeeded));
    }

    private static IEnumerable<string> NetworkArguments(ContainerCreateConfig config)
    {
      var networks = new List<string>();

      if (!string.IsNullOrEmpty(config.NetworkMode))
        networks.Add(config.NetworkMode);

      if (config.Networks != null)
        networks.AddRange(config.Networks);

      if (config.NetworkAliases != null)
        networks.AddRange(config.NetworkAliases.Keys);

      foreach (var network in networks.Distinct(StringComparer.Ordinal))
      {
        if (config.NetworkAliases != null &&
            config.NetworkAliases.TryGetValue(network, out var aliases) &&
            aliases is { Count: > 0 })
        {
          var fields = aliases.Select(alias => $"alias={alias}").Prepend($"name={network}");
          yield return string.Join(",", fields.Select(QuoteCsvField));
        }
        else
        {
          yield return network;
        }
      }
    }

    // Extended --network options are parsed as one CSV record by the Docker CLI.
    private static string QuoteCsvField(string field) =>
        field.IndexOfAny([',', '"', '\r', '\n']) < 0 ? field : "\"" + field.Replace("\"", "\"\"") + "\"";
  }
}
