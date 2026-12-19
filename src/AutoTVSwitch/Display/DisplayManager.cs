using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AutoTVSwitch.Native;
using static AutoTVSwitch.Native.NativeMethods;

namespace AutoTVSwitch.Display
{
    /// <summary>A physical display output reported by Windows (connected or not, active or not).</summary>
    public sealed class DisplayInfo
    {
        public string Id { get; init; } = "";            // short EDID monitor id, e.g. MON0001
        public string FriendlyName { get; init; } = "";
        public string DevicePath { get; init; } = "";
        public bool Connected { get; init; }
        public bool Active { get; init; }
        public string? GdiName { get; init; }             // \\.\DISPLAYn when active
        public int Width { get; init; }
        public int Height { get; init; }
        public int RefreshRate { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public bool Primary => Active && X == 0 && Y == 0;

        public string DisplayName => string.IsNullOrWhiteSpace(FriendlyName) ? Id : $"{FriendlyName} ({Id})";
        public string Detail => Active ? $"{Width}×{Height} @ {RefreshRate} Hz · {GdiName}" : "inactive";
        public override string ToString() => DisplayName;
    }

    public sealed class DisplayModeRequest
    {
        public string Id { get; init; } = "";
        public int Width { get; init; }
        public int Height { get; init; }
        public int RefreshRate { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public bool Primary { get; init; }
    }

    public class DisplayException : Exception
    {
        public DisplayException(string msg) : base(msg) { }
    }

    /// <summary>Wraps the Windows CCD API (QueryDisplayConfig/SetDisplayConfig) and GDI mode setting.</summary>
    public static class DisplayManager
    {
        private static readonly object Sync = new();

        private static (DISPLAYCONFIG_PATH_INFO[] paths, DISPLAYCONFIG_MODE_INFO[] modes) Query(uint flags)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                int err = GetDisplayConfigBufferSizes(flags, out uint np, out uint nm);
                if (err != ERROR_SUCCESS) throw new DisplayException($"GetDisplayConfigBufferSizes failed (error {err}).");
                var paths = new DISPLAYCONFIG_PATH_INFO[np];
                var modes = new DISPLAYCONFIG_MODE_INFO[nm];
                err = QueryDisplayConfig(flags, ref np, paths, ref nm, modes, IntPtr.Zero);
                if (err == ERROR_INSUFFICIENT_BUFFER) continue;
                if (err != ERROR_SUCCESS) throw new DisplayException($"QueryDisplayConfig failed (error {err}).");
                Array.Resize(ref paths, (int)np);
                Array.Resize(ref modes, (int)nm);
                return (paths, modes);
            }
            throw new DisplayException("QueryDisplayConfig failed: display configuration kept changing.");
        }

        private static (string id, string friendly, string path) GetTargetName(LUID adapter, uint targetId)
        {
            var req = new DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                monitorDevicePath = "",
                monitorFriendlyDeviceName = ""
            };
            req.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            req.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            req.header.adapterId = adapter;
            req.header.id = targetId;
            if (DisplayConfigGetDeviceInfo(ref req) != ERROR_SUCCESS) return ("", "", "");
            string path = req.monitorDevicePath ?? "";
            return (ParseShortId(path), req.monitorFriendlyDeviceName ?? "", path);
        }

        private static string? GetSourceGdiName(LUID adapter, uint sourceId)
        {
            var req = new DISPLAYCONFIG_SOURCE_DEVICE_NAME { viewGdiDeviceName = "" };
            req.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            req.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
            req.header.adapterId = adapter;
            req.header.id = sourceId;
            return DisplayConfigGetDeviceInfo(ref req) == ERROR_SUCCESS ? req.viewGdiDeviceName : null;
        }

        /// <summary>"\\?\DISPLAY#MON0001#5&amp;..." -> "MON0001"</summary>
        internal static string ParseShortId(string? devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return "";
            var parts = devicePath.Split('#');
            return parts.Length > 1 ? parts[1].ToUpperInvariant() : "";
        }

        /// <summary>Lists all displays that are currently connected or active.</summary>
        public static List<DisplayInfo> GetDisplays()
        {
            lock (Sync)
            {
                var (paths, _) = Query(QDC_ALL_PATHS);
                var result = new List<DisplayInfo>();
                // Evaluate active targets first so an active output is never shadowed by an inactive duplicate entry.
                var groups = paths
                    .GroupBy(p => (p.targetInfo.adapterId, p.targetInfo.id))
                    .OrderByDescending(g => g.Any(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0));
                foreach (var g in groups)
                {
                    bool connected = g.Any(p => p.targetInfo.targetAvailable != 0);
                    var activePath = g.Where(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0).Cast<DISPLAYCONFIG_PATH_INFO?>().FirstOrDefault();
                    if (!connected && activePath == null) continue;

                    var (id, friendly, devPath) = GetTargetName(g.Key.adapterId, g.Key.id);
                    if (string.IsNullOrEmpty(id)) continue;

                    string? gdi = null;
                    int w = 0, h = 0, hz = 0, x = 0, y = 0;
                    if (activePath is { } ap)
                    {
                        gdi = GetSourceGdiName(ap.sourceInfo.adapterId, ap.sourceInfo.id);
                        if (gdi != null)
                        {
                            var dm = DEVMODE.Create();
                            if (EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref dm))
                            {
                                w = (int)dm.dmPelsWidth; h = (int)dm.dmPelsHeight; hz = (int)dm.dmDisplayFrequency;
                                x = dm.dmPositionX; y = dm.dmPositionY;
                            }
                        }
                    }

                    // Keep the first (active-preferred) entry per EDID short id.
                    if (result.Any(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
                    result.Add(new DisplayInfo
                    {
                        Id = id, FriendlyName = friendly, DevicePath = devPath,
                        Connected = connected, Active = activePath != null, GdiName = gdi,
                        Width = w, Height = h, RefreshRate = hz, X = x, Y = y
                    });
                }
                return result;
            }
        }

        /// <summary>Activates exactly the given displays (by short id) and disables every other output.</summary>
        public static void SetActiveDisplays(IReadOnlyList<string> ids)
        {
            var uniqueIds = ids.Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (uniqueIds.Count == 0)
                throw new DisplayException("No displays specified to activate.");

            lock (Sync)
            {
                var (paths, _) = Query(QDC_ALL_PATHS);
                var names = new Dictionary<(LUID, uint), string>();
                string IdOf(DISPLAYCONFIG_PATH_INFO p)
                {
                    var key = (p.targetInfo.adapterId, p.targetInfo.id);
                    if (!names.TryGetValue(key, out var n)) names[key] = n = GetTargetName(key.Item1, key.Item2).id;
                    return n;
                }

                var chosen = new List<DISPLAYCONFIG_PATH_INFO>();
                var usedSources = new HashSet<(LUID, uint)>();
                foreach (var id in uniqueIds)
                {
                    var candidates = paths
                        .Where(p => p.targetInfo.targetAvailable != 0 && IdOf(p).Equals(id, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0)
                        .ToList();
                    if (candidates.Count == 0)
                        throw new DisplayException($"Display \"{id}\" is not connected.");

                    var maybePick = candidates
                        .Where(p => !usedSources.Contains((p.sourceInfo.adapterId, p.sourceInfo.id)))
                        .Cast<DISPLAYCONFIG_PATH_INFO?>()
                        .FirstOrDefault();
                    if (maybePick == null)
                        throw new DisplayException($"No free GPU source available for display \"{id}\".");

                    var pick = maybePick.Value;
                    usedSources.Add((pick.sourceInfo.adapterId, pick.sourceInfo.id));
                    pick.flags = DISPLAYCONFIG_PATH_ACTIVE;
                    pick.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    pick.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    chosen.Add(pick);
                }

                var arr = chosen.ToArray();
                int err = SetDisplayConfig((uint)arr.Length, arr, 0, null,
                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
                if (err != ERROR_SUCCESS)
                {
                    err = SetDisplayConfig((uint)arr.Length, arr, 0, null,
                        SDC_APPLY | SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES);
                }
                if (err != ERROR_SUCCESS)
                    throw new DisplayException($"Windows rejected the display configuration (error {err}).");
            }
        }

        // Complete active configuration (paths + modes) remembered before switching so restoring it
        // happens in a single SetDisplayConfig call instead of a topology switch followed by mode changes.
        private static readonly Dictionary<string, (DISPLAYCONFIG_PATH_INFO[] paths, DISPLAYCONFIG_MODE_INFO[] modes)> Saved = new();

        /// <summary>Captures the currently active Windows display configuration under <paramref name="key"/>.</summary>
        public static void SaveActiveConfig(string key)
        {
            lock (Sync)
            {
                try { Saved[key] = Query(QDC_ONLY_ACTIVE_PATHS); } catch { Saved.Remove(key); }
            }
        }

        public static void ClearSavedConfig(string key)
        {
            lock (Sync) { Saved.Remove(key); }
        }

        /// <summary>Restores a previously saved configuration in one step; false if none exists or Windows refuses it.</summary>
        public static bool RestoreSavedConfig(string key)
        {
            lock (Sync)
            {
                if (!Saved.TryGetValue(key, out var cfg)) return false;
                int err = SetDisplayConfig((uint)cfg.paths.Length, cfg.paths, (uint)cfg.modes.Length, cfg.modes,
                    SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
                if (err != ERROR_SUCCESS)
                {
                    Warning?.Invoke($"Saved display configuration rejected (error {err}); falling back to two-step switch.");
                    Saved.Remove(key);
                }
                return err == ERROR_SUCCESS;
            }
        }

        /// <summary>Applies resolution, refresh rate, position, and primary flag to active displays.</summary>
        public static bool ApplyModes(IReadOnlyList<DisplayModeRequest> requests)
        {
            // After a topology change, GDI device names need a short moment to appear.
            // Poll outside lock(Sync) so UI refreshes are not blocked during retries.
            Dictionary<string, string> gdiById = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 20; i++)
            {
                var displays = GetDisplays();
                gdiById = displays.Where(d => d.Active && d.GdiName != null)
                    .ToDictionary(d => d.Id, d => d.GdiName!, StringComparer.OrdinalIgnoreCase);
                if (requests.All(r => gdiById.ContainsKey(r.Id))) break;
                Thread.Sleep(250);
            }

            lock (Sync)
            {
                var errors = new List<string>();
                bool anyChange = false;
                // Primary first so secondary displays are positioned relative to (0, 0).
                foreach (var r in requests.OrderByDescending(r => r.Primary))
                {
                    if (!gdiById.TryGetValue(r.Id, out var gdi))
                    {
                        errors.Add($"{r.Id}: not active");
                        continue;
                    }
                    // Already running the requested mode? Skip to avoid a needless screen blank.
                    var cur = DEVMODE.Create();
                    bool hasCur = EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref cur);
                    if (hasCur &&
                        cur.dmPelsWidth == r.Width && cur.dmPelsHeight == r.Height &&
                        Math.Abs((int)cur.dmDisplayFrequency - r.RefreshRate) <= 1 &&
                        cur.dmPositionX == r.X && cur.dmPositionY == r.Y)
                        continue;

                    var dm = FindMode(gdi, r.Width, r.Height, r.RefreshRate, out bool halfRate);
                    if (dm == null)
                    {
                        errors.Add($"{r.Id}: mode {r.Width}×{r.Height} @ {r.RefreshRate} Hz is not supported");
                        continue;
                    }
                    var mode = dm.Value;
                    // Also skip if already running at the substituted half refresh rate (e.g. 48 Hz -> 24 Hz).
                    if (hasCur &&
                        cur.dmPelsWidth == mode.dmPelsWidth && cur.dmPelsHeight == mode.dmPelsHeight &&
                        cur.dmDisplayFrequency == mode.dmDisplayFrequency &&
                        cur.dmPositionX == r.X && cur.dmPositionY == r.Y)
                        continue;

                    if (halfRate)
                        Warning?.Invoke($"{r.Width}×{r.Height} @ {r.RefreshRate} Hz is not offered by the display; using {mode.dmDisplayFrequency} Hz.");

                    mode.dmPositionX = r.X;
                    mode.dmPositionY = r.Y;
                    mode.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_POSITION;
                    uint flags = CDS_UPDATEREGISTRY | CDS_NORESET | (r.Primary ? CDS_SET_PRIMARY : 0);
                    int res = ChangeDisplaySettingsEx(gdi, ref mode, IntPtr.Zero, flags, IntPtr.Zero);
                    if (res != DISP_CHANGE_SUCCESSFUL) errors.Add($"{r.Id}: ChangeDisplaySettings error {res}");
                    else anyChange = true;
                }
                if (anyChange)
                {
                    int res = ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
                    if (res != DISP_CHANGE_SUCCESSFUL) errors.Add($"Failed to apply display settings (error {res})");
                }
                if (errors.Count > 0) throw new DisplayException(string.Join("\n", errors));
                return anyChange;
            }
        }

        /// <summary>Receives non-fatal notes (e.g. a substituted refresh rate).</summary>
        public static Action<string>? Warning;

        private static DEVMODE? FindMode(string gdi, int w, int h, int hz, out bool substitutedHalfRate)
        {
            var all = EnumModes(gdi).Where(m => m.dmPelsWidth == w && m.dmPelsHeight == h).ToList();
            return SelectBestMode(all, w, h, hz, out substitutedHalfRate);
        }

        internal static DEVMODE? SelectBestMode(IReadOnlyList<DEVMODE> candidates, int w, int h, int hz, out bool substitutedHalfRate)
        {
            substitutedHalfRate = false;
            var all = candidates
                .Where(m => m.dmPelsWidth == w && m.dmPelsHeight == h)
                // Prefer progressive scan over interlaced, and default display scaling.
                .OrderBy(m => (m.dmDisplayFlags & DM_INTERLACED) != 0 ? 1 : 0)
                .ThenBy(m => m.dmDisplayFixedOutput == 0 ? 0 : 1)
                .ToList();
            if (all.Count == 0) return null;

            var exact = all.Where(m => m.dmDisplayFrequency == hz).Cast<DEVMODE?>().FirstOrDefault();
            if (exact != null) return exact;
            // Allow ±1 Hz rounding differences (e.g. 59/60, 143/144, 47/48 Hz).
            var near = all.Where(m => Math.Abs((int)m.dmDisplayFrequency - hz) <= 1).Cast<DEVMODE?>().FirstOrDefault();
            if (near != null || hz > 60) return near;
            // Film rates: many TVs do not offer 48 Hz; half the rate (24 Hz) plays 24p content judder-free.
            // Never fall back for >60 Hz modes (those appear after DLG is enabled and are waited for).
            if (hz % 2 != 0) return null;
            var half = all.Where(m => (int)m.dmDisplayFrequency == hz / 2).Cast<DEVMODE?>().FirstOrDefault();
            if (half != null) substitutedHalfRate = true;
            return half;
        }

        private static IEnumerable<DEVMODE> EnumModes(string gdi)
        {
            for (int i = 0; ; i++)
            {
                var dm = DEVMODE.Create();
                if (!EnumDisplaySettings(gdi, i, ref dm)) yield break;
                if (dm.dmBitsPerPel == 32 || dm.dmBitsPerPel == 0) yield return dm;
            }
        }

        /// <summary>Supported (width, height, hz) combinations of an active display.</summary>
        public static List<(int w, int h, int hz)> GetSupportedModes(string id)
        {
            var d = GetDisplays().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && x.GdiName != null);
            if (d == null) return new();
            return EnumModes(d.GdiName!).Select(m => ((int)m.dmPelsWidth, (int)m.dmPelsHeight, (int)m.dmDisplayFrequency))
                .Distinct().OrderByDescending(m => m.Item1).ThenByDescending(m => m.Item3).ToList();
        }
    }
}
