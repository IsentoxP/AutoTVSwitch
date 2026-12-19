using System;
using System.Threading;
using System.Threading.Tasks;

namespace AutoTVSwitch.Core
{
    /// <summary>
    /// Monitors TV state over a single persistent ADB shell while automatic switching is enabled,
    /// firing transitions immediately (PC HDMI selected -> TV mode; Home / other input / standby -> Desktop).
    /// </summary>
    public sealed class TvWatcher : IDisposable
    {
        private readonly Func<AppSettings> _settings;
        private readonly TvRemote _remote;
        private readonly CancellationTokenSource _cts = new();
        private bool? _stable;
        private volatile bool _resetRequested;
        private volatile bool _stopWatchRequested;
        private volatile bool _paused;
        private DateTime? _unreachableSince;
        private int _delayMs = 500;
        private bool _released;
        private int _disposed;

        public bool RawState { get; private set; }
        public string StatusText { get; private set; } = "Checking...";
        /// <summary>(raw state, human readable status)</summary>
        public event Action<bool, string>? StatusChanged;
        /// <summary>Transition: true = PC HDMI input active on TV, false = left HDMI or standby.</summary>
        public event Action<bool>? TvStateChanged;

        public TvWatcher(Func<AppSettings> settings, TvRemote remote)
        {
            _settings = settings;
            _remote = remote;
        }

        public void Start() => Task.Run(() => LoopAsync(_cts.Token));

        public void Reset()
        {
            _resetRequested = true;
            _stopWatchRequested = true;
        }

        /// <summary>Pauses state evaluation (e.g. while driving the TV's DLG menu).</summary>
        public bool Paused { get => _paused; set => _paused = value; }

        private async Task LoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var s = _settings();
                try
                {
                    if (_stopWatchRequested)
                    {
                        _stopWatchRequested = false;
                        _unreachableSince = null;
                        _released = false;
                        if (_remote.WatchRunning) await Task.Run(_remote.StopWatch, ct).ConfigureAwait(false);
                    }
                    if (!_paused)
                    {
                        var (raw, status, valid) = await DetectAsync(s, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested) break;
                        if (valid) Evaluate(s, raw, status);
                        else if (status != StatusText || raw != RawState)
                        {
                            RawState = raw;
                            StatusText = status;
                            StatusChanged?.Invoke(RawState, status);
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Warn("TV monitor error: " + ex.Message);
                }

                try { await Task.Delay(_delayMs, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        private async Task<(bool raw, string status, bool valid)> DetectAsync(AppSettings s, CancellationToken ct)
        {
            if (!s.UseAdb)
            {
                _delayMs = 1500;
                if (!_released) { _released = true; await Task.Run(() => _remote.Shutdown(force: false), ct).ConfigureAwait(false); }
                return (false, "ADB off · manual switching", true);
            }

            if (!s.AutoSwitch)
            {
                _delayMs = 1500;
                if (!_released) { _released = true; await Task.Run(_remote.Disconnect, ct).ConfigureAwait(false); }
                return (false, "Auto-switch off · ADB on demand", true);
            }

            if (!_remote.IsConfigured)
            {
                _delayMs = 2000;
                return (false, "ADB not configured (missing TV IP or adb.exe)", false);
            }

            // One persistent ADB shell monitors both active and standby states with minimal overhead.
            TvState? st = null;
            if (_remote.WatchRunning)
            {
                var (ws, at) = _remote.WatchSnapshot;
                if (DateTime.UtcNow - at > TimeSpan.FromSeconds(35))
                {
                    Logger.Warn("TV monitor stopped responding; reconnecting.");
                    await Task.Run(_remote.StopWatch, ct).ConfigureAwait(false);
                }
                else if (ws == null)
                {
                    _delayMs = 150;
                    return (RawState, StatusText, false); // waiting for first line
                }
                else
                {
                    st = ws;
                }
            }

            if (st == null)
            {
                st = await Task.Run(_remote.Poll, ct).ConfigureAwait(false);
                if (st != null && !ct.IsCancellationRequested)
                    await Task.Run(_remote.StartWatch, ct).ConfigureAwait(false);
            }

            if (st == null)
            {
                // Ignore brief network hiccups; only treat the TV as off after 20 s without response.
                _delayMs = 2000;
                _unreachableSince ??= DateTime.UtcNow;
                var err = string.IsNullOrEmpty(_remote.LastError) ? "" : $" ({_remote.LastError})";
                if (DateTime.UtcNow - _unreachableSince > TimeSpan.FromSeconds(20))
                {
                    _delayMs = 5000;
                    return (false, "TV unreachable (treated as off)" + err, true);
                }
                return (RawState, "TV not responding..." + err, false);
            }

            _unreachableSince = null;
            _released = false;
            _delayMs = 150; // reads latest in-memory snapshot from atvswitch_watch.sh

            if (!st.Awake) return (false, "TV in standby", true);
            if (st.OnHdmi) return (true, $"TV on · HDMI {s.TvHdmiPort} active", true);
            return (false, "TV on · other input / app", true);
        }

        private void Evaluate(AppSettings s, bool raw, string status)
        {
            if (raw != RawState || status != StatusText)
            {
                RawState = raw;
                StatusText = status;
                StatusChanged?.Invoke(raw, status);
            }

            if (_resetRequested || _stable == null)
            {
                _resetRequested = false;
                _stable = raw;
                return;
            }
            if (!s.IsAutoWatchEnabled) return;

            if (raw != _stable)
            {
                _stable = raw;
                TvStateChanged?.Invoke(raw);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _cts.Cancel(); } catch { }
            _cts.Dispose();
        }
    }
}
