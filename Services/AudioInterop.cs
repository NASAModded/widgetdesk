using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WidgetDesk.Services;

internal enum AudioDataFlow
{
    Render = 0,
    Capture = 1,
}

public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault);

public sealed record AudioSessionInfo(string ProcessName, float Volume, bool Muted);

public sealed record AudioSnapshot(
    float Master,
    bool Muted,
    string DeviceName,
    IReadOnlyList<AudioSessionInfo> Sessions);

/// <summary>
/// Thin Core Audio wrapper: default device enumeration/switching, master volume,
/// and per-application session volume. Everything is created per call and
/// released, so no COM state leaks into the UI thread.
/// </summary>
internal static class AudioService
{
    private const int ClsCtxAll = 23;
    private const int StgmRead = 0;

    private static readonly Guid IidAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly Guid IidAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly PROPERTYKEY PkeyDeviceFriendlyName = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 14,
    };

    public static IReadOnlyList<AudioDeviceInfo> GetDevices(AudioDataFlow flow)
    {
        var result = new List<AudioDeviceInfo>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        IMMDevice? defaultDevice = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            var hr = enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out defaultDevice);
            var defaultId = hr == 0 && defaultDevice is not null ? GetId(defaultDevice) : null;

            if (enumerator.EnumAudioEndpoints(flow, 0x1 /* DEVICE_STATE_ACTIVE */, out collection) != 0)
            {
                return result;
            }

            collection.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0 || device is null) continue;

                try
                {
                    var id = GetId(device);
                    if (string.IsNullOrEmpty(id)) continue;

                    var name = GetFriendlyName(device);
                    result.Add(new AudioDeviceInfo(id, name, id == defaultId));
                }
                finally
                {
                    Release(device);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("audio devices failed: " + ex.Message);
        }
        finally
        {
            Release(defaultDevice);
            Release(collection);
            Release(enumerator);
        }

        return result;
    }

    public static bool SetDefaultDevice(string deviceId, AudioDataFlow flow)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                // Console + multimedia is what the Sound settings page sets.
                policy.SetDefaultEndpoint(deviceId, ERole.Console);
                policy.SetDefaultEndpoint(deviceId, ERole.Multimedia);

                if (flow == AudioDataFlow.Capture)
                {
                    policy.SetDefaultEndpoint(deviceId, ERole.Communications);
                }

                return true;
            }
            finally
            {
                Release(policy);
            }
        }
        catch (Exception ex)
        {
            Log.Write("set default device failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>One call for the volume widget: endpoint state plus app sessions.</summary>
    public static AudioSnapshot GetSnapshot()
    {
        var master = 0.5f;
        var muted = false;
        var deviceName = "No output device";
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioEndpointVolume? volume = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) == 0 &&
                device is not null)
            {
                deviceName = GetFriendlyName(device);
                volume = Activate<IAudioEndpointVolume>(device, IidAudioEndpointVolume);
                if (volume.GetMasterVolumeLevelScalar(out var level) == 0) master = level;
                if (volume.GetMute(out var isMuted) == 0) muted = isMuted;
            }
        }
        catch (Exception ex)
        {
            Log.Write("audio snapshot failed: " + ex.Message);
        }
        finally
        {
            Release(volume);
            Release(device);
            Release(enumerator);
        }

        return new AudioSnapshot(master, muted, deviceName, GetSessions());
    }

    public static float GetMasterVolume()
    {
        IAudioEndpointVolume? volume = null;
        IMMDevice? device = null;
        IMMDeviceEnumerator? enumerator = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return 0.5f;
            }

            volume = Activate<IAudioEndpointVolume>(device, IidAudioEndpointVolume);
            return volume.GetMasterVolumeLevelScalar(out var level) == 0 ? level : 0.5f;
        }
        catch
        {
            return 0.5f;
        }
        finally
        {
            Release(volume);
            Release(device);
            Release(enumerator);
        }
    }

    public static void SetMasterVolume(float level)
    {
        IAudioEndpointVolume? volume = null;
        IMMDevice? device = null;
        IMMDeviceEnumerator? enumerator = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return;
            }

            volume = Activate<IAudioEndpointVolume>(device, IidAudioEndpointVolume);
            var context = Guid.Empty;
            volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref context);
        }
        catch (Exception ex)
        {
            Log.Write("master volume failed: " + ex.Message);
        }
        finally
        {
            Release(volume);
            Release(device);
            Release(enumerator);
        }
    }

    public static bool GetMute()
    {
        IAudioEndpointVolume? volume = null;
        IMMDevice? device = null;
        IMMDeviceEnumerator? enumerator = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return false;
            }

            volume = Activate<IAudioEndpointVolume>(device, IidAudioEndpointVolume);
            return volume.GetMute(out var muted) == 0 && muted;
        }
        catch
        {
            return false;
        }
        finally
        {
            Release(volume);
            Release(device);
            Release(enumerator);
        }
    }

    public static bool SetMute(bool muted)
    {
        IAudioEndpointVolume? volume = null;
        IMMDevice? device = null;
        IMMDeviceEnumerator? enumerator = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return false;
            }

            volume = Activate<IAudioEndpointVolume>(device, IidAudioEndpointVolume);
            var context = Guid.Empty;
            return volume.SetMute(muted, ref context) == 0;
        }
        catch (Exception ex)
        {
            Log.Write("mute failed: " + ex.Message);
            return false;
        }
        finally
        {
            Release(volume);
            Release(device);
            Release(enumerator);
        }
    }

    /// <summary>Top-level windows owned by a process, used for a friendly app name.</summary>
    public static string? GetProcessName(uint processId)
    {
        if (processId == 0) return null;

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<AudioSessionInfo> GetSessions()
    {
        var result = new List<AudioSessionInfo>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return result;
            }

            manager = Activate<IAudioSessionManager2>(device, IidAudioSessionManager2);
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions is null)
            {
                return result;
            }

            sessions.GetCount(out var count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var control) != 0 || control is null) continue;

                try
                {
                    var control2 = (IAudioSessionControl2)control;
                    control2.GetProcessId(out var pid);
                    var processName = GetProcessName(pid);
                    if (string.IsNullOrWhiteSpace(processName)) continue;

                    // System sounds are not an app.
                    if (string.Equals(processName, "System Sounds", StringComparison.OrdinalIgnoreCase)) continue;

                    control2.GetState(out var state);
                    if (state == 2 /* Expired */) continue;

                    var volume = control as ISimpleAudioVolume;
                    if (volume is null) continue;
                    if (volume.GetMasterVolume(out var level) != 0) continue;
                    volume.GetMute(out var muted);

                    if (!seen.Add(processName)) continue;

                    result.Add(new AudioSessionInfo(processName, level, muted));
                }
                finally
                {
                    Release(control);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("audio sessions failed: " + ex.Message);
        }
        finally
        {
            Release(sessions);
            Release(manager);
            Release(device);
            Release(enumerator);
        }

        return result.OrderBy(s => s.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void SetSessionVolume(string processName, float level)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(AudioDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device is null)
            {
                return;
            }

            manager = Activate<IAudioSessionManager2>(device, IidAudioSessionManager2);
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions is null) return;

            sessions.GetCount(out var count);
            var context = Guid.Empty;

            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var control) != 0 || control is null) continue;

                try
                {
                    var control2 = (IAudioSessionControl2)control;
                    control2.GetProcessId(out var pid);
                    if (!string.Equals(GetProcessName(pid), processName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (control is ISimpleAudioVolume volume)
                    {
                        volume.SetMasterVolume(Math.Clamp(level, 0f, 1f), ref context);
                    }
                }
                finally
                {
                    Release(control);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("session volume failed: " + ex.Message);
        }
        finally
        {
            Release(sessions);
            Release(manager);
            Release(device);
            Release(enumerator);
        }
    }

    private static string GetId(IMMDevice device)
    {
        device.GetId(out var id);
        return id ?? string.Empty;
    }

    private static string GetFriendlyName(IMMDevice device)
    {
        IPropertyStore? store = null;
        PROPVARIANT value = default;

        try
        {
            if (device.OpenPropertyStore(StgmRead, out store) != 0 || store is null) return "Unknown device";

            var key = PkeyDeviceFriendlyName;
            if (store.GetValue(ref key, out value) != 0) return "Unknown device";

            return Marshal.PtrToStringUni(value.pointerValue) ?? "Unknown device";
        }
        finally
        {
            if (value.pointerValue != IntPtr.Zero)
            {
                PropVariantClear(ref value);
            }
            Release(store);
        }
    }

    private static T Activate<T>(IMMDevice device, Guid iid) where T : class
    {
        if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var pointer) != 0 || pointer == IntPtr.Zero)
        {
            throw new InvalidOperationException("Activate failed for " + typeof(T).Name);
        }

        try
        {
            return (T)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT value);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pointerValue;
    }

    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2,
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(AudioDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);
        int GetDefaultAudioEndpoint(AudioDataFlow dataFlow, ERole role, out IMMDevice device);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr client);
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        int GetCount(out int count);
        int Item(int index, out IMMDevice device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr interfacePointer);
        int OpenPropertyStore(int access, out IPropertyStore properties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int state);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out int count);
        int GetAt(int index, out PROPERTYKEY key);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        int Commit();
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out int count);
        int SetMasterVolumeLevel(float level, ref Guid eventContext);
        int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        int GetMasterVolumeLevel(out float level);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float level, ref Guid eventContext);
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        int GetChannelVolumeLevel(uint channel, out float level);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        int GetVolumeStepInfo(out uint step, out uint stepCount);
        int VolumeStepUp(ref Guid eventContext);
        int VolumeStepDown(ref Guid eventContext);
        int QueryHardwareSupport(out uint hardwareSupportMask);
        int GetVolumeRange(out float min, out float max, out float increment);
    }

    [ComImport]
    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        int GetAudioSessionControl(ref Guid audioSessionGuid, int streamFlags, out IAudioSessionControl sessionControl);
        int GetSimpleAudioVolume(ref Guid audioSessionGuid, int streamFlags, out ISimpleAudioVolume audioVolume);
        int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        int RegisterSessionNotification(IntPtr sessionNotification);
        int UnregisterSessionNotification(IntPtr sessionNotification);
        int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
        int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport]
    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        int GetCount(out int sessionCount);
        int GetSession(int sessionIndex, out IAudioSessionControl session);
    }

    [ComImport]
    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        int GetState(out int state);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        int GetGroupingParam(out Guid groupingId);
        int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        int RegisterAudioSessionNotification(IntPtr client);
        int UnregisterAudioSessionNotification(IntPtr client);
    }

    [ComImport]
    [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        int GetState(out int state);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        int GetGroupingParam(out Guid groupingId);
        int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        int RegisterAudioSessionNotification(IntPtr client);
        int UnregisterAudioSessionNotification(IntPtr client);
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionIdentifier);
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string instanceIdentifier);
        int GetProcessId(out uint processId);
        int IsSystemSoundsSession();
        int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport]
    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        int SetMasterVolume(float level, ref Guid eventContext);
        int GetMasterVolume(out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName, out IntPtr format);
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName, bool isDefault, out IntPtr format);
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName);
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName, IntPtr endpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceName, bool isDefault, out long defaultPeriod, out long minimumPeriod);
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceName, ref long period);
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceName, out IntPtr mode);
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceName, IntPtr mode);
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceName, ref PROPERTYKEY key, out PROPVARIANT value);
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceName, ref PROPERTYKEY key, ref PROPVARIANT value);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceName, ERole role);
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceName, bool visible);
    }
}
