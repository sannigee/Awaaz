using System.Runtime.InteropServices;
using NAudio.Wave;

namespace Awaaz.Desktop;

/// <summary>
/// The microphones Windows can record from, numbered as the recorder (NAudio's WaveIn) opens them. The old
/// recording API cuts names to 31 letters, so the full names come from the Windows audio device list.
/// </summary>
internal static class WindowsMicrophones
{
    /// <summary>Opening this number records from the Windows default microphone.</summary>
    public const int DefaultNumber = -1;

    internal sealed record Device(int Number, string Name, bool IsDefault);

    public static List<Device> List()
    {
        int preferred = PreferredNumber();
        var devices = new List<Device>();
        var names = new HashSet<string>();
        for (int number = 0; number < WaveInEvent.DeviceCount; number++)
        {
            string name = FullName(number) ?? WaveInEvent.GetCapabilities(number).ProductName;
            // Two microphones of the same make get the same name; keep them apart.
            string unique = name;
            for (int n = 2; !names.Add(unique); n++) unique = $"{name} #{n}";
            devices.Add(new Device(number, unique, number == preferred));
        }
        return devices;
    }

    /// <summary>
    /// The number of the microphone Windows uses by default, or <see cref="DefaultNumber"/> if Windows
    /// does not say.
    /// </summary>
    public static int PreferredNumber()
    {
        // The wave mapper's handle is WAVE_MAPPER, a 32-bit -1 widened as unsigned.
        nint waveMapper = unchecked((nint)(nuint)uint.MaxValue);
        return waveInMessage(waveMapper, DrvmMapperPreferredGet, out int number, out _) == 0 ? number : DefaultNumber;
    }

    // The recorder's device number -> its Windows audio endpoint -> the endpoint's name as shown in Windows Settings.
    private static string? FullName(int number)
    {
        try
        {
            var device = new IntPtr(number);
            if (waveInMessage(device, DrvQueryFunctionInstanceIdSize, out int bytes, IntPtr.Zero) != 0 || bytes <= 2)
                return null;
            var buffer = Marshal.AllocHGlobal(bytes);
            try
            {
                if (waveInMessage(device, DrvQueryFunctionInstanceId, buffer, new IntPtr(bytes)) != 0) return null;
                string? endpointId = Marshal.PtrToStringUni(buffer);
                return endpointId is null ? null : EndpointName(endpointId);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static string? EndpointName(string endpointId)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            if (enumerator.GetDevice(endpointId, out var device) != 0) return null;
            try
            {
                if (device.OpenPropertyStore(StgmRead, out var properties) != 0) return null;
                try
                {
                    var key = FriendlyNameKey;
                    if (properties.GetValue(ref key, out var value) != 0) return null;
                    try
                    {
                        return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) : null;
                    }
                    finally
                    {
                        PropVariantClear(ref value);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(properties);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private const int DrvQueryFunctionInstanceId = 0x0800 + 17;      // DRV_QUERYFUNCTIONINSTANCEID
    private const int DrvQueryFunctionInstanceIdSize = 0x0800 + 18;  // DRV_QUERYFUNCTIONINSTANCEIDSIZE
    private const int DrvmMapperPreferredGet = 0x2000 + 21;          // DRVM_MAPPER_PREFERRED_GET
    private const int StgmRead = 0;
    private const ushort VtLpwstr = 31;

    // PKEY_Device_FriendlyName, e.g. "Microphone (Realtek(R) Audio)".
    private static readonly PropertyKey FriendlyNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    [DllImport("winmm.dll")]
    private static extern int waveInMessage(IntPtr device, int message, out int value1, out int value2);

    [DllImport("winmm.dll")]
    private static extern int waveInMessage(IntPtr device, int message, out int value1, IntPtr value2);

    [DllImport("winmm.dll")]
    private static extern int waveInMessage(IntPtr device, int message, IntPtr value1, IntPtr value2);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PropertyKey(Guid FormatId, int PropertyId);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        private ushort _reserved1, _reserved2, _reserved3;
        public IntPtr Pointer;
        private IntPtr _rest;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator
    {
    }

    // Only the methods used, and those before them in the vtable.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IntPtr device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, out IntPtr instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }
}
