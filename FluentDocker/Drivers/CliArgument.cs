using System;
using System.Buffers;
using System.Text;

namespace FluentDocker.Drivers
{
  internal static class CliArgument
  {
    private static readonly SearchValues<char> QuoteCharacters =
        SearchValues.Create([' ', '\t', '\n', '\r', ';', '&', '|', '>', '<', '"', '\'', '$', '`', '!', '*', '?']);

    // Encode a single ProcessStartInfo.Arguments token. Backslashes are literal
    // except before a quote or the closing delimiter.
    internal static string Quote(string value, bool alwaysQuote = false)
    {
      if (string.IsNullOrEmpty(value))
        return "\"\"";

      if (!alwaysQuote && value.AsSpan().IndexOfAny(QuoteCharacters) < 0)
        return value;

      var result = new StringBuilder().Append('"');
      var backslashes = 0;

      foreach (var c in value)
      {
        if (c == '\\')
        {
          backslashes++;
          continue;
        }

        result.Append('\\', c == '"' ? 2 * backslashes + 1 : backslashes);
        result.Append(c);
        backslashes = 0;
      }

      return result.Append('\\', 2 * backslashes).Append('"').ToString();
    }
  }
}
