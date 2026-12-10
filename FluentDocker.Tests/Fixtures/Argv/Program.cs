using System;
using System.IO;
using System.Text.Json;

// Stand in for the CLI so tests exercise the real process boundary.
if (args is ["run", "--cidfile", var file, ..])
  File.WriteAllText(file, "fixture-id");

if (args is ["kill", ..])
{
  var error = args[^1] switch
  {
    "success" => null,
    "missing" => "Error response from daemon: No such container: missing",
    "wrapped" => "Error response from daemon: cannot kill container: wrapped: No such container: wrapped",
    "stopped" => "Error response from daemon: cannot kill container: stopped: container abc is not running",
    "invalid" => "invalid signal: BAD",
    _ => "Cannot connect to the Docker daemon."
  };
  if (error != null)
  {
    Console.Error.WriteLine(error);
    return 1;
  }
}

Console.WriteLine(JsonSerializer.Serialize(args));
return 0;
