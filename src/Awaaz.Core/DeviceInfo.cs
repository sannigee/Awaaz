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

    public static DeviceInfo Unknown { get; } = new(0, 0);
}
