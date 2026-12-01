#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;

namespace AnimeStudio.CLI.Packages;

/// <summary>Minimal parser: a command followed by <c>--name value</c> options and <c>--flag</c> switches.</summary>
internal sealed class Args
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);

    public Args(string[] argv)
    {
        var i = 0;
        if (argv.Length > 0 && !argv[0].StartsWith("--", StringComparison.Ordinal)) { Command = argv[0]; i = 1; }
        for (; i < argv.Length; i++)
        {
            var a = argv[i];
            if (!a.StartsWith("--", StringComparison.Ordinal)) throw new UsageException($"Unexpected argument '{a}'.");
            var name = a[2..];
            string? value = null;
            var eq = name.IndexOf('=');
            if (eq >= 0) { value = name[(eq + 1)..]; name = name[..eq]; }
            else if (i + 1 < argv.Length && !argv[i + 1].StartsWith("--", StringComparison.Ordinal)) value = argv[++i];
            if (!_options.TryGetValue(name, out var list)) _options[name] = list = [];
            list.Add(value ?? "true");
        }
    }

    public string Command { get; } = "help";

    public bool Flag(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var v) && v[^1] != "false";
    }

    public string? Get(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var v) ? v[^1] : null;
    }

    public string Require(string name) => Get(name) ?? throw new UsageException($"--{name} is required.");

    public IReadOnlyList<string> List(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var v)
            ? v.SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList()
            : [];
    }

    public int Int(string name, int fallback)
    {
        var s = Get(name);
        if (s is null) return fallback;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new UsageException($"--{name} expects an integer.");
    }

    public void EnsureAllUsed()
    {
        var unknown = _options.Keys.Where(k => !_used.Contains(k)).ToList();
        if (unknown.Count > 0) throw new UsageException("Unknown option(s): " + string.Join(", ", unknown.Select(u => "--" + u)));
    }
}

internal sealed class UsageException(string message) : Exception(message);
