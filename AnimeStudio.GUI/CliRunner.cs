#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AnimeStudio.GUI
{
    /// <summary>
    /// Runs AnimeStudio.CLI commands for a window: one or more argument lists in sequence, output lines delivered on
    /// the UI thread, cancellable, with the exit code of each run. The GUI's tools all go through the CLI so a run can
    /// be repeated from the command line exactly.
    /// </summary>
    internal sealed class CliRunner
    {
        private readonly Control _owner;
        private readonly Action<string> _onLine;
        private readonly ConcurrentQueue<string> _pending = new();
        private Process? _process;
        private bool _cancelled;

        public CliRunner(Control owner, Action<string> onLine)
        {
            _owner = owner;
            _onLine = onLine;
        }

        public bool Running => _process != null;
        public bool Cancelled => _cancelled;

        /// <summary>Formats an argument list the way a shell would need it, for the log and for copying.</summary>
        public static string CommandLine(IEnumerable<string> arguments)
        {
            var parts = new List<string> { "AnimeStudio.CLI" };
            foreach (var argument in arguments)
                parts.Add(argument.Length == 0 || argument.IndexOfAny(new[] { ' ', '\t', '"', '&', '|', '<', '>', '^' }) >= 0
                    ? "\"" + argument.Replace("\"", "\\\"") + "\"" : argument);
            return string.Join(" ", parts);
        }

        /// <summary>Runs each argument list in turn; stops at the first non-zero exit other than 2 (finished with reported failures).</summary>
        public async Task<int> RunAsync(IReadOnlyList<IReadOnlyList<string>> runs)
        {
            var cli = DecompileGameForm.FindCli();
            if (cli == null)
            {
                _onLine("The extraction engine (AnimeStudio.CLI.exe) is missing. Keep the CLI and GUI folders from the portable package together.");
                return -1;
            }
            _cancelled = false;
            var worst = 0;
            foreach (var arguments in runs)
            {
                if (_cancelled)
                    break;
                _onLine("> " + CommandLine(arguments));
                var info = new ProcessStartInfo(cli) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                foreach (var argument in arguments)
                    info.ArgumentList.Add(argument);
                info.Environment["DOTNET_ROLL_FORWARD"] = "Major";
                try
                {
                    using var process = new Process { StartInfo = info };
                    if (!process.Start())
                        throw new InvalidOperationException("Could not start the extraction engine.");
                    _process = process;
                    process.OutputDataReceived += (_, e) => Queue(e.Data);
                    process.ErrorDataReceived += (_, e) => Queue(e.Data);
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    await process.WaitForExitAsync();
                    // The parameterless wait also waits for the output handlers to finish, so every line is queued now.
                    process.WaitForExit();
                    Flush();
                    var exit = process.ExitCode;
                    _onLine(_cancelled ? "Stopped." : $"Exit code {exit}.");
                    if (exit != 0)
                        worst = worst == 0 || exit != 2 ? exit : worst;
                    if (exit != 0 && exit != 2)
                        break;
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or System.IO.IOException)
                {
                    _onLine(e.Message);
                    return -1;
                }
                finally
                {
                    _process = null;
                }
            }
            return _cancelled ? -2 : worst;
        }

        // Output arrives on worker threads: lines are queued in order and delivered on the UI thread, and the run
        // drains the queue after the process exits so no line is lost or shown after the exit message.
        private void Queue(string? line)
        {
            if (line == null)
                return;
            _pending.Enqueue(line);
            if (!_owner.IsHandleCreated || _owner.IsDisposed)
                return;
            try
            {
                _owner.BeginInvoke(Flush);
            }
            catch (InvalidOperationException) when (!_owner.IsHandleCreated || _owner.IsDisposed) { }
        }

        private void Flush()
        {
            while (_pending.TryDequeue(out var line))
                if (!_owner.IsDisposed)
                    _onLine(line);
        }

        public void Cancel()
        {
            if (_process == null)
                return;
            _cancelled = true;
            try { _process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception e) { _onLine(e.Message); }
        }
    }
}
