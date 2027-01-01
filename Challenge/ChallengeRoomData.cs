// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    public enum ChallengeSpawnStyle
    {
        BackgroundEmerge = 0,
        // Value 1 is retired. Preserve the numeric ID used by existing Drop In saves.
        DropIn = 2
    }

    [Serializable]
    public class ChallengeLoadoutData
    {
        public bool Enabled;
        public int NeedleLevel = 4;
        public int ToolDamageLevel = 4;
        public int ToolCapacityLevel = 4;

        public ChallengeLoadoutData Clone()
        {
            return new ChallengeLoadoutData
            {
                Enabled = Enabled,
                NeedleLevel = NeedleLevel,
                ToolDamageLevel = ToolDamageLevel,
                ToolCapacityLevel = ToolCapacityLevel
            };
        }
    }

    [Serializable]
    public class ChallengeHeroStart
    {
        public float X;
        public float Y;
        public bool FacingRight = true;
        public ChallengeHeroStart Clone() => (ChallengeHeroStart)MemberwiseClone();
    }

    [Serializable]
    public class ChallengeEnemySpawn
    {
        public string JournalId = "";
        public string DisplayName = "";
        public string DonorScene = "";
        public string SourceObjectName = "";
        public float X;
        public float Y;
        public float Delay;
        public float PositionStep = 0.5f;
        public float EntranceTime = 1f;
        // Delay is relative to this group entering, not the start of the entire wave.
        public bool Reinforcement;
        public int SpawnStyle;
        public ChallengeSpawnStyle Style => ResolveStyle(SpawnStyle);
        internal static ChallengeSpawnStyle ResolveStyle(int value) =>
            value == (int)ChallengeSpawnStyle.DropIn ? ChallengeSpawnStyle.DropIn : ChallengeSpawnStyle.BackgroundEmerge;
        public bool FacingRight = true;
        public float HpMultiplier = 1f;
        public bool IsVoid;
        public float FormationWidth = 19f;
        public float ArenaLeft, ArenaRight;
        public bool FullPattern;

        public ChallengeEnemySpawn Clone()
        {
            return new ChallengeEnemySpawn
            {
                JournalId = JournalId ?? "",
                DisplayName = DisplayName ?? "",
                DonorScene = DonorScene ?? "",
                SourceObjectName = SourceObjectName ?? "",
                X = X,
                Y = Y,
                Delay = Delay,
                PositionStep = PositionStep,
                EntranceTime = EntranceTime,
                Reinforcement = Reinforcement,
                SpawnStyle = (int)Style,
                FacingRight = FacingRight,
                HpMultiplier = HpMultiplier <= 0f ? 1f : HpMultiplier,
                IsVoid = IsVoid,
                FormationWidth = FormationWidth,
                FullPattern = FullPattern,
                ArenaLeft = ArenaLeft, ArenaRight = ArenaRight
            };
        }
    }

    [Serializable]
    public class ChallengeWaveData
    {
        public List<ChallengeEnemySpawn> Spawns = new List<ChallengeEnemySpawn>();

        public ChallengeWaveData Clone()
        {
            var copy = new ChallengeWaveData();
            if (Spawns != null)
            {
                foreach (var s in Spawns)
                {
                    if (s != null) copy.Spawns.Add(s.Clone());
                }
            }
            return copy;
        }
    }

    [Serializable]
    public class CustomChallengeRoomData
    {
        public int FormatVersion = 1;
        public string Id = "";
        public string Name = "My Challenge";
        public string Author = "Player";
        public string Description = "";
        public string ArenaId = "high_halls_forum";
        public string ArenaSceneName = "Hang_04";
        // Missing on legacy rooms, which keep their native walk-in intro.
        public ChallengeHeroStart HeroStart;
        // Optional play area for multi-room maps with several camera locks.
        public float StageCenterX, StageFloorY, StageWidth;
        public ChallengeLoadoutData RecommendedLoadout = new ChallengeLoadoutData();
        public List<ChallengeWaveData> Waves = new List<ChallengeWaveData>();

        public int TotalEnemyCount
        {
            get
            {
                int total = 0;
                if (Waves == null) return 0;
                for (int i = 0; i < Waves.Count; i++)
                {
                    if (Waves[i]?.Spawns != null)
                        total += Waves[i].Spawns.Count;
                }
                return total;
            }
        }

        public int InsertAfter(int index)
        {
            Waves.Insert(index + 1, new ChallengeWaveData());
            return index + 1;
        }

        public void MoveWave(int from, int to)
        {
            var moved = Waves[from];
            Waves.RemoveAt(from);
            Waves.Insert(to, moved);
        }

        public CustomChallengeRoomData Clone()
        {
            var copy = new CustomChallengeRoomData
            {
                FormatVersion = FormatVersion,
                Id = Id ?? "",
                Name = Name ?? "My Challenge",
                Author = Author ?? "Player",
                Description = Description ?? "",
                ArenaId = ArenaId ?? "high_halls_forum",
                ArenaSceneName = ArenaSceneName ?? "Hang_04",
                HeroStart = HeroStart?.Clone(),
                StageCenterX = StageCenterX, StageFloorY = StageFloorY, StageWidth = StageWidth,
                RecommendedLoadout = RecommendedLoadout != null ? RecommendedLoadout.Clone() : new ChallengeLoadoutData(),
                Waves = new List<ChallengeWaveData>()
            };
            if (Waves != null)
            {
                foreach (var w in Waves)
                {
                    if (w != null) copy.Waves.Add(w.Clone());
                }
            }
            if (copy.Waves.Count == 0) copy.Waves.Add(new ChallengeWaveData());
            return copy;
        }

        public void EnsureDefaults()
        {
            if (string.IsNullOrWhiteSpace(Id))
                Id = $"chal_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
            if (string.IsNullOrWhiteSpace(Name)) Name = "My Challenge";
            if (string.IsNullOrWhiteSpace(Author)) Author = "Player";
            if (RecommendedLoadout == null) RecommendedLoadout = new ChallengeLoadoutData();
            if (Waves == null) Waves = new List<ChallengeWaveData>();
            if (Waves.Count == 0) Waves.Add(new ChallengeWaveData());
        }
    }

    /// <summary>
    /// Custom invariant-culture JSON serializer/parser for CustomChallengeRoomData.
    /// Avoids Unity 6 JsonUtility silently dropping nested [Serializable] classes &amp; List&lt;T&gt;
    /// (RecommendedLoadout, Waves, Spawns) in external BepInEx plugin assemblies.
    /// </summary>
    internal static class ChallengeJsonCodec
    {
        public static string Serialize(CustomChallengeRoomData data)
        {
            if (data == null) return "{}";
            data.EnsureDefaults();
            var sb = new StringBuilder(1024);
            sb.Append("{\n");
            AppendProp(sb, "FormatVersion", data.FormatVersion, 1, true);
            AppendProp(sb, "Id", data.Id ?? "", 1, true);
            AppendProp(sb, "Name", data.Name ?? "", 1, true);
            AppendProp(sb, "Author", data.Author ?? "", 1, true);
            AppendProp(sb, "Description", data.Description ?? "", 1, true);
            AppendProp(sb, "ArenaId", data.ArenaId ?? "high_halls_forum", 1, true);
            AppendProp(sb, "ArenaSceneName", data.ArenaSceneName ?? "Hang_04", 1, true);

            if (data.StageWidth > 0)
            {
                AppendProp(sb, "StageCenterX", data.StageCenterX, 1, true);
                AppendProp(sb, "StageFloorY", data.StageFloorY, 1, true);
                AppendProp(sb, "StageWidth", data.StageWidth, 1, true);
            }
            if (data.HeroStart != null)
            {
                sb.Append("  \"HeroStart\": {\n");
                AppendProp(sb, "X", data.HeroStart.X, 2, true);
                AppendProp(sb, "Y", data.HeroStart.Y, 2, true);
                AppendProp(sb, "FacingRight", data.HeroStart.FacingRight, 2, false);
                sb.Append("  },\n");
            }
            var lo = data.RecommendedLoadout ?? new ChallengeLoadoutData();
            sb.Append("  \"RecommendedLoadout\": {\n");
            AppendProp(sb, "Enabled", lo.Enabled, 2, true);
            AppendProp(sb, "NeedleLevel", lo.NeedleLevel, 2, true);
            AppendProp(sb, "ToolDamageLevel", lo.ToolDamageLevel, 2, true);
            AppendProp(sb, "ToolCapacityLevel", lo.ToolCapacityLevel, 2, false);
            sb.Append("  },\n");

            sb.Append("  \"Waves\": [");
            if (data.Waves != null && data.Waves.Count > 0)
            {
                sb.Append('\n');
                for (int w = 0; w < data.Waves.Count; w++)
                {
                    var wave = data.Waves[w] ?? new ChallengeWaveData();
                    sb.Append("    {\n");
                    sb.Append("      \"Spawns\": [");
                    if (wave.Spawns != null && wave.Spawns.Count > 0)
                    {
                        sb.Append('\n');
                        for (int s = 0; s < wave.Spawns.Count; s++)
                        {
                            var sp = wave.Spawns[s];
                            if (sp == null) continue;
                            sb.Append("        {\n");
                            AppendProp(sb, "JournalId", sp.JournalId ?? "", 5, true);
                            AppendProp(sb, "DisplayName", sp.DisplayName ?? "", 5, true);
                            AppendProp(sb, "DonorScene", sp.DonorScene ?? "", 5, true);
                            AppendProp(sb, "SourceObjectName", sp.SourceObjectName ?? "", 5, true);
                            AppendProp(sb, "X", sp.X, 5, true);
                            AppendProp(sb, "Y", sp.Y, 5, true);
                            AppendProp(sb, "Delay", sp.Delay, 5, true);
                            AppendProp(sb, "PositionStep", sp.PositionStep, 5, true);
                            AppendProp(sb, "EntranceTime", sp.EntranceTime, 5, true);
                            if (sp.Reinforcement) AppendProp(sb, "Reinforcement", true, 5, true);
                            AppendProp(sb, "SpawnStyle", (int)sp.Style, 5, true);
                            AppendProp(sb, "FacingRight", sp.FacingRight, 5, true);
                            AppendProp(sb, "HpMultiplier", sp.HpMultiplier <= 0f ? 1f : sp.HpMultiplier, 5, true);
                            if (ChallengeDancerSpec.NeedsLayout(sp.JournalId))
                            {
                                AppendProp(sb, "FormationWidth", ChallengeDancerSpec.Width(sp.FormationWidth), 5, true);
                                if (sp.FullPattern) AppendProp(sb, "FullPattern", true, 5, true);
                                if (ChallengeDancerSpec.ValidRange(sp.ArenaLeft, sp.ArenaRight))
                                {
                                    AppendProp(sb, "ArenaLeft", sp.ArenaLeft, 5, true);
                                    AppendProp(sb, "ArenaRight", sp.ArenaRight, 5, true);
                                }
                            }
                            AppendProp(sb, "IsVoid", sp.IsVoid, 5, false);
                            sb.Append("        }");
                            if (s < wave.Spawns.Count - 1) sb.Append(',');
                            sb.Append('\n');
                        }
                        sb.Append("      ");
                    }
                    sb.Append("]\n");
                    sb.Append("    }");
                    if (w < data.Waves.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append("  ");
            }
            sb.Append("]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        private static void Indent(StringBuilder sb, int level)
        {
            for (int i = 0; i < level; i++) sb.Append("  ");
        }

        private static void AppendString(StringBuilder sb, string val)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(val))
            {
                for (int i = 0; i < val.Length; i++)
                {
                    char c = val[i];
                    switch (c)
                    {
                        case '\\': sb.Append("\\\\"); break;
                        case '"': sb.Append("\\\""); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        default:
                            if (c < ' ')
                                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        private static void AppendProp(StringBuilder sb, string key, string val, int indent, bool comma)
        {
            Indent(sb, indent);
            AppendString(sb, key);
            sb.Append(": ");
            AppendString(sb, val);
            if (comma) sb.Append(',');
            sb.Append('\n');
        }

        private static void AppendProp(StringBuilder sb, string key, int val, int indent, bool comma)
        {
            Indent(sb, indent);
            AppendString(sb, key);
            sb.Append(": ").Append(val.ToString(CultureInfo.InvariantCulture));
            if (comma) sb.Append(',');
            sb.Append('\n');
        }

        private static void AppendProp(StringBuilder sb, string key, float val, int indent, bool comma)
        {
            Indent(sb, indent);
            AppendString(sb, key);
            sb.Append(": ").Append(val.ToString("0.###", CultureInfo.InvariantCulture));
            if (comma) sb.Append(',');
            sb.Append('\n');
        }

        private static void AppendProp(StringBuilder sb, string key, bool val, int indent, bool comma)
        {
            Indent(sb, indent);
            AppendString(sb, key);
            sb.Append(val ? ": true" : ": false");
            if (comma) sb.Append(',');
            sb.Append('\n');
        }

        public static CustomChallengeRoomData Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var root = new Parser(json).ParseValue() as Dictionary<string, object>;
            if (root == null) return null;

            string arenaId = GetStr(root, "ArenaId", "");
            string scene = GetStr(root, "ArenaSceneName", "");
            if (!root.ContainsKey("ArenaId") && !root.ContainsKey("ArenaSceneName")) arenaId = "high_halls_forum";
            if (scene == "Ant_04" && (arenaId == "" || arenaId == "hunters_march_gauntlet"))
                scene = "Ant_04_mid";
            var arena = ChallengeArenaCatalog.GetByIdOrScene(arenaId, scene);
            var data = new CustomChallengeRoomData
            {
                FormatVersion = GetInt(root, "FormatVersion", 1),
                Id = GetStr(root, "Id", ""),
                Name = GetStr(root, "Name", "My Challenge"),
                Author = GetStr(root, "Author", "Player"),
                Description = GetStr(root, "Description", ""),
                ArenaId = arena?.Id ?? arenaId,
                ArenaSceneName = arena?.SceneName ?? scene,
                StageCenterX = GetFloat(root, "StageCenterX", 0),
                StageFloorY = GetFloat(root, "StageFloorY", 0),
                StageWidth = GetFloat(root, "StageWidth", 0),
                RecommendedLoadout = new ChallengeLoadoutData(),
                Waves = new List<ChallengeWaveData>()
            };

            if (root.TryGetValue("HeroStart", out var start) && start is Dictionary<string, object> pos)
            {
                float x = GetFloat(pos, "X", float.NaN);
                float y = GetFloat(pos, "Y", float.NaN);
                if (float.IsFinite(x) && float.IsFinite(y))
                    data.HeroStart = new ChallengeHeroStart { X = x, Y = y, FacingRight = GetBool(pos, "FacingRight", true) };
            }

            if (root.TryGetValue("RecommendedLoadout", out var loObj) && loObj is Dictionary<string, object> loDict)
            {
                // Legacy crest, mask and equipped-tool fields have no effect.
                int Level(string key) => Math.Max(0, Math.Min(4, GetInt(loDict, key, 4)));
                data.RecommendedLoadout = new ChallengeLoadoutData
                {
                    Enabled = GetBool(loDict, "Enabled", false),
                    NeedleLevel = Level("NeedleLevel"),
                    ToolDamageLevel = Level("ToolDamageLevel"),
                    ToolCapacityLevel = Level("ToolCapacityLevel")
                };
            }

            if (root.TryGetValue("Waves", out var wObj) && wObj is List<object> wArr)
            {
                for (int i = 0; i < wArr.Count; i++)
                {
                    if (wArr[i] is not Dictionary<string, object> wDict) continue;
                    var wave = new ChallengeWaveData { Spawns = new List<ChallengeEnemySpawn>() };
                    if (wDict.TryGetValue("Spawns", out var sObj) && sObj is List<object> sArr)
                    {
                        for (int j = 0; j < sArr.Count; j++)
                        {
                            if (sArr[j] is not Dictionary<string, object> sDict) continue;
                            wave.Spawns.Add(new ChallengeEnemySpawn
                            {
                                JournalId = GetStr(sDict, "JournalId", ""),
                                DisplayName = ChallengeEnemySources.DisplayName(GetStr(sDict, "JournalId", ""), GetStr(sDict, "DisplayName", "")),
                                DonorScene = GetStr(sDict, "DonorScene", ""),
                                SourceObjectName = GetStr(sDict, "SourceObjectName", ""),
                                X = GetFloat(sDict, "X", 0f),
                                Y = GetFloat(sDict, "Y", 0f),
                                Delay = GetFloat(sDict, "Delay", 0f),
                                PositionStep = Math.Min(1f, Math.Max(0.1f, GetFloat(sDict, "PositionStep", 0.5f))),
                                EntranceTime = Math.Min(4f, Math.Max(1f, GetFloat(sDict, "EntranceTime", 1f))),
                                Reinforcement = GetBool(sDict, "Reinforcement", false),
                                SpawnStyle = (int)ChallengeEnemySpawn.ResolveStyle(GetInt(sDict, "SpawnStyle", 0)),
                                FacingRight = GetBool(sDict, "FacingRight", true),
                                HpMultiplier = GetFloat(sDict, "HpMultiplier", 1f),
                                FormationWidth = ChallengeDancerSpec.Width(GetFloat(sDict, "FormationWidth", 19f)),
                                FullPattern = GetBool(sDict, "FullPattern", false),
                                ArenaLeft = GetFloat(sDict, "ArenaLeft", 0f),
                                ArenaRight = GetFloat(sDict, "ArenaRight", 0f),
                                IsVoid = GetBool(sDict, "IsVoid", false)
                            });
                        }
                    }
                    data.Waves.Add(wave);
                }
            }

            data.EnsureDefaults();
            return data;
        }

        private static string GetStr(Dictionary<string, object> d, string k, string def) =>
            d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : def;

        private static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            if (!d.TryGetValue(k, out var v) || v == null) return def;
            if (v is double dv) return (int)Math.Round(dv);
            return int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out int r) ? r : def;
        }

        private static float GetFloat(Dictionary<string, object> d, string k, float def)
        {
            if (!d.TryGetValue(k, out var v) || v == null) return def;
            if (v is double dv) return (float)dv;
            return float.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out float r) ? r : def;
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            if (!d.TryGetValue(k, out var v) || v == null) return def;
            if (v is bool bv) return bv;
            return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out bool r) ? r : def;
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;
            public Parser(string s) { _s = s ?? ""; }

            private void SkipWs()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            public object ParseValue()
            {
                SkipWs();
                if (_i >= _s.Length) return null;
                char c = _s[_i];
                if (c == '{') return ParseObject();
                if (c == '[') return ParseArray();
                if (c == '"') return ParseString();
                if (c == 't' && Match("true")) return true;
                if (c == 'f' && Match("false")) return false;
                if (c == 'n' && Match("null")) return null;
                return ParseNumber();
            }

            private bool Match(string kw)
            {
                if (_i + kw.Length > _s.Length) return false;
                if (string.CompareOrdinal(_s, _i, kw, 0, kw.Length) != 0) return false;
                _i += kw.Length;
                return true;
            }

            private Dictionary<string, object> ParseObject()
            {
                var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                _i++; // '{'
                SkipWs();
                if (_i < _s.Length && _s[_i] == '}') { _i++; return d; }
                while (_i < _s.Length)
                {
                    SkipWs();
                    if (_i >= _s.Length || _s[_i] != '"') break;
                    string key = ParseString();
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ':') _i++;
                    object val = ParseValue();
                    d[key] = val;
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == '}') { _i++; break; }
                    break;
                }
                return d;
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                _i++; // '['
                SkipWs();
                if (_i < _s.Length && _s[_i] == ']') { _i++; return list; }
                while (_i < _s.Length)
                {
                    list.Add(ParseValue());
                    SkipWs();
                    if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                    if (_i < _s.Length && _s[_i] == ']') { _i++; break; }
                    break;
                }
                return list;
            }

            private string ParseString()
            {
                _i++; // '"'
                var sb = new StringBuilder();
                while (_i < _s.Length)
                {
                    char c = _s[_i++];
                    if (c == '"') break;
                    if (c == '\\' && _i < _s.Length)
                    {
                        char esc = _s[_i++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_i + 4 <= _s.Length &&
                                    int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                {
                                    sb.Append((char)code);
                                    _i += 4;
                                }
                                break;
                            default: sb.Append(esc); break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                return sb.ToString();
            }

            private double ParseNumber()
            {
                int start = _i;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '-' || _s[_i] == '+' || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E'))
                    _i++;
                string num = _s.Substring(start, _i - start);
                return double.TryParse(num, NumberStyles.Any, CultureInfo.InvariantCulture, out double r) ? r : 0.0;
            }
        }
    }

    public static class ChallengeRoomStorage
    {
        public static string ChallengesDirectory =>
            Path.Combine(Paths.ConfigPath, "SilkSongGodHome", "Challenges");

        private static string EnsureDir()
        {
            string dir = ChallengesDirectory;
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            return dir;
        }

        private static string MakeSafeSlug(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "challenge";
            var sb = new StringBuilder(input.Length);
            foreach (char c in input.Trim().ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                    sb.Append(c);
                else if (c == ' ')
                    sb.Append('_');
            }
            string s = sb.ToString().Trim('_');
            if (s.Length > 48) s = s.Substring(0, 48);
            return string.IsNullOrEmpty(s) ? "challenge" : s;
        }

        public static string GetFilePathFor(CustomChallengeRoomData data)
        {
            data.EnsureDefaults();
            string slug = MakeSafeSlug(data.Id);
            return Path.Combine(EnsureDir(), $"{slug}.json");
        }

        public static List<CustomChallengeRoomData> LoadAll()
        {
            var list = new List<CustomChallengeRoomData>();
            try
            {
                string dir = EnsureDir();
                string[] files = Directory.GetFiles(dir, "*.json");
                if (files.Length == 0)
                {
                    var starter = new CustomChallengeRoomData
                    {
                        Id = "starter_forum_trial",
                        Name = "Forum Trial (Starter)",
                        Author = "Godhome",
                        Description = "Starter template inside High Halls Forum. Click Go Edit Arena to fly around, pick Hunter's Journal creatures, and place your waves!",
                        ArenaId = "high_halls_forum",
                        ArenaSceneName = "Hang_04",
                        RecommendedLoadout = new ChallengeLoadoutData { Enabled = false },
                        Waves = new List<ChallengeWaveData> { new ChallengeWaveData() }
                    };
                    Save(starter);
                    list.Add(starter);
                    return list;
                }

                foreach (string file in files)
                {
                    try
                    {
                        string json = File.ReadAllText(file, Encoding.UTF8);
                        if (string.IsNullOrWhiteSpace(json)) continue;
                        var data = ChallengeJsonCodec.Deserialize(json);
                        if (data == null || ChallengeArenaCatalog.GetByIdOrScene(data.ArenaId, data.ArenaSceneName) == null) continue;
                        data.EnsureDefaults();
                        list.Add(data);
                    }
                    catch (Exception ex)
                    {
                        GodhomePlugin.Log.LogWarning($"[ChallengeForge] Skipped invalid JSON '{file}': {ex.Message}");
                    }
                }

                list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] LoadAll error: {ex.Message}");
            }
            return list;
        }

        public static string Save(CustomChallengeRoomData data)
        {
            if (data == null) return null;
            data.EnsureDefaults();
            string path = GetFilePathFor(data);
            string json = ChallengeJsonCodec.Serialize(data);
            File.WriteAllText(path, json, new UTF8Encoding(false));
            GodhomePlugin.Log.LogInfo($"[ChallengeForge] Saved '{data.Name}' ({data.Waves.Count} waves, {data.TotalEnemyCount} enemies) -> {path}");
            return path;
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            try
            {
                string dir = EnsureDir();
                string targetSlug = MakeSafeSlug(id);
                string exact = Path.Combine(dir, $"{targetSlug}.json");
                if (File.Exists(exact))
                {
                    File.Delete(exact);
                    return true;
                }

                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        var d = ChallengeJsonCodec.Deserialize(File.ReadAllText(file, Encoding.UTF8));
                        if (d != null && string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(file);
                            return true;
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Delete error: {ex.Message}");
            }
            return false;
        }

        public static bool TryImportFromFile(string path, out CustomChallengeRoomData imported, out string message)
        {
            imported = null;
            message = "";
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    message = ChallengeArenaEditor.GuideText("File not found.", "Dosya bulunamadı.", "找不到文件。");
                    return false;
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                var data = ChallengeJsonCodec.Deserialize(json);
                if (data == null || string.IsNullOrWhiteSpace(data.ArenaSceneName))
                {
                    message = ChallengeArenaEditor.GuideText("Invalid room JSON", "Geçersiz oda JSON’u", "房间 JSON 无效") + " (ArenaSceneName)";
                    return false;
                }

                if (ChallengeArenaCatalog.GetByIdOrScene(data.ArenaId, data.ArenaSceneName) == null)
                {
                    message = ChallengeArenaCatalog.Unavailable;
                    return false;
                }
                data.EnsureDefaults();
                var existing = LoadAll();
                for (int i = 0; i < existing.Count; i++)
                {
                    if (string.Equals(existing[i].Id, data.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        data.Id = $"{MakeSafeSlug(data.Id)}_{Guid.NewGuid().ToString("N").Substring(0, 4)}";
                        break;
                    }
                }

                Save(data);
                imported = data;
                message = ChallengeArenaEditor.GuideText("Imported", "İçe aktarıldı", "已导入") + $" • {data.Name} ({data.Waves.Count}W / {data.TotalEnemyCount}E)";
                return true;
            }
            catch (Exception ex)
            {
                message = ChallengeArenaEditor.GuideText("Import failed", "İçe aktarılamadı", "导入失败") + " • " + ex.Message;
                return false;
            }
        }

        public static bool TryExportToFile(CustomChallengeRoomData data, string path, out string message)
        {
            message = "";
            try
            {
                if (data == null)
                {
                    message = ChallengeArenaEditor.GuideText("No challenge selected.", "Oda seçilmedi.", "未选择房间。");
                    return false;
                }
                if (string.IsNullOrWhiteSpace(path))
                {
                    message = ChallengeArenaEditor.GuideText("No output path chosen.", "Kayıt yolu seçilmedi.", "未选择保存路径。");
                    return false;
                }
                data.EnsureDefaults();
                string json = ChallengeJsonCodec.Serialize(data);
                File.WriteAllText(path, json, new UTF8Encoding(false));
                message = ChallengeArenaEditor.GuideText("Exported", "Dışa aktarıldı", "已导出") + " • " + Path.GetFileName(path);
                return true;
            }
            catch (Exception ex)
            {
                message = ChallengeArenaEditor.GuideText("Export failed", "Dışa aktarılamadı", "导出失败") + " • " + ex.Message;
                return false;
            }
        }
    }
}
