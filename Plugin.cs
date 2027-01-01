// SPDX-License-Identifier: MPL-2.0
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SilkSongGodHome.Audio;
using SilkSongGodHome.Challenge;
using SilkSongGodHome.Core;
using SilkSongGodHome.Hk1;
using SilkSongGodHome.Hub;
using SilkSongGodHome.UI;
using UnityEngine;

namespace SilkSongGodHome
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(Hk1Bridge.RepackerPluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class GodhomePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.silksong.godhome";
        public const string PluginName = "Silksong Godhome";
        public const string PluginVersion = "2.1.6";

        public static GodhomePlugin Instance { get; private set; }
        public static ManualLogSource Log => Instance.Logger;

        public static ConfigEntry<KeyCode> ToggleMenuKey { get; private set; }
        public static ConfigEntry<KeyCode> QuickReturnHubKey { get; private set; }
        public static ConfigEntry<KeyCode> ToggleGodModeKey { get; private set; }
        public static ConfigEntry<bool> AllowGodhomeMenuInNormalSaves { get; private set; }
        public static ConfigEntry<bool> InfiniteToolsAndCurrencyInGodhome { get; private set; }
        public static ConfigEntry<bool> HideCurrencyHudInGodhome { get; private set; }
        public static ConfigEntry<float> AscendedHpMultiplier { get; private set; }
        public static ConfigEntry<float> RadiantHpMultiplier { get; private set; }
        public static ConfigEntry<bool> HasAppliedDefaultMenuTheme { get; private set; }
        public static ConfigEntry<bool> EnableGodhomeTransitionFx { get; private set; }
        public static ConfigEntry<bool> LifebloodRequiresBindings { get; private set; }
        public static ConfigEntry<bool> EnableHk1Godhome { get; private set; }
        public static ConfigEntry<string> Hk1GameDir { get; private set; }
        public static ConfigEntry<string> BossMusicMode { get; private set; }
        public static ConfigEntry<string> MainMenuMusicMode { get; private set; }
        public static ConfigEntry<string> GodhomeMainMenuMusicCue { get; private set; }
        public static ConfigEntry<string> UiLanguage { get; private set; }
        public static ConfigEntry<string> LegacyHintsHideMode { get; private set; }

        public static bool HideLegacyGuiHints
        {
            get
            {
                string m = (LegacyHintsHideMode?.Value ?? "Off").Trim();
                return string.Equals(m, "GUI", System.StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(m, "All", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool HideAllLegacyHintsAndHub
        {
            get
            {
                string m = (LegacyHintsHideMode?.Value ?? "Off").Trim();
                return string.Equals(m, "All", System.StringComparison.OrdinalIgnoreCase);
            }
        }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;

            ToggleMenuKey = Config.Bind(
                "Controls",
                "ToggleGodhomeMenuKey",
                KeyCode.F6,
                "Key to open/close the Godhome Hall of Gods & Pantheon overlay.");

            QuickReturnHubKey = Config.Bind(
                "Controls",
                "QuickReturnToHubKey",
                KeyCode.F7,
                "Emergency key to abort current boss/Pantheon fight and return to the Godhome Atrium.");

            ToggleGodModeKey = Config.Bind(
                "Controls",
                "ToggleGodModeKey",
                KeyCode.F8,
                "Hotkey to quickly toggle God Mode / Test Mode (Invulnerability) ON or OFF.");

            AllowGodhomeMenuInNormalSaves = Config.Bind(
                "General",
                "AllowGodhomeMenuInNormalSaves",
                false,
                "If false (default), Godhome only activates on dedicated Godhome Mode saves so your normal saves stay untouched.");

            InfiniteToolsAndCurrencyInGodhome = Config.Bind(
                "Gameplay",
                "InfiniteToolsAndCurrencyInGodhome",
                true,
                "Keep infinite Tool uses, Rosaries (999999), and Shell Shards (9999) active in Godhome Mode (Tools Binding still disables attack tools).");

            HideCurrencyHudInGodhome = Config.Bind(
                "UI",
                "HideCurrencyHudInGodhome",
                true,
                "Hide Rosary & Shell Shard counters on the Save Slot and HUD in Godhome Mode (Hollow Knight Godhome style).");

            AscendedHpMultiplier = Config.Bind(
                "Difficulty",
                "AscendedHpMultiplier",
                1.45f,
                "Boss HP multiplier on Ascended difficulty.");

            RadiantHpMultiplier = Config.Bind(
                "Difficulty",
                "RadiantHpMultiplier",
                1.60f,
                "Boss HP multiplier on Radiant (one-hit death) difficulty.");

            HasAppliedDefaultMenuTheme = Config.Bind(
                "UI",
                "HasAppliedDefaultMenuTheme",
                false,
                "Tracks whether the Godhome Main Menu background theme has been applied once on first launch. Players can freely switch menu styles anytime in Extras -> Menu Styles.");

            EnableGodhomeTransitionFx = Config.Bind(
                "UI",
                "EnableGodhomeTransitionFx",
                true,
                "Play the white flash and bell chime between fights.");

            LifebloodRequiresBindings = Config.Bind(
                "Gameplay",
                "LifebloodRequiresBindings",
                true,
                "Require 8/12/16 completed Pantheon Bindings to unlock 3/4/5 Lifeblood masks at Pantheon Rest Stops (authentic Hollow Knight Godhome rule).");

            EnableHk1Godhome = Config.Bind(
                "HollowKnight1",
                "EnableHk1Godhome",
                true,
                "If a compatible Unity 6 Hollow Knight installation and UnitySceneRepacker are installed locally, load HK1's GG_Atrium, GG_Workshop, GG_Atrium_Roof, and GG_Spa at runtime. Automatically falls back to Song_Enclave Sanctuary otherwise.");

            Hk1GameDir = Config.Bind(
                "HollowKnight1",
                "Hk1GameDir",
                "",
                "Optional custom Hollow Knight (Unity 6) installation folder path. Leave blank to auto-detect across Steam, XboxGames, GOG, and local drives.");

            BossMusicMode = Config.Bind(
                "Audio",
                "BossMusicMode",
                "Godhome",
                "Godhome boss fight music mode: 'Godhome' (plays the Godhome battle theme for all bosses and continuously across Pantheon fights without clashing with original boss music), 'AllNonUnique' (plays the Godhome theme only for bosses without a dedicated unique theme, preserving unique Silksong boss themes), or 'Original' (vanilla Silksong music only).");

            MainMenuMusicMode = Config.Bind(
                "Audio",
                "MainMenuMusicMode",
                "Auto",
                "Main Menu music mode: 'Auto' (default — plays Godhome menu music when the GODHOME menu theme is selected, original music otherwise), 'Godhome' (always plays Godhome menu music on the Main Menu), or 'Original' (always plays original Silksong title music).");

            GodhomeMainMenuMusicCue = Config.Bind(
                "Audio",
                "GodhomeMainMenuMusicCue",
                "CitadelHalls",
                "Original Silksong MusicCue played when the GODHOME Main Menu theme is selected (e.g. 'CitadelHalls', 'Enclave', 'Cradle', 'Shrine', or 'Title').");

            UiLanguage = Config.Bind(
                "UI",
                "Language",
                "en",
                "UI language: 'en' (English, default), 'tr' (Türkçe), or 'zh' (Simplified Chinese — AI-translated).");

            LegacyHintsHideMode = Config.Bind(
                "UI",
                "LegacyHintsHideMode",
                "Off",
                "Hide legacy Godhome hints/overlays: 'Off' (show normally), 'GUI' (hide top ESC bar, rest room prompts, banners & dev/god badges), or 'All' (also disables standalone Song_Enclave monuments/doors when HK1 is off). Hotkeys (Enter/F6/F1/F2) always stay active.");

            try
            {
                _harmony = new Harmony(PluginGuid);
                _harmony.PatchAll();
            }
            catch (System.Exception ex)
            {
                Logger.LogError($"Harmony PatchAll failed: {ex}");
                return;
            }

            // Attach persistent runtime controllers to BepInEx manager GameObject
            gameObject.AddComponent<GodhomeManager>();
            gameObject.AddComponent<GodhomeHubBuilder>();
            gameObject.AddComponent<GodhomeUI>();
            gameObject.AddComponent<GodhomeTransitionFx>();
            gameObject.AddComponent<ChallengeEnemyVault>();
            gameObject.AddComponent<ChallengeArenaEditor>();
            gameObject.AddComponent<ChallengeRoomRunner>();
            gameObject.AddComponent<ChallengeBrowserUI>();
            GodhomeBossMusic.Initialize(this);

            // Safe optional HK1 runtime detection & repacking (never fails mod startup if absent)
            try
            {
                Hk1Bridge.Initialize();
            }
            catch (System.Exception ex)
            {
                Logger.LogWarning($"Optional HK1 Bridge init skipped: {ex.Message}");
            }

            Logger.LogInfo($"{PluginName} v{PluginVersion} loaded! Create a new save and choose 'GODHOME' mode.");
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }
    }
}
