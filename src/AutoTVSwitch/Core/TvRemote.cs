using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AutoTVSwitch.Native;

namespace AutoTVSwitch.Core
{
    public sealed class TvState
    {
        public bool Awake { get; init; }
        public bool OnHdmi { get; init; }
        public string Activity { get; init; } = "";
    }

    /// <summary>Controls Android TV / Fire OS TVs over wireless ADB.</summary>
    public sealed class TvRemote
    {
        private sealed record WatchRecord(TvState? State, DateTime At);

        private readonly Func<AppSettings> _settings;
        private readonly object _sync = new();
        private string? _scriptsPushedTo;
        private DateTime _lastFailedConnect = DateTime.MinValue;
        private string? _lastFailedSerial;
        private int _pending;          // adb processes still finishing in the background (e.g. closing TV menu)
        private long _adbGeneration;   // incremented on every active ADB use so stale on-demand releases never drop a newer session
        private bool _connected;
        private string? _connectedSerial;
        private Process? _watch;
        private volatile WatchRecord _watchSnap = new(null, DateTime.MinValue);
        private string? _cachedAdbConfigured;
        private string? _cachedAdbPath;

        public string LastError { get; private set; } = "";

        public TvRemote(Func<AppSettings> settings) => _settings = settings;

        // Every adb process is assigned to a job object closed by Windows on exit, ensuring
        // no orphaned adb processes remain even if the app crashes or is killed.
        private static readonly IntPtr Job = CreateKillOnCloseJob();

        private static IntPtr CreateKillOnCloseJob()
        {
            IntPtr job = IntPtr.Zero;
            try
            {
                job = NativeMethods.CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return IntPtr.Zero;
                var info = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                if (!NativeMethods.SetInformationJobObject(job, 9, ref info,
                        System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
                {
                    NativeMethods.CloseHandle(job);
                    return IntPtr.Zero;
                }
                return job;
            }
            catch
            {
                if (job != IntPtr.Zero) NativeMethods.CloseHandle(job);
                return IntPtr.Zero;
            }
        }

        // True once this process has invoked adb (meaning an adb server may be running).
        private static volatile bool _usedAdb;
        // An adb server that was already running belongs to another tool (e.g. Android Studio) and is left alone.
        private static volatile bool _foreignServer;

        private static Process StartTracked(ProcessStartInfo psi)
        {
            if (!_usedAdb) _foreignServer = IsAdbServerRunning();
            _usedAdb = true;
            var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start adb.exe.");
            try { if (Job != IntPtr.Zero) NativeMethods.AssignProcessToJobObject(Job, p.Handle); } catch { }
            return p;
        }

        private static bool IsAdbServerRunning()
        {
            try
            {
                return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                    .GetActiveTcpListeners().Any(l => l.Port == 5037);
            }
            catch { return false; }
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_settings().TvAdbAddress) && FindAdb() != null;

        private string Serial
        {
            get
            {
                var a = (_settings().TvAdbAddress ?? "").Trim();
                if (string.IsNullOrEmpty(a)) return "";
                return a.Contains(':') ? a : a + ":5555";
            }
        }

        internal static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";

        public string? FindAdb()
        {
            var configured = (_settings().AdbPath ?? "").Trim();
            if (_cachedAdbPath != null && string.Equals(_cachedAdbConfigured, configured, StringComparison.OrdinalIgnoreCase) && File.Exists(_cachedAdbPath))
                return _cachedAdbPath;

            var found = ResolveAdb(configured);
            _cachedAdbConfigured = configured;
            _cachedAdbPath = found;
            return found;
        }

        private static string? ResolveAdb(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "adb.exe"),
                @"C:\platform-tools\adb.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk\platform-tools\adb.exe"),
            };
            foreach (var c in candidates) if (File.Exists(c)) return c;
            foreach (var rawDir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                var dir = rawDir.Trim().Trim('"');
                if (string.IsNullOrEmpty(dir)) continue;
                try { var p = Path.Combine(dir, "adb.exe"); if (File.Exists(p)) return p; } catch { }
            }
            try
            {
                var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WinGet\Packages");
                if (Directory.Exists(winget))
                    return Directory.EnumerateDirectories(winget, "Google.PlatformTools*")
                        .Select(d => Path.Combine(d, "platform-tools", "adb.exe")).FirstOrDefault(File.Exists);
            }
            catch { }
            return null;
        }

        private (int code, string output) Run(int timeoutMs, params string[] args)
        {
            var adb = FindAdb() ?? throw new InvalidOperationException("adb.exe was not found.");
            var psi = new ProcessStartInfo(adb)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = StartTracked(psi);
            // Explicitly dispose redirected streams so pipe handles are released immediately.
            using var outReader = p.StandardOutput;
            using var errReader = p.StandardError;
            var stdout = outReader.ReadToEndAsync();
            var stderr = errReader.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                try { Task.WaitAll(new Task[] { stdout, stderr }, 2000); } catch { }
                return (-1, "Timed out");
            }
            p.WaitForExit();
            return (p.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }

        /// <summary>Runs adb and returns as soon as a line starting with <paramref name="prefix"/> arrives;
        /// the process finishes and is reaped in the background.</summary>
        private (int code, string output) RunUntilLine(int timeoutMs, string prefix, params string[] args)
        {
            var adb = FindAdb() ?? throw new InvalidOperationException("adb.exe was not found.");
            var psi = new ProcessStartInfo(adb)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            var p = StartTracked(psi);
            Interlocked.Increment(ref _pending);
            var all = new StringBuilder();
            var found = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            p.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) { found.TrySetResult(""); return; }
                lock (all) all.AppendLine(e.Data);
                if (e.Data.StartsWith(prefix, StringComparison.Ordinal)) found.TrySetResult(e.Data.Trim());
            };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (all) all.AppendLine(e.Data); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            bool ok = found.Task.Wait(timeoutMs);
            if (!ok) { try { p.Kill(true); } catch { } }
            Task.Run(() =>
            {
                try
                {
                    if (!p.WaitForExit(30000)) p.Kill(true);
                }
                catch { }
                finally
                {
                    try { p.CancelOutputRead(); } catch { }
                    try { p.CancelErrorRead(); } catch { }
                    try { p.Dispose(); } catch { }
                    Interlocked.Decrement(ref _pending);
                }
            });
            if (!ok) return (-1, "Timed out");
            var line = found.Task.GetAwaiter().GetResult();
            lock (all) return (0, line.Length > 0 ? line : all.ToString());
        }

        private bool EnsureConnected(bool forceReconnect = false)
        {
            Interlocked.Increment(ref _adbGeneration);
            var serial = Serial;
            if (string.IsNullOrEmpty(serial))
            {
                LastError = "No TV IP address configured.";
                return false;
            }
            if (_connected && !string.Equals(_connectedSerial, serial, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(_connectedSerial)) { try { Run(3000, "disconnect", _connectedSerial); } catch { } }
                _connected = false;
                _connectedSerial = null;
                _scriptsPushedTo = null;
            }
            var (code, devices) = _connected ? Run(5000, "devices") : (-1, "");
            if (code == 0 && devices.Split('\n').Any(l => l.Trim().StartsWith(serial + "\t", StringComparison.Ordinal) && l.Contains("\tdevice")))
            {
                _connectedSerial = serial;
                return _connected = true;
            }
            // Back off briefly after a failed connect to the same serial so an offline TV is not hammered,
            // but always try immediately when the user changed the IP or triggered an explicit test.
            if (!forceReconnect &&
                string.Equals(_lastFailedSerial, serial, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow - _lastFailedConnect < TimeSpan.FromSeconds(10))
                return false;
            var (_, outp) = Run(8000, "connect", serial);
            if (outp.Contains("connected to", StringComparison.OrdinalIgnoreCase) &&
                !outp.Contains("failed", StringComparison.OrdinalIgnoreCase) &&
                !outp.Contains("cannot", StringComparison.OrdinalIgnoreCase) &&
                !outp.Contains("unable", StringComparison.OrdinalIgnoreCase))
            {
                _connected = true;
                _connectedSerial = serial;
                _lastFailedSerial = null;
                return true;
            }
            _lastFailedConnect = DateTime.UtcNow;
            _lastFailedSerial = serial;
            LastError = outp.Trim();
            if (outp.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
                outp.Contains("authenticate", StringComparison.OrdinalIgnoreCase))
                LastError = "Accept the ADB debugging authorization prompt on your TV.";
            return false;
        }

        private static readonly (string resource, string remote)[] Scripts =
        {
            ("tv_poll.sh", "atvswitch_poll.sh"),
            ("tv_dlg.sh", "atvswitch_dlg.sh"),
            ("tv_watch.sh", "atvswitch_watch.sh")
        };

        private void EnsureScripts()
        {
            var serial = Serial;
            if (_scriptsPushedTo == serial) return;
            foreach (var (resource, remote) in Scripts)
            {
                var tmp = Path.Combine(Path.GetTempPath(), $"AutoTVSwitch_{Environment.ProcessId}_{remote}");
                try
                {
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AutoTVSwitch.Assets." + resource)
                                   ?? throw new InvalidOperationException("Missing embedded script: " + resource))
                    using (var r = new StreamReader(s))
                        File.WriteAllText(tmp, r.ReadToEnd().Replace("\r\n", "\n"), new UTF8Encoding(false));
                    var (code, outp) = Run(10000, "-s", serial, "push", tmp, "/data/local/tmp/" + remote);
                    if (code != 0) throw new InvalidOperationException("Could not push script to TV: " + outp.Trim());
                }
                finally
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
            _scriptsPushedTo = serial;
        }

        /// <summary>Returns the current TV state, or null if the TV is unreachable.</summary>
        public TvState? Poll() => Poll(false);

        public TvState? Poll(bool full)
        {
            lock (_sync)
            {
                try
                {
                    Interlocked.Increment(ref _adbGeneration);
                    var serial = Serial;
                    var inputArg = ShellQuote((_settings().TvHdmiInputId ?? "HW2").Trim());
                    var cmd = "sh /data/local/tmp/atvswitch_poll.sh " + inputArg + (full ? " full" : "");
                    (int code, string outp) = (-1, "");
                    if (_scriptsPushedTo == serial && _connected && !string.IsNullOrEmpty(serial))
                        (code, outp) = Run(4000, "-s", serial, "shell", cmd);
                    if (code != 0 || !outp.Contains("STATE "))
                    {
                        _connected = false;
                        if (!EnsureConnected(forceReconnect: full)) return null;
                        EnsureScripts();
                        (code, outp) = Run(5000, "-s", Serial, "shell", cmd);
                    }
                    var line = outp.Split('\n').FirstOrDefault(l => l.StartsWith("STATE ", StringComparison.Ordinal));
                    var parsed = ParseState(line?.Trim());
                    if (code != 0 || parsed == null)
                    {
                        LastError = outp.Trim();
                        _scriptsPushedTo = null;
                        return null;
                    }
                    LastError = "";
                    return parsed;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
            }
        }

        /// <summary>Wakes the TV and selects the configured HDMI port.</summary>
        public bool WakeAndSelectInput(bool forceReconnect = false)
        {
            var st = Poll();
            if (st != null && st.OnHdmi) return true;
            lock (_sync)
            {
                try
                {
                    if (!EnsureConnected(forceReconnect)) return false;
                    int port = Math.Clamp(_settings().TvHdmiPort, 1, 4);
                    var cmd = st is { Awake: true }
                        ? $"input keyevent KEYCODE_TV_INPUT_HDMI_{port}"
                        : $"input keyevent KEYCODE_WAKEUP; sleep 1; input keyevent KEYCODE_TV_INPUT_HDMI_{port}";
                    var (code, _) = Run(8000, "-s", Serial, "shell", cmd);
                    return code == 0;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        internal static bool ShouldSendHomeKey(TvState? state, bool hasAnyActiveHdmiSession, bool wasRecentlyWokenByApp)
        {
            if (state == null || !state.Awake) return false;
            if (state.OnHdmi) return true;
            return wasRecentlyWokenByApp || hasAnyActiveHdmiSession;
        }

        /// <summary>
        /// Returns the TV to its Home screen via ADB when it is currently awake and on HDMI,
        /// preventing the TV from staying stuck on a "No signal" HDMI screen after a manual switch back to Desktop.
        /// </summary>
        public (bool ok, bool sent, string message) ReturnToHome(bool wasWokenByApp = false, bool wasRecentlyWoken = false)
        {
            Interlocked.Increment(ref _pending);
            try
            {
                TvState? st = null;
                if (WatchRunning)
                {
                    var (ws, at) = WatchSnapshot;
                    if (ws != null && ws.Awake && ws.OnHdmi && DateTime.UtcNow - at < TimeSpan.FromSeconds(10))
                        st = ws;
                }
                st ??= Poll();
                if (st == null)
                    return (false, false, "TV is unreachable via ADB. " + LastError);
                if (!st.Awake)
                    return (true, false, "TV is in standby.");

                bool anyHdmi = false;
                if (!st.OnHdmi && wasWokenByApp && !wasRecentlyWoken)
                {
                    // Fallback for on-demand setups where TvHdmiInputId wasn't customized yet:
                    // only treat as on-HDMI if dumpsys tv_input actually reports an active HDMI session
                    // (never interrupt streaming apps like Netflix/YouTube).
                    anyHdmi = !string.IsNullOrEmpty(DetectActiveInputId());
                }

                if (!ShouldSendHomeKey(st, anyHdmi, wasRecentlyWoken))
                    return (true, false, "TV is not on PC HDMI input.");

                lock (_sync)
                {
                    try
                    {
                        if (!EnsureConnected())
                            return (false, false, "TV is unreachable via ADB. " + LastError);
                        var (code, outp) = Run(5000, "-s", Serial, "shell", "input keyevent KEYCODE_HOME");
                        if (code != 0)
                        {
                            LastError = outp.Trim();
                            return (false, false, LastError);
                        }
                        LastError = "";
                        return (true, true, "Returned TV to Home screen.");
                    }
                    catch (Exception ex)
                    {
                        LastError = ex.Message;
                        return (false, false, ex.Message);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
        }

        internal static TvState? ParseState(string? line)
        {
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("STATE ", StringComparison.Ordinal)) return null;
            var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return null;
            string wake = parts[1];
            if (!int.TryParse(parts[2], out var sessions)) return null;
            bool awake = wake.Equals("Awake", StringComparison.Ordinal);
            return new TvState { Awake = awake, OnHdmi = awake && sessions > 0, Activity = parts.Length > 3 ? parts[3] : "" };
        }

        /// <summary>Extracts the active HDMI input ID suffix (e.g. "HW2") from 'dumpsys tv_input' output.</summary>
        internal static string? ParseActiveInputId(string? dumpsysOutput)
        {
            if (string.IsNullOrWhiteSpace(dumpsysOutput)) return null;
            string? fallback = null;
            foreach (var raw in dumpsysOutput.Split('\n'))
            {
                var line = raw.Trim();
                int idx = line.IndexOf("inputId:", StringComparison.OrdinalIgnoreCase);
                if (idx < 0) continue;
                var value = line[(idx + "inputId:".Length)..].Trim();
                // Stop at whitespace if extra fields appear on the same line.
                int sp = value.IndexOf(' ');
                if (sp > 0) value = value[..sp];
                int slash = value.LastIndexOf('/');
                if (slash < 0 || slash == value.Length - 1) continue;
                var suffix = value[(slash + 1)..].Trim();
                if (string.IsNullOrEmpty(suffix)) continue;
                if (value.Contains("hdmi", StringComparison.OrdinalIgnoreCase) || suffix.StartsWith("HW", StringComparison.OrdinalIgnoreCase))
                    return suffix;
                fallback ??= suffix;
            }
            return fallback;
        }

        /// <summary>Queries the TV via ADB for the currently active HDMI input ID suffix (e.g. "HW2").</summary>
        public string? DetectActiveInputId()
        {
            lock (_sync)
            {
                try
                {
                    if (!EnsureConnected(forceReconnect: true)) return null;
                    var (code, outp) = Run(5000, "-s", Serial, "shell", "dumpsys tv_input");
                    if (code != 0)
                    {
                        LastError = outp.Trim();
                        return null;
                    }
                    var found = ParseActiveInputId(outp);
                    if (found == null)
                        LastError = "No active HDMI input session found. Switch your TV to the PC HDMI input first.";
                    else
                        LastError = "";
                    return found;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
            }
        }

        /// <summary>True while the persistent ADB watch shell is running.</summary>
        public bool WatchRunning { get { var w = _watch; try { return w != null && !w.HasExited; } catch { return false; } } }

        /// <summary>Latest state reported by the persistent watch shell and its timestamp.</summary>
        public (TvState? state, DateTime at) WatchSnapshot
        {
            get
            {
                var snap = _watchSnap;
                return (snap.State, snap.At);
            }
        }

        /// <summary>Starts a single persistent ADB shell on the TV that streams state changes.</summary>
        public bool StartWatch()
        {
            lock (_sync)
            {
                StopWatchCore();
                try
                {
                    if (!EnsureConnected()) return false;
                    EnsureScripts();
                    var adb = FindAdb();
                    if (adb == null) return false;
                    var psi = new ProcessStartInfo(adb)
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    var inputArg = ShellQuote((_settings().TvHdmiInputId ?? "HW2").Trim());
                    foreach (var a in new[] { "-s", Serial, "shell", "sh /data/local/tmp/atvswitch_watch.sh " + inputArg })
                        psi.ArgumentList.Add(a);
                    var p = StartTracked(psi);
                    _watch = p;
                    _watchSnap = new WatchRecord(null, DateTime.UtcNow);
                    p.OutputDataReceived += (_, e) =>
                    {
                        if (!ReferenceEquals(_watch, p)) return;
                        var data = e.Data?.Trim();
                        if (string.IsNullOrEmpty(data)) return;
                        if (data == "HEARTBEAT")
                        {
                            _watchSnap = new WatchRecord(_watchSnap.State, DateTime.UtcNow);
                            return;
                        }
                        var st = ParseState(data);
                        if (st == null) return;
                        _watchSnap = new WatchRecord(st, DateTime.UtcNow);
                    };
                    p.ErrorDataReceived += (_, _) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    Logger.Info("Started ADB TV state monitor.");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        public void StopWatch() { lock (_sync) StopWatchCore(); }

        private void StopWatchCore()
        {
            var w = _watch;
            _watch = null;
            if (w == null) return;
            try { if (!w.HasExited) w.Kill(true); } catch { }
            try { w.CancelOutputRead(); } catch { }
            try { w.CancelErrorRead(); } catch { }
            try { w.Dispose(); } catch { }
        }

        /// <summary>Closes the network ADB connection to the TV.</summary>
        public void Disconnect() => DisconnectCore(expectedGeneration: null);

        private void DisconnectCore(long? expectedGeneration)
        {
            lock (_sync)
            {
                if (expectedGeneration.HasValue && Interlocked.Read(ref _adbGeneration) != expectedGeneration.Value) return;
                if (Interlocked.CompareExchange(ref _pending, 0, 0) > 0) return;
                StopWatchCore();
                if (!_usedAdb) return;
                var target = _connectedSerial ?? Serial;
                if (!string.IsNullOrEmpty(target)) { try { Run(4000, "disconnect", target); } catch { } }
                _connected = false;
                _connectedSerial = null;
                if (_settings().IsAdbOnDemand) KillServer();
            }
        }

        /// <summary>Stops the watcher, disconnects from the TV, and stops the local adb server if adb was used.</summary>
        public void Shutdown(bool force)
        {
            lock (_sync)
            {
                if (!force && Interlocked.CompareExchange(ref _pending, 0, 0) > 0) return;
                StopWatchCore();
                if (!_usedAdb) return;
                var target = _connectedSerial ?? Serial;
                if (!string.IsNullOrEmpty(target)) { try { Run(4000, "disconnect", target); } catch { } }
                _connected = false;
                _connectedSerial = null;
                KillServer();
            }
        }

        private void KillServer()
        {
            if (!_foreignServer) { try { Run(4000, "kill-server"); } catch { } }
            _scriptsPushedTo = null;
            _usedAdb = false;
        }

        /// <summary>In on-demand ADB mode (AutoSwitch off), drops the ADB connection once background tasks finish.</summary>
        public void ReleaseIfOnDemand()
        {
            if (!_settings().IsAdbOnDemand) return;
            long gen = Interlocked.Read(ref _adbGeneration);
            Task.Run(async () =>
            {
                for (int i = 0; i < 80 && Interlocked.CompareExchange(ref _pending, 0, 0) > 0; i++)
                {
                    if (Interlocked.Read(ref _adbGeneration) != gen) return;
                    await Task.Delay(500).ConfigureAwait(false);
                }
                DisconnectCore(gen);
            });
        }

        /// <summary>Toggles DLG through the TV's picture settings menu. Returns (success, changed, message).</summary>
        public (bool ok, bool changed, string message) SetDlg(bool on)
        {
            lock (_sync)
            {
                try
                {
                    if (!EnsureConnected()) return (false, false, "TV is unreachable via ADB. " + LastError);
                    EnsureScripts();
                    var s = _settings();
                    int pidx = Math.Clamp(s.TvMenuPictureIndex, 0, 50);
                    int didx = Math.Clamp(s.TvMenuDlgIndex, 0, 50);
                    int port = Math.Clamp(s.TvHdmiPort, 1, 4);
                    var input = ShellQuote((s.TvHdmiInputId ?? "HW2").Trim());
                    var (code, outp) = RunUntilLine(60000, "RESULT ", "-s", Serial, "shell",
                        $"sh /data/local/tmp/atvswitch_dlg.sh {(on ? "on" : "off")} {pidx} {didx} {input}");
                    var line = outp.Split('\n').FirstOrDefault(l => l.StartsWith("RESULT ", StringComparison.Ordinal))?.Trim() ?? outp.Trim();
                    if (line.StartsWith("RESULT ok", StringComparison.Ordinal))
                    {
                        return (true, line.Contains("changed=1", StringComparison.Ordinal), line);
                    }
                    if (line.Contains("not-on-hdmi", StringComparison.Ordinal)) return (false, false, $"HDMI {port} is not currently selected on the TV.");
                    if (line.Contains("option-not-found", StringComparison.Ordinal)) return (false, false, "DLG option was not found in the TV picture menu.");
                    return (false, false, line);
                }
                catch (Exception ex) { return (false, false, ex.Message); }
            }
        }
    }
}
