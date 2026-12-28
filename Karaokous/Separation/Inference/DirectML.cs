using System.Runtime.Versioning;
using Vortice.DXGI;

namespace Karaokous.Separation;

/// <summary>Selects the DirectML adapter with the most available local video memory.</summary>
[SupportedOSPlatform("windows")]
internal static class DirectML
{
    /// <summary>
    /// Returns the adapter with the most free dedicated memory, or null if none has at least 6 GiB
    /// available.
    /// </summary>
    public static int? PreferredAdapter()
    {
        const ulong minimum = 6UL << 30;
        ulong best = 0;
        int? selected = null;

        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

        for (uint index = 0; factory.EnumAdapters1(index, out var adapter).Success; index++)
        {
            using var device = adapter;
            using var memory = device.QueryInterfaceOrNull<IDXGIAdapter3>();

            if (memory == null)
                continue;

            // Shared system memory must not count towards the large-batch budget.
            var info = memory.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
            ulong dedicated = (ulong)device.Description1.DedicatedVideoMemory;
            ulong budget = Math.Min(dedicated, info.Budget);
            ulong free = budget > info.CurrentUsage ? budget - info.CurrentUsage : 0;

            if (free >= minimum && free > best)
            {
                selected = (int)index;
                best = free;
            }
        }

        return selected;
    }
}
