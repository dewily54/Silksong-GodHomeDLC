// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Bootstrap;
using HarmonyLib;
using HutongGames.PlayMaker;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hub;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SilkSongGodHome.Hk1
{
    /// <summary>
    /// Optional, 100% copyright-safe runtime Hollow Knight (Unity 6) Godhome Bridge:
    /// - NEVER bundles or redistributes any Hollow Knight files!
    /// - Automatically discovers the player's own local Hollow Knight installation across
    ///   custom config path, Steam (all drives via libraryfolders.vdf), Xbox Game Pass (XboxGames),
    ///   GOG Galaxy, Epic Games, and common game folders — and validates Unity 6 (6000.x) compatibility!
    /// - Uses reflection soft-dependency against 'io.github.jakobhellermann.unityscenerepacker' so
    ///   our single DLL loads cleanly with ZERO errors when UnitySceneRepacker or HK1 is not installed,
    ///   falling back automatically to our built-in Song_Enclave Godhome Sanctuary!
    /// - When active, loads GG_Atrium, GG_Atrium_Roof, GG_Workshop, GG_Spa, and GG_Blue_Room natively,
    ///   wires Pantheon Doors (I–V), Hall of Gods Statues, Bench refills, Lifeblood Cocoons in GG_Spa,
    ///   and guarantees HK1 scene names are NEVER persisted into Silksong save files.
    /// </summary>
    public static class Hk1Bridge
    {
        public const string RepackerPluginGuid = "io.github.jakobhellermann.unityscenerepacker";
        public const string PackName = "silksong-godhome-hk1";

        public const string SceneAtrium = "GG_Atrium";
        public const string SceneRoof = "GG_Atrium_Roof";
        public const string SceneWorkshop = "GG_Workshop";
        public const string SceneSpa = "GG_Spa";
        public const string SceneBlueRoom = "GG_Blue_Room";
        public const string SceneEndSequence = "GG_End_Sequence";

        public const string AtriumArriveMarker = "Godhome_BenchSpawn";
        public const string AtriumBenchDeathMarker = "Godhome_AtriumBenchDeathMarker";
        public const string DeathReturnPrefix = "Godhome_DeathReturn_";
        public const string Pantheon6DoorName = "GG_Challenge_Door_Pantheon6";
        private const int Hk1TransitionGatesLayer = 10;

        /// <summary>
        /// Exact HK1 scene, dreamReturnGate & spot name to wake up in front of after a Hall of Gods Statue
        /// or Pantheon Door fight! Cleared only upon arrival in the hub or full abort.
        /// </summary>
        public static string LastReturnScene { get; private set; }
        public static string LastReturnGate { get; private set; }
        public static string LastReturnSpotName { get; private set; }
        public static bool LastReturnWasStatueDeath { get; set; }

        public static void SetLastReturnSpot(string scene, string gate)
        {
            LastReturnScene = scene;
            LastReturnGate = gate;
            LastReturnSpotName = !string.IsNullOrEmpty(gate) && gate.StartsWith("door_dreamReturnGG_", StringComparison.Ordinal)
                ? gate.Substring("door_dreamReturnGG_".Length)
                : gate;
        }

        public static void ClearLastReturnSpot()
        {
            LastReturnScene = null;
            LastReturnGate = null;
            LastReturnSpotName = null;
            LastReturnWasStatueDeath = false;
        }

        public static string GetDeathReturnMarkerName(string spotName) =>
            string.IsNullOrEmpty(spotName) ? AtriumBenchDeathMarker : (DeathReturnPrefix + spotName);

        public static bool IsHk1BenchRoom(string sceneName) =>
            string.Equals(sceneName, SceneAtrium, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sceneName, SceneWorkshop, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(sceneName, SceneRoof, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Returns the player's last sat-on HK1 Godhome bench room (GG_Atrium / GG_Workshop / GG_Atrium_Roof)
        /// and its bench spawn gate, defaulting to GG_Atrium's central bench if none has been sat on yet.
        /// Loads slot progress from disk if CurrentProgress hasn't been initialized yet (direct save boot!).
        /// </summary>
        public static (string Scene, string Gate) GetDefaultHk1HubSpawn()
        {
            string saved = GodhomeManager.Instance?.CurrentProgress?.LastHk1BenchScene ?? "";
            if (string.IsNullOrEmpty(saved))
            {
                try
                {
                    int slot = GameManager.instance != null && GameManager.instance.profileID > 0
                        ? GameManager.instance.profileID
                        : 1;
                    saved = GodhomeStorage.Load(slot)?.LastHk1BenchScene ?? "";
                }
                catch { }
            }
            if (IsHk1BenchRoom(saved) && TryLocateScene(saved) != null)
            {
                return (saved, AtriumArriveMarker);
            }
            return (SceneAtrium, AtriumArriveMarker);
        }

        /// <summary>
        /// Creates a real Silksong RespawnMarker right in front of an HK1 Statue, Pantheon Door, or Bench
        /// so Silksong's native HeroController.Die(nonLethal: true) -> Respawn() locates it cleanly with ZERO NRE!
        /// </summary>
        public static void AddDeathReturnMarker(Scene scene, string markerName, GameObject dreamReturnGate, Transform fallback)
        {
            if (!scene.IsValid() || string.IsNullOrEmpty(markerName)) return;
            try
            {
                Vector3 pos;
                if (dreamReturnGate != null)
                {
                    var hz = dreamReturnGate.GetComponentInChildren<HazardRespawnMarker>(true);
                    pos = hz != null ? hz.transform.position : dreamReturnGate.transform.position;
                }
                else if (fallback != null)
                {
                    pos = fallback.position;
                }
                else
                {
                    return;
                }

                var go = new GameObject(markerName);
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.position = pos;
                var m = go.AddComponent<RespawnMarker>();
                m.customFadeDuration = new TeamCherry.SharedUtils.OverrideFloat();
                m.overrideMapZone = new OverrideMapZone();
                m.respawnFacingRight = true;
                try
                {
                    var markers = RespawnMarker.Markers;
                    if (markers != null && !markers.Contains(m))
                        markers.Add(m);
                }
                catch { }
            }
            catch { }
        }

        private static readonly HashSet<AudioMixer> _hk1Mixers = new HashSet<AudioMixer>();
        private static HashSet<AudioMixer> _silksongMixers;
        private static AudioMixer _soundOptionsMixer;
        private static AudioMixer _musicOptionsMixer;
        private static AudioMixer _uiOptionsMixer;
        private static float _inputStuckSince = -1f;
        private static float _lastHk1SceneEnterTime = -10f;
        private static readonly FieldInfo SliderUiMixerField =
            AccessTools.Field(typeof(MenuAudioSlider), "uiMixer");

        public static readonly string[] Hk1SceneNames =
        {
            SceneAtrium, SceneRoof, SceneWorkshop, SceneSpa, SceneBlueRoom, SceneEndSequence
        };

        private static readonly HashSet<string> Hk1SceneSet =
            new HashSet<string>(Hk1SceneNames, StringComparer.OrdinalIgnoreCase);

        private static readonly FieldInfo SceneResourceLocationField =
            AccessTools.Field(typeof(GameManager.SceneLoadInfo), "SceneResourceLocation");
        private static readonly FieldInfo BscOverrideColorField =
            AccessTools.Field(typeof(CustomSceneManager), "overrideColorSettings");
        private static readonly FieldInfo BscAtmosField =
            AccessTools.Field(typeof(CustomSceneManager), "atmosCue");
        private static readonly FieldInfo CsmMusicSnapshotField =
            AccessTools.Field(typeof(CustomSceneManager), "musicSnapshot");
        private static readonly FieldInfo CsmMusicCueField =
            AccessTools.Field(typeof(CustomSceneManager), "musicCue");
        private static readonly FieldInfo AmMusicMixerField =
            AccessTools.Field(typeof(AudioManager), "musicMixer");
        private static readonly FieldInfo AmAtmosMixerField =
            AccessTools.Field(typeof(AudioManager), "atmosMixer");
        private static readonly FieldInfo SliderMasterMixerField =
            AccessTools.Field(typeof(MenuAudioSlider), "masterMixer");
        private static readonly FieldInfo BscRestoreBindingsField =
            AccessTools.Field(typeof(BossSceneController), "restoreBindingsOnDestroy");
        private static readonly FieldInfo BscDoTransitionField =
            AccessTools.Field(typeof(BossSceneController), "doTransition");
        private static readonly FieldInfo TpSkipSceneMapCheckField =
            AccessTools.Field(typeof(TransitionPoint), "skipSceneMapCheck");
        private static readonly FieldInfo InteractOldPromptLabelField =
            AccessTools.Field(typeof(InteractableBase), "promptLabel");
        private static readonly FieldInfo InteractLabelField =
            AccessTools.Field(typeof(InteractableBase), "interactLabel");
        private static readonly FieldInfo BossChallengeStatueField =
            AccessTools.Field(typeof(BossChallengeUI), "bossStatue");
        private static readonly FieldInfo GmShouldFadeInSceneField =
            AccessTools.Field(typeof(GameManager), "shouldFadeInScene");

        public static void ForceShouldFadeInScene(GameManager gm)
        {
            if (gm == null || GmShouldFadeInSceneField == null) return;
            try { GmShouldFadeInSceneField.SetValue(gm, true); } catch { }
        }
        private static readonly FieldInfo BossDoorUiDoorField =
            AccessTools.Field(typeof(BossDoorChallengeUI), "door");
        private static readonly FieldInfo DoorCompletionField =
            AccessTools.Field(typeof(BossSequenceDoor), "completion");
        private static readonly MethodInfo DoorSetDisplayStateMethod =
            AccessTools.Method(typeof(BossSequenceDoor), "SetDisplayState");
        private static readonly FieldInfo InteractPromptPrefabField =
            AccessTools.Field(typeof(InteractManager), "interactPromptPrefab");
        private static readonly FieldInfo PromptMarkerGroupField =
            AccessTools.Field(typeof(PromptMarker), "group");
        private static readonly MethodInfo HeroResetInputMethod =
            AccessTools.Method(typeof(HeroController), "ResetInput");
        private static readonly MethodInfo HeroCancelJumpMethod =
            AccessTools.Method(typeof(HeroController), "CancelJump");
        private static readonly FieldInfo PlayMakerFsmField =
            AccessTools.Field(typeof(PlayMakerFSM), "fsm");
        private static readonly Dictionary<string, bool> KnownSilksongPdFields =
            new Dictionary<string, bool>(StringComparer.Ordinal);

        private static readonly BossSceneController.SetupEventDelegate SpaSetupHandler = OnHk1SpaSetup;

        private static bool _prepareStarted;
        private static bool _remapped;
        private static bool _extraShimsRemapped;
        private static object _repackedAssets;
        private static bool _catalogPending;
        private static readonly Dictionary<string, object> _requestedScenes = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, object> _locatedScenes = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _loggedLocateErrors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string DetectedGameDir { get; private set; }
        public static string StatusMessage { get; private set; } = "Not checked yet";
        public static bool IsRepackerInstalled =>
            Chainloader.PluginInfos.ContainsKey(RepackerPluginGuid) ||
            AccessTools.TypeByName("UnitySceneRepacker.UnitySceneRepackerPlugin") != null;

        /// <summary>
        /// True ONLY when:
        /// 1. User enabled HK1 Godhome in config (EnableHk1Godhome = true),
        /// 2. UnitySceneRepacker plugin is installed,
        /// 3. A compatible Unity 6 Hollow Knight installation was found and repacked successfully!
        /// </summary>
        public static bool IsHk1GodhomeActive =>
            GodhomePlugin.EnableHk1Godhome != null &&
            GodhomePlugin.EnableHk1Godhome.Value &&
            _repackedAssets != null &&
            _remapped &&
            TryLocateScene(SceneAtrium) != null;

        public static bool IsHk1Scene(string sceneName) =>
            !string.IsNullOrEmpty(sceneName) && Hk1SceneSet.Contains(sceneName);

        public static bool IsCurrentlyInHk1Scene()
        {
            var gm = GameManager.instance;
            return gm != null && IsHk1Scene(gm.GetSceneNameString());
        }

        /// <summary>
        /// Initiates background detection & repacking (called from Plugin.Awake / Main Menu or when user tests a path in F6).
        /// </summary>
        public static void Initialize(bool forceRetry = false)
        {
            if (_prepareStarted && !forceRetry) return;
            _prepareStarted = true;

            if (GodhomePlugin.EnableHk1Godhome != null && !GodhomePlugin.EnableHk1Godhome.Value)
            {
                StatusMessage = "Disabled in config (using Silksong Sanctuary)";
                return;
            }

            if (!IsRepackerInstalled)
            {
                DetectedGameDir = FindHollowKnightInstall(out string detectNote);
                StatusMessage = DetectedGameDir != null
                    ? $"HK1 found ({detectNote}), but UnitySceneRepacker plugin is not installed — using Silksong Sanctuary."
                    : "UnitySceneRepacker plugin not installed — using Silksong Sanctuary.";
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] {StatusMessage}");
                return;
            }

            DetectedGameDir = FindHollowKnightInstall(out string note);
            if (string.IsNullOrEmpty(DetectedGameDir))
            {
                StatusMessage = string.IsNullOrEmpty(note)
                    ? "Hollow Knight (Unity 6) install not found — set path in F6 Settings or config."
                    : note;
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] {StatusMessage}");
                return;
            }

            try
            {
                StartRepackViaReflection(DetectedGameDir);
                StatusMessage = _catalogPending ? "Preparing HK1 Godhome scenes..." : $"Active! Loading HK1 Godhome from: {DetectedGameDir}";
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] {StatusMessage}");
            }
            catch (Exception ex)
            {
                _repackedAssets = null;
                StatusMessage = $"HK1 repack failed ({ex.GetBaseException().Message}) — falling back to Silksong Sanctuary.";
                GodhomePlugin.Log.LogWarning($"[Godhome HK1] {StatusMessage}");
            }
        }

        /// <summary>
        /// Allows players to test and immediately apply a custom Hollow Knight folder path from the F6 Settings UI!
        /// </summary>
        public static string TestAndApplyCustomPath(string folderPath)
        {
            string cleaned = (folderPath ?? "").Trim().Trim('"');
            if (GodhomePlugin.Hk1GameDir != null)
            {
                GodhomePlugin.Hk1GameDir.Value = cleaned;
                GodhomePlugin.Instance?.Config.Save();
            }

            _prepareStarted = false;
            _repackedAssets = null;
            _requestedScenes.Clear();
            _locatedScenes.Clear();
            _loggedLocateErrors.Clear();
            Initialize(forceRetry: true);
            return StatusMessage;
        }

        // ==================== MULTI-STORE SMART HOLLOW KNIGHT DETECTOR ====================

        public static string FindHollowKnightInstall(out string diagnosticNote)
        {
            diagnosticNote = "";
            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddCandidate(string path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                string norm = path.Trim().Trim('"').TrimEnd('\\', '/');
                if (norm.Length > 2 && seen.Add(norm))
                    candidates.Add(norm);
            }

            // 1. User-configured path (highest priority! If explicitly set and exists on disk, validate immediately
            //    without wasting startup time scanning every local drive.)
            string cfgPath = GodhomePlugin.Hk1GameDir?.Value ?? "";
            if (!string.IsNullOrWhiteSpace(cfgPath))
            {
                string normCfg = cfgPath.Trim().Trim('"').TrimEnd('\\', '/');
                if (ValidateHollowKnightDir(normCfg, out string normalizedCfg, out string cfgReject) ||
                    ValidateHollowKnightDir(Path.Combine(normCfg, "Content"), out normalizedCfg, out cfgReject))
                {
                    diagnosticNote = "Unity 6 compatible";
                    return normalizedCfg;
                }
                if (!string.IsNullOrEmpty(cfgReject))
                {
                    diagnosticNote = $"Found Hollow Knight, but incompatible ({normCfg}: {cfgReject}).";
                    return null;
                }
                AddCandidate(normCfg);
                AddCandidate(Path.Combine(normCfg, "Content"));
            }

            // 2. Sibling folder next to Silksong itself (handles Steam, XboxGames, and custom folders automatically!)
            try
            {
                string ssGameDir = Path.GetDirectoryName(Application.dataPath.TrimEnd('\\', '/'));
                string ssParent = ssGameDir != null ? Path.GetDirectoryName(ssGameDir) : null;
                string ssGrandParent = ssParent != null ? Path.GetDirectoryName(ssParent) : null;
                foreach (var baseDir in new[] { ssParent, ssGrandParent })
                {
                    if (string.IsNullOrEmpty(baseDir)) continue;
                    AddCandidate(Path.Combine(baseDir, "Hollow Knight"));
                    AddCandidate(Path.Combine(baseDir, "Hollow Knight", "Content"));
                    AddCandidate(Path.Combine(baseDir, "Hollow Knight- Voidheart Edition", "Content"));
                    AddCandidate(Path.Combine(baseDir, "Hollow Knight - Voidheart Edition", "Content"));
                }
            }
            catch { }

            // 3. Steam Registry + libraryfolders.vdf (all Steam drives!)
            TryAddSteamLibraries(AddCandidate);

            // 4. GOG Galaxy & Epic Games Registry
            TryAddGogAndEpicRegistry(AddCandidate);

            // 5. Scan common folders across ALL ready local drives (XboxGames, Steam, Games, Oyunlar, GOG)
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if ((drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) || !drive.IsReady)
                            continue;
                        string r = drive.RootDirectory.FullName;

                        // Xbox Game Pass / Microsoft Store
                        AddCandidate(Path.Combine(r, "XboxGames", "Hollow Knight", "Content"));
                        AddCandidate(Path.Combine(r, "XboxGames", "Hollow Knight- Voidheart Edition", "Content"));
                        AddCandidate(Path.Combine(r, "XboxGames", "Hollow Knight - Voidheart Edition", "Content"));

                        // Steam libraries
                        foreach (string lib in new[]
                        {
                            "SteamLibrary", "Steam",
                            Path.Combine("Games", "Steam"),
                            Path.Combine("Program Files (x86)", "Steam"),
                            Path.Combine("Program Files", "Steam")
                        })
                        {
                            AddSteamAppsFolder(Path.Combine(r, lib, "steamapps"), AddCandidate);
                        }

                        // Common standalone / GOG / custom game folders
                        AddCandidate(Path.Combine(r, "GOG Games", "Hollow Knight"));
                        AddCandidate(Path.Combine(r, "Games", "Hollow Knight"));
                        AddCandidate(Path.Combine(r, "Oyunlar", "Hollow Knight"));
                        AddCandidate(Path.Combine(r, "Hollow Knight"));
                    }
                    catch { }
                }
            }
            catch { }

            string incompatibleReason = null;
            foreach (string cand in candidates)
            {
                if (ValidateHollowKnightDir(cand, out string normalized, out string reason))
                {
                    diagnosticNote = "Unity 6 compatible";
                    return normalized;
                }
                if (!string.IsNullOrEmpty(reason) && string.IsNullOrEmpty(incompatibleReason))
                {
                    incompatibleReason = $"{cand}: {reason}";
                }
            }

            if (!string.IsNullOrEmpty(incompatibleReason))
            {
                diagnosticNote = $"Found Hollow Knight, but incompatible ({incompatibleReason}). Update HK1 to Unity 6 (1.5.12620+).";
            }
            return null;
        }

        private static bool ValidateHollowKnightDir(string dir, out string normalizedDir, out string rejectReason)
        {
            normalizedDir = null;
            rejectReason = null;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;

            // Accept either the root folder OR the 'hollow_knight_Data' folder directly!
            string dataDir = null;
            if (dir.EndsWith("hollow_knight_Data", StringComparison.OrdinalIgnoreCase) && Directory.Exists(dir))
            {
                dataDir = dir;
                dir = Path.GetDirectoryName(dir);
            }
            else
            {
                string sub = Path.Combine(dir, "hollow_knight_Data");
                if (Directory.Exists(sub))
                {
                    dataDir = sub;
                }
                else
                {
                    string contentSub = Path.Combine(dir, "Content", "hollow_knight_Data");
                    if (Directory.Exists(contentSub))
                    {
                        dir = Path.Combine(dir, "Content");
                        dataDir = contentSub;
                    }
                }
            }

            if (string.IsNullOrEmpty(dataDir)) return false;

            string ggm = Path.Combine(dataDir, "globalgamemanagers");
            if (!File.Exists(ggm)) return false;

            // Check Unity 6 serialization header ("6000.") inside the first 128 bytes of globalgamemanagers
            try
            {
                byte[] header = new byte[128];
                using (var fs = File.OpenRead(ggm))
                {
                    int read = fs.Read(header, 0, header.Length);
                    string ascii = Encoding.ASCII.GetString(header, 0, read);
                    if (ascii.IndexOf("6000.", StringComparison.Ordinal) < 0)
                    {
                        var verMatch = Regex.Match(ascii, @"\d{4}\.\d+\.\d+[a-z]\d+");
                        string foundVer = verMatch.Success ? verMatch.Value : "legacy Unity";
                        rejectReason = $"Unity {foundVer} detected — Unity 6 (6000.x / HK 1.5.12620+) is required";
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                rejectReason = ex.Message;
                return false;
            }

            normalizedDir = dir;
            return true;
        }

        private static void TryAddSteamLibraries(Action<string> addCandidate)
        {
            try
            {
                Type reg = Type.GetType("Microsoft.Win32.Registry, mscorlib") ?? Type.GetType("Microsoft.Win32.Registry");
                MethodInfo getVal = reg?.GetMethod("GetValue", new[] { typeof(string), typeof(string), typeof(object) });
                if (getVal == null) return;

                var keys = new[]
                {
                    (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
                    (@"HKEY_CURRENT_USER\Software\Valve\Steam", "InstallPath"),
                    (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                    (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath")
                };

                foreach (var (k, v) in keys)
                {
                    if (getVal.Invoke(null, new object[] { k, v, null }) is string p && !string.IsNullOrWhiteSpace(p))
                    {
                        string steamApps = Path.Combine(p.Replace('/', '\\'), "steamapps");
                        AddSteamAppsFolder(steamApps, addCandidate);
                    }
                }
            }
            catch { }
        }

        private static void AddSteamAppsFolder(string steamAppsDir, Action<string> addCandidate)
        {
            if (string.IsNullOrWhiteSpace(steamAppsDir) || !Directory.Exists(steamAppsDir)) return;
            addCandidate(Path.Combine(steamAppsDir, "common", "Hollow Knight"));

            string vdf = Path.Combine(steamAppsDir, "libraryfolders.vdf");
            if (!File.Exists(vdf)) return;

            try
            {
                string text = File.ReadAllText(vdf);
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    string libPath = m.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                    addCandidate(Path.Combine(libPath, "steamapps", "common", "Hollow Knight"));
                }
            }
            catch { }
        }

        private static void TryAddGogAndEpicRegistry(Action<string> addCandidate)
        {
            try
            {
                Type reg = Type.GetType("Microsoft.Win32.Registry, mscorlib") ?? Type.GetType("Microsoft.Win32.Registry");
                MethodInfo getVal = reg?.GetMethod("GetValue", new[] { typeof(string), typeof(string), typeof(object) });
                if (getVal == null) return;

                // GOG Hollow Knight IDs (1308320804 / 1207664643)
                foreach (string gogId in new[] { "1308320804", "1207664643" })
                {
                    if (getVal.Invoke(null, new object[] { $@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\GOG.com\Games\{gogId}", "path", null }) is string gp &&
                        !string.IsNullOrWhiteSpace(gp))
                    {
                        addCandidate(gp);
                    }
                }
            }
            catch { }
        }

        // ==================== REFLECTION SOFT-DEPENDENCY TO UNITYSCENEREPACKER ====================

        private static void StartRepackViaReflection(string hk1GameDir)
        {
            Type pluginType = AccessTools.TypeByName("UnitySceneRepacker.UnitySceneRepackerPlugin");
            if (pluginType == null)
                throw new InvalidOperationException("UnitySceneRepackerPlugin type not found.");

            // Remap HK1's SceneManager -> Silksong's CustomSceneManager once
            if (!_remapped)
            {
                MethodInfo remapMethod = AccessTools.Method(pluginType, "RemapScript",
                    new[] { typeof(string), typeof(string), typeof(string), typeof(string) });
                if (remapMethod != null)
                {
                    remapMethod.Invoke(null, new object[] { "Assembly-CSharp", "SceneManager", "Assembly-CSharp", "CustomSceneManager" });
                    _remapped = true;
                }
                else
                {
                    // Fallback: check overload accepting (Type, string, string)
                    MethodInfo altRemap = pluginType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .FirstOrDefault(m => m.Name == "RemapScript" && m.GetParameters().Length == 3);
                    if (altRemap != null)
                    {
                        altRemap.Invoke(null, new object[] { "Assembly-CSharp", "SceneManager", typeof(CustomSceneManager) });
                        _remapped = true;
                    }
                }
            }

            if (!_remapped)
                throw new InvalidOperationException("Could not invoke UnitySceneRepackerPlugin.RemapScript.");

            // Register lightweight HK1 Godhome component shims so GG_Workshop and other HK1 rooms
            // deserialize cleanly without missing-script stalls (wrapped safely in try/catch).
            if (!_extraShimsRemapped)
            {
                _extraShimsRemapped = true;
                int shimCount = 0;
                MethodInfo remap3 = pluginType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "RemapScript" && m.GetParameters().Length == 3);
                MethodInfo remap4 = AccessTools.Method(pluginType, "RemapScript",
                    new[] { typeof(string), typeof(string), typeof(string), typeof(string) });

                if (remap3 != null)
                {
                    if (TrySafeRemapScript(remap3, "BossStatueLoadManager", typeof(GodhomeHk1BossStatueLoadManager))) shimCount++;
                    if (TrySafeRemapScript(remap3, "ObjectPoolSetting", typeof(GodhomeHk1ObjectPoolSetting))) shimCount++;
                    if (TrySafeRemapScript(remap3, "RemapTK2DSpriteAnimator", typeof(GodhomeHk1RemapTK2DSpriteAnimator))) shimCount++;
                    if (TrySafeRemapScript(remap3, "LookAnimNPC", typeof(GodhomeHk1LookAnimNPC))) shimCount++;
                    if (TrySafeRemapScript(remap3, "DeactivateGameObjectPerBuildType", typeof(GodhomeHk1DeactivateGameObjectPerBuildType))) shimCount++;
                    if (TrySafeRemapScript(remap3, "EndBossSceneTimer", typeof(GodhomeHk1EndBossSceneTimer))) shimCount++;
                }

                if (remap4 != null)
                {
                    try
                    {
                        remap4.Invoke(null, new object[] { "Assembly-CSharp", "iTween", "Assembly-CSharp-firstpass", "iTween" });
                        shimCount++;
                    }
                    catch { }
                }

                if (shimCount > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome HK1] Registered {shimCount} HK1 scene component remap(s) for fast room loading.");
                }
            }

            MethodInfo repackedMethod = AccessTools.Method(pluginType, "RepackedAssets", new[] { typeof(string), typeof(string) });
            if (repackedMethod == null)
                throw new InvalidOperationException("UnitySceneRepackerPlugin.RepackedAssets method not found.");

            object assetsObj = repackedMethod.Invoke(null, new object[] { hk1GameDir, PackName });
            if (assetsObj == null)
                throw new InvalidOperationException("RepackedAssets returned null.");

            MethodInfo reqSceneMethod = AccessTools.Method(assetsObj.GetType(), "RequestScene", new[] { typeof(string) });
            MethodInfo prepareMethod = AccessTools.Method(assetsObj.GetType(), "Prepare");
            if (reqSceneMethod == null || prepareMethod == null)
                throw new InvalidOperationException("RepackedAssets missing RequestScene/Prepare.");

            _requestedScenes.Clear();
            _locatedScenes.Clear();
            foreach (string s in Hk1SceneNames)
            {
                object handle = reqSceneMethod.Invoke(assetsObj, new object[] { s });
                if (handle != null) _requestedScenes[s] = handle;
            }

            prepareMethod.Invoke(assetsObj, null);
            // Locate calls WaitForCompletion internally. During a cold repack this
            // can block Unity's startup, even through a PlayerData getter patch.
            // The repacker's Addressables handle implements IEnumerator.
            var pending = assetsObj.GetType().GetField("processing",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(assetsObj) as IEnumerator;
            _catalogPending = pending != null && GodhomePlugin.Instance != null;
            _repackedAssets = assetsObj;

            if (GodhomePlugin.Instance != null)
            {
                GodhomePlugin.Instance.StartCoroutine(PreLocateAllHk1ScenesRoutine(assetsObj, pending));
            }
        }

        private static IEnumerator PreLocateAllHk1ScenesRoutine(object owner, IEnumerator pending)
        {
            // Allow the game and ResourceManager to advance each frame. A path
            // change in settings invalidates an older preparation coroutine.
            yield return null;
            if (pending == null) yield return new WaitForSecondsRealtime(1.2f);
            while (ReferenceEquals(owner, _repackedAssets) && pending != null && pending.MoveNext())
                yield return null;
            if (!ReferenceEquals(owner, _repackedAssets)) yield break;
            _catalogPending = false;
            foreach (string s in Hk1SceneNames)
            {
                if (!ReferenceEquals(owner, _repackedAssets)) yield break;
                try { TryLocateScene(s); } catch { }
                yield return null;
            }
            if (ReferenceEquals(owner, _repackedAssets) && _locatedScenes.ContainsKey(SceneAtrium))
            {
                StatusMessage = $"Active! Loading HK1 Godhome from: {DetectedGameDir}";
                GodhomePlugin.Log.LogInfo("[Godhome HK1] Scene catalog ready.");
            }
        }

        private static bool TrySafeRemapScript(MethodInfo remap3, string hk1TypeName, Type targetType)
        {
            try
            {
                remap3.Invoke(null, new object[] { "Assembly-CSharp", hk1TypeName, targetType });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static object TryLocateScene(string sceneName)
        {
            if (_catalogPending || string.IsNullOrEmpty(sceneName)) return null;
            if (_locatedScenes.TryGetValue(sceneName, out var cached) && cached != null)
                return cached;

            if (!_requestedScenes.TryGetValue(sceneName, out var reqObj) || reqObj == null)
                return null;

            try
            {
                MethodInfo locateMethod = AccessTools.Method(reqObj.GetType(), "Locate");
                if (locateMethod == null) return null;
                object loc = locateMethod.Invoke(reqObj, null);
                if (loc != null)
                {
                    _locatedScenes[sceneName] = loc;
                    return loc;
                }
            }
            catch (Exception ex)
            {
                var baseEx = ex.GetBaseException();
                if (_loggedLocateErrors.Add(sceneName))
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome HK1] Locate('{sceneName}') failed: {baseEx.GetType().Name}: {baseEx.Message}");
                }
                if (baseEx is DllNotFoundException || Application.platform == RuntimePlatform.LinuxPlayer)
                {
                    StatusMessage = $"HK1 repack failed ({baseEx.GetType().Name}: {baseEx.Message}) — on Linux/Steam Deck, switch both games to Proton (Windows).";
                }
            }

            return null;
        }

        public static bool AttachResourceLocationIfHk1(GameManager.SceneLoadInfo info)
        {
            if (info == null || !IsHk1Scene(info.SceneName)) return false;
            object loc = TryLocateScene(info.SceneName);
            if (loc == null) return false;

            try
            {
                SceneResourceLocationField?.SetValue(info, loc);
                return true;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"Failed to set SceneResourceLocation for '{info.SceneName}': {ex.Message}");
                return false;
            }
        }

        // ==================== HK1 SCENE FIXUPS (ATRIUM, WORKSHOP, ROOF, SPA) ====================

        public static void PrepareSpaBeforeLoad()
        {
            try { BossSceneController.SetupEvent = SpaSetupHandler; } catch { }
        }

        public static void ClearSpaSetup()
        {
            try
            {
                if (BossSceneController.SetupEvent == SpaSetupHandler)
                    BossSceneController.SetupEvent = null;
            }
            catch { }
        }

        private static void OnHk1SpaSetup(BossSceneController self)
        {
            if (self == null) return;
            try
            {
                if (!string.Equals(self.gameObject.scene.name, SceneSpa, StringComparison.OrdinalIgnoreCase))
                    return;
                self.DreamReturnEvent = "DREAM EXIT";
                BscRestoreBindingsField?.SetValue(self, false);
                BscDoTransitionField?.SetValue(self, false);
            }
            catch { }
        }

        public static void PrepareCustomSceneManagerOnAwake(CustomSceneManager csm)
        {
            if (csm == null || csm.gameObject == null || !IsHk1Scene(csm.gameObject.scene.name)) return;
            try
            {
                if (csm.scenePools == null)
                    csm.scenePools = Array.Empty<SceneObjectPool>();
                BscAtmosField?.SetValue(csm, null);
                BscOverrideColorField?.SetValue(csm, true);
                if (!csm.ignorePlatformSaturationModifiers)
                {
                    csm.saturation += 0.17f;
                    csm.ignorePlatformSaturationModifiers = true;
                }
                csm.redChannel ??= AnimationCurve.Linear(0f, 0f, 1f, 1f);
                csm.greenChannel ??= AnimationCurve.Linear(0f, 0f, 1f, 1f);
                csm.blueChannel ??= AnimationCurve.Linear(0f, 0f, 1f, 1f);

                AdoptSilksongAudioForHk1Scene(csm);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"PrepareCustomSceneManagerOnAwake warning: {ex.Message}");
            }
        }

        private static void AdoptSilksongAudioForHk1Scene(CustomSceneManager csm)
        {
            try
            {
                var gm = GameManager.instance;
                var am = gm != null ? gm.AudioManager : null;
                var musicMixer = am != null ? AmMusicMixerField?.GetValue(am) as AudioMixer : null;
                var atmosMixer = am != null ? AmAtmosMixerField?.GetValue(am) as AudioMixer : null;
                var actorsMixer = gm != null && gm.actorSnapshotUnpaused != null ? gm.actorSnapshotUnpaused.audioMixer : null;

                // Capture HK1 mixer seeds BEFORE swapping snapshots so we can route ALL HK1 mixers into Silksong's volume sliders!
                AudioMixer[] hk1Seeds =
                {
                    (CsmMusicSnapshotField?.GetValue(csm) as AudioMixerSnapshot)?.audioMixer,
                    csm.atmosSnapshot?.audioMixer,
                    csm.enviroSnapshot?.audioMixer,
                    csm.actorSnapshot?.audioMixer,
                    csm.shadeSnapshot?.audioMixer
                };

                AudioMixerSnapshot SwapSnapshot(AudioMixerSnapshot hk1Snap, AudioMixer ours, string fallback = null)
                {
                    if (hk1Snap == null) return null;
                    if (ours != null && hk1Snap.audioMixer == ours) return hk1Snap;
                    AudioMixerSnapshot found = null;
                    if (ours != null)
                    {
                        try
                        {
                            found = ours.FindSnapshot(hk1Snap.name);
                            if (found == null && !string.IsNullOrEmpty(fallback))
                                found = ours.FindSnapshot(fallback);
                        }
                        catch { }
                    }
                    try { hk1Snap.TransitionTo(0f); } catch { }
                    return found;
                }

                if (CsmMusicSnapshotField != null)
                {
                    var ms = CsmMusicSnapshotField.GetValue(csm) as AudioMixerSnapshot;
                    CsmMusicSnapshotField.SetValue(csm, SwapSnapshot(ms, musicMixer, "Normal"));
                }
                csm.atmosSnapshot = SwapSnapshot(csm.atmosSnapshot, atmosMixer);
                csm.actorSnapshot = SwapSnapshot(csm.actorSnapshot, actorsMixer);
                csm.shadeSnapshot = null;

                // Clear HK1 MusicCue alternatives (HK1 uses string bools; Silksong uses PlayerDataTest)
                if (CsmMusicCueField?.GetValue(csm) is MusicCue cue && cue != null)
                {
                    var altsField = AccessTools.Field(typeof(MusicCue), "alternatives");
                    if (altsField != null && altsField.GetValue(cue) is Array arr && arr.Length > 0)
                    {
                        altsField.SetValue(cue, Array.CreateInstance(arr.GetType().GetElementType(), 0));
                    }
                }

                if (am != null && am.CurrentAtmosCue != null)
                {
                    am.StopAndClearAtmos();
                }

                RouteHk1MixersIntoSilksong(csm.gameObject.scene, hk1Seeds, actorsMixer, musicMixer, atmosMixer);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"AdoptSilksongAudioForHk1Scene warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Routes EVERY HK1 AudioMixer (Actors, EnviroEffects, UI, Sound Options, Music, DamageEffects, Master)
        /// into Silksong's volume-slider mixers (Sound Options / Music Options / UI) so HK1 Godhome sounds
        /// ALWAYS obey Silksong's Audio volume sliders instead of blasting at 100% full volume!
        /// </summary>
        private static void RouteHk1MixersIntoSilksong(Scene scene, AudioMixer[] hk1Seeds, AudioMixer actors, AudioMixer music, AudioMixer atmos)
        {
            try
            {
                if (actors == null || music == null) return;
                _hk1Mixers.RemoveWhere(m => m == null);

                var sceneSources = new List<AudioSource>();
                if (scene.IsValid())
                {
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root != null)
                            sceneSources.AddRange(root.GetComponentsInChildren<AudioSource>(true));
                    }
                }

                // Fast path: once Silksong & HK1 mixers are already discovered and routed, ONLY route bare AudioSources
                // and skip the heavy Resources.FindObjectsOfTypeAll<AudioMixer>() heap scan!
                bool hasUnroutedMixer = false;
                if (_silksongMixers != null && _silksongMixers.Count > 0 && _soundOptionsMixer != null)
                {
                    foreach (var s in hk1Seeds)
                    {
                        if (s != null && !_silksongMixers.Contains(s) && !_hk1Mixers.Contains(s))
                        {
                            hasUnroutedMixer = true;
                            break;
                        }
                    }
                    if (!hasUnroutedMixer)
                    {
                        foreach (var src in sceneSources)
                        {
                            var m = src != null && src.outputAudioMixerGroup != null ? src.outputAudioMixerGroup.audioMixer : null;
                            if (m != null && !_silksongMixers.Contains(m) && !_hk1Mixers.Contains(m))
                            {
                                hasUnroutedMixer = true;
                                break;
                            }
                        }
                    }
                    if (!hasUnroutedMixer)
                    {
                        AudioMixerGroup fastActorsGrp = actors.FindMatchingGroups("Actors").FirstOrDefault() ?? _soundOptionsMixer.FindMatchingGroups("Master").FirstOrDefault();
                        if (fastActorsGrp != null)
                        {
                            foreach (var src in sceneSources)
                            {
                                if (src != null && src.outputAudioMixerGroup == null)
                                    src.outputAudioMixerGroup = fastActorsGrp;
                            }
                        }
                        return;
                    }
                }

                var allMixers = Resources.FindObjectsOfTypeAll<AudioMixer>();
                var ours = new HashSet<AudioMixer>();
                foreach (var seed in new[] { actors, music, atmos })
                {
                    var m = seed;
                    for (int g = 0; m != null && g < 32 && ours.Add(m); g++)
                        m = m.outputAudioMixerGroup != null ? m.outputAudioMixerGroup.audioMixer : null;
                }
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (var m in allMixers)
                    {
                        if (m != null && !ours.Contains(m) && !_hk1Mixers.Contains(m) &&
                            m.outputAudioMixerGroup != null && ours.Contains(m.outputAudioMixerGroup.audioMixer))
                        {
                            grew |= ours.Add(m);
                        }
                    }
                }
                _silksongMixers = ours;

                var ui = GameManager.instance?.ui;
                AudioMixer PickSlider(MenuAudioSlider sl, FieldInfo fi, string fallbackName)
                {
                    var m = (sl != null && fi != null) ? fi.GetValue(sl) as AudioMixer : null;
                    if (m != null && ours.Contains(m)) return m;
                    return ours.FirstOrDefault(x => x != null && x.name == fallbackName);
                }

                _soundOptionsMixer = PickSlider(ui?.soundSlider, SliderMasterMixerField, "Sound Options");
                _uiOptionsMixer = PickSlider(ui?.soundSlider, SliderUiMixerField, "UI");
                _musicOptionsMixer = PickSlider(ui?.musicSlider, SliderMasterMixerField, "Music Options");

                var sliderSet = new HashSet<AudioMixer>();
                if (_soundOptionsMixer != null) sliderSet.Add(_soundOptionsMixer);
                if (_uiOptionsMixer != null) sliderSet.Add(_uiOptionsMixer);
                if (_musicOptionsMixer != null) sliderSet.Add(_musicOptionsMixer);

                AudioMixerGroup GetInlet(AudioMixer targetMixer)
                {
                    if (targetMixer == null) return null;
                    foreach (var m in ours)
                    {
                        var og = m != null ? m.outputAudioMixerGroup : null;
                        if (og != null && og.audioMixer == targetMixer) return og;
                    }
                    return targetMixer.FindMatchingGroups("Master").FirstOrDefault();
                }

                bool GoesThroughSlider(AudioMixerGroup grp)
                {
                    for (int i = 0; grp != null && i < 32; i++)
                    {
                        if (sliderSet.Contains(grp.audioMixer)) return true;
                        grp = grp.audioMixer.outputAudioMixerGroup;
                    }
                    return false;
                }

                // Collect HK1 mixers (from seeds + scene AudioSources + anything outputting into HK1 mixers)
                foreach (var s in hk1Seeds)
                {
                    var m = s;
                    for (int g = 0; m != null && g < 32 && !ours.Contains(m); g++)
                    {
                        _hk1Mixers.Add(m);
                        m = m.outputAudioMixerGroup != null ? m.outputAudioMixerGroup.audioMixer : null;
                    }
                }
                foreach (var src in sceneSources)
                {
                    var m = src.outputAudioMixerGroup != null ? src.outputAudioMixerGroup.audioMixer : null;
                    for (int g = 0; m != null && g < 32 && !ours.Contains(m); g++)
                    {
                        _hk1Mixers.Add(m);
                        m = m.outputAudioMixerGroup != null ? m.outputAudioMixerGroup.audioMixer : null;
                    }
                }
                grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (var m in allMixers)
                    {
                        if (m != null && !ours.Contains(m) && m.outputAudioMixerGroup != null &&
                            _hk1Mixers.Contains(m.outputAudioMixerGroup.audioMixer))
                        {
                            grew |= _hk1Mixers.Add(m);
                        }
                    }
                }

                var twins = new Dictionary<string, AudioMixer>(StringComparer.Ordinal);
                foreach (var m in sliderSet.Concat(ours))
                {
                    if (m != null && !twins.ContainsKey(m.name)) twins[m.name] = m;
                }

                AudioMixerGroup soundInlet = GetInlet(_soundOptionsMixer);
                int routedCount = 0;
                foreach (var hkMixer in _hk1Mixers)
                {
                    if (hkMixer == null) continue;
                    AudioMixerGroup dest = null;
                    if (!twins.TryGetValue(hkMixer.name, out var twin))
                    {
                        if (hkMixer.outputAudioMixerGroup == null) dest = soundInlet;
                    }
                    else if (sliderSet.Contains(twin))
                    {
                        dest = GetInlet(twin);
                    }
                    else
                    {
                        dest = GoesThroughSlider(twin.outputAudioMixerGroup) ? twin.outputAudioMixerGroup : soundInlet;
                    }

                    if (dest != null && hkMixer.outputAudioMixerGroup != dest)
                    {
                        hkMixer.outputAudioMixerGroup = dest;
                        routedCount++;
                    }
                }

                // Route any bare HK1 AudioSource (null outputAudioMixerGroup) into Silksong's Actors mixer group!
                AudioMixerGroup actorsGrp = actors.FindMatchingGroups("Actors").FirstOrDefault() ?? soundInlet;
                if (actorsGrp != null)
                {
                    foreach (var src in sceneSources)
                    {
                        if (src != null && src.outputAudioMixerGroup == null)
                            src.outputAudioMixerGroup = actorsGrp;
                    }
                }

                ui?.soundSlider?.RefreshValueFromSettings();
                ui?.musicSlider?.RefreshValueFromSettings();

                if (routedCount > 0)
                    GodhomePlugin.Log.LogInfo($"[Godhome HK1 Audio] Routed {routedCount} HK1 AudioMixer(s) through Silksong's volume sliders.");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"RouteHk1MixersIntoSilksong warning: {ex.Message}");
            }
        }

        public static void OnGamePausedStateChanged(GameManager gm, bool paused)
        {
            if (gm == null || _hk1Mixers.Count == 0) return;
            try
            {
                var snap = paused ? gm.actorSnapshotPaused : gm.actorSnapshotUnpaused;
                if (snap == null || snap.audioMixer == null) return;
                foreach (var m in _hk1Mixers)
                {
                    if (m != null && m.name == snap.audioMixer.name)
                    {
                        var found = m.FindSnapshot(snap.name);
                        if (found != null) found.TransitionTo(0f);
                    }
                }
            }
            catch { }
        }

        private static readonly List<BossChallengeUI> _cachedChallengeUis = new List<BossChallengeUI>();
        private static readonly List<BossDoorChallengeUI> _cachedDoorUis = new List<BossDoorChallengeUI>();
        private static readonly List<BossSummaryUI> _cachedSummaryUis = new List<BossSummaryUI>();

        private static readonly FieldInfo HeroTransitionStateField = AccessTools.Field(typeof(HeroController), "transitionState");
        private static readonly FieldInfo HeroInputBlockersField = AccessTools.Field(typeof(HeroController), "inputBlockers");
        private static readonly FieldInfo HeroPreventCastTimerField = AccessTools.Field(typeof(HeroController), "preventCastByDialogueEndTimer");

        internal static void RegisterHk1Ui(BossChallengeUI ui)
        {
            if (ui != null && !_cachedChallengeUis.Contains(ui)) _cachedChallengeUis.Add(ui);
        }

        internal static void RegisterHk1Ui(BossDoorChallengeUI ui)
        {
            if (ui != null && !_cachedDoorUis.Contains(ui)) _cachedDoorUis.Add(ui);
        }

        internal static void RegisterHk1Ui(BossSummaryUI ui)
        {
            if (ui != null && !_cachedSummaryUis.Contains(ui)) _cachedSummaryUis.Add(ui);
        }

        /// <summary>
        /// Scene-scoped UI cache refresh (only walks the freshly loaded HK1 scene's roots instead of
        /// three global FindObjectsByType(Include) sweeps across every loaded object in the game).
        /// UIs spawned later still register themselves via RegisterHk1Ui.
        /// </summary>
        private static void RefreshCachedHk1Uis(Scene scene)
        {
            _cachedChallengeUis.RemoveAll(u => u == null);
            _cachedDoorUis.RemoveAll(u => u == null);
            _cachedSummaryUis.RemoveAll(u => u == null);
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (var ui in root.GetComponentsInChildren<BossChallengeUI>(true)) RegisterHk1Ui(ui);
                    foreach (var ui in root.GetComponentsInChildren<BossDoorChallengeUI>(true)) RegisterHk1Ui(ui);
                    foreach (var ui in root.GetComponentsInChildren<BossSummaryUI>(true)) RegisterHk1Ui(ui);
                }
            }
            catch { }
        }

        private static bool IsCanvasUiVisible(MonoBehaviour ui)
        {
            if (ui == null || !ui.isActiveAndEnabled) return false;
            var cg = ui.GetComponent<CanvasGroup>();
            return cg == null || cg.alpha > 0.05f || cg.interactable;
        }

        /// <summary>
        /// Zero-allocation check for whether ANY HK1 Godhome modal UI (BossChallengeUI, BossDoorChallengeUI,
        /// BossSummaryUI) is currently visible! Uses cached references (no per-frame FindObjectsByType lag!).
        /// </summary>
        public static bool IsAnyHk1ChallengeUiOpen()
        {
            try
            {
                for (int i = _cachedChallengeUis.Count - 1; i >= 0; i--)
                {
                    var ui = _cachedChallengeUis[i];
                    if (ui == null) { _cachedChallengeUis.RemoveAt(i); continue; }
                    if (IsCanvasUiVisible(ui)) return true;
                }
                for (int i = _cachedDoorUis.Count - 1; i >= 0; i--)
                {
                    var ui = _cachedDoorUis[i];
                    if (ui == null) { _cachedDoorUis.RemoveAt(i); continue; }
                    if (IsCanvasUiVisible(ui)) return true;
                }
                for (int i = _cachedSummaryUis.Count - 1; i >= 0; i--)
                {
                    var ui = _cachedSummaryUis[i];
                    if (ui == null) { _cachedSummaryUis.RemoveAt(i); continue; }
                    if (IsCanvasUiVisible(ui)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Fully restores Hornet's movement, attack, Silk skills, and Tools after a stalled HK1 gate transition
        /// (such as climbing GG_Atrium top1 -> GG_Atrium_Roof bot1, where transitionState can remain ENTERING_SCENE
        /// and block CanAttack / CanCast / CanUseTool even after movement returns!).
        /// </summary>
        public static void ForceUnlockHeroCombatAndInput(HeroController hero)
        {
            if (hero == null) return;
            try
            {
                // 1. Reset HeroTransitionState -> WAITING_TO_TRANSITION (required by CanAttack / CanCast / CanBind / CanUseTool!)
                try { HeroTransitionStateField?.SetValue(hero, GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION); } catch { }
                try { HeroPreventCastTimerField?.SetValue(hero, 0f); } catch { }
                try
                {
                    if (HeroInputBlockersField?.GetValue(hero) is System.Collections.ICollection col && col.Count > 0)
                    {
                        col.GetType().GetMethod("Clear")?.Invoke(col, null);
                    }
                }
                catch { }

                // 2. Clear stuck HeroControllerStates flags
                if (hero.cState != null)
                {
                    hero.cState.transitioning = false;
                    hero.cState.floating = false;
                    hero.cState.inWalkZone = false;
                    hero.cState.isInCutsceneMovement = false;
                    hero.cState.isTriggerEventsPaused = false;
                    hero.cState.preventBackDash = false;
                    hero.cState.preventDash = false;
                }

                // 3. Re-enable Silk abilities, pause, inventory & Tools
                var pd = PlayerData.instance;
                if (pd != null)
                {
                    pd.disableSilkAbilities = false;
                    pd.disablePause = false;
                    pd.disableInventory = false;
                    pd.disableSaveQuit = false;
                }
                try { ToolItemManager.SetActiveState(ToolsActiveStates.Active, true); } catch { }

                // 4. Restore gravity, animation, control & input cleanly
                try { hero.AffectedByGravity(true); } catch { }
                try { hero.TryRestoreGravity(); } catch { }
                try { hero.StartAnimationControl(); } catch { }
                try { hero.RegainControl(); } catch { }
                try { hero.EnterWithoutInput(false); } catch { }
                try { hero.AcceptInput(); } catch { }

                // 5. Ensure GameManager is in PLAYING state and not stuck in scene transition
                var gm = GameManager.instance;
                if (gm != null)
                {
                    if (gm.GameState == GlobalEnums.GameState.ENTERING_LEVEL)
                    {
                        try { gm.SetState(GlobalEnums.GameState.PLAYING); } catch { }
                    }
                    if (gm.IsInSceneTransition)
                    {
                        try { gm.FinishedEnteringScene(); } catch { }
                    }
                }
            }
            catch { }
        }

        private static bool _lockedForHk1Ui;

        /// <summary>
        /// 1. Locks Hornet completely stationary while any Pantheon/Boss Challenge UI is open, and releases cleanly on close.
        /// 2. Recovers Hornet's input & combat ONLY when genuinely stuck (e.g. falling off GG_Atrium
        ///    or climbing into GG_Atrium_Roof with stalled transitionState) — ZERO per-frame FindObjectsByType overhead!
        /// </summary>
        public static void UpdateInputWatch()
        {
            var gm = GameManager.instance;
            var hero = HeroController.instance;
            var pd = PlayerData.instance;

            if (!IsHk1GodhomeActive || !IsCurrentlyInHk1Scene() || gm == null || hero == null || pd == null)
            {
                _inputStuckSince = -1f;
                _lockedForHk1Ui = false;
                return;
            }

            // Keep Hornet completely immobilized while a Pantheon Door or Boss Statue UI is open!
            bool hk1UiOpen = IsAnyHk1ChallengeUiOpen();
            if (hk1UiOpen)
            {
                _inputStuckSince = -1f;
                if (!_lockedForHk1Ui)
                {
                    _lockedForHk1Ui = true;
                    try
                    {
                        hero.RelinquishControl();
                        hero.StopAnimationControl();
                        hero.ResetVelocity();
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        if (!hero.controlReqlinquished) hero.RelinquishControl();
                        hero.ResetVelocity();
                    }
                    catch { }
                }
                return;
            }
            else if (_lockedForHk1Ui)
            {
                _lockedForHk1Ui = false;
                try
                {
                    if (!gm.IsInSceneTransition && !pd.atBench)
                    {
                        hero.StartAnimationControl();
                        hero.RegainControl();
                        hero.EnterWithoutInput(false);
                        hero.AcceptInput();
                    }
                }
                catch { }
                return;
            }

            string curScene = gm.GetSceneNameString() ?? "";

            // Never run InputWatch inside GG_End_Sequence (ceremony handles its own input!)
            if (string.Equals(curScene, SceneEndSequence, StringComparison.OrdinalIgnoreCase))
            {
                _inputStuckSince = -1f;
                return;
            }

            // Never interrupt active scene transitions!
            if (gm.IsInSceneTransition)
            {
                _inputStuckSince = -1f;
                return;
            }

            bool menuOpen = UI.GodhomeUI.Instance != null && UI.GodhomeUI.Instance.IsMenuOpen;
            bool isRoof = string.Equals(curScene, SceneRoof, StringComparison.OrdinalIgnoreCase);
            bool stuckTransitionState = false;
            if (isRoof && HeroTransitionStateField != null)
            {
                try
                {
                    var ts = (GlobalEnums.HeroTransitionState)HeroTransitionStateField.GetValue(hero);
                    stuckTransitionState = ts != GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION;
                }
                catch { }
            }

            // NEVER trigger while Hornet is actively using movement/silk abilities (Silk Soar, Sprint,
            // Dash, Harpoon, Bind, Cast, Attack, Swimming, Wall-slide) which legitimately set controlReqlinquished!
            bool performingAbility = hero.cState != null &&
                (hero.cState.dashing || hero.cState.superDashing || hero.cState.isSprinting ||
                 hero.cState.isBinding || hero.cState.casting || hero.cState.attacking ||
                 hero.cState.swimming || hero.cState.wallSliding || hero.cState.bouncing ||
                 hero.cState.recoiling || hero.cState.floating);

            // Give GG_Atrium_Roof's bot1 shaft entry arc 1.8s to land cleanly on the upper ledge before watching!
            if (isRoof && Time.unscaledTime - _lastHk1SceneEnterTime < 1.8f)
            {
                _inputStuckSince = -1f;
                return;
            }

            bool stuck = gm.GameState == GlobalEnums.GameState.PLAYING &&
                         !gm.IsGamePaused() &&
                         !IsHk1EntryPosePending &&
                         hero.cState != null && !hero.cState.dead &&
                         !hero.cState.hazardDeath && !hero.cState.hazardRespawning &&
                         !performingAbility &&
                         !pd.atBench && !pd.isInventoryOpen && !menuOpen &&
                         InteractManager.BlockingInteractable == null &&
                         ((!hero.acceptingInput && !hero.controlReqlinquished) ||
                          (isRoof && (hero.enterWithoutInput || hero.cState.transitioning || stuckTransitionState)));

            if (!stuck)
            {
                _inputStuckSince = -1f;
                return;
            }

            if (_inputStuckSince < 0f)
            {
                _inputStuckSince = Time.unscaledTime;
                return;
            }

            if (Time.unscaledTime - _inputStuckSince >= 0.65f)
            {
                _inputStuckSince = -1f;
                ForceUnlockHeroCombatAndInput(hero);
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] InputWatch recovered stuck hero input & combat in '{gm.GetSceneNameString()}'.");
            }
        }

        /// <summary>
        /// Resolves Silksong's SFX AudioMixerGroup so original HK1 transition chimes and sounds
        /// always respect Silksong's Sound Effects and Master volume sliders!
        /// </summary>
        public static AudioMixerGroup GetSilksongSfxMixerGroup(bool acrossScenes)
        {
            try
            {
                var gm = GameManager.instance;
                if (gm == null) return null;

                AudioSource prefab = GlobalSettings.Audio.Default2DAudioSourcePrefab;
                AudioMixerGroup group = prefab != null ? prefab.outputAudioMixerGroup : null;
                AudioMixer actors = gm.actorSnapshotPaused != null ? gm.actorSnapshotPaused.audioMixer : null;

                if (acrossScenes && actors != null && group != null && group.audioMixer == actors)
                    group = actors.outputAudioMixerGroup;

                if (group != null) return group;

                var slider = gm.ui != null ? gm.ui.soundSlider : null;
                var soundMixer = slider != null ? SliderMasterMixerField?.GetValue(slider) as AudioMixer : null;
                if (soundMixer != null)
                {
                    var groups = soundMixer.FindMatchingGroups("Sound");
                    if (groups != null && groups.Length > 0) return groups[0];
                    groups = soundMixer.FindMatchingGroups("Master");
                    if (groups != null && groups.Length > 0) return groups[0];
                }
            }
            catch { }
            return null;
        }

        public static void OnEnteredHk1Scene(Scene scene)
        {
            if (!scene.IsValid() || !IsHk1Scene(scene.name)) return;
            _lastHk1SceneEnterTime = Time.unscaledTime;

            ClearSpaSetup();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                if (string.Equals(scene.name, SceneEndSequence, StringComparison.OrdinalIgnoreCase))
                {
                    ConfigureHk1EndSequenceScene(scene);
                    GodhomePlugin.Log.LogInfo($"[Godhome HK1] Configured authentic Hollow Knight '{SceneEndSequence}' in {sw.ElapsedMilliseconds}ms.");
                    return;
                }

                FixSceneLightingAndBlur(scene);
                long tLight = sw.ElapsedMilliseconds;
                FixDoorsAndInteractableLabels(scene);
                FixRespawnMarkersAndCages(scene);
                DisableHk1RespawnTriggersAndBenchCharmPrompt(scene);
                long tDoors = sw.ElapsedMilliseconds;

                if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(scene.name, SceneRoof, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(scene.name, SceneSpa, StringComparison.OrdinalIgnoreCase))
                {
                    Hk1HotSpring.Prepare(scene.GetRootGameObjects());
                }

                if (IsHk1BenchRoom(scene.name))
                {
                    CreateBenchSpawnGate(scene);
                }

                // Capture entry gate & return spot NOW (before ClearLastReturnSpot clears them),
                // but START the coroutine AFTER PrepareWorkshop clones any urgent return statue!
                string capturedGate = GameManager.instance != null ? (GameManager.instance.entryGateName ?? "") : "";
                string capturedReturnGate = LastReturnGate ?? "";
                bool capturedStatueDeath = LastReturnWasStatueDeath &&
                    string.Equals(scene.name, SceneWorkshop, StringComparison.OrdinalIgnoreCase);
                LastReturnWasStatueDeath = false;

                if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase))
                {
                    SpawnPantheon6DoorBesidePantheon4(scene);
                    KeepRoofShaftExit(scene);
                    SpawnChallengeForgeStatueInAtrium(scene);
                    ConfigureHk1LifebloodRoomVisuals(scene);
                }
                else if (string.Equals(scene.name, SceneBlueRoom, StringComparison.OrdinalIgnoreCase))
                {
                    ConfigureHk1LifebloodRoomVisuals(scene);
                }
                else if (string.Equals(scene.name, SceneRoof, StringComparison.OrdinalIgnoreCase))
                {
                    RaiseRoofShaftEntry(scene);
                    var roofRoots = scene.GetRootGameObjects();
                    Hk1RoofPlatform.Prepare(roofRoots);
                    Hk1RoofSpringWall.Prepare(roofRoots);
                }

                if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(scene.name, SceneRoof, StringComparison.OrdinalIgnoreCase))
                {
                    EnsureAllPantheonDoorReturnGatesAndMarkers(scene);
                }

                FixAllInteractiveFsmsInScene(scene);
                RefreshCachedHk1Uis(scene);
                long tFsm = sw.ElapsedMilliseconds;

                var mgr = GodhomeManager.Instance;
                if (string.Equals(scene.name, SceneWorkshop, StringComparison.OrdinalIgnoreCase))
                {
                    Hk1WorkshopStatues.PrepareWorkshop(scene);
                }
                else if (string.Equals(scene.name, SceneSpa, StringComparison.OrdinalIgnoreCase) && mgr != null)
                {
                    ConfigureHk1SpaExitAndController(scene, mgr);
                    PantheonLifebloodCocoon.ConfigureHk1SpaCocoon(scene, mgr.CurrentProgress);
                }
                if (GodhomePlugin.Instance != null)
                {
                    GodhomePlugin.Instance.StartCoroutine(ApplyHk1EntryPoseRoutine(scene, capturedGate, capturedReturnGate, capturedStatueDeath));
                }
                long tTotal = sw.ElapsedMilliseconds;

                // Do NOT snap ScreenFaderUtils.SetColour(Color.clear) here during sceneLoaded:
                // doing so while BeginSceneTransition is still running flashes the new room for 1 frame
                // before Silksong re-blacks it for EnterHero, causing a 1-second black flicker on every transition!
                GodhomePlugin.Log.LogInfo(
                    $"[Godhome HK1] Configured '{scene.name}' in {tTotal}ms (light={tLight}ms, doors={tDoors - tLight}ms, fsms={tFsm - tDoors}ms, room={tTotal - tFsm}ms).");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"OnEnteredHk1Scene warning ({scene.name}): {ex.Message}");
            }
        }

        /// <summary>
        /// Keeps GG_Atrium's top1 shaft exit open ONLY once Pantheon IV is cleared (Pantheon V / Roof unlocked!).
        /// On a fresh save (before beating Pantheon IV), both top1 and top2 remain locked/closed just like HK1!
        /// </summary>
        private sealed class ChallengeForgeInteractPrompt : MonoBehaviour
        {
            private bool _nearby;
            private GUIStyle _style;

            private void Update()
            {
                var hero = HeroController.instance;
                if (hero == null ||
                    UI.GodhomePauseMenu.IsAnyGodhomeScreenOpen ||
                    (Challenge.ChallengeBrowserUI.Instance != null && Challenge.ChallengeBrowserUI.Instance.IsOpen) ||
                    (Challenge.ChallengeArenaEditor.Instance != null && Challenge.ChallengeArenaEditor.Instance.IsEditing))
                {
                    _nearby = false;
                    return;
                }

                float dx = Mathf.Abs(hero.transform.position.x - transform.position.x);
                float dy = Mathf.Abs(hero.transform.position.y - (transform.position.y + 1.0f));
                _nearby = dx <= 1.8f && dy <= 3.0f;

                if (_nearby)
                {
                    var ia = InputHandler.Instance?.inputActions;
                    if (ia != null && ia.Up.WasPressed)
                    {
                        SetLastReturnSpot(SceneAtrium, AtriumArriveMarker);
                        UI.GodhomePauseMenu.OpenChallengesFromWorld();
                    }
                }
            }

            private void OnGUI()
            {
                if (!_nearby || GodhomePlugin.HideLegacyGuiHints) return;
                Camera cam = GameCameras.instance?.mainCamera ?? Camera.main;
                if (cam == null) return;
                Vector3 sp = cam.WorldToScreenPoint(transform.position + new Vector3(0f, 3.6f, 0f));
                if (sp.z <= 0f) return;

                if (_style == null)
                {
                    _style = new GUIStyle(GUI.skin.box)
                    {
                        fontSize = 13,
                        fontStyle = FontStyle.Bold,
                        alignment = TextAnchor.MiddleCenter
                    };
                    _style.normal.textColor = new Color(1f, 0.88f, 0.42f);
                }
                GUI.Box(new Rect(sp.x - 105f, Screen.height - sp.y - 16f, 210f, 28f), "CHALLENGE FORGE  [E / UP]", _style);
            }
        }

        private static void SpawnChallengeForgeStatueInAtrium(Scene scene)
        {
            if (!scene.IsValid()) return;
            try
            {
                if (GameObject.Find("Godhome_ChallengeForge_Statue") != null) return;
                var benchGo = GameObject.Find("RestBench");
                Vector3 benchPos = benchGo != null ? benchGo.transform.position : new Vector3(119f, 52.5f, 0f);
                Vector3 pos = benchPos + new Vector3(-4.2f, -0.6f, 0.12f);

                var go = new GameObject("Godhome_ChallengeForge_Statue");
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.position = pos;
                go.transform.localScale = new Vector3(0.82f, 0.82f, 1f);

                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = UI.GodhomeArt.TabletHallOfGodsSprite;
                sr.color = new Color(1.0f, 0.90f, 0.62f, 1f);
                sr.sortingOrder = -1;

                go.AddComponent<ChallengeForgeInteractPrompt>();
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] Spawned Challenge Forge statue in GG_Atrium at {pos}.");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"SpawnChallengeForgeStatueInAtrium warning: {ex.Message}");
            }
        }

        private static void KeepRoofShaftExit(Scene scene)
        {
            try
            {
                bool roofOpen = IsPantheon5Unlocked();
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (var tp in root.GetComponentsInChildren<TransitionPoint>(true))
                    {
                        if (tp == null) continue;
                        if (tp.name == "top1")
                        {
                            if (!roofOpen)
                            {
                                tp.gameObject.SetActive(false);
                                continue;
                            }
                            foreach (var d in tp.GetComponents<DeactivateAfterDelay>())
                            {
                                if (d != null)
                                {
                                    d.enabled = false;
                                    UnityEngine.Object.Destroy(d);
                                }
                            }
                            tp.gameObject.SetActive(true);
                        }
                        else if (tp.name == "top2")
                        {
                            tp.gameObject.SetActive(roofOpen);
                        }
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Raises GG_Atrium_Roof's bot1 shaft arrival offset onto the solid right ledge (7.5, 11.5)
        /// so Hornet lands cleanly on the roof platform instead of getting stuck floating in the shaft!
        /// </summary>
        private static void RaiseRoofShaftEntry(Scene scene)
        {
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (var tp in root.GetComponentsInChildren<TransitionPoint>(true))
                    {
                        if (tp == null || tp.name != "bot1") continue;
                        tp.alwaysEnterRight = true;
                        tp.alwaysEnterLeft = false;
                        tp.entryOffset = new Vector2(7.5f, 11.5f);
                        GodhomePlugin.Log.LogInfo("[Godhome HK1] Raised GG_Atrium_Roof bot1 entry offset onto roof ledge (7.5, 11.5).");
                    }
                }
            }
            catch { }
        }

        private static void EnsureAllPantheonDoorReturnGatesAndMarkers(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                foreach (var door in root.GetComponentsInChildren<BossSequenceDoor>(true))
                {
                    if (door == null || string.IsNullOrEmpty(door.name)) continue;
                    if (door.dreamReturnGate != null)
                    {
                        string expected = "door_dreamReturnGG_" + door.name;
                        if (door.dreamReturnGate.name != expected)
                            door.dreamReturnGate.name = expected;
                        var tp = door.dreamReturnGate.GetComponent<TransitionPoint>();
                        if (tp != null)
                        {
                            tp.SetIsInactive(true);
                            tp.customFade = false;
                            tp.customFadeFSM = null;
                            tp.additionalFadeFSM = null;
                            tp.sceneLoadVisualization = GameManager.SceneLoadVisualizations.Default;
                        }
                    }
                    AddDeathReturnMarker(scene, GetDeathReturnMarkerName(door.name), door.dreamReturnGate, door.transform);
                }
            }
        }

        private static void FixSceneLightingAndBlur(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                var sm = root.GetComponentInChildren<CustomSceneManager>(true);
                if (sm != null)
                {
                    BscOverrideColorField?.SetValue(sm, true);
                }
                // Lower HK1 BlurPlanes behind foreground so they don't blur Hornet and platforms!
                foreach (var bp in root.GetComponentsInChildren<BlurPlane>(true))
                {
                    if (bp == null) continue;
                    var mr = bp.GetComponent<MeshRenderer>();
                    if (mr != null) mr.sortingOrder = short.MinValue;
                }
                // Disable unported HK1 Dream Exit Warp in GG_Atrium
                if (string.Equals(root.name, "Dream Exit Warp", StringComparison.OrdinalIgnoreCase))
                {
                    root.SetActive(false);
                }
            }
            if (!string.Equals(scene.name, SceneWorkshop, StringComparison.OrdinalIgnoreCase))
            {
                try { CustomSceneManager.SetLighting(new Color(1.0f, 0.94f, 0.78f, 1f), 1.05f); } catch { }
            }
        }

        public static bool IsPantheon4Unlocked()
        {
            return PantheonCatalog.IsPantheonUnlocked("pantheon_4", GodhomeManager.Instance?.CurrentProgress);
        }

        public static bool IsPantheon5Unlocked()
        {
            return PantheonCatalog.IsPantheonUnlocked("pantheon_5", GodhomeManager.Instance?.CurrentProgress);
        }

        /// <summary>
        /// Immediately refreshes Pantheon IV cage, Pantheon V roof shaft exits, and BossSequenceDoors
        /// in the currently active HK1 scene (e.g. when toggling Developer Mode ON/OFF inside GG_Atrium!).
        /// </summary>
        public static void RefreshCurrentRoomPantheonLocks()
        {
            if (!IsHk1GodhomeActive) return;
            try
            {
                var scene = SceneManager.GetActiveScene();
                if (!scene.IsValid() || !scene.isLoaded || !IsHk1Scene(scene.name)) return;

                bool p4Open = IsPantheon4Unlocked();
                bool p5Open = IsPantheon5Unlocked();

                if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase))
                {
                    KeepRoofShaftExit(scene);
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root == null) continue;
                        foreach (var cage in root.GetComponentsInChildren<BossDoorCage>(true))
                        {
                            if (cage != null && cage.gameObject != null)
                                cage.gameObject.SetActive(!p4Open);
                        }
                        foreach (var tLock in root.GetComponentsInChildren<BossDoorTargetLock>(true))
                        {
                            if (tLock != null && tLock.gameObject != null && p5Open)
                                tLock.gameObject.SetActive(false);
                        }
                    }
                }

                if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(scene.name, SceneRoof, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root == null) continue;
                        foreach (var door in root.GetComponentsInChildren<BossSequenceDoor>(true))
                        {
                            if (door != null)
                                SetupHk1PantheonDoorOnStart(door);
                        }
                    }
                }

                GodhomePlugin.Log.LogInfo($"[Godhome HK1] Refreshed room pantheon locks in '{scene.name}' (P4={p4Open}, P5={p5Open}).");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"RefreshCurrentRoomPantheonLocks warning: {ex.Message}");
            }
        }

        public static bool IsLifebloodRoomUnlocked()
        {
            var prog = GodhomeManager.Instance?.CurrentProgress;
            return prog != null && PantheonLifebloodCocoon.CalculateCompletedBindingCount(prog) >= 8;
        }

        /// <summary>
        /// Syncs GG_Atrium's 'blue_vine_set' (Lifeblood vines around the Lifeblood Door) and
        /// GG_Blue_Room's 'gg_blue_core' to our real Silksong Pantheon binding completion count
        /// (DeactivateIfPlayerdataFalse reads raw PlayerData fields and bypasses GetBool!).
        /// </summary>
        private static void ConfigureHk1LifebloodRoomVisuals(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            try
            {
                var prog = GodhomeManager.Instance?.CurrentProgress;
                int marks = PantheonLifebloodCocoon.CalculateCompletedBindingCount(prog);
                int seeds = PantheonLifebloodCocoon.CalculateSeedCount(prog);
                bool open = seeds > 0;

                var roots = scene.GetRootGameObjects();
                if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase))
                {
                    var vines = roots.FirstOrDefault(r => r != null && string.Equals(r.name, "blue_vine_set", StringComparison.OrdinalIgnoreCase));
                    if (vines != null)
                    {
                        if (vines.TryGetComponent<DeactivateIfPlayerdataFalse>(out var gate))
                            gate.enabled = false;
                        vines.SetActive(open);
                    }
                }
                else if (string.Equals(scene.name, SceneBlueRoom, StringComparison.OrdinalIgnoreCase) && open)
                {
                    var core = roots.FirstOrDefault(r => r != null && string.Equals(r.name, "gg_blue_core", StringComparison.OrdinalIgnoreCase));
                    if (core != null)
                        core.SetActive(false);
                }

                GodhomePlugin.Log.LogInfo(
                    $"[Godhome HK1 Lifeblood] Synced '{scene.name}': CompletedBindings={marks}, Seeds={seeds}, DoorUnlocked={open}.");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ConfigureHk1LifebloodRoomVisuals warning: {ex.Message}");
            }
        }

        public static bool IsRadianceHallUnlocked()
        {
            // Lost Lace's Radiance chamber door is ALWAYS open with zero opening animation!
            return true;
        }

        private static void FixRespawnMarkersAndCages(Scene scene)
        {
            bool p4Open = IsPantheon4Unlocked();

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;

                // HK1 RespawnMarkers lack Silksong's serialized OverrideFloat/OverrideMapZone -> initialize to prevent NRE!
                foreach (var m in root.GetComponentsInChildren<RespawnMarker>(true))
                {
                    if (m == null) continue;
                    if (m.customFadeDuration == null) m.customFadeDuration = new TeamCherry.SharedUtils.OverrideFloat();
                    if (m.overrideMapZone == null) m.overrideMapZone = new OverrideMapZone();
                }

                // Pantheon IV bone cage stays locked until Pantheons I-III are cleared!
                foreach (var cage in root.GetComponentsInChildren<BossDoorCage>(true))
                {
                    if (cage != null && cage.gameObject != null && p4Open)
                        cage.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// Creates a runtime TransitionPoint ("Godhome_BenchSpawn") right on top of this HK1 Godhome room's
        /// RestBench (GG_Atrium -> RestBench, GG_Workshop / GG_Atrium_Roof -> RestBench (1)) so spawning into
        /// whichever of the 3 benches the player last sat on lands cleanly right at that bench!
        /// </summary>
        private static void CreateBenchSpawnGate(Scene scene)
        {
            try
            {
                string wantBench = string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase)
                    ? "RestBench"
                    : "RestBench (1)";
                Transform benchTf = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (var m in root.GetComponentsInChildren<RespawnMarker>(true))
                    {
                        if (m != null && (string.Equals(m.name, wantBench, StringComparison.OrdinalIgnoreCase) ||
                                          m.name.StartsWith("RestBench", StringComparison.OrdinalIgnoreCase)))
                        {
                            benchTf = m.transform;
                            if (string.Equals(m.name, wantBench, StringComparison.OrdinalIgnoreCase)) break;
                        }
                    }
                    if (benchTf != null && string.Equals(benchTf.name, wantBench, StringComparison.OrdinalIgnoreCase)) break;
                }
                if (benchTf == null) return;

                var existing = GameObject.Find(AtriumArriveMarker);
                if (existing != null && existing.scene == scene) return;

                var go = new GameObject(AtriumArriveMarker);
                go.SetActive(false);
                SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.position = benchTf.position + new Vector3(0f, 0.8f, 0f);

                var tp = go.AddComponent<TransitionPoint>();
                tp.isADoor = true;
                tp.isInactive = true;
                tp.dontWalkOutOfDoor = true;
                tp.alwaysEnterRight = true;
                tp.alwaysEnterLeft = false;
                tp.targetScene = "";
                tp.entryPoint = "";

                var hrmGo = new GameObject("HazardRespawnMarker");
                hrmGo.transform.SetParent(go.transform, false);
                hrmGo.transform.localPosition = Vector3.zero;
                tp.respawnMarker = hrmGo.AddComponent<HazardRespawnMarker>();

                go.SetActive(true);

                // Also place a Silksong RespawnMarker right at the Atrium Bench for death-respawn fallback!
                AddDeathReturnMarker(scene, AtriumBenchDeathMarker, go, benchTf);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"CreateAtriumBenchSpawnGate warning: {ex.Message}");
            }
        }

        public static bool IsHk1EntryPosePending { get; private set; }

        /// <summary>
        /// Seats Hornet directly ON the HK1 RestBench when spawning at Godhome_BenchSpawn
        /// (Atrium / Roof / Workshop bench) using Silksong's native Bench Control RESPAWN event.
        /// On Hall of Gods statue boss DEATH returns in GG_Workshop, Hornet collapses ("Prostrate")
        /// in front of the statue and stays asleep until the player presses a key/button ("Wake Up Ground").
        /// </summary>
        private static IEnumerator ApplyHk1EntryPoseRoutine(Scene scene, string initialGate, string initialReturnGate, bool isStatueDeathReturn)
        {
            if (!scene.IsValid() || !IsHk1Scene(scene.name)) yield break;

            bool likelyBench = string.Equals(initialGate, AtriumArriveMarker, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(initialGate, AtriumBenchDeathMarker, StringComparison.OrdinalIgnoreCase);
            bool likelyStatueDeath = isStatueDeathReturn &&
                                     string.Equals(scene.name, SceneWorkshop, StringComparison.OrdinalIgnoreCase);
            if (likelyBench || likelyStatueDeath)
                IsHk1EntryPosePending = true;

            void DisableAllReturnFromBossFsms()
            {
                try
                {
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root == null) continue;
                        foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(true))
                        {
                            if (fsm != null && string.Equals(fsm.FsmName, "Return from boss", StringComparison.OrdinalIgnoreCase))
                                fsm.enabled = false;
                        }
                    }
                }
                catch { }
            }

            if (likelyStatueDeath)
            {
                // Disable ALL "Return from boss" PlayMakerFSMs immediately so HK1's FSM / Hk1StatueReturnReadyAction
                // can NEVER call RegainControl() behind our back (even on cloned upper-floor statues)!
                DisableAllReturnFromBossFsms();
            }

            // Keep the native doorway entry for positioning, but never render
            // the walk-out pose on a statue defeat. Release in the same frame
            // that installs Prostrate, including interrupted transitions.
            Renderer hiddenEntry = null;
            try
            {
                float waited = 0f;
                while (waited < 2.5f)
                {
                    if (likelyStatueDeath && hiddenEntry == null && HeroController.instance != null)
                    {
                        var renderer = HeroController.instance.GetComponent<Renderer>();
                        if (renderer != null && !renderer.forceRenderingOff)
                        {
                            hiddenEntry = renderer;
                            hiddenEntry.forceRenderingOff = true;
                        }
                    }
                    yield return null;
                    waited += Time.unscaledDeltaTime;
                    if (!scene.IsValid() || !scene.isLoaded)
                    {
                        IsHk1EntryPosePending = false;
                        yield break;
                    }
                    var gmLoop = GameManager.instance;
                    var hLoop = HeroController.instance;
                    if (gmLoop != null && !gmLoop.IsInSceneTransition && hLoop != null &&
                        (hLoop.cState == null || !hLoop.cState.transitioning))
                        break;
                }
            }
            finally { if (hiddenEntry != null) hiddenEntry.forceRenderingOff = false; }

            var gm = GameManager.instance;
            string liveGate = gm != null ? (gm.entryGateName ?? "") : "";
            string gate = !string.IsNullOrEmpty(liveGate) ? liveGate : initialGate;

            bool isBenchSpawn = string.Equals(gate, AtriumArriveMarker, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(gate, AtriumBenchDeathMarker, StringComparison.OrdinalIgnoreCase);

            if (likelyStatueDeath)
            {
                IsHk1EntryPosePending = true;
                DisableAllReturnFromBossFsms();

                var heroD = HeroController.instance;
                if (heroD == null || !scene.IsValid() || !scene.isLoaded)
                {
                    IsHk1EntryPosePending = false;
                    yield break;
                }

                HeroAnimationController animCtrl = null;
                tk2dSpriteAnimator tkAnim = null;
                BoxCollider2D colD = null;
                Rigidbody2D rbD = null;
                Vector3 exactSpot = heroD.transform.position;
                bool startedSleep = false;

                try
                {
                    // Restore physics & clear cState.dead BEFORE calling RelinquishControl()
                    // (HeroController.RelinquishControl() early-returns if cState.dead == true!)
                    if (heroD.cState != null)
                    {
                        heroD.cState.dead = false;
                        heroD.cState.hazardDeath = false;
                        heroD.cState.hazardRespawning = false;
                        heroD.cState.swimming = false;
                        heroD.cState.transitioning = false;
                        heroD.cState.jumping = false;
                        heroD.cState.dashing = false;
                    }

                    // Locate the exact door_dreamReturnGG_* gate for this statue and snap cleanly onto the floor surface!
                    string targetGate = !string.IsNullOrEmpty(gate) && gate.StartsWith("door_dreamReturnGG_", StringComparison.OrdinalIgnoreCase)
                        ? gate
                        : initialReturnGate;
                    Transform gateTf = null;
                    if (!string.IsNullOrEmpty(targetGate))
                    {
                        foreach (var root in scene.GetRootGameObjects())
                        {
                            if (root == null) continue;
                            foreach (var tf in root.GetComponentsInChildren<Transform>(true))
                            {
                                if (tf != null && string.Equals(tf.name, targetGate, StringComparison.OrdinalIgnoreCase))
                                {
                                    gateTf = tf;
                                    break;
                                }
                            }
                            if (gateTf != null) break;
                        }
                    }

                    colD = heroD.GetComponent<BoxCollider2D>();
                    if (colD != null)
                    {
                        colD.enabled = true;
                        colD.isTrigger = false;
                    }

                    Vector3 basePos = gateTf != null ? gateTf.position : heroD.transform.position;
                    int terrainMask = LayerMask.GetMask("Terrain");
                    RaycastHit2D hit = terrainMask != 0
                        ? Physics2D.Raycast(new Vector2(basePos.x, basePos.y + 3.0f), Vector2.down, 8.0f, terrainMask)
                        : default;
                    if (hit.collider != null)
                    {
                        float footOffset = colD != null ? (colD.size.y * 0.5f - colD.offset.y) : 0.95f;
                        exactSpot = new Vector3(basePos.x, hit.point.y + footOffset + 0.02f, 0.004f);
                    }
                    else
                    {
                        exactSpot = new Vector3(basePos.x, basePos.y, 0.004f);
                    }
                    heroD.transform.position = exactSpot;

                    // Keep Rigidbody2D Kinematic & gravity off while collapsed / waking up so jumping or falling is impossible!
                    rbD = heroD.GetComponent<Rigidbody2D>();
                    if (rbD != null)
                    {
                        rbD.simulated = true;
                        rbD.bodyType = RigidbodyType2D.Kinematic;
                        rbD.linearVelocity = Vector2.zero;
                    }
                    heroD.AffectedByGravity(false);

                    // Ensure Hornet is visible (HeroController.Die() disables MeshRenderer!) & camera frames her cleanly!
                    heroD.EnableRenderer();
                    var camCtrl = GameCameras.instance?.cameraController;
                    if (camCtrl != null)
                    {
                        camCtrl.SetMode(CameraController.CameraMode.FOLLOWING);
                        camCtrl.PositionToHeroInstant(false);
                    }

                    heroD.RelinquishControl();
                    heroD.IgnoreInput();
                    heroD.StopAnimationControl();
                    HeroCancelJumpMethod?.Invoke(heroD, null);
                    HeroResetInputMethod?.Invoke(heroD, null);

                    animCtrl = heroD.GetComponent<HeroAnimationController>();
                    tkAnim = heroD.GetComponent<tk2dSpriteAnimator>();
                    if (animCtrl != null)
                    {
                        animCtrl.PlayClipForced("Prostrate");
                        startedSleep = true;
                    }
                }
                catch
                {
                    startedSleep = false;
                }

                if (!startedSleep)
                {
                    try
                    {
                        if (HeroController.instance != null)
                        {
                            var hFail = HeroController.instance;
                            if (rbD != null)
                            {
                                rbD.simulated = true;
                                rbD.bodyType = RigidbodyType2D.Dynamic;
                                rbD.constraints = RigidbodyConstraints2D.FreezeRotation;
                                rbD.linearVelocity = Vector2.zero;
                            }
                            hFail.AffectedByGravity(true);
                            hFail.ResetGravity();
                            hFail.EnableRenderer();
                            hFail.RegainControl();
                            hFail.AcceptInput();
                            hFail.StartAnimationControl();
                        }
                    }
                    catch { }
                    IsHk1EntryPosePending = false;
                    yield break;
                }

                void EnforceCollapsedLock()
                {
                    var h = HeroController.instance;
                    if (h == null) return;
                    if (h.cState != null)
                    {
                        h.cState.dead = false;
                        h.cState.jumping = false;
                        h.cState.dashing = false;
                    }
                    if (!h.controlReqlinquished) h.RelinquishControl();
                    if (h.acceptingInput) h.IgnoreInput();
                    h.StopAnimationControl();
                    try { HeroCancelJumpMethod?.Invoke(h, null); } catch { }
                    try { HeroResetInputMethod?.Invoke(h, null); } catch { }
                    if (rbD == null) rbD = h.GetComponent<Rigidbody2D>();
                    if (rbD != null)
                    {
                        if (rbD.bodyType != RigidbodyType2D.Kinematic) rbD.bodyType = RigidbodyType2D.Kinematic;
                        rbD.linearVelocity = Vector2.zero;
                    }
                    h.transform.position = exactSpot;
                }

                // Wait until screen fade-in is clear (max 1.8s)
                float fadeWait = 0f;
                while (fadeWait < 1.8f)
                {
                    if (!scene.IsValid() || !scene.isLoaded)
                    {
                        IsHk1EntryPosePending = false;
                        yield break;
                    }
                    EnforceCollapsedLock();
                    if (tkAnim != null && animCtrl != null && tkAnim.CurrentClip?.name != "Prostrate")
                        animCtrl.PlayClipForced("Prostrate");
                    bool screenClear = false;
                    try { screenClear = ScreenFaderUtils.GetColour().a < 0.08f; }
                    catch { screenClear = fadeWait >= 0.5f; }
                    if (screenClear && fadeWait >= 0.2f)
                        break;
                    yield return null;
                    fadeWait += Time.unscaledDeltaTime;
                }

                // Brief 0.25s settle so keys still held from the boss fight don't wake Hornet instantly
                float settle = 0f;
                while (settle < 0.25f)
                {
                    if (!scene.IsValid() || !scene.isLoaded)
                    {
                        IsHk1EntryPosePending = false;
                        yield break;
                    }
                    EnforceCollapsedLock();
                    if (tkAnim != null && animCtrl != null &&
                        (tkAnim.CurrentClip == null || !string.Equals(tkAnim.CurrentClip.name, "Prostrate", StringComparison.Ordinal)))
                    {
                        animCtrl.PlayClipForced("Prostrate");
                    }
                    yield return null;
                    settle += Time.unscaledDeltaTime;
                }

                GodhomePlugin.Log.LogInfo("[Godhome HK1] Hornet collapsed ('Prostrate') in front of statue after defeat — press any movement/action key to wake up.");

                // Stay collapsed until the player presses a gameplay input (Escape intentionally excluded so pause still works!)
                bool woke = false;
                while (!woke)
                {
                    if (!scene.IsValid() || !scene.isLoaded || HeroController.instance == null)
                    {
                        IsHk1EntryPosePending = false;
                        yield break;
                    }

                    EnforceCollapsedLock();
                    if (tkAnim != null && animCtrl != null &&
                        (tkAnim.CurrentClip == null || !string.Equals(tkAnim.CurrentClip.name, "Prostrate", StringComparison.Ordinal)))
                    {
                        animCtrl.PlayClipForced("Prostrate");
                    }

                    var gmCur = GameManager.instance;
                    bool blocked = gmCur == null || gmCur.IsGamePaused() ||
                                   IsAnyHk1ChallengeUiOpen() ||
                                   (UI.GodhomeUI.Instance != null && UI.GodhomeUI.Instance.IsMenuOpen) ||
                                   UI.GodhomePauseMenu.IsAnyGodhomeScreenOpen;

                    if (!blocked)
                    {
                        bool pressed = false;
                        try
                        {
                            var ia = InputHandler.Instance?.inputActions;
                            if (ia != null)
                            {
                                pressed = ia.Jump.WasPressed || ia.Attack.WasPressed || ia.Dash.WasPressed ||
                                          ia.Cast.WasPressed || ia.QuickCast.WasPressed ||
                                          ia.Left.WasPressed || ia.Right.WasPressed ||
                                          ia.Up.WasPressed || ia.Down.WasPressed ||
                                          ia.MoveVector.WasPressed;
                            }
                        }
                        catch { }

                        if (!pressed)
                        {
                            pressed = Input.GetKeyDown(KeyCode.Space) ||
                                      Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.A) ||
                                      Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.D) ||
                                      Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.DownArrow) ||
                                      Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.RightArrow) ||
                                      Input.GetKeyDown(KeyCode.Z) || Input.GetKeyDown(KeyCode.X) || Input.GetKeyDown(KeyCode.C);
                        }

                        if (pressed)
                            woke = true;
                    }

                    if (!woke)
                        yield return null;
                }

                // Play Silksong's native "Wake Up Ground" animation reliably!
                float wakeDur = 0.9f;
                tk2dSpriteAnimationClip wakeClip = null;
                try
                {
                    if (HeroController.instance != null && scene.IsValid() && scene.isLoaded)
                    {
                        if (animCtrl == null)
                            animCtrl = HeroController.instance.GetComponent<HeroAnimationController>();
                        if (tkAnim == null)
                            tkAnim = HeroController.instance.GetComponent<tk2dSpriteAnimator>();

                        if (GameManager.instance == null || !GameManager.instance.IsGamePaused())
                        {
                            if (Mathf.Approximately(Time.timeScale, 0f))
                                Time.timeScale = 1f;
                        }

                        if (tkAnim != null)
                        {
                            tkAnim.enabled = true;
                            tkAnim.Paused = false;
                            tkAnim.Resume();
                        }

                        // Call PlayClipForced first so HeroAnimationController hooks AnimationEventTriggered
                        // for Silksong's native wakeUpGround1/wakeUpGround2 audio events!
                        try
                        {
                            animCtrl?.PlayClipForced("Wake Up Ground");
                        }
                        catch { }

                        wakeClip = tkAnim != null ? tkAnim.CurrentClip : null;
                        if (tkAnim != null &&
                            (wakeClip == null ||
                             !string.Equals(wakeClip.name, "Wake Up Ground", StringComparison.Ordinal) ||
                             !tkAnim.Playing))
                        {
                            wakeClip = tkAnim.GetClipByName("Wake Up Ground");
                            if (wakeClip != null)
                            {
                                tkAnim.PlayFromFrame(wakeClip, 0);
                            }
                        }

                        float d = 0f;
                        if (wakeClip != null && wakeClip.Duration > 0.1f)
                        {
                            d = wakeClip.Duration;
                        }
                        else if (animCtrl != null)
                        {
                            try { d = animCtrl.GetClipDuration("Wake Up Ground"); } catch { }
                        }
                        if (d > 0.1f)
                        {
                            wakeDur = Mathf.Clamp(d, 0.5f, 3.0f);
                        }

                        GodhomePlugin.Log.LogInfo(
                            $"[Godhome HK1] Playing 'Wake Up Ground' (clip='{wakeClip?.name ?? "null"}', frames={wakeClip?.frames?.Length ?? 0}, dur={wakeDur:F2}s, playing={tkAnim?.Playing}, paused={tkAnim?.Paused}).");
                    }
                }
                catch { }

                float wakeElapsed = 0f;
                while (wakeElapsed < wakeDur)
                {
                    if (!scene.IsValid() || !scene.isLoaded || HeroController.instance == null)
                    {
                        IsHk1EntryPosePending = false;
                        yield break;
                    }
                    EnforceCollapsedLock();
                    bool isPausedNow = GameManager.instance != null && GameManager.instance.IsGamePaused();
                    if (!isPausedNow)
                    {
                        if (tkAnim != null && tkAnim.Paused)
                            tkAnim.Resume();
                        if (wakeElapsed >= 0.25f && wakeClip != null && tkAnim != null && !tkAnim.IsPlaying(wakeClip))
                            break;
                        wakeElapsed += Time.deltaTime;
                    }
                    yield return null;
                }

                try
                {
                    var hEnd = HeroController.instance;
                    if (hEnd != null && scene.IsValid() && scene.isLoaded)
                    {
                        if (rbD != null)
                        {
                            rbD.simulated = true;
                            rbD.bodyType = RigidbodyType2D.Dynamic;
                            rbD.constraints = RigidbodyConstraints2D.FreezeRotation;
                            rbD.linearVelocity = Vector2.zero;
                        }
                        if (colD != null)
                        {
                            colD.enabled = true;
                            colD.isTrigger = false;
                        }
                        hEnd.AffectedByGravity(true);
                        hEnd.ResetGravity();
                        try { HeroCancelJumpMethod?.Invoke(hEnd, null); } catch { }
                        try { HeroResetInputMethod?.Invoke(hEnd, null); } catch { }
                        hEnd.EnableRenderer();
                        hEnd.RegainControl();
                        hEnd.AcceptInput();
                        hEnd.StartAnimationControl();
                    }
                }
                catch { }

                IsHk1EntryPosePending = false;
                yield break;
            }

            if (!isBenchSpawn || !IsHk1BenchRoom(scene.name))
            {
                // Pantheon Door / Statue victory return: ensure camera frames Hornet cleanly & screen is faded in
                if (!string.IsNullOrEmpty(gate) && gate.StartsWith("door_dreamReturnGG_", StringComparison.OrdinalIgnoreCase))
                {
                    try { GameManager.instance?.ForceCurrentSceneIsMemory(false); } catch { }
                    try
                    {
                        var hRet = HeroController.instance;
                        if (hRet != null)
                        {
                            hRet.EnableRenderer();
                            var cc = GameCameras.instance?.cameraController;
                            if (cc != null)
                            {
                                cc.SetMode(CameraController.CameraMode.FOLLOWING);
                                cc.PositionToHeroInstant(false);
                            }
                        }
                    }
                    catch { }
                    GodhomeManager.EnsureScreenFadedIn(forceImmediateIfStuck: false, minAlpha: 0.45f);
                    yield return new WaitForSecondsRealtime(0.45f);
                    GodhomeManager.EnsureScreenFadedIn(forceImmediateIfStuck: false, minAlpha: 0.45f);
                }
                IsHk1EntryPosePending = false;
                yield break;
            }

            IsHk1EntryPosePending = true;

            // Brief settle so EnterScene finishes positioning Hornet
            yield return new WaitForSeconds(0.12f);

            var hero = HeroController.instance;
            if (hero == null || !scene.IsValid() || !scene.isLoaded)
            {
                IsHk1EntryPosePending = false;
                yield break;
            }

            try
            {
                string wantBench = string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase)
                    ? "RestBench"
                    : "RestBench (1)";
                PlayMakerFSM benchFsm = null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(true))
                    {
                        if (fsm == null || !string.Equals(fsm.FsmName, "Bench Control", StringComparison.OrdinalIgnoreCase))
                            continue;
                        benchFsm = fsm;
                        if (string.Equals(fsm.gameObject.name, wantBench, StringComparison.OrdinalIgnoreCase))
                            break;
                    }
                    if (benchFsm != null && string.Equals(benchFsm.gameObject.name, wantBench, StringComparison.OrdinalIgnoreCase))
                        break;
                }

                if (benchFsm != null && benchFsm.Fsm != null && benchFsm.Fsm.Initialized)
                {
                    // Use Silksong's EXACT native Respawn() bench-seating sequence:
                    // position = bench + Adjust Vector, RespawnResting = true, SendEvent("RESPAWN")!
                    Vector3 adjust = new Vector3(0f, 0.5f, 0f);
                    var adjVar = benchFsm.FsmVariables?.FindFsmVector3("Adjust Vector");
                    if (adjVar != null && adjVar.Value != Vector3.zero)
                        adjust = adjVar.Value;

                    Vector3 seatPos = benchFsm.transform.position + adjust;
                    hero.transform.position = new Vector3(seatPos.x, seatPos.y, hero.transform.position.z);
                    var rb = hero.GetComponent<Rigidbody2D>();
                    if (rb != null) rb.linearVelocity = Vector2.zero;

                    if (PlayerData.instance != null) PlayerData.instance.atBench = true;
                    var rrVar = benchFsm.FsmVariables?.FindFsmBool("RespawnResting");
                    if (rrVar != null) rrVar.Value = true;

                    benchFsm.SendEvent("RESPAWN");
                    GodhomePlugin.Log.LogInfo($"[Godhome HK1] Seated Hornet ON '{benchFsm.gameObject.name}' via native RESPAWN (adjust={adjust}).");
                }
            }
            catch { }
            // Hide any leftover "Sit" PromptMarker that appeared on the bench trigger before RESPAWN seated Hornet,
            // and keep IsHk1EntryPosePending true briefly so GodhomeManager.OnSceneLoaded won't race!
            for (int pf = 0; pf < 4; pf++)
            {
                try
                {
                    foreach (var pm in UnityEngine.Object.FindObjectsByType<PromptMarker>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (pm != null) pm.Hide();
                    }
                }
                catch { }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.35f);
            IsHk1EntryPosePending = false;
        }

        /// <summary>
        /// Spawns a 100% authentic Hollow Knight Pantheon VI (Sea of Sorrow) door beside Pantheon IV in GG_Atrium
        /// by cloning GG_Challenge_Door (1) with ALL PlayMaker FsmVariables & child references faithfully
        /// remapped onto the clone (so Hornet walks to the side, looks up, opens BossDoorChallengeUI with
        /// animated ESC close, and walks out of the door after fights — 100% identical to Pantheons I–IV!).
        /// </summary>
        private static void SpawnPantheon6DoorBesidePantheon4(Scene scene)
        {
            try
            {
                var allDoors = scene.GetRootGameObjects()
                    .SelectMany(r => r != null ? r.GetComponentsInChildren<BossSequenceDoor>(true) : Array.Empty<BossSequenceDoor>())
                    .ToList();

                if (allDoors.Any(d => d != null && d.name == Pantheon6DoorName))
                    return;

                var door4 = allDoors.FirstOrDefault(d => d != null && d.name == "GG_Challenge_Door (4)");
                var templateDoor = allDoors.FirstOrDefault(d => d != null && d.name == "GG_Challenge_Door (1)") ?? door4;
                if (door4 == null || templateDoor == null) return;

                Vector3 p6Pos = door4.transform.position + new Vector3(9.5f, 0f, 0f);
                bool wasActive = templateDoor.gameObject.activeSelf;
                templateDoor.gameObject.SetActive(false);
                BossSequenceDoor clone;
                try
                {
                    clone = UnityEngine.Object.Instantiate(templateDoor, p6Pos, Quaternion.identity);
                    if (clone.gameObject.scene != scene)
                        SceneManager.MoveGameObjectToScene(clone.gameObject, scene);
                    clone.name = Pantheon6DoorName;
                    clone.transform.SetParent(door4.transform.parent, true);
                    clone.transform.position = p6Pos;
                    clone.transform.localScale = templateDoor.transform.localScale;
                }
                finally
                {
                    templateDoor.gameObject.SetActive(wasActive);
                }

                if (clone.dreamReturnGate != null)
                {
                    clone.dreamReturnGate.name = "door_dreamReturnGG_" + Pantheon6DoorName;
                    var tp = clone.dreamReturnGate.GetComponent<TransitionPoint>();
                    if (tp != null)
                    {
                        tp.SetIsInactive(true);
                        tp.customFade = false;
                        tp.customFadeFSM = null;
                        tp.additionalFadeFSM = null;
                        tp.sceneLoadVisualization = GameManager.SceneLoadVisualizations.Default;
                    }
                }

                clone.gameObject.SetActive(true);
                SetupHk1PantheonDoorOnStart(clone);

                // Same proven path used for the cloned Hall of Gods statues: copy per-object "Prompt Name" from the twin FSM
                // and bridge HK1 CanTalk / ShowPromptMarker actions right away (works if the FSM is already Initialized)...
                FixAllFsmsUnderObject(clone.gameObject, templateDoor.gameObject);

                // ...and ALSO re-bridge + restart a few frames later, once PlayMaker has really Initialized/Started the clone's FSMs.
                // FixSingleHk1Fsm() silently skips FSMs that are not Initialized yet, which would leave HK1's original broken
                // ShowPromptMarker (blank icon) and HeroController.CanTalk (never true -> no interaction) on the clone!
                if (GodhomePlugin.Instance != null)
                    GodhomePlugin.Instance.StartCoroutine(FinalizePantheon6DoorRoutine(clone, templateDoor));

                GodhomePlugin.Log.LogInfo($"[Godhome HK1] Spawned native HK1 Pantheon VI (Sea of Sorrow) door at {p6Pos} (cloned from '{templateDoor.name}').");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"SpawnPantheon6DoorBesidePantheon4 warning: {ex.Message}");
            }
        }

        private static IEnumerator FinalizePantheon6DoorRoutine(BossSequenceDoor clone, BossSequenceDoor templateDoor)
        {
            // Let PlayMakerFSM.Awake/Start run on the clone first
            for (int i = 0; i < 5; i++) yield return null;
            if (clone == null) yield break;

            int rebridged = 0, restarted = 0, notInit = 0;
            foreach (var pm in clone.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (pm == null) continue;
                try
                {
                    if (pm.Fsm == null || !pm.Fsm.Initialized) { notInit++; continue; }

                    // Copy HK1's per-object Prompt Name (InitTemplate may have wiped it on the runtime clone)
                    PlayMakerFSM twin = null;
                    if (templateDoor != null)
                    {
                        foreach (var t in templateDoor.GetComponentsInChildren<PlayMakerFSM>(true))
                        {
                            if (t != null && t.FsmName == pm.FsmName && t.name == pm.name) { twin = t; break; }
                        }
                    }
                    var want = twin?.FsmVariables?.FindFsmString("Prompt Name");
                    var have = pm.FsmVariables?.FindFsmString("Prompt Name");
                    if (want != null && have != null && !string.IsNullOrEmpty(want.Value))
                        have.Value = want.Value;

                    // Force a fresh walk of every action so unbridged HK1 actions get replaced
                    _processedFsmIds.Remove(pm.GetInstanceID());
                    if (FixSingleHk1Fsm(pm)) rebridged++;

                    // Restart interactive FSMs so freshly bridged actions are the ones actually running
                    bool isReturn = string.Equals(pm.FsmName, "Return from boss", StringComparison.OrdinalIgnoreCase);
                    if (!isReturn && pm.enabled && pm.gameObject.activeInHierarchy &&
                        !string.IsNullOrEmpty(pm.Fsm.StartState))
                    {
                        pm.SetState(pm.Fsm.StartState);
                        restarted++;
                    }
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"FinalizePantheon6Door '{pm.FsmName}' warning: {ex.Message}");
                }
            }

            GodhomePlugin.Log.LogInfo($"[Godhome HK1] Pantheon VI door finalized: rebridged={rebridged}, restarted={restarted}, notInitialized={notInit}.");
        }

        private static BossSequence _runtimeEndSequenceAsset;
        private static readonly FieldInfo BscCurrentDataField =
            AccessTools.Field(typeof(BossSequenceController), "currentData");
        private static readonly FieldInfo BscCurrentSequenceField =
            AccessTools.Field(typeof(BossSequenceController), "currentSequence");
        private static readonly FieldInfo BscWasCompletedField =
            AccessTools.Field(typeof(BossSequenceController), "<WasCompleted>k__BackingField");

        /// <summary>
        /// Populates Silksong's native BossSequenceController static state with our completed Pantheon's
        /// exact bindings, hitless status, clear time, and previous completion so the 100% authentic original
        /// Hollow Knight 'GG_End_Sequence' scene plays its full animation, chimes, binding seals, radiant core,
        /// and fanfare natively!
        /// </summary>
        public static bool PrepareEndSequenceBeforeLoad(
            PantheonEntry pantheon,
            PantheonBindings bindings,
            float totalTime,
            bool hitless,
            PantheonRecord prevSnapshot)
        {
            if (!IsHk1GodhomeActive || TryLocateScene(SceneEndSequence) == null) return false;
            try
            {
                if (_runtimeEndSequenceAsset == null)
                {
                    _runtimeEndSequenceAsset = ScriptableObject.CreateInstance<BossSequence>();
                    _runtimeEndSequenceAsset.name = "Godhome_Silksong_PantheonSequence";
                    _runtimeEndSequenceAsset.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }

                BossSequenceController.ChallengeBindings hkBindings = BossSequenceController.ChallengeBindings.None;
                if (bindings.HasFlag(PantheonBindings.Needle)) hkBindings |= BossSequenceController.ChallengeBindings.Nail;
                if (bindings.HasFlag(PantheonBindings.Mask)) hkBindings |= BossSequenceController.ChallengeBindings.Shell;
                if (bindings.HasFlag(PantheonBindings.Tools)) hkBindings |= BossSequenceController.ChallengeBindings.Charms;
                if (bindings.HasFlag(PantheonBindings.Silk)) hkBindings |= BossSequenceController.ChallengeBindings.Soul;

                // Always pass Completion.None as previousCompletion so Hollow Knight's GG_End_Sequence
                // plays the FULL iconic animation (Appear -> sequential Binding flash bursts -> All Bindings
                // golden transformation -> Core explosion & particles -> Timer fade-in) on every victory!
                var data = new BossSequenceController.BossSequenceData
                {
                    bindings = hkBindings,
                    timer = Mathf.Max(0f, totalTime),
                    knightDamaged = !hitless,
                    playerData = "",
                    previousCompletion = BossSequenceDoor.Completion.None,
                    previousEquippedCharms = Array.Empty<int>(),
                    wasOvercharmed = false,
                    bossSequenceName = pantheon?.DisplayName ?? "Pantheon"
                };

                BscCurrentSequenceField?.SetValue(null, _runtimeEndSequenceAsset);
                BscCurrentDataField?.SetValue(null, data);
                BscWasCompletedField?.SetValue(null, true);

                // Ensure BossDoorChallengeCompleteUI's final return transition lands straight back at the
                // Pantheon door / Atrium bench instead of an empty or invalid dreamReturnScene!
                var pd = PlayerData.instance;
                if (pd != null)
                {
                    var fallback = GetDefaultHk1HubSpawn();
                    string retScene = (!string.IsNullOrEmpty(LastReturnScene) && TryLocateScene(LastReturnScene) != null)
                        ? LastReturnScene
                        : fallback.Scene;
                    string retGate = (!string.IsNullOrEmpty(LastReturnScene) && !string.IsNullOrEmpty(LastReturnGate) && retScene == LastReturnScene)
                        ? LastReturnGate
                        : fallback.Gate;
                    pd.dreamReturnScene = retScene;
                    pd.bossReturnEntryGate = retGate;
                }

                GodhomePlugin.Log.LogInfo(
                    $"[Godhome HK1] Prepared authentic 'GG_End_Sequence' (Pantheon={pantheon?.Id}, Bindings={hkBindings}, Hitless={hitless}, Time={totalTime:F1}s).");
                return true;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"PrepareEndSequenceBeforeLoad warning: {ex.Message}");
                return false;
            }
        }

        private static void ConfigureHk1EndSequenceScene(Scene scene)
        {
            try
            {
                FixSceneLightingAndBlur(scene);
                try { GameCameras.instance?.HUDOut(); } catch { }
                try
                {
                    if (UIManager.instance != null &&
                        AccessTools.Field(typeof(UIManager), "screenFader")?.GetValue(UIManager.instance) is CanvasGroup uiFader)
                    {
                        uiFader.alpha = 0f;
                    }
                }
                catch { }

                int uiLayer = LayerMask.NameToLayer("UI");
                if (uiLayer < 0) uiLayer = 5;

                // Determine the highest depth among ALL active Silksong cameras so our dedicated
                // GG_End_Sequence camera always renders strictly on top of MainCamera, HudCamera, and CameraRenderScaled!
                float maxExistingCamDepth = 50f;
                try
                {
                    foreach (var c in Camera.allCameras)
                    {
                        if (c != null && c.depth > maxExistingCamDepth)
                            maxExistingCamDepth = c.depth;
                    }
                }
                catch { }

                // Create a dedicated scene-owned orthographic camera for GG_End_Sequence!
                // Uses positive clip planes [0.3, 100] with the Canvas at planeDistance=10 (z=0),
                // and ONLY renders GG_Challenge_Door_Complete_Canvas + its ParticleSystems/flashEffects
                // (never moving HK1's black background quads in front of the Canvas!).
                var camGo = new GameObject("GodhomeEndSequenceCamera");
                SceneManager.MoveGameObjectToScene(camGo, scene);
                camGo.transform.position = new Vector3(0f, 0f, -10f);
                camGo.transform.rotation = Quaternion.identity;
                var endCam = camGo.AddComponent<Camera>();
                endCam.orthographic = true;
                endCam.orthographicSize = 5f;
                endCam.nearClipPlane = 0.3f;
                endCam.farClipPlane = 100f;
                endCam.rect = new Rect(0f, 0f, 1f, 1f);
                endCam.targetTexture = null;
                // Use Depth-only clear so HK1's world-space GG_End_Sequence golden orbs, Big Orb Flash,
                // and _Effects render underneath the UI Canvas — matching original Hollow Knight 1:1!
                endCam.clearFlags = CameraClearFlags.Depth;
                endCam.depth = maxExistingCamDepth + 100f;
                endCam.cullingMask = 1 << uiLayer;
                endCam.allowHDR = false;
                endCam.allowMSAA = false;
                endCam.enabled = true;

                int canvasCount = 0;
                int completeUiCount = 0;
                int particleCount = 0;
                int fixedShaders = 0;
                int fixedUiMats = 0;
                Shader spriteDefaultShader = Shader.Find("Sprites/Default");
                Shader particleAdditiveShader = Shader.Find("Legacy Shaders/Particles/Additive")
                    ?? Shader.Find("Particles/Additive")
                    ?? Shader.Find("Mobile/Particles/Additive")
                    ?? spriteDefaultShader;

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null || root == camGo) continue;
                    FixAllMissingHk1UiTexts(root.transform);

                    var canvases = root.GetComponentsInChildren<Canvas>(true);
                    bool rootHasCanvas = canvases != null && canvases.Length > 0;
                    if (!rootHasCanvas)
                    {
                        // Keep non-Canvas world roots (such as HK1's black background quad / BlurPlane)
                        // OFF uiLayer so they NEVER draw in front of GG_Challenge_Door_Complete_Canvas!
                        continue;
                    }

                    foreach (var canvas in canvases)
                    {
                        if (canvas == null) continue;
                        canvasCount++;

                        // Put ONLY the Canvas hierarchy onto uiLayer so endCam renders UI + Particles cleanly!
                        foreach (var tf in canvas.GetComponentsInChildren<Transform>(true))
                        {
                            if (tf != null) tf.gameObject.layer = uiLayer;
                        }

                        // CRITICAL: Reset HK1's serialized sortingLayerID (which does not exist in Silksong's
                        // TagManager and causes ScreenSpaceCamera to drop/skip rendering the entire Canvas!).
                        canvas.enabled = true;
                        canvas.renderMode = RenderMode.ScreenSpaceCamera;
                        canvas.worldCamera = endCam;
                        canvas.planeDistance = 10f;
                        canvas.sortingLayerID = 0;
                        canvas.sortingLayerName = "Default";
                        canvas.overrideSorting = false;
                        canvas.sortingOrder = 500;

                        // Reset any broken UI Graphic materials to Unity's default UI material
                        foreach (var g in canvas.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                        {
                            if (g == null) continue;
                            var gm = g.material;
                            if (gm != null && gm != Canvas.GetDefaultCanvasMaterial() &&
                                (gm.shader == null || !gm.shader.isSupported ||
                                 gm.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                g.material = null;
                                fixedUiMats++;
                            }
                        }

                        // Fix ONLY ParticleSystemRenderers & flash-effect Renderers inside the Canvas
                        // (putting them on valid "Default" sorting layer at order 510, strictly in front of Canvas 500!).
                        foreach (var r in canvas.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r == null) continue;
                            bool isParticle = r is ParticleSystemRenderer;
                            if (isParticle) particleCount++;

                            r.sortingLayerID = 0;
                            r.sortingLayerName = "Default";
                            if (isParticle || r.name.IndexOf("Flash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                r.name.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                r.name.IndexOf("Spark", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                r.sortingOrder = Mathf.Max(r.sortingOrder, 510);
                            }

                            var mat = r.sharedMaterial;
                            if (mat != null && (mat.shader == null || !mat.shader.isSupported ||
                                mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                Shader targetShader = isParticle ? particleAdditiveShader : spriteDefaultShader;
                                if (targetShader != null)
                                {
                                    var cloneMat = new Material(mat);
                                    cloneMat.shader = targetShader;
                                    r.sharedMaterial = cloneMat;
                                    fixedShaders++;
                                }
                            }
                        }
                    }

                    // Ensure BossDoorChallengeCompleteUI animator plays cleanly in unscaled time after white veil lifts!
                    var ui = root.GetComponentInChildren<BossDoorChallengeCompleteUI>(true);
                    if (ui != null)
                    {
                        completeUiCount++;
                        if (ui.animator != null)
                        {
                            ui.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                            ui.animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                        }
                        // Give white transition ~0.35s extra to lift before the Appear burst begins
                        ui.appearAnimDelay = Mathf.Max(ui.appearAnimDelay, 0.55f);

                        // Guarantee all flash-effect children draw in front of the Canvas (order 515)
                        void BoostFlashArray(GameObject[] arr)
                        {
                            if (arr == null) return;
                            foreach (var go in arr)
                            {
                                if (go == null) continue;
                                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                                {
                                    if (r == null) continue;
                                    r.sortingLayerID = 0;
                                    r.sortingLayerName = "Default";
                                    r.sortingOrder = 515;
                                }
                            }
                        }
                        BoostFlashArray(ui.coreFlashEffects);
                        BoostFlashArray(ui.bindingCapNail?.flashEffects);
                        BoostFlashArray(ui.bindingCapShell?.flashEffects);
                        BoostFlashArray(ui.bindingCapCharm?.flashEffects);
                        BoostFlashArray(ui.bindingCapSoul?.flashEffects);

                        var sfxGrp = GetSilksongSfxMixerGroup(acrossScenes: false);
                        if (ui.audioSourcePrefab != null && sfxGrp != null)
                            ui.audioSourcePrefab.outputAudioMixerGroup = sfxGrp;
                        if (ui.musicSource != null)
                        {
                            AudioMixerGroup musicGrp = null;
                            try
                            {
                                var gm = GameManager.instance;
                                if (gm?.ui?.musicSlider != null &&
                                    SliderMasterMixerField?.GetValue(gm.ui.musicSlider) is AudioMixer mMix)
                                {
                                    var g = mMix.FindMatchingGroups("Music");
                                    if (g != null && g.Length > 0) musicGrp = g[0];
                                }
                            }
                            catch { }
                            if (musicGrp != null) ui.musicSource.outputAudioMixerGroup = musicGrp;
                        }
                    }
                }

                GodhomePlugin.Log.LogInfo(
                    $"[Godhome HK1 EndSeq] Canvases={canvasCount}, CompleteUI={completeUiCount}, Particles={particleCount}, FixedShaders={fixedShaders}, FixedUiMats={fixedUiMats}, Cam={endCam.name}(depth={endCam.depth},clip=0.3..100,plane=10).");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ConfigureHk1EndSequenceScene warning: {ex.Message}");
            }
        }

        private static void ConfigureHk1SpaExitAndController(Scene scene, GodhomeManager mgr)
        {
            string nextScene = GodhomeHubBuilder.HubSceneName;
            if (mgr.ActivePantheon != null &&
                mgr.CurrentPantheonBossIndex >= 0 &&
                mgr.CurrentPantheonBossIndex < mgr.ActivePantheon.BossIds.Length)
            {
                var nextBoss = BossCatalog.GetById(mgr.ActivePantheon.BossIds[mgr.CurrentPantheonBossIndex]);
                if (nextBoss != null) nextScene = nextBoss.SceneName;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                foreach (var bsc in root.GetComponentsInChildren<BossSceneController>(true))
                {
                    if (bsc == null) continue;
                    BscRestoreBindingsField?.SetValue(bsc, false);
                    BscDoTransitionField?.SetValue(bsc, false);

                    // Fill GG_Spa's exit TransitionPoint so walking through the right exit triggers BeginSceneTransition
                    // (which our Hk1BridgePatches intercepts and routes cleanly via mgr.ContinuePantheonFromRest())!
                    if (bsc.customExitPoint != null)
                    {
                        bsc.customExitPoint.targetScene = nextScene;
                        bsc.customExitPoint.entryPoint = "door_dreamEnter";
                        TpSkipSceneMapCheckField?.SetValue(bsc.customExitPoint, true);
                    }
                }
            }
        }

        private static void FixDoorsAndInteractableLabels(Scene scene)
        {
            var transitions = UnityEngine.Object.FindObjectsByType<TransitionPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var tp in transitions)
            {
                if (tp == null || tp.gameObject == null) continue;
                if (!string.Equals(tp.gameObject.scene.name, scene.name, StringComparison.OrdinalIgnoreCase)) continue;

                // HK1's top1/top2 shaft gates to GG_Atrium_Roof are on layer 10; Silksong detects layer 13 (HERO_DETECTOR)!
                if (tp.gameObject.layer == Hk1TransitionGatesLayer)
                {
                    tp.gameObject.layer = (int)GlobalEnums.PhysLayers.HERO_DETECTOR;
                }

                // Replace HK1's legacy "Speak" default label with "Enter" AND lift the prompt marker
                // cleanly above Hornet's head (HK1 door TransitionPoints sit at foot level Y=0!)
                try
                {
                    InteractOldPromptLabelField?.SetValue(tp, null);
                    InteractLabelField?.SetValue(tp, InteractableBase.PromptLabels.Enter);

                    string tpName = tp.gameObject.name ?? "";
                    if (tp.isADoor && !tpName.StartsWith("door_dream", StringComparison.OrdinalIgnoreCase))
                    {
                        var promptMarkerField = AccessTools.Field(typeof(InteractableBase), "promptMarker");
                        Transform existingPm = promptMarkerField?.GetValue(tp) as Transform;
                        if (existingPm == null || existingPm == tp.transform)
                        {
                            Transform childPm = tp.transform.Find("Godhome_DoorPromptMarker");
                            if (childPm == null)
                            {
                                var pmGo = new GameObject("Godhome_DoorPromptMarker");
                                pmGo.transform.SetParent(tp.transform, false);
                                pmGo.transform.localPosition = new Vector3(0f, 2.4f, 0f);
                                childPm = pmGo.transform;
                            }
                            promptMarkerField?.SetValue(tp, childPm);
                        }
                        else if (existingPm.position.y - tp.transform.position.y < 1.3f)
                        {
                            existingPm.position = new Vector3(existingPm.position.x, tp.transform.position.y + 2.4f, existingPm.position.z);
                        }
                    }
                }
                catch { }

                string n = tp.gameObject.name ?? "";
                // HK1 dream return doors must NOT show Silksong's interact prompt (still work as spawn gates!)
                if (n.StartsWith("door_dream", StringComparison.OrdinalIgnoreCase))
                {
                    if (tp.gameObject.activeInHierarchy) tp.SetIsInactive(true);
                    else tp.isInactive = true;
                }
                // In GG_Atrium, keep Workshop, Roof & Blue Room open and disable unported HK1 exits
                else if (string.Equals(scene.name, SceneAtrium, StringComparison.OrdinalIgnoreCase))
                {
                    bool allowed =
                        string.Equals(tp.targetScene, SceneWorkshop, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tp.targetScene, SceneRoof, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tp.targetScene, SceneBlueRoom, StringComparison.OrdinalIgnoreCase);
                    if (!allowed && !string.IsNullOrEmpty(tp.targetScene))
                    {
                        if (tp.gameObject.activeInHierarchy) tp.SetIsInactive(true);
                        else tp.isInactive = true;
                    }
                }
            }
        }

        private static void DisableHk1RespawnTriggersAndBenchCharmPrompt(Scene scene)
        {
            bool isSpa = string.Equals(scene.name, SceneSpa, StringComparison.OrdinalIgnoreCase);

            // Never let HK1 RespawnTriggers overwrite Silksong's respawnScene with "GG_Atrium"!
            var triggers = UnityEngine.Object.FindObjectsByType<RespawnTrigger>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var tr in triggers)
            {
                if (tr != null && tr.gameObject != null &&
                    string.Equals(tr.gameObject.scene.name, scene.name, StringComparison.OrdinalIgnoreCase))
                {
                    tr.enabled = false;
                    foreach (var col in tr.GetComponents<Collider2D>())
                    {
                        if (col != null) col.enabled = false;
                    }
                }
            }

            // Skip HK1's missing 'Charm Prompt?' state on HK1 benches so sitting never pops an unlocalized error,
            // AND hook bench sitting to also refill Hornet's Silk and Tools!
            var fsms = UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var fsm in fsms)
            {
                if (fsm == null || fsm.Fsm == null) continue;
                if (!string.Equals(fsm.gameObject.scene.name, scene.name, StringComparison.OrdinalIgnoreCase)) continue;

                if (fsm.FsmName == "Bench Control")
                {
                    if (isSpa)
                    {
                        var setRespawn = fsm.FsmVariables?.FindFsmBool("Set Respawn");
                        if (setRespawn != null) setRespawn.Value = false;
                    }

                    // Attach live Silksong Silk-regen + Tool-refill + Bench-spawn-memory controller to EVERY HK1 bench!
                    if (fsm.gameObject.GetComponent<Hk1BenchSilkRegen>() == null)
                    {
                        var comp = fsm.gameObject.AddComponent<Hk1BenchSilkRegen>();
                        comp.BenchFsm = fsm;
                        comp.SceneName = scene.name;
                    }

                    var charmPrompt = fsm.Fsm.GetState("Charm Prompt?");
                    if (charmPrompt != null)
                    {
                        foreach (var tr in charmPrompt.Transitions)
                        {
                            if (tr != null && tr.EventName == "SKIP")
                            {
                                charmPrompt.Actions = new FsmStateAction[]
                                {
                                    new Hk1BenchRefillAction(),
                                    new InstantSendEventAction { EventName = "SKIP" }
                                };
                                break;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Drives authentic Silksong Silk regeneration (Sylphsong-style gradual spool fill), Tool refill,
        /// maggot clearing, and 3-bench spawn memory on every HK1 Godhome RestBench!
        /// </summary>
        private sealed class Hk1BenchSilkRegen : MonoBehaviour
        {
            public PlayMakerFSM BenchFsm;
            public string SceneName;
            private bool _seated;
            private float _nextSilkTime;

            private void Update()
            {
                var pd = PlayerData.instance;
                var hero = HeroController.SilentInstance;
                var mgr = GodhomeManager.Instance;
                if (BenchFsm == null || pd == null || hero == null || mgr == null)
                {
                    _seated = false;
                    return;
                }

                bool resting = pd.atBench && BenchFsm.isActiveAndEnabled &&
                               BenchFsm.ActiveStateName != "Get Off" &&
                               BenchFsm.ActiveStateName != "Idle" &&
                               BenchFsm.ActiveStateName != "Idle Pause";
                if (!resting)
                {
                    _seated = false;
                    return;
                }

                int maxSilk = (mgr.State == GodhomeRunState.PantheonBenchRest &&
                               mgr.ActiveBindings.HasFlag(PantheonBindings.Silk))
                    ? 9
                    : Mathf.Max(9, pd.CurrentSilkMax);

                if (!_seated)
                {
                    if (BenchFsm.ActiveStateName != "Resting" && BenchFsm.ActiveStateName != "Rest Burst")
                        return;

                    _seated = true;
                    _nextSilkTime = Time.unscaledTime + 0.40f;

                    try
                    {
                        if (mgr.State == GodhomeRunState.PantheonBenchRest)
                            mgr.OnSatOnPantheonRestBench();
                        else
                            GodhomeManager.ReplenishAllToolsFree();
                    }
                    catch { }
                    try
                    {
                        if (hero.cState != null && hero.cState.isMaggoted) hero.SetIsMaggoted(false);
                        GodhomeManager.ResetMaggotCharmSafe(hero);
                        GodhomeManager.ClearStaleSilkSpoolState(SilkSpool.Instance);
                        SilkSpool.Instance?.RefreshSilk();
                    }
                    catch { }

                    if (IsHk1BenchRoom(SceneName) && mgr.CurrentProgress != null &&
                        !string.Equals(mgr.CurrentProgress.LastHk1BenchScene, SceneName, StringComparison.OrdinalIgnoreCase))
                    {
                        mgr.CurrentProgress.LastHk1BenchScene = SceneName;
                        GodhomeStorage.Save(mgr.CurrentProgress);
                        GodhomePlugin.Log.LogInfo($"[Godhome HK1] Saved preferred Godhome bench spawn: {SceneName}.");
                    }
                }

                // Gradually refill Silk just like Silksong's Sylphsong bench regeneration!
                if (Time.unscaledTime >= _nextSilkTime && pd.silk < maxSilk)
                {
                    _nextSilkTime = Time.unscaledTime + 0.14f;
                    try
                    {
                        hero.AddSilk(1, false);
                        SilkSpool.Instance?.RefreshSilk();
                    }
                    catch
                    {
                        pd.silk = Mathf.Min(maxSilk, pd.silk + 1);
                        try { SilkSpool.Instance?.RefreshSilk(); } catch { }
                    }
                }
            }
        }

        private sealed class Hk1BenchRefillAction : FsmStateAction
        {
            public override void OnEnter()
            {
                try
                {
                    var mgr = GodhomeManager.Instance;
                    var pd = PlayerData.instance;
                    if (mgr != null && pd != null)
                    {
                        GodhomeManager.ReplenishAllToolsFree();
                        bool silkBound = mgr.State == GodhomeRunState.PantheonBenchRest &&
                                         mgr.ActiveBindings.HasFlag(PantheonBindings.Silk);
                        pd.silkMax = silkBound ? 9 : 18;
                        pd.silk = silkBound ? 9 : Mathf.Max(18, pd.CurrentSilkMax);
                        try { SilkSpool.Instance?.RefreshSilk(); } catch { }
                        EventRegister.SendEvent("HERO HEALED FULL");
                        EventRegister.SendEvent("SILK REFRESHED");

                        // Remember whichever of the 3 HK1 Godhome benches Hornet last sat on as her spawn point!
                        string curScene = GameManager.instance?.GetSceneNameString() ?? "";
                        if (IsHk1BenchRoom(curScene) && mgr.CurrentProgress != null &&
                            !string.Equals(mgr.CurrentProgress.LastHk1BenchScene, curScene, StringComparison.OrdinalIgnoreCase))
                        {
                            mgr.CurrentProgress.LastHk1BenchScene = curScene;
                            GodhomeStorage.Save(mgr.CurrentProgress);
                            GodhomePlugin.Log.LogInfo($"[Godhome HK1] Saved preferred Godhome bench spawn: {curScene}.");
                        }
                    }
                }
                catch { }
                Finish();
            }
        }

        private sealed class InstantSendEventAction : FsmStateAction
        {
            public string EventName = "SKIP";
            public override void OnEnter()
            {
                Fsm?.Event(EventName);
                Finish();
            }
        }

        // ==================== HK1 INTERACTION FSM BRIDGE (CanTalk + ShowPromptMarker + FadeIn) ====================

        internal static GameObject GetSilksongPromptPrefab()
        {
            try
            {
                var im = ManagerSingleton<InteractManager>.UnsafeInstance;
                var pm = im != null ? InteractPromptPrefabField?.GetValue(im) as PromptMarker : null;
                return pm != null ? pm.gameObject : null;
            }
            catch { return null; }
        }

        private static bool NeedsSilksongPromptReplacement(GameObject prefab)
        {
            if (prefab == null) return true;
            var pm = prefab.GetComponent<PromptMarker>();
            if (pm == null) return true;
            return PromptMarkerGroupField?.GetValue(pm) == null;
        }

        private static string GetActionMethodName(FsmStateAction action)
        {
            if (action == null) return null;
            object val = AccessTools.Field(action.GetType(), "methodName")?.GetValue(action);
            if (val is FsmString fs) return fs.Value;
            return val as string;
        }

        public static void FixAllInteractiveFsmsInScene(Scene scene)
        {
            int fixedCount = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                foreach (var pm in root.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (FixSingleHk1Fsm(pm)) fixedCount++;
                }
            }
            if (fixedCount > 0)
            {
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] Bridged {fixedCount} interactive FSM(s) (CanTalk / PromptMarker) in '{scene.name}'.");
            }
        }

        public static void FixAllFsmsUnderObject(GameObject clone, GameObject template)
        {
            if (clone == null) return;
            var twins = template != null ? template.GetComponentsInChildren<PlayMakerFSM>(true) : Array.Empty<PlayMakerFSM>();
            foreach (var pm in clone.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (pm == null) continue;
                try
                {
                    if (twins.Length > 0)
                    {
                        var twin = twins.FirstOrDefault(t => t != null && t.FsmName == pm.FsmName && t.name == pm.name);
                        var want = twin?.FsmVariables?.FindFsmString("Prompt Name");
                        var have = pm.FsmVariables?.FindFsmString("Prompt Name");
                        if (want != null && have != null && !string.IsNullOrEmpty(want.Value))
                            have.Value = want.Value;
                    }
                    FixSingleHk1Fsm(pm);
                }
                catch { }
            }
        }

        // FSMs already bridged (by PlayMakerFSM.Awake hook or scene pass) — skip re-walking every state/action!
        private static readonly HashSet<int> _processedFsmIds = new HashSet<int>();

        public static bool FixSingleHk1Fsm(PlayMakerFSM pm)
        {
            if (pm == null || pm.Fsm == null || !pm.Fsm.Initialized)
                return false;

            int fsmId = pm.GetInstanceID();
            if (_processedFsmIds.Contains(fsmId))
                return false;
            if (_processedFsmIds.Count > 40000) _processedFsmIds.Clear();
            _processedFsmIds.Add(fsmId);

            if (pm.Fsm.States == null)
                return false;

            string fsmName = pm.FsmName ?? "";
            // Fast skip for purely decorative/audio/camera FSMs (cuts GG_Atrium load time from ~400ms -> ~15ms!)
            if (fsmName.StartsWith("Audio", StringComparison.OrdinalIgnoreCase) ||
                fsmName.StartsWith("Particle", StringComparison.OrdinalIgnoreCase) ||
                fsmName.StartsWith("Blur", StringComparison.OrdinalIgnoreCase) ||
                fsmName.StartsWith("Camera", StringComparison.OrdinalIgnoreCase))
                return false;

            bool changed = false;
            var fsm = pm.Fsm;
            bool isReturnFromBoss = fsmName == "Return from boss";

            // Ensure HK1 return doors fade Silksong's ScreenFader back in cleanly
            string fadeState = fsmName == "Boss Sequence Finish" ? "Fade In"
                : isReturnFromBoss ? "Transition Wait"
                : null;
            if (fadeState != null && fsm.GetState(fadeState) is FsmState fadeSt &&
                !fadeSt.Actions.Any(a => a is Hk1FadeInAction))
            {
                fadeSt.Actions = new FsmStateAction[] { new Hk1FadeInAction() }.Concat(fadeSt.Actions).ToArray();
                changed = true;
            }

            var states = fsm.States;
            for (int sIdx = 0; sIdx < states.Length; sIdx++)
            {
                var st = states[sIdx];
                if (st == null || st.Actions == null) continue;
                var acts = st.Actions;
                bool stateChanged = false;
                bool checkCreateObj = isReturnFromBoss && st.Name == "Transition Wait";

                for (int i = 0; i < acts.Length; i++)
                {
                    var a = acts[i];
                    if (a == null) continue;

                    // 1. Fast zero-reflection check for HK1 HeroController.CanTalk -> Silksong HeroController.CanInteract!
                    if (a is HutongGames.PlayMaker.Actions.CallMethodProper cmp &&
                        cmp.methodName != null && cmp.methodName.Value == "CanTalk")
                    {
                        string storeName = cmp.storeResult?.variableName;
                        acts[i] = new Hk1CanTalkBridgeAction
                        {
                            Store = pm.FsmVariables.GetFsmBool(string.IsNullOrEmpty(storeName) ? "Talk Allowed" : storeName),
                            EveryFrame = cmp.EveryFrame
                        };
                        stateChanged = true;
                    }
                    // 2. Replace HK1 ShowPromptMarker (broken Arrow Prompt New prefab) with Silksong's InteractManager PromptMarker!
                    else if (a is ShowPromptMarker spm && NeedsSilksongPromptReplacement(spm.prefab?.Value))
                    {
                        acts[i] = new Hk1ShowPromptBridgeAction
                        {
                            Label = spm.labelName,
                            SpawnPoint = spm.spawnPoint,
                            Store = spm.storeObject
                        };
                        stateChanged = true;
                    }
                    // 3. Disable parameterless HK1 SaveGame SendMessage calls (Silksong's SaveGame takes parameters)
                    else if (a is HutongGames.PlayMaker.Actions.SendMessage sm && sm.Enabled &&
                             sm.functionCall?.FunctionName == "SaveGame")
                    {
                        sm.Enabled = false;
                        stateChanged = true;
                    }
                    // 4. Disable duplicate HK1 gg_battle_transitions spawning & fade-to-black actions inside Return from boss
                    else if (checkCreateObj && a.Enabled &&
                             (a is HutongGames.PlayMaker.Actions.CreateObject ||
                              a.GetType().Name.IndexOf("SpawnObject", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        a.Enabled = false;
                        stateChanged = true;
                    }
                    else if (isReturnFromBoss && a.Enabled &&
                             (a.GetType().Name.IndexOf("ScreenFade", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              (a is HutongGames.PlayMaker.Actions.SendEvent se && se.sendEvent != null &&
                               (string.Equals(se.sendEvent.Name, "FADE OUT", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(se.sendEvent.Name, "CAMERA FADE OUT", StringComparison.OrdinalIgnoreCase)))))
                    {
                        a.Enabled = false;
                        stateChanged = true;
                    }
                }

                if (stateChanged)
                {
                    st.Actions = acts;
                    changed = true;
                }

                // Ensure waking up sleeping in front of a Statue / Pantheon Door completes cleanly in Silksong!
                if (isReturnFromBoss &&
                    (st.Name == "Transition In" || st.Name == "Get Up Wait") &&
                    !st.Actions.Any(a => a is Hk1StatueReturnReadyAction))
                {
                    string ev = st.Name == "Transition In" ? "DREAM WAKE" : "FINISHED";
                    st.Actions = st.Actions.Concat(new FsmStateAction[] { new Hk1StatueReturnReadyAction { EventName = ev } }).ToArray();
                    changed = true;
                }
            }

            return changed;
        }

        private sealed class Hk1StatueReturnReadyAction : FsmStateAction
        {
            public string EventName = "FINISHED";
            private float _wait;

            public override void OnEnter() => _wait = 0f;

            public override void OnUpdate()
            {
                if (IsHk1EntryPosePending) return;
                var gm = GameManager.instance;
                var hero = HeroController.instance;
                if (gm == null || hero == null || gm.IsInSceneTransition || gm.IsGamePaused())
                    return;
                _wait += Time.unscaledDeltaTime;
                if (_wait < 0.35f) return;
                Finish();
                Fsm?.Event(EventName);
            }
        }

        private sealed class Hk1CanTalkBridgeAction : FsmStateAction
        {
            public FsmBool Store;
            public bool EveryFrame;

            public override void OnEnter()
            {
                Evaluate();
                if (!EveryFrame) Finish();
            }

            public override void OnUpdate() => Evaluate();

            private void Evaluate()
            {
                var hero = HeroController.SilentInstance;
                bool menuBusy = (UI.GodhomeUI.Instance != null && UI.GodhomeUI.Instance.IsMenuOpen) ||
                                IsAnyHk1ChallengeUiOpen();
                bool grounded = hero != null && hero.cState != null &&
                                hero.cState.onGround && !hero.cState.jumping && !hero.cState.falling;
                bool ok = hero != null && grounded && hero.CanInteract() && !menuBusy;
                if (Store != null) Store.Value = ok;
            }
        }

        private sealed class Hk1ShowPromptBridgeAction : FsmStateAction
        {
            public FsmString Label;
            public FsmGameObject SpawnPoint;
            public FsmGameObject Store;

            public override void OnEnter()
            {
                try
                {
                    GameObject prefab = GetSilksongPromptPrefab();
                    GameObject at = SpawnPoint?.Value;
                    if (prefab != null && at != null)
                    {
                        GameObject go = (Store?.Value != null) ? Store.Value : prefab.Spawn();
                        if (Store != null) Store.Value = go;

                        var pm = go.GetComponent<PromptMarker>();
                        if (pm != null)
                        {
                            string lbl = ResolvePromptKey(Label?.Value);
                            pm.SetLabel(lbl);
                            pm.SetOwner(Owner);
                            pm.SetFollowing(at.transform, Vector3.zero);
                            pm.Show();
                        }
                    }
                }
                catch { }
                Finish();
            }

            private static string ResolvePromptKey(string raw)
            {
                if (string.IsNullOrEmpty(raw)) return "Inspect";
                string up = raw.ToUpperInvariant();
                if (TeamCherry.Localization.Language.Has(up, "Prompts")) return raw;
                if (up.StartsWith("ASCEND", StringComparison.Ordinal)) return "Ascend";
                if (up.StartsWith("DESCEND", StringComparison.Ordinal)) return "Descend";
                return "Inspect";
            }
        }

        private static readonly FieldInfo Hk1UiScreenFaderField =
            AccessTools.Field(typeof(UIManager), "screenFader");
        private static readonly MethodInfo Hk1UiFadeScreenBlankerToMethod =
            AccessTools.Method(typeof(UIManager), "FadeScreenBlankerTo", new[] { typeof(float), typeof(float), typeof(float) });

        private sealed class Hk1FadeInAction : FsmStateAction
        {
            public override void OnEnter()
            {
                try
                {
                    // Never snap ScreenFaderUtils.SetColour(Color.clear) right before FadeSceneIn(),
                    // because FadeSceneIn() resets alpha to 1 (black) and fades in — snapping clear first
                    // caused a 1-frame visible -> black flicker on every HK1 room entry!
                    if (GameManager.instance != null && ScreenFaderUtils.IsInBlack)
                    {
                        GameManager.instance.FadeSceneIn();
                    }

                    // Also smoothly fade out UIManager's screenFader blanker if left opaque (never snap or call FadeSceneIn!)
                    if (UIManager.instance != null &&
                        Hk1UiScreenFaderField?.GetValue(UIManager.instance) is CanvasGroup uiFader &&
                        uiFader != null && uiFader.gameObject.activeInHierarchy && uiFader.alpha >= 0.95f)
                    {
                        Hk1UiFadeScreenBlankerToMethod?.Invoke(UIManager.instance, new object[] { 0f, 0.30f, 0f });
                    }
                }
                catch { }
                Finish();
            }
        }

        /// <summary>
        /// Releases Hornet from HK1's Door/Statue FSM control lock before launching our Silksong boss scene
        /// so Hornet NEVER arrives in Boss #1 unable to move or pause!
        /// </summary>
        public static void ReleaseHeroFromHk1Fsm()
        {
            try
            {
                if (PlayerData.instance != null)
                    PlayerData.instance.disablePause = false;

                var hero = HeroController.instance;
                if (hero != null)
                {
                    hero.EnterWithoutInput(false);
                    hero.RegainControl();
                    hero.StartAnimationControl();
                    hero.AcceptInput();
                }
            }
            catch { }
        }

        // ==================== PANTHEON DOOR & HALL OF GODS STATUE ROUTING ====================

        public static bool HandleHk1PantheonDoorChallenge(BossDoorChallengeUI ui)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !IsHk1GodhomeActive || ui == null) return false;

            PantheonBindings bindings = PantheonBindings.None;
            try
            {
                if (ui.boundNailButton != null && ui.boundNailButton.Selected) bindings |= PantheonBindings.Needle;
                if (ui.boundHeartButton != null && ui.boundHeartButton.Selected) bindings |= PantheonBindings.Mask;
                if (ui.boundSoulButton != null && ui.boundSoulButton.Selected) bindings |= PantheonBindings.Silk;
                if (ui.boundCharmsButton != null && ui.boundCharmsButton.Selected) bindings |= PantheonBindings.Tools;
            }
            catch { }

            var doorObj = BossDoorUiDoorField?.GetValue(ui) as BossSequenceDoor;
            string pantheonId = ResolvePantheonIdForDoor(doorObj);
            var pantheon = PantheonCatalog.GetById(pantheonId) ?? PantheonCatalog.AllPantheons[0];

            // Remember this exact Pantheon Door so victory or defeat wakes Hornet up right in front of it!
            LastReturnWasStatueDeath = false;
            if (doorObj != null && doorObj.gameObject != null)
            {
                LastReturnScene = doorObj.gameObject.scene.name;
                LastReturnSpotName = doorObj.name;
                LastReturnGate = "door_dreamReturnGG_" + doorObj.name;
                if (doorObj.dreamReturnGate != null)
                    doorObj.dreamReturnGate.name = LastReturnGate;
            }

            try { ui.Hide(); } catch { }
            ReleaseHeroFromHk1Fsm();

            GodhomePlugin.Log.LogInfo($"[Godhome HK1] Launching {pantheon.DisplayName} from HK1 Door '{doorObj?.name}' (Bindings={bindings}, Return={LastReturnScene}/{LastReturnGate}).");
            mgr.StartPantheon(pantheon, bindings, fromHk1WorldInteract: true);
            return true;
        }

        public static bool HandleHk1StatueChallenge(BossChallengeUI ui, int level)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !IsHk1GodhomeActive || ui == null) return false;

            var statue = BossChallengeStatueField?.GetValue(ui) as BossStatue;
            var boss = ResolveBossForHk1Statue(statue);
            if (boss == null) return false;

            var diff = level >= 2 ? BossDifficulty.Radiant : level == 1 ? BossDifficulty.Ascended : BossDifficulty.Attuned;

            // Remember this exact Statue so victory or defeat wakes Hornet up right in front of it!
            LastReturnWasStatueDeath = false;
            if (statue != null && statue.gameObject != null)
            {
                LastReturnScene = SceneWorkshop;
                LastReturnSpotName = statue.name;
                LastReturnGate = "door_dreamReturnGG_" + statue.name;
                if (statue.dreamReturnGate != null)
                    statue.dreamReturnGate.name = LastReturnGate;
            }

            try { ui.Hide(); } catch { }
            ReleaseHeroFromHk1Fsm();

            GodhomePlugin.Log.LogInfo($"[Godhome HK1] Launching {boss.DisplayName} ({diff}) from HK1 Statue '{statue?.name}' (Return={LastReturnScene}/{LastReturnGate}).");
            mgr.StartHallOfGodsFight(boss, diff, fromHk1WorldInteract: true);
            return true;
        }

        // ==================== HK1 UI LOCALIZATION FIX (NO MORE !!CP3/...!!) ====================

        private static readonly Dictionary<string, string> Hk1UiTextOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["UIBINDINGS_TITLE"] = "BINDINGS",
            ["UI_BINDINGS_TITLE"] = "BINDINGS",
            ["UI_BEGIN"] = "BEGIN",
            ["BEGIN"] = "BEGIN",
            ["BINDING_NAIL"] = "NEEDLE",
            ["BINDING_SHELL"] = "MASK",
            ["BINDING_HEART"] = "MASK",
            ["BINDING_CHARMS"] = "TOOLS",
            ["BINDING_SOUL"] = "SILK",
            ["BOSS_STATUE_TIER_1"] = "ATTUNED",
            ["BOSS_STATUE_TIER_2"] = "ASCENDED",
            ["BOSS_STATUE_TIER_3"] = "RADIANT",
            ["TIER_1"] = "ATTUNED",
            ["TIER_2"] = "ASCENDED",
            ["TIER_3"] = "RADIANT",
            ["ATTUNED"] = "ATTUNED",
            ["ASCENDED"] = "ASCENDED",
            ["RADIANT"] = "RADIANT",
            ["LOCKED"] = "LOCKED",
            ["DOOR_LOCKED"] = "LOCKED",
            ["GG_SUMMARY_TITLE"] = "HALL OF GODS"
        };

        public static void SetUiTextClean(Text t, string text)
        {
            if (t == null) return;
            foreach (var mb in t.GetComponents<MonoBehaviour>())
            {
                if (mb != null && mb.GetType().Name.StartsWith("AutoLocalize", StringComparison.OrdinalIgnoreCase))
                    mb.enabled = false;
            }
            t.text = text;
        }

        public static void FixAllMissingHk1UiTexts(Component root)
        {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<Text>(true))
            {
                if (t == null) continue;
                string s = t.text ?? "";
                if (!s.StartsWith("!!", StringComparison.Ordinal) || !s.EndsWith("!!", StringComparison.Ordinal) || s.Length < 5)
                    continue;

                string inner = s.Substring(2, s.Length - 4);
                int slash = inner.LastIndexOf('/');
                string key = slash >= 0 ? inner.Substring(slash + 1) : inner;

                if (Hk1UiTextOverrides.TryGetValue(key, out string mapped))
                {
                    SetUiTextClean(t, mapped);
                }
                else
                {
                    // Clean human-readable fallback so NO raw !!SHEET/KEY!! string ever shows!
                    string pretty = key.Replace("UI_", "").Replace("UI", "").Replace("_", " ").Trim();
                    SetUiTextClean(t, string.IsNullOrEmpty(pretty) ? key : pretty);
                }
            }
        }

        public static bool SetupHk1PantheonDoorOnStart(BossSequenceDoor door)
        {
            if (!IsHk1GodhomeActive || door == null || door.gameObject == null || !IsHk1Scene(door.gameObject.scene.name))
                return false;

            try
            {
                string pid = ResolvePantheonIdForDoor(door);
                var rec = GodhomeManager.Instance?.CurrentProgress?.GetOrCreatePantheon(pid);
                bool unlocked = pid != "pantheon_4" || IsPantheon4Unlocked();
                var comp = new BossSequenceDoor.Completion
                {
                    canUnlock = unlocked,
                    unlocked = unlocked,
                    completed = rec != null && rec.Cleared,
                    allBindings = rec != null && rec.AllBindingsCleared,
                    noHits = rec != null && rec.HitlessCleared,
                    boundNail = rec != null && rec.NeedleBindingCleared,
                    boundShell = rec != null && rec.MaskBindingCleared,
                    boundCharms = rec != null && rec.ToolsBindingCleared,
                    boundSoul = rec != null && rec.SilkBindingCleared,
                    viewedBossSceneCompletions = new List<string>()
                };

                DoorCompletionField?.SetValue(door, comp);
                DoorSetDisplayStateMethod?.Invoke(door, new object[] { comp });
                if (door.lockSet != null) door.lockSet.SetActive(!unlocked);
                if (door.unlockedSet != null) door.unlockedSet.SetActive(unlocked);
                if (door.challengeFSM != null && door.bossSequence != null && door.bossSequence.Count > 0)
                {
                    var toScene = door.challengeFSM.FsmVariables?.FindFsmString("To Scene");
                    if (toScene != null) toScene.Value = door.bossSequence.GetSceneAt(0);
                }
                if (door.dreamReturnGate != null && !door.dreamReturnGate.name.EndsWith("_" + door.name, StringComparison.Ordinal))
                {
                    door.dreamReturnGate.name = "door_dreamReturnGG_" + door.name;
                }
                return true;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"SetupHk1PantheonDoorOnStart warning ({door.name}): {ex.Message}");
                return false;
            }
        }

        public static void DressHk1DoorChallengeUi(BossDoorChallengeUI ui, BossSequenceDoor door)
        {
            if (!IsHk1GodhomeActive || ui == null || door == null) return;
            try
            {
                var p = PantheonCatalog.GetById(ResolvePantheonIdForDoor(door));
                if (p != null)
                {
                    SetUiTextClean(ui.titleTextSuper, $"PANTHEON {p.RomanNumeral}");
                    SetUiTextClean(ui.titleTextMain, p.DisplayName);
                    SetUiTextClean(ui.descriptionText, p.Subtitle);
                    if (ui.descriptionText != null)
                    {
                        ui.descriptionText.resizeTextForBestFit = true;
                        ui.descriptionText.resizeTextMinSize = 10;
                        ui.descriptionText.resizeTextMaxSize = Mathf.Max(16, ui.descriptionText.fontSize);
                        ui.descriptionText.verticalOverflow = VerticalWrapMode.Overflow;
                    }
                }

                // Set clean Silksong Binding names on the 4 native HK1 binding buttons
                void LabelBtn(BossDoorChallengeUIBindingButton btn, string label)
                {
                    if (btn == null) return;
                    foreach (var txt in btn.GetComponentsInChildren<Text>(true))
                        SetUiTextClean(txt, label);
                }
                LabelBtn(ui.boundNailButton, "NEEDLE");
                LabelBtn(ui.boundHeartButton, "MASK");
                LabelBtn(ui.boundCharmsButton, "TOOLS");
                LabelBtn(ui.boundSoulButton, "SILK");

                FixAllMissingHk1UiTexts(ui);
            }
            catch { }
        }

        public static void DressHk1StatueChallengeUi(BossChallengeUI ui, BossStatue statue)
        {
            if (!IsHk1GodhomeActive || ui == null || statue == null) return;
            try
            {
                var boss = ResolveBossForHk1Statue(statue);
                if (boss != null)
                {
                    SetUiTextClean(ui.bossNameText, boss.DisplayName);
                    SetUiTextClean(ui.descriptionText, boss.Subtitle);
                }

                void LabelTier(BossChallengeUI.ButtonDisplay tier, string label)
                {
                    if (tier?.button == null) return;
                    foreach (var txt in tier.button.GetComponentsInChildren<Text>(true))
                        SetUiTextClean(txt, label);
                }
                LabelTier(ui.tier1Button, "ATTUNED");
                LabelTier(ui.tier2Button, "ASCENDED");
                LabelTier(ui.tier3Button, "RADIANT");

                FixAllMissingHk1UiTexts(ui);
            }
            catch { }
        }

        private static string ResolvePantheonIdForDoor(BossSequenceDoor door)
        {
            if (door == null || door.gameObject == null) return "pantheon_1";
            string n = door.gameObject.name ?? "";

            // Exact canonical HK1 door object names (matches GG_Atrium & GG_Atrium_Roof 100% accurately!)
            if (string.Equals(n, Pantheon6DoorName, StringComparison.OrdinalIgnoreCase)) return "pantheon_6_sea";
            if (string.Equals(n, "GG_Final_Challenge_Door", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(door.gameObject.scene.name, SceneRoof, StringComparison.OrdinalIgnoreCase))
                return "pantheon_5";
            if (string.Equals(n, "GG_Challenge_Door (1)", StringComparison.OrdinalIgnoreCase)) return "pantheon_1";
            if (string.Equals(n, "GG_Challenge_Door (2)", StringComparison.OrdinalIgnoreCase)) return "pantheon_2";
            if (string.Equals(n, "GG_Challenge_Door (3)", StringComparison.OrdinalIgnoreCase)) return "pantheon_3";
            if (string.Equals(n, "GG_Challenge_Door (4)", StringComparison.OrdinalIgnoreCase)) return "pantheon_4";

            return "pantheon_1";
        }

        private static BossEntry ResolveBossForHk1Statue(BossStatue statue)
        {
            var mapped = Hk1WorkshopStatues.GetActiveBossForStatue(statue);
            if (mapped != null) return mapped;

            if (BossCatalog.AllBosses.Count == 0) return null;
            if (statue == null || statue.gameObject == null) return BossCatalog.AllBosses[0];

            var statues = UnityEngine.Object.FindObjectsByType<BossStatue>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(s => s != null && s.gameObject != null)
                .OrderBy(s => Mathf.RoundToInt(s.transform.position.y / 8f))
                .ThenBy(s => s.transform.position.x)
                .ToList();

            int idx = statues.IndexOf(statue);
            if (idx < 0) idx = 0;
            return BossCatalog.AllBosses[idx % BossCatalog.AllBosses.Count];
        }

        internal static bool IsSilksongPlayerDataField(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (KnownSilksongPdFields.TryGetValue(name, out bool exists)) return exists;
            exists = AccessTools.Field(typeof(PlayerData), name) != null ||
                     AccessTools.Property(typeof(PlayerData), name) != null;
            KnownSilksongPdFields[name] = exists;
            return exists;
        }
    }

    /// <summary>
    /// Harmony patches powering HK1 Godhome scene loading, GG_Spa exit continuation,
    /// MapZone 50 particle crash guard, and HK1 Door/Statue routing.
    /// </summary>
    [HarmonyPatch]
    public static class Hk1BridgePatches
    {
        [HarmonyPatch(typeof(CustomSceneManager), "Awake")]
        [HarmonyPrefix]
        public static void CustomSceneManager_Awake_Prefix(CustomSceneManager __instance)
        {
            Hk1Bridge.PrepareCustomSceneManagerOnAwake(__instance);
        }

        [HarmonyPatch(typeof(BossScene), nameof(BossScene.IsUnlockedSelf))]
        [HarmonyPrefix]
        public static bool BossScene_IsUnlockedSelf_Prefix(ref bool __result)
        {
            if (Hk1Bridge.IsHk1GodhomeActive)
            {
                __result = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.GetBool))]
        [HarmonyPrefix]
        public static bool PlayerData_GetBool_Hk1_Prefix(string boolName, ref bool __result)
        {
            if (!Hk1Bridge.IsHk1GodhomeActive || string.IsNullOrEmpty(boolName)) return true;

            // Keep Pantheon 4 cage, Lifeblood door, and Radiance/Lost Lace hall door gated by real progression!
            switch (boolName)
            {
                case "bossDoorCageUnlocked":
                    __result = Hk1Bridge.IsPantheon4Unlocked();
                    return false;
                case "blueRoomDoorUnlocked":
                case "blueRoomActivated":
                    __result = Hk1Bridge.IsLifebloodRoomUnlocked();
                    return false;
                case "unlockedBossDoor5":
                case "finalBossDoorUnlocked":
                    __result = Hk1Bridge.IsPantheon5Unlocked();
                    return false;
                case "finalBossStatueUnlocked":
                    __result = Hk1Bridge.IsRadianceHallUnlocked();
                    return false;
            }

            // For all other HK1-only first-visit / opening flags (when inside an HK1 room),
            // return TRUE so rooms NEVER replay "first time entering / opening" animations!
            if (Hk1Bridge.IsCurrentlyInHk1Scene() && !Hk1Bridge.IsSilksongPlayerDataField(boolName))
            {
                if (boolName.IndexOf("blueRoom", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __result = Hk1Bridge.IsLifebloodRoomUnlocked();
                    return false;
                }
                if (boolName.IndexOf("Radiance", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __result = Hk1Bridge.IsRadianceHallUnlocked();
                    return false;
                }
                if (boolName.IndexOf("visited", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("entered", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("opened", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("unlocked", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("met", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("seen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("godseeker", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("Atrium", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    boolName.IndexOf("Workshop", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    __result = true;
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// HK1's Lifeblood Door (8 lock notches + 16 binding lamps) counts completed Pantheon Bindings
        /// via BossSequenceBindingsDisplay.CountBindings. Feed our real Silksong Pantheon binding marks!
        /// </summary>
        [HarmonyPatch(typeof(BossSequenceBindingsDisplay), nameof(BossSequenceBindingsDisplay.CountBindings))]
        [HarmonyPrefix]
        public static bool BossSequenceBindingsDisplay_CountBindings_Prefix(ref int total, ref int completed)
        {
            if (!Hk1Bridge.IsHk1GodhomeActive || !GodhomeManager.IsGodhomeModeActive)
                return true;

            total = PantheonCatalog.AllPantheons.Count * 4;
            completed = PantheonLifebloodCocoon.CalculateCompletedBindingCount(GodhomeManager.Instance?.CurrentProgress);
            return false;
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetBool))]
        [HarmonyPrefix]
        public static bool PlayerData_SetBool_Hk1_Prefix(string boolName)
        {
            if (!Hk1Bridge.IsHk1GodhomeActive || string.IsNullOrEmpty(boolName)) return true;
            if (boolName == "blueRoomDoorUnlocked" ||
                boolName == "blueRoomActivated" ||
                boolName == "finalBossDoorUnlocked" ||
                boolName == "bossDoorCageUnlocked")
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Preserve HK1's per-object "Prompt Name" (Challenge / Inspect / Listen) across PlayMakerFSM.InitTemplate
        /// AND bridge newly awakened FSMs in HK1 scenes!
        /// </summary>
        [HarmonyPatch(typeof(PlayMakerFSM), "InitTemplate")]
        [HarmonyPrefix]
        public static void PlayMakerFSM_InitTemplate_Prefix(PlayMakerFSM __instance, out string __state)
        {
            __state = null;
            if (!Hk1Bridge.IsHk1GodhomeActive || __instance == null || __instance.gameObject == null) return;
            if (!Hk1Bridge.IsHk1Scene(__instance.gameObject.scene.name)) return;
            try
            {
                var rawFsm = AccessTools.Field(typeof(PlayMakerFSM), "fsm")?.GetValue(__instance) as Fsm;
                __state = rawFsm?.Variables?.FindFsmString("Prompt Name")?.Value;
            }
            catch { }
        }

        [HarmonyPatch(typeof(PlayMakerFSM), "InitTemplate")]
        [HarmonyPostfix]
        public static void PlayMakerFSM_InitTemplate_Postfix(PlayMakerFSM __instance, string __state)
        {
            if (string.IsNullOrEmpty(__state) || __instance == null) return;
            try
            {
                var v = __instance.FsmVariables?.FindFsmString("Prompt Name");
                if (v != null && v.Value != __state) v.Value = __state;
            }
            catch { }
        }

        [HarmonyPatch(typeof(PlayMakerFSM), "Awake")]
        [HarmonyPostfix]
        public static void PlayMakerFSM_Awake_Postfix(PlayMakerFSM __instance)
        {
            if (!Hk1Bridge.IsHk1GodhomeActive || __instance == null || __instance.gameObject == null) return;
            if (Hk1Bridge.IsHk1Scene(__instance.gameObject.scene.name))
            {
                try { Hk1Bridge.FixSingleHk1Fsm(__instance); } catch { }
            }
        }

        // Wire GG_Workshop BossStatue state getters/setters & lever toggles directly to our Silksong boss records!
        [HarmonyPatch(typeof(BossStatue), nameof(BossStatue.StatueState), MethodType.Getter)]
        [HarmonyPrefix]
        public static bool BossStatue_StatueState_Get_Prefix(BossStatue __instance, ref BossStatue.Completion __result)
        {
            var slot = Hk1WorkshopStatues.GetSlot(__instance);
            if (slot == null) return true;
            __result = Hk1WorkshopStatues.BuildCompletion(slot.MainBoss, slot.UsingAlt);
            return false;
        }

        [HarmonyPatch(typeof(BossStatue), nameof(BossStatue.StatueState), MethodType.Setter)]
        [HarmonyPrefix]
        public static bool BossStatue_StatueState_Set_Prefix(BossStatue __instance, BossStatue.Completion value)
        {
            var slot = Hk1WorkshopStatues.GetSlot(__instance);
            if (slot == null) return true;
            bool nextAlt = value.usingAltVersion && slot.AltBoss != null;
            if (slot.UsingAlt != nextAlt)
            {
                slot.UsingAlt = nextAlt;
                Hk1WorkshopStatues.SaveStatueAltState(slot);
            }
            return false;
        }

        [HarmonyPatch(typeof(BossStatue), nameof(BossStatue.DreamStatueState), MethodType.Getter)]
        [HarmonyPrefix]
        public static bool BossStatue_DreamStatueState_Get_Prefix(BossStatue __instance, ref BossStatue.Completion __result)
        {
            var slot = Hk1WorkshopStatues.GetSlot(__instance);
            if (slot == null) return true;
            __result = slot.AltBoss != null
                ? Hk1WorkshopStatues.BuildCompletion(slot.AltBoss, slot.UsingAlt)
                : BossStatue.Completion.None;
            return false;
        }

        [HarmonyPatch(typeof(BossStatue), nameof(BossStatue.DreamStatueState), MethodType.Setter)]
        [HarmonyPrefix]
        public static bool BossStatue_DreamStatueState_Set_Prefix(BossStatue __instance, BossStatue.Completion value)
        {
            var slot = Hk1WorkshopStatues.GetSlot(__instance);
            if (slot == null) return true;
            bool nextAlt = value.usingAltVersion && slot.AltBoss != null;
            if (slot.UsingAlt != nextAlt)
            {
                slot.UsingAlt = nextAlt;
                Hk1WorkshopStatues.SaveStatueAltState(slot);
            }
            return false;
        }

        [HarmonyPatch(typeof(BossStatue), "Start")]
        [HarmonyPostfix]
        public static void BossStatue_Start_Postfix(BossStatue __instance)
        {
            var slot = Hk1WorkshopStatues.GetSlot(__instance);
            if (slot == null || slot.AltBoss == null) return;

            bool useAlt = slot.UsingAlt;
            try
            {
                if (useAlt)
                {
                    // Ensure BossStatue & its lever/plaque/statueDisplayAlt are 100% synced to the saved Alt variant!
                    var wasField = AccessTools.Field(typeof(BossStatue), "wasUsingDreamVersion");
                    wasField?.SetValue(__instance, false);
                    __instance.SetDreamVersion(true, useAltStatue: true, doAnim: false);
                }
                if (__instance.statueDisplay != null)
                    __instance.statueDisplay.SetActive(!useAlt);
                if (__instance.statueDisplayAlt != null)
                    __instance.statueDisplayAlt.SetActive(useAlt);
            }
            catch { }
        }

        [HarmonyPatch(typeof(BossStatue), nameof(BossStatue.SetDreamVersion))]
        [HarmonyPrefix]
        public static void BossStatue_SetDreamVersion_Prefix(BossStatue __instance, bool value)
        {
            var slot = Hk1WorkshopStatues.GetSlot(__instance);
            if (slot != null && slot.AltBoss != null)
            {
                slot.UsingAlt = value;
                Hk1WorkshopStatues.SaveStatueAltState(slot);
            }
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetString))]
        [HarmonyPrefix]
        public static bool PlayerData_SetString_Hk1_Prefix(string stringName, string value)
        {
            // NEVER allow HK1 benches or triggers to persist GG_* into Silksong's respawnScene!
            if (!string.IsNullOrEmpty(value) && Hk1Bridge.IsHk1Scene(value) &&
                (stringName == nameof(PlayerData.respawnScene) ||
                 stringName == nameof(PlayerData.tempRespawnScene) ||
                 stringName == nameof(PlayerData.nonLethalRespawnScene)))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.BeginSceneTransition))]
        [HarmonyPrefix]
        public static bool GameManager_BeginSceneTransition_Prefix(GameManager.SceneLoadInfo info)
        {
            if (info == null) return true;
            var mgr = GodhomeManager.Instance;

            // When Hollow Knight's authentic GG_End_Sequence finishes and transitions out,
            // clean up BossSequenceController and route cleanly back to the Pantheon Door / Atrium Bench!
            if (mgr != null && Hk1Bridge.IsHk1GodhomeActive &&
                string.Equals(GameManager.instance?.GetSceneNameString(), Hk1Bridge.SceneEndSequence, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(info.SceneName, Hk1Bridge.SceneEndSequence, StringComparison.OrdinalIgnoreCase) &&
                !mgr.IsStartingSceneTransitionInternal)
            {
                try { BossSequenceController.Reset(); } catch { }
                bool hasSpot = !string.IsNullOrEmpty(Hk1Bridge.LastReturnScene) &&
                               !string.IsNullOrEmpty(Hk1Bridge.LastReturnGate) &&
                               Hk1Bridge.TryLocateScene(Hk1Bridge.LastReturnScene) != null;
                var defaultHub = Hk1Bridge.GetDefaultHk1HubSpawn();
                info.SceneName = hasSpot ? Hk1Bridge.LastReturnScene : defaultHub.Scene;
                info.EntryGateName = hasSpot ? Hk1Bridge.LastReturnGate : defaultHub.Gate;
                info.AlwaysUnloadUnusedAssets = false;
                info.EntryDelay = 0f;
                Hk1Bridge.AttachResourceLocationIfHk1(info);
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] Returning from authentic 'GG_End_Sequence' -> {info.SceneName}@{info.EntryGateName}.");
                return true;
            }

            // If Hornet walks out of HK1's GG_Spa rest room during PantheonBenchRest, advance directly to the next boss!
            if (mgr != null && mgr.State == GodhomeRunState.PantheonBenchRest &&
                Hk1Bridge.IsHk1GodhomeActive &&
                string.Equals(GameManager.instance?.GetSceneNameString(), Hk1Bridge.SceneSpa, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(info.SceneName, Hk1Bridge.SceneSpa, StringComparison.OrdinalIgnoreCase) &&
                !mgr.IsStartingSceneTransitionInternal)
            {
                // Release HK1 Spa exit door's RelinquishControl / EnterWithoutInput BEFORE transitioning to next boss!
                Hk1Bridge.ReleaseHeroFromHk1Fsm();
                mgr.ContinuePantheonFromRest();
                return false;
            }

            // Always normalize fade settings when returning to Hub after death (HK1 and non-HK1)
            if (mgr != null && mgr.State == GodhomeRunState.ReturningToHub && !mgr.IsStartingSceneTransitionInternal)
            {
                info.Visualization = GameManager.SceneLoadVisualizations.Default;
                // ReadyForRespawn already has the native death cover. A second
                // camera fade can finish after the statue has restored input.
                if (GameManager.instance == null || !GameManager.instance.RespawningHero)
                {
                    info.PreventCameraFadeOut = false;
                    info.WaitForSceneTransitionCameraFade = true;
                }
                try { GameManager.instance?.ForceCurrentSceneIsMemory(false); } catch { }
                try { if (GameManager.instance != null) Hk1Bridge.ForceShouldFadeInScene(GameManager.instance); } catch { }
            }

            // When Hornet dies (non-lethal dream death) and Silksong's native Die() initiates respawn back to Hub,
            // wake Hornet up right in front of THAT exact Statue / Pantheon Door using door_dreamReturnGG_*
            // (identical to authentic HK1 Godhome — guarantees she NEVER falls back to the room entrance door!).
            if (mgr != null && mgr.State == GodhomeRunState.ReturningToHub &&
                !mgr.IsStartingSceneTransitionInternal &&
                Hk1Bridge.IsHk1GodhomeActive &&
                !Hk1Bridge.IsHk1Scene(info.SceneName))
            {
                var gm = GameManager.instance;
                bool hasSpot = !string.IsNullOrEmpty(Hk1Bridge.LastReturnScene) &&
                               !string.IsNullOrEmpty(Hk1Bridge.LastReturnGate) &&
                               Hk1Bridge.TryLocateScene(Hk1Bridge.LastReturnScene) != null;

                var defaultHub = Hk1Bridge.GetDefaultHk1HubSpawn();
                string destScene = hasSpot ? Hk1Bridge.LastReturnScene : defaultHub.Scene;
                string destEntry = hasSpot ? Hk1Bridge.LastReturnGate : defaultHub.Gate;

                info.SceneName = destScene;
                info.EntryGateName = destEntry;
                if (!string.IsNullOrEmpty(destEntry) && destEntry.StartsWith("door_dreamReturnGG_", StringComparison.OrdinalIgnoreCase))
                    info.HeroLeaveDirection = GlobalEnums.GatePosition.door;
                info.AlwaysUnloadUnusedAssets = false;
                info.EntryDelay = 0f;

                if (gm != null)
                {
                    // Use the exact dream-return TransitionPoint gate (same as victory!) so Hornet ALWAYS spawns
                    // right beside the Statue / Pantheon Door / Bench instead of falling back to left1!
                    gm.RespawningHero = false;
                    if (gm.playerData != null)
                    {
                        gm.playerData.ResetTempRespawn();
                    }
                }

                Hk1Bridge.LastReturnWasStatueDeath =
                    string.Equals(destScene, Hk1Bridge.SceneWorkshop, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(destEntry) &&
                    destEntry.StartsWith("door_dreamReturnGG_", StringComparison.OrdinalIgnoreCase);

                Hk1Bridge.AttachResourceLocationIfHk1(info);
                GodhomePlugin.Log.LogInfo($"[Godhome HK1] Redirected post-death return -> {destScene}@{destEntry}.");
                return true;
            }

            // DIRECT BOOT INTO HK1 GODHOME (skip loading Silksong's Song_Enclave first!):
            // Whenever a Godhome Mode save (bossRushMode == true) starts/continues from the Main Menu into
            // Song_Enclave while HK1 Godhome is ready, rewrite the very first SceneLoadInfo directly to the
            // player's HK1 Godhome Hub bench (GG_Atrium / GG_Workshop / GG_Atrium_Roof)!
            if (PlayerData.instance != null && PlayerData.instance.bossRushMode &&
                Hk1Bridge.IsHk1GodhomeActive &&
                (mgr == null || !mgr.IsInGodhomeFight) &&
                string.Equals(info.SceneName, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase))
            {
                var defaultHub = Hk1Bridge.GetDefaultHk1HubSpawn();
                if (Hk1Bridge.TryLocateScene(defaultHub.Scene) != null)
                {
                    info.SceneName = defaultHub.Scene;
                    info.EntryGateName = defaultHub.Gate;
                    info.EntryDelay = 0f;
                    info.AlwaysUnloadUnusedAssets = false;
                    if (!info.PreventCameraFadeOut)
                    {
                        info.WaitForSceneTransitionCameraFade = true;
                    }
                    var gmBoot = GameManager.instance;
                    if (gmBoot != null)
                    {
                        gmBoot.RespawningHero = false;
                        gmBoot.playerData?.ResetTempRespawn();
                    }
                    Hk1Bridge.AttachResourceLocationIfHk1(info);
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome HK1] Direct boot into HK1 Godhome -> {info.SceneName}@{info.EntryGateName} (skipped {GodhomeHubBuilder.HubSceneName}).");
                    return true;
                }
            }

            // Attach repacked IResourceLocation whenever transitioning into any HK1 Godhome scene,
            // skip heavy AlwaysUnloadUnusedAssets sweeps so entering GG_Workshop / GG_Atrium is FAST,
            // and ALWAYS wait for the camera fade-out to finish before swapping scenes (HK1 repacked
            // TransitionPoints deserialize WaitForSceneTransitionCameraFade=false, which otherwise causes
            // a brief black flash right after the new HK1 room appears!).
            if (Hk1Bridge.IsHk1Scene(info.SceneName))
            {
                Hk1Bridge.AttachResourceLocationIfHk1(info);
                info.AlwaysUnloadUnusedAssets = false;
                info.EntryDelay = 0f;
                if (!info.PreventCameraFadeOut)
                {
                    info.WaitForSceneTransitionCameraFade = true;
                }
            }

            return true;
        }

        [HarmonyPatch(typeof(BossSequenceController), nameof(BossSequenceController.RestoreBindings))]
        [HarmonyPrefix]
        public static bool BossSequenceController_RestoreBindings_Prefix()
        {
            return !GodhomeManager.IsGodhomeModeActive;
        }

        [HarmonyPatch(typeof(BossSequenceController), nameof(BossSequenceController.ShouldUnlockGGMode), MethodType.Getter)]
        [HarmonyPrefix]
        public static bool BossSequenceController_ShouldUnlockGGMode_Prefix(ref bool __result)
        {
            if (!GodhomeManager.IsGodhomeModeActive) return true;
            __result = false;
            return false;
        }

        private static IEnumerator EmptyCoroutine() { yield break; }

        [HarmonyPatch(typeof(BossDoorChallengeCompleteUI), "ShowAchievements")]
        [HarmonyPrefix]
        public static bool BossDoorChallengeCompleteUI_ShowAchievements_Prefix(ref IEnumerator __result)
        {
            if (!GodhomeManager.IsGodhomeModeActive) return true;
            __result = EmptyCoroutine();
            return false;
        }

        [HarmonyPatch(typeof(TransitionPoint), "SceneGateExists")]
        [HarmonyPrefix]
        public static bool TransitionPoint_SceneGateExists_Prefix(string sceneName, ref bool __result)
        {
            if (Hk1Bridge.IsHk1GodhomeActive && Hk1Bridge.IsHk1Scene(sceneName))
            {
                __result = true;
                return false;
            }
            return true;
        }

        /// <summary>
        /// HK1 Godhome rooms use MapZone index 50, which exceeds Silksong's 42-entry SceneParticles array
        /// and would throw IndexOutOfRangeException during camera setup. Guard cleanly!
        /// </summary>
        [HarmonyPatch(typeof(SceneParticlesController), nameof(SceneParticlesController.EnableParticles))]
        [HarmonyPrefix]
        public static bool SceneParticlesController_EnableParticles_Prefix()
        {
            if (Hk1Bridge.IsCurrentlyInHk1Scene())
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(BossSequenceDoor), "Start")]
        [HarmonyPrefix]
        public static bool BossSequenceDoor_Start_Prefix(BossSequenceDoor __instance)
        {
            if (Hk1Bridge.SetupHk1PantheonDoorOnStart(__instance))
                return false;
            return true;
        }

        [HarmonyPatch(typeof(BossSequenceDoor), "SaveState")]
        [HarmonyPrefix]
        public static bool BossSequenceDoor_SaveState_Prefix(BossSequenceDoor __instance)
        {
            if (Hk1Bridge.IsHk1GodhomeActive && __instance != null && __instance.gameObject != null &&
                Hk1Bridge.IsHk1Scene(__instance.gameObject.scene.name))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(BossDoorChallengeUI), nameof(BossDoorChallengeUI.Setup))]
        [HarmonyPostfix]
        public static void BossDoorChallengeUI_Setup_Postfix(BossDoorChallengeUI __instance, BossSequenceDoor door)
        {
            Hk1Bridge.RegisterHk1Ui(__instance);
            Hk1Bridge.DressHk1DoorChallengeUi(__instance, door);
        }

        [HarmonyPatch(typeof(BossChallengeUI), nameof(BossChallengeUI.Setup))]
        [HarmonyPostfix]
        public static void BossChallengeUI_Setup_Postfix(BossChallengeUI __instance, BossStatue bossStatue)
        {
            Hk1Bridge.RegisterHk1Ui(__instance);
            Hk1Bridge.DressHk1StatueChallengeUi(__instance, bossStatue);
        }

        [HarmonyPatch(typeof(GameManager), "SetPausedState")]
        [HarmonyPostfix]
        public static void GameManager_SetPausedState_Postfix(GameManager __instance, bool value)
        {
            Hk1Bridge.OnGamePausedStateChanged(__instance, value);
        }

        [HarmonyPatch(typeof(BossDoorChallengeUI), nameof(BossDoorChallengeUI.Begin))]
        [HarmonyPrefix]
        public static bool BossDoorChallengeUI_Begin_Prefix(BossDoorChallengeUI __instance)
        {
            if (Hk1Bridge.IsHk1GodhomeActive && Hk1Bridge.IsCurrentlyInHk1Scene())
            {
                if (Hk1Bridge.HandleHk1PantheonDoorChallenge(__instance))
                {
                    return false;
                }
            }
            return true;
        }

        [HarmonyPatch(typeof(BossChallengeUI), nameof(BossChallengeUI.LoadBoss), new Type[] { typeof(int), typeof(bool) })]
        [HarmonyPrefix]
        public static bool BossChallengeUI_LoadBoss_Prefix(BossChallengeUI __instance, int level)
        {
            if (Hk1Bridge.IsHk1GodhomeActive && Hk1Bridge.IsCurrentlyInHk1Scene())
            {
                if (Hk1Bridge.HandleHk1StatueChallenge(__instance, level))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Replaces HK1's Hall of Gods Wall Plaque / Boss Summary Board beside the GG_Workshop entrance
        /// with all 56 Silksong + Sea of Sorrow bosses (clean names + real Attuned/Ascended/Radiant badges,
        /// fitted neatly across 4 columns with zero broken localization keys!).
        /// </summary>
        [HarmonyPatch(typeof(BossSummaryUI), nameof(BossSummaryUI.SetupUI))]
        [HarmonyPrefix]
        public static bool BossSummaryUI_SetupUI_Prefix(BossSummaryUI __instance)
        {
            Hk1Bridge.RegisterHk1Ui(__instance);
            if (!Hk1Bridge.IsHk1GodhomeActive || !Hk1Bridge.IsCurrentlyInHk1Scene())
                return true;

            GameObject template = __instance?.listItemTemplate;
            if (template == null) return true;

            try
            {
                // Clean any previously spawned rows
                Transform parent = template.transform.parent;
                if (parent != null)
                {
                    for (int i = parent.childCount - 1; i >= 0; i--)
                    {
                        var ch = parent.GetChild(i);
                        if (ch != null && ch.gameObject != template)
                            UnityEngine.Object.Destroy(ch.gameObject);
                    }
                }

                template.SetActive(true);
                var createdRows = new List<GameObject>();
                var bosses = BossCatalog.AllBosses;

                for (int i = 0; i < bosses.Count; i++)
                {
                    var b = bosses[i];
                    if (b == null) continue;
                    var c = Hk1WorkshopStatues.BuildCompletion(b, false);
                    int state = c.completedTier3 ? 4 : c.completedTier2 ? 3 : c.completedTier1 ? 2 : 1;

                    GameObject row = UnityEngine.Object.Instantiate(template, parent);
                    row.name = $"{template.name} ({b.Id})";

                    var img = row.GetComponentInChildren<Image>(true);
                    if (img != null && __instance.stateSprites != null && state < __instance.stateSprites.Length)
                    {
                        img.sprite = __instance.stateSprites[state];
                        img.SetNativeSize();
                    }

                    var txt = row.GetComponentInChildren<Text>(true);
                    if (txt != null)
                    {
                        txt.text = b.DisplayName;
                        txt.supportRichText = false;
                        txt.resizeTextForBestFit = true;
                        txt.resizeTextMinSize = 10;
                        txt.resizeTextMaxSize = Mathf.Max(14, txt.fontSize);
                    }

                    createdRows.Add(row);
                }

                // Scale 4-column grid height cleanly so all 56 bosses fit neatly on the tablet
                var grid = parent != null ? parent.GetComponent<GridLayoutGroup>() : null;
                if (grid != null && createdRows.Count > 0)
                {
                    const int columns = 4;
                    int rowsPerCol = Mathf.CeilToInt(createdRows.Count / (float)columns);
                    var rt = parent as RectTransform;
                    float step = grid.cellSize.y + grid.spacing.y;
                    int origPerCol = grid.constraint == GridLayoutGroup.Constraint.FixedRowCount
                        ? grid.constraintCount
                        : (rt != null && step > 0f ? Mathf.FloorToInt((rt.rect.height + grid.spacing.y) / step) : 11);

                    if (origPerCol > 0 && rowsPerCol > origPerCol)
                    {
                        float k = origPerCol / (float)rowsPerCol;
                        grid.cellSize = new Vector2(grid.cellSize.x, grid.cellSize.y * k);
                        grid.spacing = new Vector2(grid.spacing.x, grid.spacing.y * k);
                        if (grid.constraint == GridLayoutGroup.Constraint.FixedRowCount)
                            grid.constraintCount = rowsPerCol;

                        foreach (var row in createdRows)
                        {
                            foreach (var img in row.GetComponentsInChildren<Image>(true))
                            {
                                if (img?.rectTransform != null)
                                    img.rectTransform.sizeDelta *= k;
                            }
                            foreach (var t in row.GetComponentsInChildren<Text>(true))
                            {
                                if (t != null)
                                    t.fontSize = Mathf.Max(10, Mathf.FloorToInt(t.fontSize * k));
                            }
                        }
                    }
                }

                // Fix header title ("HALL OF GODS") and disable AutoLocalizeTextUI so !!CP3/GG_SUMMARY_TITLE!! NEVER returns!
                Hk1Bridge.FixAllMissingHk1UiTexts(__instance);
                foreach (var t in __instance.GetComponentsInChildren<Text>(true))
                {
                    if (t == null) continue;
                    string txt = t.text ?? "";
                    bool hasAutoLoc = false;
                    foreach (var mb in t.GetComponents<MonoBehaviour>())
                    {
                        if (mb != null && mb.GetType().Name.StartsWith("AutoLocalize", StringComparison.OrdinalIgnoreCase))
                        {
                            hasAutoLoc = true;
                            break;
                        }
                    }
                    if (txt.Contains("!!") || txt.IndexOf("SUMMARY", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (hasAutoLoc && t.transform.parent != parent))
                    {
                        Hk1Bridge.SetUiTextClean(t, "HALL OF GODS");
                    }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"BossSummaryUI_SetupUI warning: {ex.Message}");
            }
            finally
            {
                template.SetActive(false);
            }
            return false;
        }

        [HarmonyPatch(typeof(BossSummaryUI), nameof(BossSummaryUI.Show))]
        [HarmonyPostfix]
        public static void BossSummaryUI_Show_Postfix(BossSummaryUI __instance)
        {
            if (!Hk1Bridge.IsHk1GodhomeActive || __instance == null) return;
            Hk1Bridge.RegisterHk1Ui(__instance);
            Hk1Bridge.FixAllMissingHk1UiTexts(__instance);
            foreach (var t in __instance.GetComponentsInChildren<Text>(true))
            {
                if (t == null) continue;
                string txt = t.text ?? "";
                if (txt.Contains("!!") || txt.IndexOf("SUMMARY", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Hk1Bridge.SetUiTextClean(t, "HALL OF GODS");
                }
            }
        }
    }

    /// <summary>
    /// Negative cache for PlayMaker's ReflectionUtils.GetGlobalType & ActionData.GetActionType:
    /// PlayMaker explicitly removes missing types from its internal typeLookup instead of caching misses,
    /// causing every missing HK1 action in GG_Workshop (and across cloned statues) to re-scan every
    /// assembly/type in the AppDomain repeatedly. Caching misses cuts GG_Workshop / GG_Atrium load times dramatically!
    /// </summary>
    [HarmonyPatch]
    internal static class PlayMakerMissingTypeCachePatches
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _missingPlayMakerTypes =
            new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        private static bool _asmLoadHooked;

        private static void EnsureAssemblyLoadHook()
        {
            if (_asmLoadHooked) return;
            _asmLoadHooked = true;
            try
            {
                AppDomain.CurrentDomain.AssemblyLoad += (_, __) => _missingPlayMakerTypes.Clear();
            }
            catch { }
        }

        [HarmonyPatch(typeof(HutongGames.PlayMaker.ReflectionUtils), nameof(HutongGames.PlayMaker.ReflectionUtils.GetGlobalType), new[] { typeof(string) })]
        [HarmonyPrefix]
        public static bool ReflectionUtils_GetGlobalType_Prefix(string typeName, ref Type __result)
        {
            if (string.IsNullOrEmpty(typeName)) return true;
            EnsureAssemblyLoadHook();
            if (_missingPlayMakerTypes.ContainsKey(typeName))
            {
                __result = null;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HutongGames.PlayMaker.ReflectionUtils), nameof(HutongGames.PlayMaker.ReflectionUtils.GetGlobalType), new[] { typeof(string) })]
        [HarmonyPostfix]
        public static void ReflectionUtils_GetGlobalType_Postfix(string typeName, Type __result)
        {
            if (__result == null && !string.IsNullOrEmpty(typeName))
            {
                _missingPlayMakerTypes[typeName] = 1;
            }
        }

        [HarmonyPatch(typeof(HutongGames.PlayMaker.ActionData), nameof(HutongGames.PlayMaker.ActionData.GetActionType), new[] { typeof(string) })]
        [HarmonyPrefix]
        public static bool ActionData_GetActionType_Prefix(string actionName, ref Type __result)
        {
            if (string.IsNullOrEmpty(actionName)) return true;
            if (_missingPlayMakerTypes.ContainsKey(actionName))
            {
                __result = null;
                return false;
            }
            return true;
        }
    }
}
