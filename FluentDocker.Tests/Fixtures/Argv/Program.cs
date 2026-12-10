using System;
using System.IO;
using System.Text.Json;

if (args is ["service", "ls", ..])
{
  Console.WriteLine("""{"ID":"one","Name":"web","Image":"nginx:alpine","Mode":"replicated","Replicas":"1/1","Ports":""}""");
  Console.WriteLine("""{"ID":"two","Name":"proxy","Replicas":"2/2","Ports":"*:80->80/tcp, *:443->443/tcp"}""");
  return 0;
}

if (args is ["info", "--format", ..])
{
  Console.WriteLine("""{"ServerVersion":"29.0","OSType":"linux","Name":"runner","Runtimes":{"runc":{"path":"runc"}},"Swarm":{"LocalNodeState":"active"}}""");
  return 0;
}

if (args is ["network", "ls", ..])
{
  const string id = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

  Console.WriteLine(JsonSerializer.Serialize(new
  {
    ID = Array.IndexOf(args, "--no-trunc") >= 0 ? id : id[..12],
    Name = "shared",
    Driver = "bridge",
    Scope = "local",
    IPv6 = "false",
    Internal = "true",
    Labels = "team=qa,env=test"
  }));

  Console.WriteLine("{broken");
  Console.WriteLine("""{"ID":"bad","Name":"invalid","IPv6":"unknown"}""");
  Console.WriteLine("""{"ID":"abcd12345679","Name":"local","IPv6":true,"Internal":false,"Labels":{"team":"dev"}}""");

  return 0;
}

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
