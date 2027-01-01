// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;

namespace SilkSongGodHome.Challenge
{
    public class ChallengeArenaEntry
    {
        public string Id;
        public string DisplayName;
        public string SubtitleEn, SubtitleTr, SubtitleZh;
        public string Subtitle => ChallengeArenaEditor.GuideText(SubtitleEn, SubtitleTr, SubtitleZh);
        public string SceneName;
        public string EntryGate;
        public string BattleSceneName, BattleObjectName;
        public float DefaultCenterX;
        public float DefaultCenterY;
        public float DefaultWidth;
    }

    public static class ChallengeArenaCatalog
    {
        public static readonly List<ChallengeArenaEntry> AllArenas = new List<ChallengeArenaEntry>
        {
            new ChallengeArenaEntry
            {
                Id = "high_halls_forum",
                DisplayName = "High Halls Forum",
                SubtitleEn = "Iconic Citadel gauntlet chamber", SubtitleTr = "Hisar’ın dalga savaşı salonu", SubtitleZh = "圣堡的波次战斗大厅",
                SceneName = "Hang_04",
                DefaultCenterX = 31.5f, DefaultCenterY = 11f, DefaultWidth = 34f,
                BattleSceneName = "Hang_04_boss", BattleObjectName = "Battle Scene",
                EntryGate = "left1"
            },
            new ChallengeArenaEntry
            {
                Id = "hunters_march_gauntlet",
                DisplayName = "Hunter's March Gauntlet",
                SubtitleEn = "Skarr ambush hall in Hunter's March", SubtitleTr = "Avcı Yolu’nda Skarr pususu", SubtitleZh = "猎人之路的斯卡尔伏击厅",
                SceneName = "Ant_04_mid",
                DefaultCenterX = 199.25f, DefaultCenterY = 19f, DefaultWidth = 26f,
                BattleSceneName = "Ant_04_mid", BattleObjectName = "Battle Scene",
                EntryGate = "left1"
            },
            new ChallengeArenaEntry
            {
                Id = "crow_court",
                DisplayName = "Craw Court",
                SubtitleEn = "Wide timber arena above Greymoor", SubtitleTr = "Greymoor üzerinde geniş ahşap arena", SubtitleZh = "灰沼上方的宽阔木制场地",
                SceneName = "Room_CrowCourt_02",
                DefaultCenterX = 33.5f, DefaultCenterY = 28f, DefaultWidth = 24f,
                BattleSceneName = "Room_CrowCourt_02", BattleObjectName = "Battle Scene",
                EntryGate = "top1"
            },
            new ChallengeArenaEntry
            {
                Id = "slab_gauntlet",
                DisplayName = "The Slab Gauntlet",
                SubtitleEn = "Fortified prison wave room", SubtitleTr = "Tahkim edilmiş hapishane salonu", SubtitleZh = "戒备森严的监狱大厅",
                SceneName = "Slab_16b",
                DefaultCenterX = 61f, DefaultCenterY = 12f, DefaultWidth = 22f,
                BattleSceneName = "Slab_16b", BattleObjectName = "Battle Scene Broodmother",
                EntryGate = "left1"
            },
            new ChallengeArenaEntry
            {
                Id = "sinners_kitchen",
                DisplayName = "Sinner's Road Kitchen",
                SubtitleEn = "Compact multi-level kitchen arena", SubtitleTr = "Dar, çok katlı mutfak", SubtitleZh = "紧凑的多层厨房",
                SceneName = "Dust_Chef",
                DefaultCenterX = 42f, DefaultCenterY = 42.02f, DefaultWidth = 23f,
                BattleSceneName = "Dust_Chef", BattleObjectName = "Battle Scene",
                EntryGate = "left1"
            },
            new ChallengeArenaEntry
            {
                Id = "pharloom_bay_fort",
                DisplayName = "Pharloom Bay Fort",
                SubtitleEn = "Sea of Sorrow fortress deck", SubtitleTr = "Keder Denizi kale güvertesi", SubtitleZh = "悲伤之海要塞甲板",
                SceneName = "Bay_Fort_04",
                DefaultCenterX = 28.5f, DefaultCenterY = 12f, DefaultWidth = 43f,
                BattleSceneName = "Bay_Fort_04", BattleObjectName = "Battle Scene",
                EntryGate = "left1"
            }
        };

        public static ChallengeArenaEntry GetByIdOrScene(string arenaId, string sceneName)
        {
            if (string.IsNullOrEmpty(arenaId) && string.IsNullOrEmpty(sceneName)) return null;
            foreach (var arena in AllArenas)
            {
                if (!string.IsNullOrEmpty(arenaId) &&
                    !string.Equals(arena.Id, arenaId, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(sceneName) &&
                    !string.Equals(arena.SceneName, sceneName, StringComparison.OrdinalIgnoreCase)) continue;
                return arena;
            }
            return null;
        }

        internal static string Unavailable => ChallengeArenaEditor.GuideText(
            "Unsupported wave arena", "Bu dalga arenası desteklenmiyor", "不支持此波次竞技场");
    }
}
