using System;

namespace ConflictZoneLaunchCN
{
    public enum ValidationState
    {
        Empty,
        DirNotFound,
        ExeMissing,
        ExeMismatch,
        Ok
    }

    public enum GameDataRevision { Unknown, Base10, Update15, Mixed }

    public sealed class ValidationResult
    {
        public ValidationState State;
        public string Message;
        public string MessageEn;
        public string FoundExePath;
        public string NormalizedDir;
        public string SuggestedRoot;
        public bool HasBackup;
        public bool HasLocalizationBackup;
        public bool IsRestored;
        public bool IsInstalled;
        public bool StaticPatched;
        internal bool FullyPatched;
        internal bool DllNeedsRepair;
        internal bool AudioNeedsRepair;
        internal GameExeLayout Layout;
        public GameDataRevision DataRevision;
        public OfficialExeKind OfficialExe;

        public string GetDataHint(bool en)
        {
            switch (DataRevision)
            {
                case GameDataRevision.Base10:
                    return en ? "The data matches v1.0. Apply the v1.5 update before localization."
                              : "数据样本与 1.0 一致。请先完成 1.5 升级，再安装汉化。";
                case GameDataRevision.Update15:
                    return en ? "Four data files match v1.5." : "4 个数据样本与 1.5 一致。";
                case GameDataRevision.Mixed:
                    return en ? "Mixed v1.0 and v1.5 data. Check the update before localization."
                              : "检测到 1.0 与 1.5 数据混用。请先检查升级是否完整。";
                default:
                    return en ? "Data version unconfirmed. Check that the v1.5 update is complete."
                              : "数据版本未确认，请检查是否已完成 1.5 升级。";
            }
        }

        public string GetMessage(bool en)
        {
            return en ? (MessageEn ?? Message ?? "") : (Message ?? "");
        }

        public bool CanInstall(bool force)
        {
            if (OfficialExe == OfficialExeKind.Packed15) return false;
            return State == ValidationState.Ok ||
                (force && State == ValidationState.ExeMismatch && Layout != null);
        }
    }

    public sealed class InstallResult
    {
        public int FilesWritten;
        public int FilesBackedUp;
        public bool LauncherCopied;
        public string LauncherTargetPath;
        public bool ShortcutCreated;
    }

    public sealed class UninstallResult
    {
        public int FilesRestored;
        public int FilesRemoved;
        public bool KeptRunningLauncher;
    }
}
