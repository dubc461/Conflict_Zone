using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ConflictZoneLaunchCN
{
    public enum MissionFaction
    {
        Icp = 0,
        Ghost = 1,
        Other = 2
    }

    public sealed class MissionEntry
    {
        public string Id { get; set; }
        public string[] Aliases { get; set; }
        public MissionFaction Faction { get; set; }
        public int Number { get; set; }
        public string BadgeText { get; set; }
        public string BadgeTextEn { get; set; }
        public string ShortSummary { get; set; }
        public string ShortSummaryEn { get; set; }
        public string Title { get; set; }
        public string TitleEn { get; set; }
        public string Subtitle { get; set; }
        public string SubtitleEn { get; set; }
        public string ScriptName { get; set; }
        public string IntermissionScript { get; set; }
        public int EngineMissionId { get; set; }
        public int EngineCampIcp { get; set; }
        public bool ForceStandalone { get; set; }

        public bool HasIntermission
        {
            get { return !string.IsNullOrEmpty(IntermissionScript); }
        }

        public bool RequiresIntermission(bool campaignMode)
        {
            return campaignMode && !ForceStandalone && HasIntermission;
        }

        public string GetBadgeText(bool en) { return en ? (BadgeTextEn ?? BadgeText) : BadgeText; }
        public string GetShortSummary(bool en) { return en ? (ShortSummaryEn ?? ShortSummary) : ShortSummary; }
        public string GetTitle(bool en) { return en ? (TitleEn ?? Title) : Title; }
        public string GetSubtitle(bool en) { return en ? (SubtitleEn ?? Subtitle) : Subtitle; }
    }

    public static class MissionCatalog
    {
        // Verified 35 playable missions (17 ICP + 17 GHOST + 1 Tutorial).
        // RT_STRING 582..615 have a separate faction/number prefix; 1719 is the full tutorial label.
        // mission18 lacks project17. Some discs include partial project35..37 folders for test scripts.
        static readonly MissionEntry[] Entries = new MissionEntry[]
        {
            // ---- ICP 联合部队 (g_CampICP = 1, g_NumMission = 0..16) ----
            Icp(0,  1,  "受命干涉",     "乌克兰·波玛维斯克",     "Intervention requested", "Pormavisk, Ukraine",                   "intermission1.csc"),
            Icp(1,  2,  "通信阻断",     "乌克兰东部",            "Transmissions jammed",   "Eastern Ukraine",                      null),
            Icp(2,  3,  "人道救援",     "乌克兰山区",            "Humanitarian mission",   "Ukrainian Highlands",                  null),
            Icp(3,  4,  "解放",         "俄乌边境·营救呼贝尔",   "Liberation",             "Ukraine-Russia Border · Rescue",       null),
            Icp(4,  5,  "胜利女神",     "乌俄边境·卡波夫主基地", "Victory",                "Border Region · Karpov's Stronghold",  null),
            Icp(5,  6,  "杀出一条血路", "克什米尔·巴尔提斯坦",   "Forcing a passage",      "Baltistan, Kashmir",                   "intermission6.csc"),
            Icp(6,  7,  "勇往直前",     "巴尔提斯坦北部",        "Decisive advance",       "Northern Baltistan",                   null),
            Icp(7,  8,  "坚持到底",     "印度河大坝",            "Fierce defense",         "Indus River Dam",                      null),
            Icp(8,  9,  "两面夹击",     "印尼·婆罗洲化学研究中心", "Double blow",           "Borneo Chemical Research Center",      "intermission9.csc"),
            Icp(9,  10, "护送总统",     "婆罗洲丛林",            "Presidential escort",    "Borneo Jungle",                        null),
            Icp(10, 11, "海豚神风队",   "婆罗洲海岸海军实验中心", "The kamikaze dolphins", "Borneo Naval Research Base",           null),
            Icp(11, 12, "被困的大使们", "尼日尔·尼亚美",         "The ambassadors",        "Niamey, Niger",                        "intermission12.csc"),
            Icp(12, 13, "排雷行动",     "尼日尔南部咽喉地带",    "Mine-clearing",          "Southern Niger Corridor",              null),
            Icp(13, 14, "燃烧的井架",   "撒哈拉沙漠油田",        "Derricks on fire",       "Saharan Oil Fields",                   null),
            Icp(14, 15, "实力的考验",   "尼日尔南部高原",        "Trial of strength",      "Southern Niger Plateau",               null),
            Icp(15, 16, "最终胜利",     "几内亚湾海岸",          "Triumph",                "Gulf of Guinea Coast",                 null),
            new MissionEntry
            {
                Id = "icp17",
                Aliases = new[] { "icp-bonus", "icp_bonus", "icpbonus" },
                Faction = MissionFaction.Icp,
                Number = 17,
                BadgeText = "奖励关",
                BadgeTextEn = "Bonus",
                ShortSummary = "ICP 奖励关",
                ShortSummaryEn = "ICP Bonus",
                Title = "二选一的游戏",
                TitleEn = "1 chance in 2",
                Subtitle = "乌克兰河桥 · ICP 奖励关卡",
                SubtitleEn = "Ukraine River Bridges · ICP Bonus Mission",
                ScriptName = "mission17.csc",
                IntermissionScript = "intermission17.csc",
                EngineMissionId = 16,
                EngineCampIcp = 1
            },

            // ---- GHOST 幽灵组织 (g_CampICP = 0, g_NumMission = 18..34) ----
            Ghost(18, 1,  "艰难汇合", "尼日尔·曼格内高地", "Difficult junction",    "Mangéné Heights, Niger",          "intermission19.csc"),
            Ghost(19, 2,  "从新开始", "尼日尔北部机场",     "Resumption",            "Northern Niger Airfield",         null),
            Ghost(20, 3,  "夜间狩猎", "尼日尔·尼古拉山",    "Night hunt",            "Mount Nikola, Niger",             null),
            Ghost(21, 4,  "悄然袭击", "尼日尔中部遗址",     "Stealthy attack",       "Central Niger Ruins",             null),
            Ghost(22, 5,  "沙漠野战", "尼日尔北部油田",     "Battle in open desert", "Northern Niger Oil Fields",       null),
            Ghost(23, 6,  "媒体陷阱", "婆罗洲·沙捞越",      "Media trap",            "Sarawak, Borneo",                 "intermission24.csc"),
            Ghost(24, 7,  "重大发现", "马来西亚新闻中心",   "Major revelations",     "Malaysia Press Center",           null),
            Ghost(25, 8,  "羞耻",     "婆罗洲高级军工厂",   "Humiliation",           "Borneo Advanced Weapons Factory", null),
            Ghost(26, 9,  "进攻边境", "印巴边境",           "Border attack",         "India-Pakistan Border",           "intermission27.csc"),
            Ghost(27, 10, "破坏",     "巴尔提斯坦水坝",     "Sabotage",              "Baltistan Hydroelectric Dam",     null),
            Ghost(28, 11, "护送记者", "巴尔提斯坦·苏卡多大坝", "Journalist escort", "Skardu Dam, Baltistan",           null),
            Ghost(29, 12, "间谍侦察", "乌克兰战略情报基地", "Espionage",             "Ukrainian Intelligence Base",     "intermission30.csc"),
            Ghost(30, 13, "死灰复燃", "乌克兰·巴拉克里亚",  "Recovery of warheads",  "Balakliia, Ukraine",              null),
            Ghost(31, 14, "拆除危险", "切尔诺贝利核电站",   "Dismantling",           "Chernobyl Nuclear Plant",         null),
            Ghost(32, 15, "艰难行进", "克里米亚半岛外围",   "Difficult progress",    "Crimean Peninsula Outskirts",     null),
            Ghost(33, 16, "原子风暴", "克里米亚·塔兰克基地", "Nuclear incident",     "Terekly Base, Crimea",            null),
            new MissionEntry
            {
                Id = "ghost17",
                Aliases = new[] { "ghost-bonus", "ghost_bonus", "ghostbonus" },
                Faction = MissionFaction.Ghost,
                Number = 17,
                BadgeText = "奖励关",
                BadgeTextEn = "Bonus",
                ShortSummary = "GHOST 奖励关",
                ShortSummaryEn = "GHOST Bonus",
                Title = "我们的动物朋友",
                TitleEn = "Animals are our friends",
                Subtitle = "南极洲 · GHOST 奖励关卡",
                SubtitleEn = "Antarctica · GHOST Bonus Mission",
                ScriptName = "mission35.csc",
                IntermissionScript = "intermission35.csc",
                EngineMissionId = 34,
                EngineCampIcp = 0
            },

            // ---- 其他 / 教学训练 (g_CampICP = 1, g_bCampagne = 0 forced, g_NumMission = 60) ----
            new MissionEntry
            {
                Id = "tutorial",
                Aliases = new[] { "tut", "training", "mission61" },
                Faction = MissionFaction.Other,
                Number = 0,
                BadgeText = "教学",
                BadgeTextEn = "Tutorial",
                ShortSummary = "训练任务",
                ShortSummaryEn = "Tutorial",
                Title = "指导 : 训练任务",
                TitleEn = "Tutorial : training mission",
                Subtitle = "联合部队基础操作与战术训练（自动独立模式）",
                SubtitleEn = "ICP basic controls & tactical training (standalone mode)",
                ScriptName = "mission61.csc",
                IntermissionScript = null,
                EngineMissionId = 60,
                EngineCampIcp = 1,
                ForceStandalone = true
            }
        };

        static MissionEntry Icp(int engineNum, int seq, string title, string region, string titleEn, string regionEn, string intermission)
        {
            string num2 = seq.ToString("00", CultureInfo.InvariantCulture);
            return new MissionEntry
            {
                Id = "icp" + num2,
                Aliases = new[] { "icp" + seq.ToString(CultureInfo.InvariantCulture) },
                Faction = MissionFaction.Icp,
                Number = seq,
                BadgeText = "第 " + num2 + " 关",
                BadgeTextEn = "Stage " + num2,
                ShortSummary = "ICP 第 " + seq.ToString(CultureInfo.InvariantCulture) + " 关",
                ShortSummaryEn = "ICP Stage " + num2,
                Title = title,
                TitleEn = titleEn,
                Subtitle = region,
                SubtitleEn = regionEn,
                ScriptName = "mission" + (engineNum + 1).ToString(CultureInfo.InvariantCulture) + ".csc",
                IntermissionScript = intermission,
                EngineMissionId = engineNum,
                EngineCampIcp = 1
            };
        }

        static MissionEntry Ghost(int engineNum, int seq, string title, string region, string titleEn, string regionEn, string intermission)
        {
            string num2 = seq.ToString("00", CultureInfo.InvariantCulture);
            return new MissionEntry
            {
                Id = "ghost" + num2,
                Aliases = new[] { "ghost" + seq.ToString(CultureInfo.InvariantCulture) },
                Faction = MissionFaction.Ghost,
                Number = seq,
                BadgeText = "第 " + num2 + " 关",
                BadgeTextEn = "Stage " + num2,
                ShortSummary = "GHOST 第 " + seq.ToString(CultureInfo.InvariantCulture) + " 关",
                ShortSummaryEn = "GHOST Stage " + num2,
                Title = title,
                TitleEn = titleEn,
                Subtitle = region,
                SubtitleEn = regionEn,
                ScriptName = "mission" + (engineNum + 1).ToString(CultureInfo.InvariantCulture) + ".csc",
                IntermissionScript = intermission,
                EngineMissionId = engineNum,
                EngineCampIcp = 0
            };
        }

        public static IList<MissionEntry> All
        {
            get { return Array.AsReadOnly(Entries); }
        }

        // A project*.dat directory alone can be an incomplete disc or editor project.
        public static bool HasMissionAssets(string gameDir, MissionEntry mission, bool campaignMode = false)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || mission == null || string.IsNullOrWhiteSpace(mission.ScriptName))
                return false;
            try
            {
                string data = Path.Combine(gameDir, "DATA");
                string terrain = Path.Combine(data, "Land", "project" + mission.EngineMissionId.ToString(CultureInfo.InvariantCulture) + ".dat");
                return HasData(Path.Combine(data, "Missions", mission.ScriptName))
                    && (!mission.RequiresIntermission(campaignMode)
                        || HasData(Path.Combine(data, "Missions", mission.IntermissionScript)))
                    && HasData(Path.Combine(terrain, "land.edl"))
                    && HasData(Path.Combine(terrain, "PatchAr.dat"))
                    && HasData(Path.Combine(terrain, "PatchFq.dat"))
                    && HasData(Path.Combine(terrain, "PatchFqC.dat"));
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        static bool HasData(string path)
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length > 0;
        }

        public static List<MissionEntry> GetByFaction(MissionFaction faction)
        {
            var list = new List<MissionEntry>();
            for (int i = 0; i < Entries.Length; i++)
            {
                if (Entries[i].Faction == faction)
                    list.Add(Entries[i]);
            }
            return list;
        }

        public static MissionEntry Find(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            string t = token.Trim();
            string bare = StripScriptExt(t);

            for (int i = 0; i < Entries.Length; i++)
            {
                MissionEntry e = Entries[i];
                if (string.Equals(e.Id, t, StringComparison.OrdinalIgnoreCase)) return e;
                if (string.Equals(e.ScriptName, t, StringComparison.OrdinalIgnoreCase)) return e;
                if (string.Equals(StripScriptExt(e.ScriptName), bare, StringComparison.OrdinalIgnoreCase)) return e;
                if (e.Aliases != null)
                {
                    for (int k = 0; k < e.Aliases.Length; k++)
                        if (string.Equals(e.Aliases[k], t, StringComparison.OrdinalIgnoreCase)) return e;
                }
            }

            if (t.StartsWith("icp", StringComparison.OrdinalIgnoreCase))
            {
                int n;
                string rest = t.Substring(3).TrimStart('-', '_', ' ');
                if (int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                {
                    for (int i = 0; i < Entries.Length; i++)
                        if (Entries[i].Faction == MissionFaction.Icp && Entries[i].Number == n) return Entries[i];
                }
            }
            else if (t.StartsWith("ghost", StringComparison.OrdinalIgnoreCase))
            {
                int n;
                string rest = t.Substring(5).TrimStart('-', '_', ' ');
                if (int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                {
                    for (int i = 0; i < Entries.Length; i++)
                        if (Entries[i].Faction == MissionFaction.Ghost && Entries[i].Number == n) return Entries[i];
                }
            }

            return null;
        }

        public static string StripScriptExt(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Trim();
            if (t.EndsWith(".esc", StringComparison.OrdinalIgnoreCase) ||
                t.EndsWith(".csc", StringComparison.OrdinalIgnoreCase))
                return t.Substring(0, t.Length - 4);
            return t;
        }
    }
}
