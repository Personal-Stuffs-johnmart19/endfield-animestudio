#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace AnimeStudio.GUI;

internal static class CliArguments
{
    public static List<string> Split(string line)
    {
        var args = new List<string>();
        var index = 0;
        while (index < line.Length)
        {
            if (char.IsWhiteSpace(line[index]))
            {
                index++;
                continue;
            }

            var value = new StringBuilder();
            var quoted = false;
            while (index < line.Length && (quoted || !char.IsWhiteSpace(line[index])))
            {
                var start = index;
                while (index < line.Length && line[index] == '\\')
                    index++;
                var slashes = index - start;
                if (index < line.Length && line[index] == '"')
                {
                    value.Append('\\', slashes / 2);
                    index++;
                    if (slashes % 2 != 0)
                        value.Append('"');
                    else if (quoted && index < line.Length && line[index] == '"')
                    {
                        value.Append('"');
                        index++;
                    }
                    else
                        quoted = !quoted;
                    continue;
                }

                value.Append('\\', slashes);
                if (index < line.Length && (quoted || !char.IsWhiteSpace(line[index])))
                    value.Append(line[index++]);
            }
            if (quoted)
                throw new FormatException("Close the quoted argument before running the command.");
            args.Add(value.ToString());
        }
        return args;
    }

    public static string Quote(string value)
    {
        if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '\r', '\n', '"', '&', '|', '<', '>', '^', '(', ')' }) < 0)
            return value;

        var argument = new StringBuilder().Append('"');
        var slashes = 0;
        foreach (var character in value)
        {
            if (character == '\\')
            {
                slashes++;
                continue;
            }
            argument.Append('\\', character == '"' ? slashes * 2 + 1 : slashes);
            argument.Append(character);
            slashes = 0;
        }
        return argument.Append('\\', slashes * 2).Append('"').ToString();
    }
}
