using System;
using System.IO;

namespace ConflictZoneLaunchCN
{
    // Combines all install-time static patches applied to CONFLICT ZONE.exe:
    //   - StaticPatcher: hkcz.dll text rendering imports/hooks + hkcz.dll export wrapper
    //   - MouseFixPatcher: AVMouseDI::Update replacement and cooperative level
    //   - StaticRuntimePatcher: .czrt section with configurable Hor+/polish/unlock/mission hooks
    // Only the official 1.5 layout is supported.
    internal static class StaticAllPatcher
    {
        public static bool IsFullyPatched(byte[] exe)
        {
            bool needsAudioRepair;
            return IsFullyPatched(exe, out needsAudioRepair);
        }

        internal static bool IsFullyPatched(byte[] exe, out bool needsAudioRepair)
        {
            needsAudioRepair = false;
            var layout = GameExeLayout.Detect(exe);
            if (layout == null) return false;
            return StaticPatcher.IsPatchedExeBytes(exe) &&
                   MouseFixPatcher.IsPatched(exe, layout) &&
                   StaticRuntimePatcher.IsPatched(exe, layout, out needsAudioRepair);
        }

        public static bool IsAnyPatched(byte[] exe)
        {
            if (exe == null) return false;
            if (MouseFixPatcher.IsPatched(exe)) return true;
            if (StaticRuntimePatcher.IsPatched(exe)) return true;
            if (StaticRuntimePatcher.HasSection(exe, ".hkcz") || StaticRuntimePatcher.HasSection(exe, ".czrt")) return true;
            try { return StaticPatcher.IsPatchedExeBytes(exe); }
            catch { return false; }
        }

        // Used to validate the saved 1.5 .orig backup.
        public static bool IsOriginalGameExe(byte[] exe)
        {
            if (exe == null) return false;
            var layout = GameExeLayout.Detect(exe);
            if (layout == null) return false;
            if (MouseFixPatcher.IsPatched(exe, layout) || StaticRuntimePatcher.IsPatched(exe, layout)) return false;
            if (StaticRuntimePatcher.HasSection(exe, ".hkcz") || StaticRuntimePatcher.HasSection(exe, ".czrt")) return false;
            if (!MouseFixPatcher.CanPatchOriginal(exe, layout)) return false;
            return exe.Length >= layout.MouseMinLength;
        }

        public static byte[] PatchExe(byte[] exe)
        {
            var layout = GameExeLayout.Detect(exe);
            if (layout == null)
                throw new InvalidDataException("Unsupported game executable layout / 不支持的游戏主程序布局");
            if (IsFullyPatched(exe)) return (byte[])exe.Clone();
            byte[] b = exe;
            if (!MouseFixPatcher.IsPatched(b, layout)) b = MouseFixPatcher.Patch(b, layout);
            if (!StaticPatcher.IsPatchedExeBytes(b)) b = StaticPatcher.PatchExeBytes(b);
            if (!StaticRuntimePatcher.IsPatched(b, layout)) b = StaticRuntimePatcher.Patch(b, layout);
            return b;
        }
    }
}
