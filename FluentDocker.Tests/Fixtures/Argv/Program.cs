using System;
using System.IO;
using System.Text.Json;

// Stand in for the CLI so tests exercise the real process boundary.
if (args is ["run", "--cidfile", var file, ..])
  File.WriteAllText(file, "fixture-id");

Console.WriteLine(JsonSerializer.Serialize(args));
return 0;
