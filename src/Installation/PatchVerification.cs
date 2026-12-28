using System;
using System.IO;

namespace ConflictZoneLaunchCN
{
    internal sealed class PatchVerification
    {
        internal bool ExeOk, DataOk, AudioOk, BackupOk = true, LocalizationOk = true, PackageOk = true;
        internal string Exe, Data, Audio;
        internal bool Ok { get { return ExeOk && DataOk && AudioOk && BackupOk && LocalizationOk && PackageOk; } }
        internal int ExitCode { get { return !ExeOk ? 2 : Ok ? 0 : 4; } }
    }

    public static partial class PatchCore
    {
        // Full checks are explicit. Keep the four-sample hint and launch path cheap.
        internal static PatchVerification VerifyAll(ValidationResult v, bool en, Action<string> log, string updateSource = null)
        {
            var result = new PatchVerification();
            string root = v.NormalizedDir;
            log("STATE=" + v.State + " | INSTALLED=" + (v.IsInstalled ? 1 : 0) +
                " | HAS_BACKUP=" + (v.HasBackup ? 1 : 0) + " | " + v.GetMessage(en));
            log("DATA_LAYOUT=" + v.DataRevision + " | " + v.GetDataHint(en));
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                result.Exe = result.Data = result.Audio = "NO_DIRECTORY";
                log("EXE=NO_DIRECTORY"); log("DATA=NO_DIRECTORY"); log("AUDIO=NO_DIRECTORY");
                return result;
            }

            try
            {
                string name = v.FoundExePath;
                result.Exe = "MISSING";
                if (name != null)
                {
                    CheckPath(root, Path.GetFileName(name));
                    string hash = Digest(name);
                    log("EXE_SHA256=" + hash);
                    if (v.OfficialExe == OfficialExeKind.Packed15 || (v.State != ValidationState.Ok && hash == OfficialExe))
                    {
                        result.Exe = "OFFICIAL_15_INCOMPATIBLE";
                    }
                    else if (v.State == ValidationState.Ok)
                    {
                        if (v.FullyPatched) result.Exe = "LOCALIZED";
                        else if (v.StaticPatched) result.Exe = "NEEDS_REPAIR";
                        else if (v.OfficialExe == OfficialExeKind.Unpacked15) result.Exe = "OFFICIAL_15_UNPACKED";
                        else result.Exe = "MISMATCH";
                        result.ExeOk = result.Exe == "LOCALIZED" ||
                                       result.Exe == "OFFICIAL_15_UNPACKED";
                    }
                    else result.Exe = hash == DiscExe ? "RETAIL_INCOMPATIBLE" : "MISMATCH";
                }
                string backup = ExeBackup(root, name);
                if (File.Exists(backup))
                {
                    byte[] original = ReadOriginalExe(backup);
                    if (result.ExeOk)
                    {
                        byte[] expected = v.FullyPatched ? StaticAllPatcher.PatchExe(original) : original;
                        if (ComputeSha256(expected) != Digest(name))
                        {
                            result.Exe = "DIFFERS_FROM_BACKUP";
                            result.ExeOk = false;
                        }
                    }
                    log("EXE_BACKUP=OK | " + ComputeSha256(original));
                }
                else if (v.StaticPatched || File.Exists(backup + ".sha256"))
                    throw new FileNotFoundException("Missing EXE backup / 缺少主程序备份: " + backup);
                else log("EXE_BACKUP=NONE");
            }
            catch (Exception ex)
            {
                result.ExeOk = false;
                result.Exe = "ERROR";
                log("EXE_CHECK_ERROR=" + ex.Message);
            }
            log("EXE=" + result.Exe);

            UpdateHistory history = null;
            try
            {
                history = new UpdateHistory(root);
                history.CheckBackups();
                log("UPDATE_BACKUP=" + (history.Active ? "OK" : history.Before.Count > 0 ? "RESTORED" : "NONE"));
            }
            catch (Exception ex) { result.BackupOk = false; log("UPDATE_BACKUP=ERROR | " + ex.Message); }

            var catalog = UpdateFiles.Value;
            if (updateSource != null)
            {
                try { catalog.Read(updateSource); log("PACKAGE=OK | files.bf + US.bf"); }
                catch (Exception ex) { result.PackageOk = false; log("PACKAGE=ERROR | " + ex.Message); }
            }
            int common = 0, us = 0, pcm = 0, mp3 = 0, failed = 0;
            bool correctedMusic = false, editor = false;
            Action<string> problem = message => { if (++failed <= 12) log(message); };
            foreach (var a in catalog.Audio)
            {
                try
                {
                    CheckPath(root, a.Mp3);
                    if (Matches(Path.Combine(root, a.Mp3), a.Mp3Size, a.Mp3Hash)) mp3++;
                    else problem("MP3_MISSING_OR_CHANGED=" + a.Mp3);
                }
                catch (Exception ex) { problem("MP3_ERROR=" + ex.Message); }
                try
                {
                    string file = DataPath(v, a.Name);
                    string expected = history != null && history.Active ? history.After[a.Name] : a.Hash;
                    if (Matches(file, a.Size, expected) && PatchAudio.IsPcm(file, a.Size))
                    {
                        pcm++;
                        if (FileNames.Equals(a.Name, MusicFix)) correctedMusic = true;
                    }
                    else problem("PCM_MISSING_OR_CHANGED=" + a.Name);
                }
                catch (Exception ex) { problem("WAV_ERROR=" + ex.Message); }
            }
            result.AudioOk = pcm == catalog.Audio.Count && mp3 == catalog.Audio.Count;
            result.Audio = string.Format("PCM {0}/331 · MP3 {1}/331", pcm, mp3);
            log("AUDIO=" + (result.AudioOk ? "OK" : "INCOMPLETE") + " | " + result.Audio);
            if (failed > 12) log("OTHER_AUDIO_ERRORS=" + (failed - 12));
            failed = 0;
            foreach (var d in catalog.Package.Values)
            {
                try
                {
                    bool ok = (correctedMusic && FileNames.Equals(d.Name, MusicFix)) ||
                              Matches(DataPath(v, d.Name), d.Size, d.Hash);
                    if (FileNames.Equals(d.Name, Editor)) editor = ok;
                    else if (!ok) problem("DATA_MISSING_OR_CHANGED=" + d.Name);
                    else if (d.Archive == "US.bf") us++;
                    else common++;
                }
                catch (Exception ex) { problem("DATA_ERROR=" + ex.Message); }
            }
            if (failed > 12) log("OTHER_DATA_ERRORS=" + (failed - 12));
            result.DataOk = common == 767 && us == 20;
            result.Data = string.Format("{0}/787 · US {1}/20", common + us, us);
            log("DATA=" + (result.DataOk ? "OK" : "INCOMPLETE") + " | files.bf=" + common + "/767 | US.bf=" + us + "/20");
            log("EDLAND=" + (editor ? "OK" : "MISSING_OR_CHANGED"));
            if (!editor && history != null && history.Active)
            {
                result.Data += " · EdLand !";
                result.DataOk = false;
            }

            try
            {
                VerifyInstallation(root, false);
                if (!HasLocalization(v) && (v.StaticPatched || v.IsInstalled))
                    throw new InvalidDataException("Missing active localization inventory / 缺少有效汉化清单");
                log("INTEGRITY=" + (!v.HasBackup ? "NO_MANIFEST" : HasLocalization(v) ? "OK" : "BACKUP_OK"));
            }
            catch (Exception ex) { result.LocalizationOk = false; log("INTEGRITY=ERROR | " + ex.Message); }
            return result;
        }
    }
}
