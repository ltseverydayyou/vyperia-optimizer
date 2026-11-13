using System;
using System.Runtime.InteropServices;

namespace Vyperia.Optimizer;

internal static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Info { public uint Size; public long Bytes; public long Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref Info info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr owner, string? root, uint flags);

    internal static Info Read()
    {
        var state = new Info { Size = (uint)Marshal.SizeOf(typeof(Info)) };
        Marshal.ThrowExceptionForHR(SHQueryRecycleBin(null, ref state));
        return state;
    }

    internal static void Empty() => Marshal.ThrowExceptionForHR(SHEmptyRecycleBin(IntPtr.Zero, null, 7));
}
