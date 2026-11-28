using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HdrEdgeDimmer;

internal static class DisplayApi
{
    private const uint ActivePaths = 2;
    private const int InsufficientBuffer = 122;
    private const uint SetSdrWhite = 0xFFFFFFEE;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid { public uint Low; public int High; }
    internal readonly record struct Target(Luid Adapter, uint Id);
    internal readonly record struct DisplayState(Target Target, int Percent);

    [StructLayout(LayoutKind.Sequential)]
    private struct SourcePath { public Luid Adapter; public uint Id, ModeIndex, Status; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TargetPath
    {
        public Luid Adapter;
        public uint Id, ModeIndex, Technology, Rotation, Scaling;
        public uint RefreshNumerator, RefreshDenominator, ScanLine, Available, Status;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Path { public SourcePath Source; public TargetPath Target; public uint Flags; }
    // Native DISPLAYCONFIG_MODE_INFO contains an 8-byte-aligned union. We only need the paths.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct Mode { [FieldOffset(0)] public ulong Alignment; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public uint Type, Size; public Luid Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public Header Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WhiteLevel { public Header Header; public uint Level; }
    [StructLayout(LayoutKind.Sequential)]
    private struct SetWhiteLevel { public Header Header; public uint Level; public byte FinalValue; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ColorInfo { public Header Header; public uint Flags, Encoding, Bits; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ColorInfo2 { public Header Header; public uint Flags, Encoding, Bits, ActiveMode; }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] Path[] pathArray, ref uint modes, [Out] Mode[] modeArray, IntPtr topology);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int GetInfo(ref SourceName info);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int GetInfo(ref WhiteLevel info);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int GetInfo(ref ColorInfo info);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int GetInfo(ref ColorInfo2 info);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigSetDeviceInfo")] private static extern int SetInfo(ref SetWhiteLevel info);

    private static Header MakeHeader<T>(uint type, Luid adapter, uint id) where T : struct =>
        new() { Type = type, Size = (uint)Marshal.SizeOf<T>(), Adapter = adapter, Id = id };

    private static void Check(int code, string action)
    {
        if (code != 0) throw new Win32Exception(code, $"{action}: {new Win32Exception(code).Message} ({code})");
    }

    private static Path[] GetPaths()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            Check(GetDisplayConfigBufferSizes(ActivePaths, out uint count, out uint modeCount), "Anzeige abfragen");
            var paths = new Path[checked((int)count)];
            var modes = new Mode[checked((int)modeCount)];
            int result = QueryDisplayConfig(ActivePaths, ref count, paths, ref modeCount, modes, IntPtr.Zero);
            if (result == InsufficientBuffer) continue;
            Check(result, "Anzeigepfade abfragen");
            Array.Resize(ref paths, checked((int)count));
            return paths;
        }
        throw new InvalidOperationException("Anzeigekonfiguration ändert sich gerade.");
    }

    private static bool HdrEnabled(Target target)
    {
        var modern = new ColorInfo2 { Header = MakeHeader<ColorInfo2>(15, target.Adapter, target.Id) };
        if (GetInfo(ref modern) == 0) return modern.ActiveMode == 2;
        var legacy = new ColorInfo { Header = MakeHeader<ColorInfo>(9, target.Adapter, target.Id) };
        Check(GetInfo(ref legacy), "HDR-Status abfragen");
        return (legacy.Flags & 2) != 0;
    }

    internal static DisplayState Read(string gdiName)
    {
        var matches = new List<Target>();
        foreach (var path in GetPaths())
        {
            var source = new SourceName { Header = MakeHeader<SourceName>(1, path.Source.Adapter, path.Source.Id), Name = string.Empty };
            if (GetInfo(ref source) != 0 || !string.Equals(source.Name, gdiName, StringComparison.OrdinalIgnoreCase)) continue;
            var target = new Target(path.Target.Adapter, path.Target.Id);
            if (!matches.Contains(target)) matches.Add(target);
        }
        if (matches.Count == 0) throw new InvalidOperationException("Monitor nicht gefunden.");
        if (matches.Count > 1) throw new InvalidOperationException("Duplizierte Anzeige: keine eindeutige Auswahl.");
        var selected = matches[0];
        if (!HdrEnabled(selected)) throw new InvalidOperationException("HDR ist auf diesem Monitor deaktiviert.");
        return new DisplayState(selected, ReadPercent(selected));
    }

    internal static int ReadPercent(Target target)
    {
        var value = new WhiteLevel { Header = MakeHeader<WhiteLevel>(11, target.Adapter, target.Id) };
        Check(GetInfo(ref value), "SDR-Helligkeit lesen");
        return Math.Clamp((int)Math.Round(((double)value.Level - 1000) / 50), 0, 100);
    }

    internal static void Write(Target target, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        var value = new SetWhiteLevel
        {
            Header = MakeHeader<SetWhiteLevel>(SetSdrWhite, target.Adapter, target.Id),
            Level = (uint)(1000 + 50 * percent),
            FinalValue = 1
        };
        Check(SetInfo(ref value), "SDR-Helligkeit setzen");
    }

    internal static void VerifyLayouts()
    {
        if (Marshal.SizeOf<Path>() != 72 || Marshal.SizeOf<Mode>() != 64 || Marshal.SizeOf<Header>() != 20 ||
            Marshal.SizeOf<SourceName>() != 84 || Marshal.SizeOf<WhiteLevel>() != 24 || Marshal.SizeOf<SetWhiteLevel>() != 28 ||
            Marshal.SizeOf<ColorInfo>() != 32 || Marshal.SizeOf<ColorInfo2>() != 36)
            throw new InvalidOperationException("Unerwartetes Windows-API-Strukturlayout.");
    }
}
