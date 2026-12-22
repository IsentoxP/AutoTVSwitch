using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace AutoTVSwitch.Core
{
    public sealed class AudioDeviceInfo
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public bool IsActive { get; init; }
        public bool IsDefault { get; init; }

        public string DisplayLabel => string.IsNullOrEmpty(Id)
            ? Name
            : IsActive ? Name : $"{Name} (inactive)";

        public override string ToString() => DisplayLabel;
    }

    /// <summary>Enumerates Windows audio playback devices and switches the default endpoint via Core Audio COM.</summary>
    public static class AudioManager
    {
        private const uint DEVICE_STATE_ACTIVE = 0x00000001;
        private const uint DEVICE_STATE_UNPLUGGED = 0x00000008;
        private const uint STGM_READ = 0x00000000;
        private const ushort VT_LPWSTR = 31;

        private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid ClsidPolicyConfigClient = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
        private static PROPERTYKEY PkeyDeviceFriendlyName = new()
        {
            fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            pid = 14
        };

        /// <summary>Returns all active (and optionally unplugged, e.g. inactive HDMI) playback devices.</summary>
        public static List<AudioDeviceInfo> GetPlaybackDevices(bool includeUnplugged = true)
        {
            var list = new List<AudioDeviceInfo>();
            IMMDeviceEnumerator? enumerator = null;
            IMMDeviceCollection? collection = null;
            try
            {
                var enumType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator);
                if (enumType == null) return list;
                enumerator = Activator.CreateInstance(enumType) as IMMDeviceEnumerator;
                if (enumerator == null) return list;

                string? defaultId = GetDefaultDeviceId(enumerator);
                uint mask = includeUnplugged ? (DEVICE_STATE_ACTIVE | DEVICE_STATE_UNPLUGGED) : DEVICE_STATE_ACTIVE;
                if (enumerator.EnumAudioEndpoints(EDataFlow.eRender, mask, out collection) != 0 || collection == null)
                    return list;

                if (collection.GetCount(out uint count) != 0) return list;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice? dev = null;
                    try
                    {
                        if (collection.Item(i, out dev) != 0 || dev == null) continue;
                        if (dev.GetId(out var id) != 0 || string.IsNullOrWhiteSpace(id)) continue;
                        dev.GetState(out uint state);
                        string name = GetFriendlyName(dev);
                        if (string.IsNullOrWhiteSpace(name)) name = id;
                        list.Add(new AudioDeviceInfo
                        {
                            Id = id,
                            Name = name,
                            IsActive = (state & DEVICE_STATE_ACTIVE) != 0,
                            IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                        });
                    }
                    finally
                    {
                        Release(dev);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not enumerate audio devices: " + ex.Message);
            }
            finally
            {
                Release(collection);
                Release(enumerator);
            }
            return list
                .OrderByDescending(d => d.IsActive)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Switches the Windows default playback device (Console, Multimedia, and Communications roles).
        /// Retries briefly so newly activated HDMI audio endpoints have time to appear.
        /// </summary>
        public static (bool ok, bool changed, string message) SetDefaultPlaybackDevice(string deviceId, int retryMs = 3000)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return (true, false, "Audio unchanged.");
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(0, retryMs));
            while (true)
            {
                var active = GetPlaybackDevices(includeUnplugged: false);
                var target = active.FirstOrDefault(d => d.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    if (target.IsDefault)
                        return (true, false, $"Audio already set to {target.Name}.");
                    return ApplyDefaultEndpoint(target.Id, target.Name);
                }
                if (DateTime.UtcNow >= deadline)
                    return (false, false, "Selected audio output device is not currently active.");
                Thread.Sleep(250);
            }
        }

        /// <summary>
        /// Keeps the device selected while Windows settles. When the audio endpoint of a TV appears or disappears, Windows
        /// picks a new default on its own, often shortly after the display switch, and would undo the user's choice.
        /// </summary>
        public static void HoldDefaultPlaybackDevice(string deviceId, int durationMs, CancellationToken ct)
        {
            var deadline = Environment.TickCount64 + durationMs;
            while (Environment.TickCount64 < deadline && !ct.WaitHandle.WaitOne(300))
            {
                var target = GetPlaybackDevices(includeUnplugged: false)
                    .FirstOrDefault(d => d.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
                if (target == null || target.IsDefault || ct.IsCancellationRequested) continue;
                if (ApplyDefaultEndpoint(target.Id, target.Name).ok)
                    Logger.Info($"Windows changed the audio output; set back to {target.Name}.");
            }
        }

        private static (bool ok, bool changed, string message) ApplyDefaultEndpoint(string deviceId, string deviceName)
        {
            IPolicyConfig? policy = null;
            try
            {
                var policyType = Type.GetTypeFromCLSID(ClsidPolicyConfigClient);
                if (policyType == null) return (false, false, "Windows audio policy interface is unavailable.");
                policy = Activator.CreateInstance(policyType) as IPolicyConfig;
                if (policy == null) return (false, false, "Could not initialize Windows audio policy client.");

                int hr1 = policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
                int hr2 = policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
                policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
                if (hr1 != 0 && hr2 != 0)
                    return (false, false, $"SetDefaultEndpoint failed (0x{hr1:X8}).");

                return (true, true, $"Audio output switched to {deviceName}.");
            }
            catch (Exception ex)
            {
                return (false, false, ex.Message);
            }
            finally
            {
                Release(policy);
            }
        }

        private static string? GetDefaultDeviceId(IMMDeviceEnumerator enumerator)
        {
            IMMDevice? def = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out def) == 0 && def != null)
                {
                    if (def.GetId(out var id) == 0) return id;
                }
            }
            catch { }
            finally { Release(def); }
            return null;
        }

        private static string GetFriendlyName(IMMDevice dev)
        {
            IPropertyStore? store = null;
            PROPVARIANT pv = default;
            try
            {
                if (dev.OpenPropertyStore(STGM_READ, out store) != 0 || store == null) return "";
                var key = PkeyDeviceFriendlyName;
                if (store.GetValue(ref key, out pv) != 0) return "";
                if (pv.vt == VT_LPWSTR && pv.ptr != IntPtr.Zero)
                    return Marshal.PtrToStringUni(pv.ptr) ?? "";
                return "";
            }
            catch
            {
                return "";
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
                Release(store);
            }
        }

        private static void Release(object? comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                try { Marshal.ReleaseComObject(comObj); } catch { }
            }
        }

        private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
        private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr ptr;
            public IntPtr ptr2;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint pcDevices);
            [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out uint pdwState);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint cProps);
            [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, out PROPVARIANT pv);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, ref PROPVARIANT pv);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
        }
    }
}
