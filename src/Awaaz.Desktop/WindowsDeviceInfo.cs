using System.IO;
using Awaaz.Core;
using Microsoft.Win32;

namespace Awaaz.Desktop;

/// <summary>Reads RAM and graphics card memory on Windows, without loading any graphics runtime.</summary>
internal static class WindowsDeviceInfo
{
    // Display adapters' device class; each adapter's driver records its dedicated memory here.
    private const string DisplayAdapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static DeviceInfo Read() => new(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, LargestGpuMemory());

    private static long LargestGpuMemory()
    {
        try
        {
            using var adapters = Registry.LocalMachine.OpenSubKey(DisplayAdapters);
            if (adapters is null) return 0;

            long largest = 0;
            foreach (string name in adapters.GetSubKeyNames())
            {
                if (!int.TryParse(name, out _)) continue;
                using var adapter = adapters.OpenSubKey(name);
                largest = Math.Max(largest, MemoryOf(adapter));
            }
            return largest;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return 0;
        }
    }

    // Newer drivers write a 64-bit value; older ones a 32-bit one (as a number or 4 raw bytes).
    private static long MemoryOf(RegistryKey? adapter) =>
        adapter?.GetValue("HardwareInformation.qwMemorySize") switch
        {
            long q => q,
            _ => adapter?.GetValue("HardwareInformation.MemorySize") switch
            {
                int d => (uint)d,
                byte[] { Length: >= 4 } b => BitConverter.ToUInt32(b, 0),
                _ => 0,
            },
        };
}
