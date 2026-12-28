using System;
using System.Security.Cryptography;

namespace ConflictZoneLaunchCN
{
    // Addresses below are specific to the 32-bit official 1.5 layout.
    internal static partial class StaticRuntimePatcher
    {
        sealed class SoundSite
        {
            internal readonly uint VA;
            internal readonly string Name;
            internal readonly byte[] Original;
            internal SoundSite(uint va, string name, params byte[] original)
            {
                VA = va;
                Name = name;
                Original = original;
            }
        }

        static readonly SoundSite[] SoundSites = {
            new SoundSite(0x690829, "SetCooperativeLevel", 0x6a,3,0x52,0x50,0xff,0x51,0x18,0x85,0xc0),
            new SoundSite(0x690854, "Primary.GetCaps",
                0xff,0x51,0x10,0x8b,0x44,0x24,0x44,0x85,0xc0,0x76,9,0xc7,0x46,4,0,0,4,0,
                0xeb,7,0xc7,0x46,4,2,0,0,0,0x8b,0x46,4),
            new SoundSite(0x692778, "Effect.GetCaps",
                0xff,0x52,0x10,0x8b,0x84,0x24,0xb4,0,0,0,0x8a,0x8c,0x24,0x84,0,0,0,
                0x33,0xd2,0x3b,0xd0,0x1b,0xc0,0x25,0xfe,0xff,3,0,0x83,0xc0,2),
        };

        static void CheckSoundSites(byte[] exe)
        {
            CheckRel(exe, 0x690810, 0xe8, 0x6ab40a);
            foreach (var site in SoundSites) Check(exe, site.VA, site.Original);
        }

        static void WriteSoundSites(byte[] exe, Built built)
        {
            foreach (var site in SoundSites)
                WriteRel(exe, site.VA, built.Labels[site.Name], 0xe9, site.Original.Length);
        }

        static bool CheckInstalledSound(byte[] exe, Section s, GameExeLayout layout, out bool repair)
        {
            repair = false;
            // Only the known diagnostic build redirected DirectSoundCreate.
            // Allow the installer to rebuild it from the verified .orig backup.
            if (exe[FileOff(0x690810)] == 0xe9)
            {
                using (var sha = SHA256.Create())
                    repair = BitConverter.ToString(sha.ComputeHash(exe)).Replace("-", "") ==
                        "ACBA3A62638BC2856EDA93526B750632E147BDBD7CE52A62DF8491D819058D06";
                return false;
            }
            CheckRel(exe, 0x690810, 0xe8, 0x6ab40a);
            if (exe[FileOff(SoundSites[0].VA)] != 0xe9)
            {
                CheckSoundSites(exe);
                repair = true; // intact older installation
                return false;
            }
            uint start = GameBase + s.VA;
            Built expected = BuildContent(start, layout);
            foreach (var site in SoundSites)
            {
                CheckRel(exe, site.VA, 0xe9, expected.Labels[site.Name]);
                if (!NopsAt(exe, site.VA + 5, site.Original.Length - 5)) return false;
            }
            if (s.VSize != expected.Data.Length || s.RawSize < s.VSize) return false;
            for (int i = (int)(expected.Labels["sound_start"] - start); i < expected.Data.Length; i++)
                if (exe[s.RawPtr + i] != expected.Data[i]) return false;
            return true;
        }

        static void EmitDirectSound(Asm a)
        {
            a.Mark("sound_start");
            foreach (var site in SoundSites)
            {
                a.Mark(site.Name);
                if (site.Name == "SetCooperativeLevel")
                {
                    // DSSCL_PRIORITY, then DSSCL_NORMAL if priority is unavailable.
                    a.B(0x6a,2,0x52,0x50,0xff,0x51,0x18);
                    a.B(0x85,0xc0);
                    a.Jcc(0x89,"coop_done");
                    a.B(0x8b,0x94,0x24,0x80,0,0,0,0x8b,0x45,0,0x8b,0x08);
                    a.B(0x6a,1,0x52,0x50,0xff,0x51,0x18);
                    a.B(0x85,0xc0);
                    a.Mark("coop_done");
                }
                else
                {
                    // The stdcall arguments (device, DSCAPS*) are already on the
                    // stack. Clear 24 DWORDs, set dwSize and restore the registers.
                    a.B(0x60,0x8b,0x7c,0x24,0x24,0x33,0xc0,0xb9,24,0,0,0,0xfc,0xf3,0xab);
                    a.B(0xc7,0x47,0xa0,96,0,0,0,0x61);
                    a.B(0xff,site.Original[1],0x10);
                    // Use deterministic flags even when GetCaps fails. The game
                    // adds the primary and control bits after returning.
                    if (site.Name == "Primary.GetCaps")
                        a.B(0x33,0xc0);
                    else
                    {
                        a.MovEaxImm(8); // DSBCAPS_LOCSOFTWARE
                        a.B(0x33,0xc9); // no hardware algorithm
                    }
                }
                a.JmpVA(site.VA + (uint)site.Original.Length);
            }
        }
    }
}
