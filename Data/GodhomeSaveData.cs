// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;

namespace SilkSongGodHome.Data
{
    public enum BossDifficulty
    {
        Attuned = 0,
        Ascended = 1,
        Radiant = 2
    }

    [Flags]
    public enum PantheonBindings
    {
        None = 0,
        Needle = 1 << 0,
        Mask = 1 << 1,
        Silk = 1 << 2,
        Tools = 1 << 3,
        All = Needle | Mask | Silk | Tools
    }

    [Serializable]
    public class BossRecord
    {
        public string BossId;
        public bool AttunedCleared;
        public bool AscendedCleared;
        public bool RadiantCleared;
        public float BestAttunedTime = -1f;
        public float BestAscendedTime = -1f;
        public float BestRadiantTime = -1f;

        public int HighestTier => RadiantCleared ? 3 : AscendedCleared ? 2 : AttunedCleared ? 1 : 0;
    }

    [Serializable]
    public class PantheonRecord
    {
        public string PantheonId;
        public bool Cleared;
        public bool HitlessCleared;
        public bool AllBindingsCleared;
        public bool NeedleBindingCleared;
        public bool MaskBindingCleared;
        public bool SilkBindingCleared;
        public bool ToolsBindingCleared;
        public float BestTime = -1f;
    }

    [Serializable]
    public class GodhomeSlotProgress
    {
        public int ProfileId;
        public int CustomNeedleUpgrade = 4; // 0..4
        public int CustomMaxHealth = 10;    // 4..10
        public int CustomToolKitUpgrade = 4;   // 0..4 (Tool Damage / Crafting Kit)
        public int CustomToolPouchUpgrade = 4; // 0..4 (Tool Capacity / Tool Pouch)
        public bool PracticeInfiniteSilk = false;
        public bool GodModeInvulnerable = false;
        public bool UsingImportedPlayerSave = false;
        public string LastHk1BenchScene = "";
        public bool RoofShortcutOpened = false;
        public List<string> AltStatueIds = new List<string>();

        public bool IsStatueUsingAlt(string mainBossId)
        {
            if (string.IsNullOrEmpty(mainBossId) || AltStatueIds == null) return false;
            for (int i = 0; i < AltStatueIds.Count; i++)
            {
                if (string.Equals(AltStatueIds[i], mainBossId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool SetStatueUsingAlt(string mainBossId, bool usingAlt)
        {
            if (string.IsNullOrEmpty(mainBossId)) return false;
            AltStatueIds ??= new List<string>();
            int idx = -1;
            for (int i = 0; i < AltStatueIds.Count; i++)
            {
                if (string.Equals(AltStatueIds[i], mainBossId, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (usingAlt)
            {
                if (idx >= 0) return false;
                AltStatueIds.Add(mainBossId);
                return true;
            }
            if (idx < 0) return false;
            AltStatueIds.RemoveAt(idx);
            return true;
        }

        public List<BossRecord> BossRecords = new List<BossRecord>();
        public List<PantheonRecord> PantheonRecords = new List<PantheonRecord>();

        public BossRecord GetOrCreateBoss(string bossId)
        {
            BossRecords ??= new List<BossRecord>();
            for (int i = 0; i < BossRecords.Count; i++)
            {
                if (BossRecords[i].BossId == bossId)
                    return BossRecords[i];
            }
            var rec = new BossRecord { BossId = bossId };
            BossRecords.Add(rec);
            return rec;
        }

        public PantheonRecord GetOrCreatePantheon(string pantheonId)
        {
            PantheonRecords ??= new List<PantheonRecord>();
            for (int i = 0; i < PantheonRecords.Count; i++)
            {
                if (PantheonRecords[i].PantheonId == pantheonId)
                    return PantheonRecords[i];
            }
            var rec = new PantheonRecord { PantheonId = pantheonId };
            PantheonRecords.Add(rec);
            return rec;
        }

        public float CalculateCompletionPercent(int totalBosses, int totalPantheons)
        {
            int points = 0;
            int maxPoints = totalBosses * 3 + totalPantheons * 5;
            if (maxPoints <= 0) return 0f;

            if (BossRecords != null)
            {
                foreach (var b in BossRecords)
                {
                    if (b.AttunedCleared) points++;
                    if (b.AscendedCleared) points++;
                    if (b.RadiantCleared) points++;
                }
            }

            if (PantheonRecords != null)
            {
                foreach (var p in PantheonRecords)
                {
                    if (p.Cleared) points++;
                    if (p.NeedleBindingCleared) points++;
                    if (p.MaskBindingCleared) points++;
                    if (p.SilkBindingCleared) points++;
                    if (p.ToolsBindingCleared) points++;
                }
            }

            return (points * 100f) / maxPoints;
        }
    }

    /// <summary>
    /// Zero-dependency pure-C# JSON persistence for Godhome progress.
    /// Avoids UnityEngine.JsonUtility (which silently drops List&lt;CustomClass&gt; in external BepInEx DLLs!)
    /// and avoids Newtonsoft.Json.dll (blocked by XboxGames ACL).
    /// </summary>
    public static class GodhomeStorage
    {
        private static readonly string SaveDir = Path.Combine(Paths.ConfigPath, "SilkSongGodHome");
        private static readonly Dictionary<int, GodhomeSlotProgress> Cache = new Dictionary<int, GodhomeSlotProgress>();

        public static string GetSlotPath(int profileId)
        {
            Directory.CreateDirectory(SaveDir);
            return Path.Combine(SaveDir, $"godhome_slot_{profileId}.json");
        }

        public static GodhomeSlotProgress Load(int profileId, bool forceReload = false)
        {
            if (profileId <= 0) profileId = 1;
            if (!forceReload && Cache.TryGetValue(profileId, out var existing))
                return existing;

            string path = GetSlotPath(profileId);
            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var loaded = ParseJson(json, profileId);
                    Cache[profileId] = loaded;
                    return loaded;
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"Failed to load Godhome slot {profileId}: {ex.Message}");
                }
            }

            var fresh = new GodhomeSlotProgress { ProfileId = profileId };
            Cache[profileId] = fresh;
            return fresh;
        }

        public static void Save(GodhomeSlotProgress progress)
        {
            if (progress == null) return;
            if (progress.ProfileId <= 0) progress.ProfileId = 1;
            try
            {
                string path = GetSlotPath(progress.ProfileId);
                string json = SerializeJson(progress);
                File.WriteAllText(path, json, Encoding.UTF8);
                Cache[progress.ProfileId] = progress;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogError($"Failed to save Godhome slot {progress.ProfileId}: {ex.Message}");
            }
        }

        public static void Delete(int profileId)
        {
            Cache.Remove(profileId);
            string path = GetSlotPath(profileId);
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string FmtFloat(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static string FmtBool(bool v) => v ? "true" : "false";

        private static string SerializeJson(GodhomeSlotProgress p)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("{");
            sb.AppendLine($"  \"ProfileId\": {p.ProfileId},");
            sb.AppendLine($"  \"CustomNeedleUpgrade\": {p.CustomNeedleUpgrade},");
            sb.AppendLine($"  \"CustomMaxHealth\": {p.CustomMaxHealth},");
            sb.AppendLine($"  \"CustomToolKitUpgrade\": {p.CustomToolKitUpgrade},");
            sb.AppendLine($"  \"CustomToolPouchUpgrade\": {p.CustomToolPouchUpgrade},");
            sb.AppendLine($"  \"PracticeInfiniteSilk\": {FmtBool(p.PracticeInfiniteSilk)},");
            sb.AppendLine($"  \"GodModeInvulnerable\": {FmtBool(p.GodModeInvulnerable)},");
            sb.AppendLine($"  \"UsingImportedPlayerSave\": {FmtBool(p.UsingImportedPlayerSave)},");
            sb.AppendLine($"  \"LastHk1BenchScene\": \"{Escape(p.LastHk1BenchScene)}\",");
            sb.AppendLine($"  \"RoofShortcutOpened\": {FmtBool(p.RoofShortcutOpened)},");

            sb.Append("  \"AltStatueIds\": [");
            var altIds = p.AltStatueIds ?? new List<string>();
            for (int i = 0; i < altIds.Count; i++)
            {
                if (string.IsNullOrEmpty(altIds[i])) continue;
                if (i > 0) sb.Append(", ");
                sb.Append($"\"{Escape(altIds[i])}\"");
            }
            sb.AppendLine("],");

            sb.AppendLine("  \"BossRecords\": [");
            var bosses = p.BossRecords ?? new List<BossRecord>();
            for (int i = 0; i < bosses.Count; i++)
            {
                var b = bosses[i];
                if (b == null || string.IsNullOrEmpty(b.BossId)) continue;
                string comma = (i < bosses.Count - 1) ? "," : "";
                sb.AppendLine(
                    $"    {{ \"BossId\": \"{Escape(b.BossId)}\", " +
                    $"\"AttunedCleared\": {FmtBool(b.AttunedCleared)}, " +
                    $"\"AscendedCleared\": {FmtBool(b.AscendedCleared)}, " +
                    $"\"RadiantCleared\": {FmtBool(b.RadiantCleared)}, " +
                    $"\"BestAttunedTime\": {FmtFloat(b.BestAttunedTime)}, " +
                    $"\"BestAscendedTime\": {FmtFloat(b.BestAscendedTime)}, " +
                    $"\"BestRadiantTime\": {FmtFloat(b.BestRadiantTime)} }}{comma}");
            }
            sb.AppendLine("  ],");

            sb.AppendLine("  \"PantheonRecords\": [");
            var panths = p.PantheonRecords ?? new List<PantheonRecord>();
            for (int i = 0; i < panths.Count; i++)
            {
                var r = panths[i];
                if (r == null || string.IsNullOrEmpty(r.PantheonId)) continue;
                string comma = (i < panths.Count - 1) ? "," : "";
                sb.AppendLine(
                    $"    {{ \"PantheonId\": \"{Escape(r.PantheonId)}\", " +
                    $"\"Cleared\": {FmtBool(r.Cleared)}, " +
                    $"\"HitlessCleared\": {FmtBool(r.HitlessCleared)}, " +
                    $"\"AllBindingsCleared\": {FmtBool(r.AllBindingsCleared)}, " +
                    $"\"NeedleBindingCleared\": {FmtBool(r.NeedleBindingCleared)}, " +
                    $"\"MaskBindingCleared\": {FmtBool(r.MaskBindingCleared)}, " +
                    $"\"SilkBindingCleared\": {FmtBool(r.SilkBindingCleared)}, " +
                    $"\"ToolsBindingCleared\": {FmtBool(r.ToolsBindingCleared)}, " +
                    $"\"BestTime\": {FmtFloat(r.BestTime)} }}{comma}");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static GodhomeSlotProgress ParseJson(string json, int profileId)
        {
            var prog = new GodhomeSlotProgress
            {
                ProfileId = profileId,
                CustomNeedleUpgrade = ReadInt(json, "CustomNeedleUpgrade", 4),
                CustomMaxHealth = ReadInt(json, "CustomMaxHealth", 10),
                CustomToolKitUpgrade = ReadInt(json, "CustomToolKitUpgrade", 4),
                CustomToolPouchUpgrade = ReadInt(json, "CustomToolPouchUpgrade", 4),
                PracticeInfiniteSilk = ReadBool(json, "PracticeInfiniteSilk", false),
                GodModeInvulnerable = ReadBool(json, "GodModeInvulnerable", false),
                UsingImportedPlayerSave = ReadBool(json, "UsingImportedPlayerSave", false),
                LastHk1BenchScene = ReadString(json, "LastHk1BenchScene") ?? "",
                RoofShortcutOpened = ReadBool(json, "RoofShortcutOpened", false),
                AltStatueIds = new List<string>(),
                BossRecords = new List<BossRecord>(),
                PantheonRecords = new List<PantheonRecord>()
            };

            string altBlock = ExtractArrayBlock(json, "AltStatueIds");
            if (!string.IsNullOrEmpty(altBlock))
            {
                foreach (Match m in Regex.Matches(altBlock, "\"((?:\\\\.|[^\"\\\\])*)\""))
                {
                    string val = m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
                    if (!string.IsNullOrEmpty(val)) prog.AltStatueIds.Add(val);
                }
            }

            string bossBlock = ExtractArrayBlock(json, "BossRecords");
            if (!string.IsNullOrEmpty(bossBlock))
            {
                foreach (Match obj in Regex.Matches(bossBlock, @"\{[^{}]*\}"))
                {
                    string s = obj.Value;
                    string id = ReadString(s, "BossId");
                    if (string.IsNullOrEmpty(id)) continue;
                    prog.BossRecords.Add(new BossRecord
                    {
                        BossId = id,
                        AttunedCleared = ReadBool(s, "AttunedCleared", false),
                        AscendedCleared = ReadBool(s, "AscendedCleared", false),
                        RadiantCleared = ReadBool(s, "RadiantCleared", false),
                        BestAttunedTime = ReadFloat(s, "BestAttunedTime", -1f),
                        BestAscendedTime = ReadFloat(s, "BestAscendedTime", -1f),
                        BestRadiantTime = ReadFloat(s, "BestRadiantTime", -1f)
                    });
                }
            }

            string panthBlock = ExtractArrayBlock(json, "PantheonRecords");
            if (!string.IsNullOrEmpty(panthBlock))
            {
                foreach (Match obj in Regex.Matches(panthBlock, @"\{[^{}]*\}"))
                {
                    string s = obj.Value;
                    string id = ReadString(s, "PantheonId");
                    if (string.IsNullOrEmpty(id)) continue;
                    prog.PantheonRecords.Add(new PantheonRecord
                    {
                        PantheonId = id,
                        Cleared = ReadBool(s, "Cleared", false),
                        HitlessCleared = ReadBool(s, "HitlessCleared", false),
                        AllBindingsCleared = ReadBool(s, "AllBindingsCleared", false),
                        NeedleBindingCleared = ReadBool(s, "NeedleBindingCleared", false),
                        MaskBindingCleared = ReadBool(s, "MaskBindingCleared", false),
                        SilkBindingCleared = ReadBool(s, "SilkBindingCleared", false),
                        ToolsBindingCleared = ReadBool(s, "ToolsBindingCleared", false),
                        BestTime = ReadFloat(s, "BestTime", -1f)
                    });
                }
            }

            return prog;
        }

        private static string ExtractArrayBlock(string json, string fieldName)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(fieldName)}\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string ReadString(string json, string fieldName)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(fieldName)}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            return m.Success ? m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\") : "";
        }

        private static int ReadInt(string json, string fieldName, int fallback)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(fieldName)}\"\\s*:\\s*(-?\\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        private static float ReadFloat(string json, string fieldName, float fallback)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(fieldName)}\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?(?:[eE][+-]?\\d+)?)");
            return m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        private static bool ReadBool(string json, string fieldName, bool fallback)
        {
            var m = Regex.Match(json, $"\"{Regex.Escape(fieldName)}\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            if (!m.Success) return fallback;
            return m.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
