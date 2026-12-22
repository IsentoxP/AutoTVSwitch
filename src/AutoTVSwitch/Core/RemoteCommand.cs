using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AutoTVSwitch.Core
{
    public enum CommandKind { Show, Tray, Exit, Desktop, Tv, Toggle }

    /// <summary>
    /// A command-line request. The first instance runs it itself; every later start hands it to the
    /// running instance over a named pipe, so Stream Deck, Task Scheduler or scripts can drive the app.
    /// </summary>
    public sealed record RemoteCommand(CommandKind Kind, string Argument = "")
    {
        public static string PipeName => $"AutoTVSwitch.Control.{Process.GetCurrentProcess().SessionId}";

        public static RemoteCommand Parse(IReadOnlyList<string> args)
        {
            for (int i = 0; i < args.Count; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--exit": return new(CommandKind.Exit);
                    case "--desktop": return new(CommandKind.Desktop);
                    case "--toggle": return new(CommandKind.Toggle);
                    case "--tv":
                        // Accept unquoted names as well: --tv 120 Hz Gaming
                        return new(CommandKind.Tv, string.Join(' ', args.Skip(i + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal))).Trim());
                    case "--tray": return new(CommandKind.Tray);
                }
            }
            return new(CommandKind.Show);
        }

        internal string Serialize() => $"{Kind}\t{Argument.Replace('\r', ' ').Replace('\n', ' ')}";

        internal static RemoteCommand? Deserialize(string? line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            var parts = line.Split('\t', 2);
            return Enum.TryParse<CommandKind>(parts[0], out var kind) && Enum.IsDefined(kind)
                ? new RemoteCommand(kind, parts.Length > 1 ? parts[1].Trim() : "")
                : null;
        }

        /// <summary>Finds a mode by name, ID, or 1-based position; an empty argument selects the default mode.</summary>
        internal static TvMode? FindMode(AppSettings settings, string argument)
        {
            if (string.IsNullOrWhiteSpace(argument)) return settings.DefaultTvMode;
            var a = argument.Trim();
            return settings.TvModes.FirstOrDefault(m => m.Name.Equals(a, StringComparison.OrdinalIgnoreCase))
                ?? settings.TvModes.FirstOrDefault(m => m.Id.Equals(a, StringComparison.OrdinalIgnoreCase))
                ?? (int.TryParse(a, out int n) && n >= 1 && n <= settings.TvModes.Count ? settings.TvModes[n - 1] : null);
        }

        /// <summary>Sends this command to the running instance. False if none answered.</summary>
        public bool Send(string pipeName, int timeoutMs = 3000)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                pipe.Connect(timeoutMs);
                using var writer = new StreamWriter(pipe);
                writer.WriteLine(Serialize());
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Accepts commands from later app starts (same Windows user only) until cancelled.</summary>
        public static async Task ListenAsync(string pipeName, Action<RemoteCommand> handle, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(pipe);
                    // A client that connects but never writes must not block later commands.
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(2000);
                    var command = Deserialize(await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false));
                    if (command != null) handle(command);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Logger.Warn("Command listener error: " + ex.Message);
                    try { await Task.Delay(1000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
            }
        }
    }
}
