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
        public int Orientation { get; init; }
        public bool Primary => Active && X == 0 && Y == 0;

        public string DisplayName => string.IsNullOrWhiteSpace(FriendlyName) ? Id : $"{FriendlyName} ({Id})";
        public string Detail => Active
            ? $"{Width}×{Height} @ {RefreshRate} Hz{(Orientation is 1 or 3 ? " · Portrait" : Orientation == 2 ? " · 180°" : "")} · {GdiName}"
            : "inactive";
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
        public int Orientation { get; init; }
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

        /// <summary>"\\?\DISPLAY#MON0001#5&amp;123456&amp;0&amp;UID4352#{...}" -> "MON0001"</summary>
        internal static string ParseShortId(string? devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return "";
            var parts = devicePath.Split('#');
            return parts.Length > 1 ? parts[1].ToUpperInvariant() : "";
        }

        /// <summary>Extracts the stable per-port instance token (e.g. "UID4352") from a monitor device path.</summary>
        internal static string ParseInstanceToken(string? devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return "";
            var parts = devicePath.Split('#');
            if (parts.Length <= 2 || string.IsNullOrWhiteSpace(parts[2])) return "";
            var seg = parts[2].ToUpperInvariant();
            var tokens = seg.Split('&', StringSplitOptions.RemoveEmptyEntries);
            var uid = tokens.LastOrDefault(t => t.StartsWith("UID", StringComparison.Ordinal));
            return !string.IsNullOrEmpty(uid) ? uid : seg;
        }

        /// <summary>
        /// Assigns stable display IDs: keeps the plain EDID short ID when unique (backwards-compatible),
        /// and appends the connector UID token when multiple displays share the same EDID model ID
        /// (e.g. two identical dual monitors).
        /// </summary>
        internal static List<string> AssignDisplayIds(IReadOnlyList<(string shortId, string devicePath)> entries)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (shortId, _) in entries)
                counts[shortId] = counts.TryGetValue(shortId, out int c) ? c + 1 : 1;

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new List<string>(entries.Count);
            foreach (var (shortId, devicePath) in entries)
            {
                string candidate = shortId;
                if (counts[shortId] > 1)
                {
                    var tok = ParseInstanceToken(devicePath);
                    if (!string.IsNullOrEmpty(tok)) candidate = $"{shortId}#{tok}";
                }
                if (!used.Add(candidate))
                {
                    int n = 2;
                    while (!used.Add($"{candidate}#{n}")) n++;
                    candidate = $"{candidate}#{n}";
                }
                ids.Add(candidate);
            }
            return ids;
        }

        /// <summary>True when a DisplayInfo matches a saved display ID (supporting both plain and disambiguated IDs).</summary>
        internal static bool MatchesId(DisplayInfo display, string? savedId)
        {
            if (string.IsNullOrWhiteSpace(savedId)) return false;
            if (display.Id.Equals(savedId, StringComparison.OrdinalIgnoreCase)) return true;
            var shortId = ParseShortId(display.DevicePath);
            if (string.IsNullOrEmpty(shortId)) return false;
            var tok = ParseInstanceToken(display.DevicePath);
            if (!string.IsNullOrEmpty(tok) && $"{shortId}#{tok}".Equals(savedId, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        /// <summary>Lists all displays that are currently connected or active.</summary>
        public static List<DisplayInfo> GetDisplays()
        {
            lock (Sync)
            {
                var (paths, _) = Query(QDC_ALL_PATHS);
                var raw = new List<(string shortId, string friendly, string devPath, bool connected, bool active, string? gdi, int w, int h, int hz, int x, int y, int orientation)>();
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                // Evaluate active targets first so an active output is never shadowed by an inactive duplicate entry.
                var groups = paths
                    .GroupBy(p => (p.targetInfo.adapterId, p.targetInfo.id))
                    .OrderByDescending(g => g.Any(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0));
                foreach (var g in groups)
                {
                    bool connected = g.Any(p => p.targetInfo.targetAvailable != 0);
                    var activePath = g.Where(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0).Cast<DISPLAYCONFIG_PATH_INFO?>().FirstOrDefault();
                    if (!connected && activePath == null) continue;

                    var (shortId, friendly, devPath) = GetTargetName(g.Key.adapterId, g.Key.id);
                    if (string.IsNullOrEmpty(shortId)) continue;
                    // Deduplicate identical physical device paths, while preserving identical monitor models on different ports.
                    if (!string.IsNullOrEmpty(devPath) && !seenPaths.Add(devPath)) continue;

                    string? gdi = null;
                    int w = 0, h = 0, hz = 0, x = 0, y = 0, orientation = 0;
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
                                orientation = (int)dm.dmDisplayOrientation;
                            }
                        }
                    }

                    raw.Add((shortId, friendly, devPath, connected, activePath != null, gdi, w, h, hz, x, y, orientation));
                }

                var assignedIds = AssignDisplayIds(raw.Select(r => (r.shortId, r.devPath)).ToList());
                var result = new List<DisplayInfo>(raw.Count);
                for (int i = 0; i < raw.Count; i++)
                {
                    var r = raw[i];
                    result.Add(new DisplayInfo
                    {
                        Id = assignedIds[i], FriendlyName = r.friendly, DevicePath = r.devPath,
                        Connected = r.connected, Active = r.active, GdiName = r.gdi,
                        Width = r.w, Height = r.h, RefreshRate = r.hz, X = r.x, Y = r.y,
                        Orientation = r.orientation
                    });
                }
                return result;
            }
        }

        /// <summary>Waits until all given displays are connected or the timeout expires; returns the IDs that are.</summary>
        public static HashSet<string> WaitForConnected(IReadOnlyList<string> ids, int timeoutMs)
        {
            var deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                var displays = GetDisplays().Where(d => d.Connected).ToList();
                var found = ids.Where(id => displays.Any(d => MatchesId(d, id))).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (found.Count >= ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() || Environment.TickCount64 >= deadline) return found;
                Thread.Sleep(250);
            }
        }

        /// <summary>Activates exactly the given displays (by display id) and disables every other output.</summary>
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
                var targetGroups = paths
                    .Where(p => p.targetInfo.targetAvailable != 0)
                    .GroupBy(p => (p.targetInfo.adapterId, p.targetInfo.id))
                    .OrderByDescending(g => g.Any(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0))
                    .ToList();

                var targetEntries = new List<((LUID adapter, uint targetId) key, string shortId, string devPath)>();
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in targetGroups)
                {
                    var (shortId, _, devPath) = GetTargetName(g.Key.adapterId, g.Key.id);
                    if (string.IsNullOrEmpty(shortId)) continue;
                    if (!string.IsNullOrEmpty(devPath) && !seenPaths.Add(devPath)) continue;
                    targetEntries.Add((g.Key, shortId, devPath));
                }
                var targetIds = AssignDisplayIds(targetEntries.Select(t => (t.shortId, t.devPath)).ToList());
                var targetInfoByKey = new Dictionary<(LUID, uint), (string assignedId, string shortId, string instanceId)>();
                for (int i = 0; i < targetEntries.Count; i++)
                {
                    var e = targetEntries[i];
                    var tok = ParseInstanceToken(e.devPath);
                    var instId = string.IsNullOrEmpty(tok) ? e.shortId : $"{e.shortId}#{tok}";
                    targetInfoByKey[e.key] = (targetIds[i], e.shortId, instId);
                }

                var chosen = new List<DISPLAYCONFIG_PATH_INFO>();
                var usedSources = new HashSet<(LUID, uint)>();
                var usedTargets = new HashSet<(LUID, uint)>();
                foreach (var id in uniqueIds)
                {
                    var candidates = paths
                        .Where(p => p.targetInfo.targetAvailable != 0 &&
                                    !usedTargets.Contains((p.targetInfo.adapterId, p.targetInfo.id)) &&
                                    targetInfoByKey.TryGetValue((p.targetInfo.adapterId, p.targetInfo.id), out var ti) &&
                                    (ti.assignedId.Equals(id, StringComparison.OrdinalIgnoreCase) ||
                                     ti.instanceId.Equals(id, StringComparison.OrdinalIgnoreCase) ||
                                     (!id.Contains('#') && ti.shortId.Equals(id, StringComparison.OrdinalIgnoreCase))))
                        .OrderByDescending(p =>
                        {
                            var ti = targetInfoByKey[(p.targetInfo.adapterId, p.targetInfo.id)];
                            return ti.assignedId.Equals(id, StringComparison.OrdinalIgnoreCase) || ti.instanceId.Equals(id, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                        })
                        .ThenByDescending(p => (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0)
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
                    usedTargets.Add((pick.targetInfo.adapterId, pick.targetInfo.id));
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
            List<DisplayInfo> activeDisplays = new();
            string? ResolveGdi(string reqId) =>
                activeDisplays.FirstOrDefault(d => MatchesId(d, reqId))?.GdiName;

            for (int i = 0; i < 20; i++)
            {
                activeDisplays = GetDisplays().Where(d => d.Active && d.GdiName != null).ToList();
                if (requests.All(r => ResolveGdi(r.Id) != null)) break;
                Thread.Sleep(250);
            }

            lock (Sync)
            {
                var errors = new List<string>();
                bool anyChange = false;
                // Primary first so secondary displays are positioned relative to (0, 0).
                foreach (var r in requests.OrderByDescending(r => r.Primary))
                {
                    var gdi = ResolveGdi(r.Id);
                    if (gdi == null)
                    {
                        errors.Add($"{r.Id}: not active");
                        continue;
                    }
                    // Already running the requested mode? Skip to avoid a needless screen blank.
                    uint targetOrientation = (uint)Math.Clamp(r.Orientation, 0, 3);
                    var cur = DEVMODE.Create();
                    bool hasCur = EnumDisplaySettings(gdi, ENUM_CURRENT_SETTINGS, ref cur);
                    if (hasCur &&
                        cur.dmPelsWidth == r.Width && cur.dmPelsHeight == r.Height &&
                        Math.Abs((int)cur.dmDisplayFrequency - r.RefreshRate) <= 1 &&
                        cur.dmPositionX == r.X && cur.dmPositionY == r.Y &&
                        cur.dmDisplayOrientation == targetOrientation)
                        continue;

                    var dm = FindModeForOrientation(gdi, r.Width, r.Height, r.RefreshRate, (int)targetOrientation, out bool halfRate);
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
                        cur.dmPositionX == r.X && cur.dmPositionY == r.Y &&
                        cur.dmDisplayOrientation == mode.dmDisplayOrientation)
                        continue;

                    if (halfRate)
                        Warning?.Invoke($"{r.Width}×{r.Height} @ {r.RefreshRate} Hz is not offered by the display; using {mode.dmDisplayFrequency} Hz.");

                    mode.dmPositionX = r.X;
                    mode.dmPositionY = r.Y;
                    mode.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_POSITION | DM_DISPLAYORIENTATION;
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

        private static DEVMODE? FindModeForOrientation(string gdi, int w, int h, int hz, int orientation, out bool substitutedHalfRate)
        {
            var all = EnumModes(gdi).ToList();
            return SelectBestModeForOrientation(all, w, h, hz, orientation, out substitutedHalfRate);
        }

        /// <summary>
        /// Selects the best DEVMODE for a target resolution, refresh rate, and display orientation.
        /// For 90° / 270° portrait modes, Windows enumerates native landscape resolutions (H×W) while
        /// ChangeDisplaySettingsEx expects oriented dimensions (W×H) alongside dmDisplayOrientation.
        /// </summary>
        internal static DEVMODE? SelectBestModeForOrientation(IReadOnlyList<DEVMODE> candidates, int w, int h, int hz, int orientation, out bool substitutedHalfRate)
        {
            int clampedOrientation = Math.Clamp(orientation, 0, 3);
            var direct = SelectBestMode(candidates, w, h, hz, out substitutedHalfRate);
            if (direct != null)
            {
                var mode = direct.Value;
                mode.dmDisplayOrientation = (uint)clampedOrientation;
                return mode;
            }

            if (clampedOrientation is (int)DMDO_90 or (int)DMDO_270 && w != h)
            {
                var swapped = SelectBestMode(candidates, h, w, hz, out substitutedHalfRate);
                if (swapped != null)
                {
                    var mode = swapped.Value;
                    mode.dmPelsWidth = (uint)w;
                    mode.dmPelsHeight = (uint)h;
                    mode.dmDisplayOrientation = (uint)clampedOrientation;
                    return mode;
                }
            }

            return null;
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
            var d = GetDisplays().FirstOrDefault(x => MatchesId(x, id) && x.GdiName != null);
            if (d == null) return new();
            return EnumModes(d.GdiName!).Select(m => ((int)m.dmPelsWidth, (int)m.dmPelsHeight, (int)m.dmDisplayFrequency))
                .Distinct().OrderByDescending(m => m.Item1).ThenByDescending(m => m.Item3).ToList();
        }

        /// <summary>
        /// Reads HDR support and state. Windows 11 24H2 separates HDR from wide color gamut; the older call reports
        /// "enabled" for both, so an SDR display with automatic color management would look like HDR is already on.
        /// </summary>
        private static int QueryHdr(LUID adapter, uint targetId, out bool supported, out bool enabled, out bool modernApi)
        {
            var info2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2();
            info2.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2;
            info2.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2>();
            info2.header.adapterId = adapter;
            info2.header.id = targetId;
            modernApi = DisplayConfigGetDeviceInfo(ref info2) == ERROR_SUCCESS;
            if (modernApi)
            {
                supported = (info2.value & 0x10) != 0;
                enabled = (info2.value & 0x20) != 0;
                return ERROR_SUCCESS;
            }

            var info = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
            info.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
            info.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
            info.header.adapterId = adapter;
            info.header.id = targetId;
            int err = DisplayConfigGetDeviceInfo(ref info);
            supported = (info.value & 1) != 0;
            enabled = (info.value & 2) != 0;
            return err;
        }

        /// <summary>
        /// Enables or disables Windows HDR (Advanced Color) on the given active display.
        /// Returns (ok, changed, message). Never throws on unsupported displays.
        /// </summary>
        public static (bool ok, bool changed, string message) SetHdrState(string displayId, bool enable)
        {
            if (string.IsNullOrWhiteSpace(displayId)) return (false, false, "No display specified.");
            lock (Sync)
            {
                try
                {
                    var (paths, _) = Query(QDC_ONLY_ACTIVE_PATHS);
                    var activeTargets = paths
                        .GroupBy(p => (p.targetInfo.adapterId, p.targetInfo.id))
                        .ToList();

                    var entries = new List<((LUID adapter, uint targetId) key, string shortId, string devPath)>();
                    var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var g in activeTargets)
                    {
                        var (shortId, _, devPath) = GetTargetName(g.Key.adapterId, g.Key.id);
                        if (string.IsNullOrEmpty(shortId)) continue;
                        if (!string.IsNullOrEmpty(devPath) && !seenPaths.Add(devPath)) continue;
                        entries.Add((g.Key, shortId, devPath));
                    }
                    var assigned = AssignDisplayIds(entries.Select(e => (e.shortId, e.devPath)).ToList());

                    (LUID adapter, uint targetId)? match = null;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i];
                        var tok = ParseInstanceToken(e.devPath);
                        var instId = string.IsNullOrEmpty(tok) ? e.shortId : $"{e.shortId}#{tok}";
                        if (assigned[i].Equals(displayId, StringComparison.OrdinalIgnoreCase) ||
                            instId.Equals(displayId, StringComparison.OrdinalIgnoreCase) ||
                            (!displayId.Contains('#') && e.shortId.Equals(displayId, StringComparison.OrdinalIgnoreCase)))
                        {
                            match = e.key;
                            break;
                        }
                    }

                    if (match == null)
                        return (false, false, $"Display \"{displayId}\" is not currently active.");

                    var (adapter, targetId) = match.Value;
                    int err = QueryHdr(adapter, targetId, out bool supported, out bool currentlyEnabled, out bool modernApi);
                    if (err != ERROR_SUCCESS)
                        return (false, false, $"Could not query HDR capability (error {err}).");
                    if (!supported)
                        return (false, false, "Display does not report HDR support.");
                    if (currentlyEnabled == enable)
                        return (true, false, $"HDR already {(enable ? "on" : "off")}.");

                    var set = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
                    {
                        value = enable ? 1u : 0u
                    };
                    set.header.type = modernApi ? DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE : DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE;
                    set.header.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>();
                    set.header.adapterId = adapter;
                    set.header.id = targetId;

                    err = DisplayConfigSetDeviceInfo(ref set);
                    if (err != ERROR_SUCCESS)
                        return (false, false, $"Windows rejected HDR change (error {err}).");

                    return (true, true, $"HDR switched {(enable ? "on" : "off")}.");
                }
                catch (Exception ex)
                {
                    return (false, false, ex.Message);
                }
            }
        }
    }
}
