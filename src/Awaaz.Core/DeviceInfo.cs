namespace Awaaz.Core;

/// <summary>What the computer has, so the app can pick a model it runs well on. 0 = unknown.</summary>
public sealed record DeviceInfo(long SystemMemoryBytes, long GpuMemoryBytes)
{
    private const long GiB = 1L << 30;

    // Measured on the developer's laptop (Quadro M2000M, 4 GB): Urdu accurate ran slower than speech
    // (0.5-0.75x) and used about 1.5 GB of RAM, while Urdu fast on the CPU alone ran 2.25x faster than
    // speech in about 280 MB. The accurate model is only picked automatically for a clearly stronger
    // graphics card and enough memory.
    public bool IsStrong => GpuMemoryBytes >= 6 * GiB && SystemMemoryBytes >= 12 * GiB;

    // Measured on built-in Intel UHD 630 graphics (1 GB, through Vulkan): Urdu accurate took 16-29 s for 2.5 s of
    // speech, against 8.5 s on the computer's 8-core processor. Graphics with little memory of their own are
    // slower than the processor, so they are not used; when the memory is not known, the setting decides.
    /// <summary>Whether the graphics card is likely faster than the processor for speech recognition.</summary>
    public bool GpuHelps => GpuMemoryBytes == 0 || GpuMemoryBytes >= 2 * GiB;

    public static DeviceInfo Unknown { get; } = new(0, 0);
}
