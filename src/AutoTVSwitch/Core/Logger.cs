using System;
using System.Collections.Generic;
using System.IO;

namespace AutoTVSwitch.Core
{
    public enum LogLevel { Info, Success, Warning, Error }

    public sealed class LogEntry
    {
        public DateTime Time { get; init; }
        public LogLevel Level { get; init; }
        public string Message { get; init; } = "";
        public string TimeText => Time.ToString("MM-dd HH:mm:ss");
        public string Glyph => Level switch
        {
            LogLevel.Success => "\uE73E",
            LogLevel.Warning => "\uE7BA",
            LogLevel.Error => "\uEA39",
            _ => "\uE946"
        };
    }

    public static class Logger
    {
        private static readonly object Sync = new();
        private static readonly List<LogEntry> Buffer = new();
        public static event Action<LogEntry>? Logged;

        public static IReadOnlyList<LogEntry> Entries { get { lock (Sync) return Buffer.ToArray(); } }

        public static string FormatEntries()
        {
            LogEntry[] snapshot;
            lock (Sync) snapshot = Buffer.ToArray();
            var lines = new string[snapshot.Length];
            for (int i = 0; i < snapshot.Length; i++)
            {
                var e = snapshot[i];
                lines[i] = $"{e.Time:yyyy-MM-dd HH:mm:ss} [{e.Level}] {e.Message}";
            }
            return string.Join(Environment.NewLine, lines);
        }

        public static void Info(string m) => Write(LogLevel.Info, m);
        public static void Success(string m) => Write(LogLevel.Success, m);
        public static void Warn(string m) => Write(LogLevel.Warning, m);
        public static void Error(string m) => Write(LogLevel.Error, m);

        private static void Write(LogLevel level, string message)
        {
            var e = new LogEntry { Time = DateTime.Now, Level = level, Message = message };
            lock (Sync)
            {
                Buffer.Add(e);
                if (Buffer.Count > 500) Buffer.RemoveRange(0, Buffer.Count - 500);
                try
                {
                    Directory.CreateDirectory(AppSettings.Folder);
                    var file = Path.Combine(AppSettings.Folder, "log.txt");
                    if (File.Exists(file) && new FileInfo(file).Length > 1_000_000)
                        File.Move(file, file + ".old", true);
                    File.AppendAllText(file, $"{e.Time:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
                }
                catch { /* logging must never crash the app */ }
            }
            var handlers = Logged;
            if (handlers != null)
            {
                foreach (Action<LogEntry> handler in handlers.GetInvocationList())
                {
                    try { handler(e); } catch { }
                }
            }
        }
    }
}
