// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using SilkSongGodHome.Audio;
using SilkSongGodHome.Challenge;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hk1;
using SilkSongGodHome.Hub;
using SilkSongGodHome.Patches;
using SilkSongGodHome.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Core
{
    public enum GodhomeRunState
    {
        IdleInHub = 0,
        TransitioningToBoss = 1,
        FightingBoss = 2,
        BossVictoryDelay = 3,
        PantheonBenchRest = 4,
        ReturningToHub = 5
    }

    public class RunResultBanner
    {
        public string Title;
        public string Subtitle;
        public string Detail;
        public Color AccentColor;
        public float ExpireTime;
    }

    public class PantheonResultData
    {
        public string RomanNumeral;
        public string PantheonName;
        public int BossesDefeated;
        public float TotalTime;
        public PantheonBindings Bindings;
        public bool Hitless;
        public string CrestName;
    }

    /// <summary>
    /// Core runtime state machine driving Hall of Gods fights, 5 sequential Pantheons,
    /// Attuned/Ascended/Radiant scaling, Silksong Bindings, full Memory Locket unlocks,
    /// safe unpaused scene transitions, and full HUD/BindOrb synchronization.
    /// </summary>
    public class GodhomeManager : MonoBehaviour
    {
        public static GodhomeManager Instance { get; private set; }

        public GodhomeRunState State { get; private set; } = GodhomeRunState.IdleInHub;
        public BossEntry CurrentBoss { get; private set; }
        public BossDifficulty CurrentDifficulty { get; private set; } = BossDifficulty.Attuned;
        public PantheonEntry ActivePantheon { get; private set; }
        public PantheonBindings ActiveBindings { get; private set; } = PantheonBindings.None;
        public int CurrentPantheonBossIndex { get; private set; } = -1;

        public float FightElapsed { get; private set; }
        public float RunElapsed { get; private set; }
        public bool TookDamageInFight { get; set; }
        public bool TookDamageInRun { get; set; }

        public RunResultBanner ActiveBanner { get; private set; }
        public PantheonResultData ActivePantheonResult { get; private set; }
        private PantheonResultData _pendingPantheonResult;
        public float ActivePantheonResultShownTime { get; private set; }
        public bool IsStartingSceneTransitionInternal => _isStartingSceneTransition;

        public void DismissPantheonResult()
        {
            ActivePantheonResult = null;
        }

        public void NotifyTerminalBossVictory()
        {
            if (State == GodhomeRunState.FightingBoss && CurrentBoss != null)
            {
                _lastVictoryWasFallbackTimer = false;
                OnCurrentBossDefeated();
            }
        }

        private static bool _pendingLoadoutUnlock;
        private static bool _hasUnlockedLoadoutThisSession;
        private static bool _isReplenishingTools;
        public static bool IsInternalToolReplenish => _isReplenishingTools;

        /// <summary>
        /// Silksong's native HUD BlueHealth pool supports up to 8 normal Lifeblood masks
        /// (9+ triggers Plasmium Overdose / HUD pool exhaustion). Cap Godhome blue masks cleanly at 8!
        /// </summary>
        public const int MaxSafeBlueHealth = 8;

        public bool HasRefilledToolsInCurrentRestRoom { get; private set; }
        private bool _isStartingSceneTransition;
        private bool _forcingFreshStartReset;
        private bool _satOnRestBenchInRoom;
        private Coroutine _blueHealthSyncCoroutine;
        private float _nextMaskHudEnforceTime;
        private string _lastHandledSceneKey = "";
        private float _lastHandledSceneTime = -10f;
        public bool IsSuppressingCrestReset { get; private set; }
        public string PantheonActiveCrestId { get; private set; } = "";

        /// <summary>
        /// True while Godhome is adding/restoring Lifeblood masks (Rest Room Cocoons or Pantheon scene carryover)
        /// so stacking 9+ blue masks across Rest Rooms never accidentally triggers Silksong's Plasmium Overdose!
        /// </summary>
        public static bool IsAddingGodhomeBlueHealth { get; set; }

        private bool _sawActiveBossInScene;
        private bool _sawBossHealthManagerDeath;
        private bool _lastVictoryWasFallbackTimer;
        private float _allBossesDeadTimer;
        private float _sceneEnteredTime;
        private int _savedMaxHealth = 10;
        private int _savedSilkMax = 18;
        private int _savedSilkRegenMax = 3;
        private int _savedNeedleUpgrade = 4;

        // Pantheon HP & Silk carryover between consecutive bosses
        private bool _preserveVitalsForNextBoss;
        private int _carriedHealth = -1;
        private int _carriedBlueHealth = 0;
        private bool _carriedLifebloodOverdose = false;
        private int _carriedSilk = -1;

        private readonly HashSet<int> _scaledHealthManagers = new HashSet<int>();
        private float _nextSpecialBossCheckTime;
        private readonly List<PlayMakerFSM> _cachedSpecialBossFsms = new List<PlayMakerFSM>();
        private bool _cachedSpecialBossFsmsReady;
        private static readonly FieldInfo InitHpField = AccessTools.Field(typeof(HealthManager), "initHp");
        private static readonly FieldInfo BindOrbIsActiveField = AccessTools.Field(typeof(BindOrbHudFrame), "isActive");
        private static readonly MethodInfo BindOrbRefreshMethod =
            AccessTools.Method(typeof(BindOrbHudFrame), "Refresh", new[] { typeof(bool), typeof(bool) });
        private static readonly FieldInfo HeroCol2dField = AccessTools.Field(typeof(HeroController), "col2d");
        private static readonly FieldInfo HeroRb2dField = AccessTools.Field(typeof(HeroController), "rb2d");
        private static readonly FieldInfo UiScreenFaderField = AccessTools.Field(typeof(UIManager), "screenFader");
        private static readonly MethodInfo UiFadeScreenBlankerToMethod =
            AccessTools.Method(typeof(UIManager), "FadeScreenBlankerTo", new[] { typeof(float), typeof(float), typeof(float) });
        private static readonly MethodInfo UiSetScreenBlankerAlphaMethod =
            AccessTools.Method(typeof(UIManager), "SetScreenBlankerAlpha", new[] { typeof(float) });
        private static readonly FieldInfo CamCtrlFadeFsmField =
            AccessTools.Field(typeof(CameraController), "fadeFSM");

        private float _stuckBlackTimer;
        private float _lastObservedFaderAlpha;
        private bool _stuckBlackSoftAttempted;
        private string _lastWatchdogScene;

        private static int GetInitHp(HealthManager hm)
        {
            if (InitHpField != null)
            {
                try { return (int)InitHpField.GetValue(hm); } catch { }
            }
            return hm.hp;
        }

        private static void SetInitHp(HealthManager hm, int value)
        {
            if (InitHpField != null)
            {
                try { InitHpField.SetValue(hm, value); } catch { }
            }
        }

        public static bool IsGodhomeModeActive
        {
            get
            {
                var pd = PlayerData.instance;
                if (pd == null) return false;
                return pd.bossRushMode || GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value;
            }
        }

        public bool IsInGodhomeFight =>
            State == GodhomeRunState.FightingBoss ||
            State == GodhomeRunState.TransitioningToBoss ||
            State == GodhomeRunState.BossVictoryDelay ||
            (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying);

        /// <summary>
        /// True throughout an active Pantheon run (including entering/walking in the Rest Room and transitions into
        /// consecutive bosses), EXCEPT while actively sitting on a Rest Bench (which authentically clears blue masks
        /// in exchange for healing red HP / changing loadout — use the GG_Spa Hot Spring to heal without losing blue!).
        /// </summary>
        public bool ShouldPreserveBlueHealthNow =>
            !_forcingFreshStartReset &&
            IsGodhomeModeActive &&
            ActivePantheon != null &&
            !(HeroController.SilentInstance != null && HeroController.SilentInstance.IsInLifebloodState) &&
            (State == GodhomeRunState.TransitioningToBoss ||
             State == GodhomeRunState.FightingBoss ||
             State == GodhomeRunState.BossVictoryDelay ||
             (State == GodhomeRunState.PantheonBenchRest && !IsHeroCurrentlyAtBench()));

        public bool ShouldPreserveLifebloodStateNow =>
            !_forcingFreshStartReset &&
            IsGodhomeModeActive &&
            ActivePantheon != null &&
            (State == GodhomeRunState.TransitioningToBoss ||
             State == GodhomeRunState.FightingBoss ||
             State == GodhomeRunState.BossVictoryDelay ||
             (State == GodhomeRunState.PantheonBenchRest && !IsHeroCurrentlyAtBench()));

        public static bool IsHeroCurrentlyAtBench()
        {
            var pd = PlayerData.instance;
            return pd != null && pd.atBench;
        }

        /// <summary>
        /// Called when Hornet sits down on a Pantheon Rest Bench (GG_Spa or Sanctuary):
        /// authentically heals red HP (respecting Mask Binding), replenishes tools, and clears existing blue masks
        /// (just like a real bench — while preserving Crest stacks unless the player swaps Crests!).
        /// Players who want to keep existing blue masks in GG_Spa can soak in the Hot Spring instead of sitting!
        /// </summary>
        public void OnSatOnPantheonRestBench()
        {
            if (State != GodhomeRunState.PantheonBenchRest) return;
            _satOnRestBenchInRoom = true;
            _carriedBlueHealth = 0;
            _carriedLifebloodOverdose = false;
            if (_blueHealthSyncCoroutine != null)
            {
                try { StopCoroutine(_blueHealthSyncCoroutine); } catch { }
                _blueHealthSyncCoroutine = null;
            }

            var pd = PlayerData.instance;
            if (pd != null)
            {
                int targetMax = ActiveBindings.HasFlag(PantheonBindings.Mask) ? 5 : _savedMaxHealth;
                pd.maxHealth = targetMax;
                pd.maxHealthBase = targetMax;
                pd.health = targetMax;
                pd.healthBlue = 0;
            }

            _forcingFreshStartReset = true;
            try
            {
                if (GameManager.instance != null) GameManager.instance.QueuedBlueHealth = 0;
                HeroController.instance?.ResetLifebloodState();
                EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth);
                EventRegister.SendEvent(EventRegisterEvents.HeroHealedToMax);
                EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                // Sitting on any bench behaves like a normal bench: refills HP, clears blue masks,
                // and refills Tools ONLY when Tools Binding is NOT active!
                if (!IsToolsBindingActiveNow)
                {
                    ReplenishAllToolsFree();
                }
                EnforceMaskBindingHudSlots();
            }
            catch { }
            finally
            {
                _forcingFreshStartReset = false;
            }
        }

        /// <summary>
        /// Called right after HeroController.HitMaxBlueHealthBurst() completes the Plasmium/Lifeblood Overdose
        /// transformation: clears extra blue masks (PlayerData.healthBlue + HUD BlueHealth icons + carried state)
        /// so behavior matches vanilla Silksong cleanly.
        /// </summary>
        public void OnEnteredLifebloodOverdose()
        {
            _carriedBlueHealth = 0;
            if (_blueHealthSyncCoroutine != null)
            {
                try { StopCoroutine(_blueHealthSyncCoroutine); } catch { }
                _blueHealthSyncCoroutine = null;
            }
            try
            {
                if (GameManager.instance != null) GameManager.instance.QueuedBlueHealth = 0;
                if (PlayerData.instance != null) PlayerData.instance.healthBlue = 0;
                EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth);
                EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
            }
            catch { }
        }

        /// <summary>
        /// True during Pantheon boss-to-boss transitions and Pantheon Rest Rooms/Benches (NEVER on fresh Pantheon
        /// Boss #1 or Hall of Gods starts!) so Hunter's Crest focus stacks and other Crest states survive Rest Benches!
        /// </summary>
        public bool ShouldPreserveCrestStateNow =>
            !_forcingFreshStartReset &&
            IsGodhomeModeActive &&
            ActivePantheon != null &&
            (State == GodhomeRunState.PantheonBenchRest ||
             (State == GodhomeRunState.TransitioningToBoss && _preserveVitalsForNextBoss) ||
             IsSuppressingCrestReset);

        /// <summary>
        /// True whenever Mask Binding is actively enforced (both inside boss fights AND inside Pantheon Rest Rooms)
        /// so Barbed Bracelet, Fractured Mask, and HUD mask frames stay strictly capped at 4 masks!
        /// </summary>
        public bool IsMaskBindingActiveNow =>
            IsGodhomeModeActive &&
            ActivePantheon != null &&
            ActiveBindings.HasFlag(PantheonBindings.Mask) &&
            (IsInGodhomeFight || State == GodhomeRunState.PantheonBenchRest);

        /// <summary>
        /// True whenever Tools Binding is actively enforced (both inside boss fights AND inside Pantheon Rest Rooms)
        /// so Red/Blue/Yellow tools stay disabled and NEVER refill in Pantheon Rest Rooms!
        /// </summary>
        public bool IsToolsBindingActiveNow =>
            IsGodhomeModeActive &&
            ActivePantheon != null &&
            ActiveBindings.HasFlag(PantheonBindings.Tools) &&
            (IsInGodhomeFight || State == GodhomeRunState.PantheonBenchRest);

        /// <summary>
        /// True whenever Silk Binding is actively enforced (both inside boss fights AND inside Pantheon Rest Rooms)
        /// so Spool Extender & Weavelight never bypass the 9-silk (1 Bind) cap visually or mechanically!
        /// </summary>
        public bool IsSilkBindingActiveNow =>
            IsGodhomeModeActive &&
            ActivePantheon != null &&
            ActiveBindings.HasFlag(PantheonBindings.Silk) &&
            (IsInGodhomeFight || State == GodhomeRunState.PantheonBenchRest);

        public bool DeveloperModeEnabled { get; private set; }
        public bool DevInfiniteSilk { get; set; }
        public float DevDamageMultiplier { get; set; } = 1.0f;

        private int _devF2Streak;
        private float _devF2LastTime = -10f;
        private float _bossEntryInvulnUntil = -10f;

        public bool IsGodModeEnabled =>
            DeveloperModeEnabled && IsGodhomeModeActive && CurrentProgress != null && CurrentProgress.GodModeInvulnerable;

        /// <summary>
        /// Grants brief spawn safety upon entering any new boss room AND full invulnerability ONLY once
        /// the tink bell / white dream transition actually begins (so Hornet can still take damage or die
        /// cleanly during the post-kill death animation delay without softlocking!).
        /// </summary>
        public bool IsTransitionInvulnerable =>
            IsGodhomeModeActive &&
            (Time.unscaledTime < _bossEntryInvulnUntil ||
             State == GodhomeRunState.ReturningToHub ||
             _isStartingSceneTransition ||
             (GodhomeTransitionFx.Instance != null && GodhomeTransitionFx.Instance.IsTransitioningOut));

        public bool IsInvulnerableNow =>
            IsGodModeEnabled ||
            IsTransitionInvulnerable ||
            (ChallengeArenaEditor.Instance != null && ChallengeArenaEditor.Instance.IsEditing);

        public void EnableDeveloperMode()
        {
            DeveloperModeEnabled = true;
            Hk1Bridge.RefreshCurrentRoomPantheonLocks();
            UI.GodhomePauseMenu.OnDeveloperModeChanged(true);
            ShowBanner(
                GodhomeLocale.T("DEV_ENABLED_TITLE"),
                GodhomeLocale.T("DEV_ENABLED_SUB"),
                "",
                new Color(0.98f, 0.84f, 0.42f),
                2.5f);
        }

        public void DisableDeveloperMode()
        {
            DeveloperModeEnabled = false;
            DevInfiniteSilk = false;
            DevDamageMultiplier = 1.0f;
            if (CurrentProgress != null && CurrentProgress.GodModeInvulnerable)
            {
                CurrentProgress.GodModeInvulnerable = false;
                GodhomeStorage.Save(CurrentProgress);
            }
            CheatManager.Invincibility = CheatManager.InvincibilityStates.Off;
            if (PlayerData.instance != null)
                PlayerData.instance.isInvincible = false;
            ActiveBanner = null;
            Hk1Bridge.RefreshCurrentRoomPantheonLocks();
            UI.GodhomePauseMenu.OnDeveloperModeChanged(false);
        }

        public bool IsInHubScene
        {
            get
            {
                var gm = GameManager.instance;
                if (gm == null) return false;
                string s = gm.GetSceneNameString();
                return string.Equals(s, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) ||
                       Hk1Bridge.IsHk1Scene(s);
            }
        }

        public GodhomeSlotProgress CurrentProgress
        {
            get
            {
                int slot = GameManager.instance != null ? GameManager.instance.profileID : 1;
                return GodhomeStorage.Load(slot);
            }
        }

        public static void QueueFullLoadoutUnlock()
        {
            _pendingLoadoutUnlock = true;
            _hasUnlockedLoadoutThisSession = false;
        }

        /// <summary>
        /// Completely clears all in-memory Pantheon, Boss, Banner, and scene-dedup runtime state.
        /// Must be called when returning to Main Menu, deleting a save, starting a new save, or loading a save
        /// so a brand-new save NEVER inherits an active Pantheon/Rest/Boss state from a previous save!
        /// </summary>
        public void ResetSessionState()
        {
            try { StopAllCoroutines(); } catch { }
            GodhomeBossMusic.HoldFinalBossMusic(false);
            State = GodhomeRunState.IdleInHub;
            CurrentBoss = null;
            CurrentDifficulty = BossDifficulty.Attuned;
            ActivePantheon = null;
            ActiveBindings = PantheonBindings.None;
            CurrentPantheonBossIndex = -1;
            FightElapsed = 0f;
            RunElapsed = 0f;
            TookDamageInFight = false;
            TookDamageInRun = false;
            ActiveBanner = null;
            ActivePantheonResult = null;
            _pendingPantheonResult = null;
            _stuckBlackTimer = 0f;
            _lastObservedFaderAlpha = 0f;
            _stuckBlackSoftAttempted = false;
            _lastWatchdogScene = null;
            try { GodhomeTransitionFx.Instance?.ForceClear(); } catch { }
            try { GodhomeBossMusic.OnReturnedToHubOrMenu(); } catch { }
            _isStartingSceneTransition = false;
            _lastHandledSceneKey = "";
            _lastHandledSceneTime = -10f;
            _sawActiveBossInScene = false;
            _sawBossHealthManagerDeath = false;
            _lastVictoryWasFallbackTimer = false;
            _allBossesDeadTimer = 0f;
            _preserveVitalsForNextBoss = false;
            _carriedHealth = -1;
            _carriedBlueHealth = 0;
            _carriedSilk = -1;
            _scaledHealthManagers.Clear();
            _cachedSpecialBossFsms.Clear();
            _cachedSpecialBossFsmsReady = false;
            _hasUnlockedLoadoutThisSession = false;
            try { ChallengeArenaEditor.Instance?.NotifyAbortingToHub(); } catch { }
            try { ChallengeRoomRunner.Instance?.NotifyAbortingToHub(); } catch { }
            try { ChallengeBrowserUI.Instance?.Close(); } catch { }
            try { ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes(); } catch { }
            try { GodhomeUI.Instance?.SetMenuOpen(false); } catch { }
        }

        private void Awake()
        {
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // Silksong loads Addressables scenes with LoadSceneMode.Additive!
            if (string.IsNullOrEmpty(scene.name)) return;
            // Harvest before Start, and never dispatch a donor as a room entry.
            if (ChallengeEnemyVault.IsDonor(scene))
            {
                ChallengeEnemyVault.Instance.IsolateDonor(scene);
                return;
            }

            // Hide persistent GG_Workshop clone pool immediately when entering any other main scene!
            if (mode == LoadSceneMode.Single && !string.Equals(scene.name, Hk1Bridge.SceneWorkshop, StringComparison.OrdinalIgnoreCase))
            {
                Hk1WorkshopStatues.HideClonePool();
            }

            // Prepare custom dream entry doors, skip pre-boss waves, and install terminal death hooks
            // right inside sceneLoaded (before Start / EnterHero runs!) for BOTH main & additive boss scenes!
            if (IsGodhomeModeActive && IsInGodhomeFight && CurrentBoss != null)
            {
                if (string.Equals(scene.name, CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase) ||
                    scene.name.StartsWith(CurrentBoss.SceneName + "_", StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(CurrentBoss.ForceAdditiveScene) &&
                     string.Equals(scene.name, CurrentBoss.ForceAdditiveScene, StringComparison.OrdinalIgnoreCase)))
                {
                    ArenaEnhancements.PrepareOnSceneLoaded(scene, CurrentBoss);
                    GodhomeBossMusic.RouteArenaAudioSources(scene);
                }
                if (string.Equals(scene.name, CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase))
                {
                    try { GodhomeTransitionFx.Instance?.CoverScene(scene); } catch { }
                }
            }

            if (IsGodhomeModeActive && Hk1Bridge.IsHk1Scene(scene.name))
            {
                Hk1Bridge.OnEnteredHk1Scene(scene);
                if (string.Equals(scene.name, Hk1Bridge.SceneSpa, StringComparison.OrdinalIgnoreCase))
                {
                    try { GodhomeTransitionFx.Instance?.CoverScene(scene); } catch { }
                }
                NotifyEnteredScene(scene.name);
                return;
            }

            // Notify custom Challenge Forge editor / wave runner on arena scene load
            if (IsGodhomeModeActive)
            {
                if (ChallengeArenaEditor.Instance != null && ChallengeArenaEditor.Instance.IsEditing)
                    ChallengeArenaEditor.Instance.OnArenaSceneLoaded(scene);
                if (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying)
                    ChallengeRoomRunner.Instance.OnArenaSceneLoaded(scene);
            }

            if (string.Equals(scene.name, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) ||
                (CurrentBoss != null && string.Equals(scene.name, CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase)))
            {
                NotifyEnteredScene(scene.name);
            }
        }

        /// <summary>
        /// Called both from GameManager.FinishedEnteringScene() Harmony hook and SceneManager.sceneLoaded.
        /// Deduplicated within 0.6s per scene so it reliably runs ONCE on every room entry!
        /// </summary>
        public void NotifyEnteredScene(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return;
            if (ChallengeEnemyVault.IsDonor(sceneName) || ChallengeEnemyVault.IsDonor(SceneManager.GetActiveScene())) return;

            // CRITICAL FIX: Hitting spikes/lava (HazardRespawn) calls GameManager.FinishedEnteringScene()
            // inside the SAME boss room! Never treat a hazard respawn as entering a new scene,
            // otherwise it would heal Hornet, refill tools/Plasmium, and reset the fight timer!
            if (State == GodhomeRunState.FightingBoss && CurrentBoss != null &&
                string.Equals(sceneName, CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // Also ignore duplicate FinishedEnteringScene calls while already idle/resting in the Hub
            if ((State == GodhomeRunState.IdleInHub || State == GodhomeRunState.PantheonBenchRest) &&
                string.Equals(sceneName, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(sceneName, _lastHandledSceneKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (string.Equals(sceneName, _lastHandledSceneKey, StringComparison.OrdinalIgnoreCase) &&
                Time.unscaledTime - _lastHandledSceneTime < 0.6f)
            {
                return;
            }
            _lastHandledSceneKey = sceneName;
            _lastHandledSceneTime = Time.unscaledTime;

            _isStartingSceneTransition = false;
            _scaledHealthManagers.Clear();
            _cachedSpecialBossFsms.Clear();
            _cachedSpecialBossFsmsReady = false;
            _nextSpecialBossCheckTime = 0f;
            _sawActiveBossInScene = false;
            _sawBossHealthManagerDeath = false;
            _lastVictoryWasFallbackTimer = false;
            _allBossesDeadTimer = 0f;
            _sceneEnteredTime = Time.time;

            if (!IsGodhomeModeActive) return;

            GodhomePlugin.Log.LogInfo($"[Godhome] Entered scene '{sceneName}' (State={State}, CurrentBoss={CurrentBoss?.DisplayName ?? "none"})");
            StartCoroutine(HandlePostSceneLoadRoutine(sceneName));
        }

        private IEnumerator HandlePostSceneLoadRoutine(string sceneName)
        {
            // Wait until Silksong finishes scene transition so HeroController, RestBench,
            // and HUD objects are fully positioned and initialized (fixes initial-load NRE!)
            float waitElapsed = 0f;
            while (GameManager.instance != null && GameManager.instance.IsInSceneTransition && waitElapsed < 3.0f)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                waitElapsed += 0.05f;
            }
            yield return new WaitForSecondsRealtime(0.18f);

            if (!IsGodhomeModeActive) yield break;
            if ((ChallengeArenaEditor.Instance != null && ChallengeArenaEditor.Instance.IsEditing) ||
                (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying))
            {
                yield break;
            }

            // If we just entered HK1's authentic GG_End_Sequence Pantheon ceremony, keep HUD hidden,
            // fade IN cleanly so ALL original Hollow Knight ScreenSpaceCamera particles, binding flashes,
            // and core explosion animations render 1:1 on hudCamera!
            if (string.Equals(sceneName, Hk1Bridge.SceneEndSequence, StringComparison.OrdinalIgnoreCase))
            {
                try { GodhomeTransitionFx.Instance?.PlayTransitionIn(); } catch { }
                try { GameCameras.instance?.HUDOut(); } catch { }
                try
                {
                    if (GameCameras.instance != null)
                    {
                        if (GameCameras.instance.hudCamera != null)
                            GameCameras.instance.hudCamera.enabled = true;
                        if (GameCameras.instance.cameraFadeFSM != null)
                        {
                            GameCameras.instance.cameraFadeFSM.SendEvent("FADE IN");
                        }
                    }
                    if (ScreenFaderUtils.IsInBlack || ScreenFaderUtils.GetColour().a > 0.05f)
                    {
                        GameManager.instance?.FadeSceneIn();
                    }
                }
                catch { }

                yield return new WaitForSecondsRealtime(0.85f);
                try
                {
                    if (GameManager.instance != null &&
                        string.Equals(GameManager.instance.GetSceneNameString(), Hk1Bridge.SceneEndSequence, StringComparison.OrdinalIgnoreCase))
                    {
                        if (ScreenFaderUtils.IsInBlack || ScreenFaderUtils.GetColour().a > 0.05f)
                        {
                            ScreenFaderUtils.SetColour(Color.clear);
                            GameManager.instance.FadeSceneIn();
                        }

                        var endScene = SceneManager.GetActiveScene();
                        if (endScene.IsValid())
                        {
                            int visibleImgs = 0, totalImgs = 0, activeParts = 0;
                            string canvasInfo = "";
                            string uiInfo = "";
                            string rootList = "";
                            foreach (var r in endScene.GetRootGameObjects())
                            {
                                if (r == null) continue;
                                rootList += r.name + ",";
                                foreach (var c in r.GetComponentsInChildren<UnityEngine.Canvas>(true))
                                {
                                    if (c == null) continue;
                                    canvasInfo += $"{c.name}(mode={c.renderMode},cam={c.worldCamera?.name ?? "null"},dist={c.planeDistance:F1},sl={c.sortingLayerName}/{c.sortingLayerID},sf={c.scaleFactor:F2}) ";
                                }
                                foreach (var img in r.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                                {
                                    if (img == null) continue;
                                    totalImgs++;
                                    if (img.gameObject.activeInHierarchy && img.enabled && img.sprite != null && img.color.a > 0.02f)
                                        visibleImgs++;
                                }
                                foreach (var ps in r.GetComponentsInChildren<ParticleSystem>(true))
                                {
                                    if (ps != null && ps.gameObject.activeInHierarchy) activeParts++;
                                }
                                var completeUi = r.GetComponentInChildren<BossDoorChallengeCompleteUI>(true);
                                if (completeUi != null)
                                {
                                    string animSt = completeUi.animator != null && completeUi.animator.isActiveAndEnabled
                                        ? $"normT={completeUi.animator.GetCurrentAnimatorStateInfo(0).normalizedTime:F2}"
                                        : "noAnim";
                                    uiInfo = $"uiAct={completeUi.gameObject.activeInHierarchy},{animSt},timer='{completeUi.timerText?.text}'";
                                }
                            }
                            string camsInfo = "";
                            foreach (var cam in Camera.allCameras)
                            {
                                if (cam != null) camsInfo += $"{cam.name}(d={cam.depth},m={cam.cullingMask},rt={(cam.targetTexture != null ? 1 : 0)}) ";
                            }
                            float sfAlpha = -1f;
                            try
                            {
                                if (UIManager.instance != null &&
                                    AccessTools.Field(typeof(UIManager), "screenFader")?.GetValue(UIManager.instance) is CanvasGroup uiFader)
                                {
                                    sfAlpha = uiFader.alpha;
                                }
                            }
                            catch { }
                            GodhomePlugin.Log.LogInfo(
                                $"[Godhome HK1 EndSeq Live] {canvasInfo}| {uiInfo} | imgs={visibleImgs}/{totalImgs} | activePS={activeParts} | camFade={GameCameras.instance?.cameraFadeFSM?.ActiveStateName} | sfA={sfAlpha:F2} | roots=[{rootList}] | cams=[{camsInfo}]");
                        }
                    }
                }
                catch { }
                yield break;
            }

            // Only run full loadout unlock once per session (or when explicitly queued on new save),
            // NEVER mid-Pantheon or during boss fights (which would overwrite HP/Plasmium/Tools)!
            bool isHub = string.Equals(sceneName, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) ||
                         Hk1Bridge.IsHk1Scene(sceneName);
            bool isTargetBossScene = CurrentBoss != null &&
                string.Equals(sceneName, CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase);

            // Reveal our copyright-free Godhome Dream Transition once the new scene has entered!
            try { GodhomeTransitionFx.Instance?.PlayTransitionIn(); } catch { }

            if ((_pendingLoadoutUnlock || !_hasUnlockedLoadoutThisSession) &&
                (isHub || !IsInGodhomeFight))
            {
                EnsureFullGodhomeLoadout();
                _pendingLoadoutUnlock = false;
                _hasUnlockedLoadoutThisSession = true;
            }

            // If HK1 Godhome is active and the player landed in Song_Enclave (save file fallback or post-death respawn),
            // smoothly warp them straight into their exact HK1 Statue / Door / Atrium Bench!
            if (string.Equals(sceneName, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) &&
                (State == GodhomeRunState.IdleInHub || State == GodhomeRunState.ReturningToHub) &&
                Hk1Bridge.IsHk1GodhomeActive &&
                !_isStartingSceneTransition)
            {
                if (State == GodhomeRunState.ReturningToHub)
                {
                    State = GodhomeRunState.IdleInHub;
                    GodhomeBossMusic.OnReturnedToHubOrMenu();
                    RestoreCustomLoadoutStats();
                    ReplenishAllToolsFree();
                    HealHeroFull(respectMaskBinding: false);
                }

                var defaultHub = Hk1Bridge.GetDefaultHk1HubSpawn();
                string destScene = (!string.IsNullOrEmpty(Hk1Bridge.LastReturnScene) &&
                                    Hk1Bridge.TryLocateScene(Hk1Bridge.LastReturnScene) != null)
                    ? Hk1Bridge.LastReturnScene
                    : defaultHub.Scene;
                string destGate = (!string.IsNullOrEmpty(Hk1Bridge.LastReturnScene) &&
                                   !string.IsNullOrEmpty(Hk1Bridge.LastReturnGate) &&
                                   destScene == Hk1Bridge.LastReturnScene)
                    ? Hk1Bridge.LastReturnGate
                    : defaultHub.Gate;

                BeginSafeSceneTransition(destScene, destGate, isPantheonFinal: false, skipTransitionFx: true);
                yield break;
            }

            // Remove opening-sequence fatigue/collapse triggers in Moss Mother's room (Tut_03)
            if (string.Equals(sceneName, "Tut_03", StringComparison.OrdinalIgnoreCase))
            {
                SanitizeTut03FatigueObjects();
            }

            // Open any locked / one-way / lever entrance doors ONLY inside the target boss arena
            // (never run boss-room hooks if Hornet stepped out into an adjacent room like Bay_Cave_12!)
            if (isTargetBossScene && (State == GodhomeRunState.TransitioningToBoss || State == GodhomeRunState.FightingBoss))
            {
                // Grant 1.0s of room-entry invulnerability & clear ONLY lingering GG_Spa transition gate locks
                // (enterWithoutInput / !acceptingInput when controlReqlinquished is FALSE).
                // NEVER call ForceUnlockHeroCombatAndInput when controlReqlinquished is true, or we break Boss Roar Locks!
                _bossEntryInvulnUntil = Time.unscaledTime + 1.0f;
                var heroEntry = HeroController.instance;
                if (heroEntry != null && !heroEntry.controlReqlinquished &&
                    (heroEntry.enterWithoutInput || !heroEntry.acceptingInput))
                {
                    try
                    {
                        heroEntry.EnterWithoutInput(false);
                        heroEntry.AcceptInput();
                    }
                    catch { }
                }

                OpenAllBlockingDoorsInScene(sceneName);
                if (CurrentBoss.Id == "tormented_trobbio")
                {
                    EnsureTormentedTrobbioStageReady();
                }
                else if (CurrentBoss.Id == "pinstress")
                {
                    EnsurePinstressArenaReady();
                    StartCoroutine(EnsureGenericBossEntryTriggersRoutine(CurrentBoss));
                }
                else if (CurrentBoss.Id == "lost_garmond")
                {
                    EnsureLostGarmondArenaReady();
                }
                else if (CurrentBoss.Id == "captain_blueblood_final")
                {
                    StartCoroutine(EnsureCaptainBluebloodHatcheryReadyRoutine());
                    StartCoroutine(MonitorCaptainBluebloodBoundsRoutine(CurrentBoss.Id));
                }
                else if (CurrentBoss.Id == "captain_blueblood_bay")
                {
                    StartCoroutine(EnsureGenericBossEntryTriggersRoutine(CurrentBoss));
                    StartCoroutine(MonitorCaptainBluebloodBoundsRoutine(CurrentBoss.Id));
                }
                else if (CurrentBoss.Id == "abersham")
                {
                    StartCoroutine(EnsureGenericBossEntryTriggersRoutine(CurrentBoss));
                    StartCoroutine(MonitorAbershamFallRescueRoutine());
                }
                else if (CurrentBoss.Id == "plasmalax")
                {
                    StartCoroutine(EnsurePlasmalaxSpawnAboveWaterRoutine());
                }
                else if (CurrentBoss.Id == "skull_tyrant_invasion")
                {
                    StartCoroutine(EnsureSkullTyrantInvasionReadyRoutine());
                }
                else if (CurrentBoss.Id == "garmond_zaza")
                {
                    StartCoroutine(EnsureGarmondZazaArenaReadyRoutine());
                }
                else if (CurrentBoss.Id == "shakra")
                {
                    StartCoroutine(EnsureShakraArenaReadyRoutine());
                }
                else
                {
                    StartCoroutine(EnsureGenericBossEntryTriggersRoutine(CurrentBoss));
                }

                // Re-check black room masks & darkness once more after additive sub-scenes finish loading
                StartCoroutine(DelayedUncoverArenaMasksRoutine(sceneName));
                // Replay overlapping PlayMaker Trigger2dEvent entries once Hornet is in position
                // (immediately closes Cogwork Dancers doors & triggers Crawfather's Battle Start without moving!)
                if (CurrentBoss != null && CurrentBoss.HasCustomDreamEntry)
                {
                    StartCoroutine(ArenaEnhancements.ReplayOverlappingFsmEnterTriggersRoutine(CurrentBoss));
                }
            }
            else if (!isHub && !isTargetBossScene && State == GodhomeRunState.FightingBoss && CurrentBoss != null)
            {
                ShowBanner(
                    "LEFT BOSS ARENA",
                    $"Walk back into {CurrentBoss.DisplayName}'s room, or press [{GodhomePlugin.QuickReturnHubKey.Value}] for Atrium.",
                    "",
                    new Color(0.95f, 0.78f, 0.35f),
                    4.5f);
            }

            if (isHub)
            {
                bool returningFromBossOrRest =
                    State == GodhomeRunState.ReturningToHub ||
                    State == GodhomeRunState.PantheonBenchRest;

                // Always clear memory-scene flag upon entering any Hub scene so post-death transitions
                // never leak ForceCurrentSceneIsMemory(true) into GG_Atrium / Song_Enclave!
                try { GameManager.instance?.ForceCurrentSceneIsMemory(false); } catch { }

                if (State == GodhomeRunState.ReturningToHub)
                {
                    State = GodhomeRunState.IdleInHub;
                    if (Hk1Bridge.IsHk1Scene(sceneName))
                    {
                        Hk1Bridge.ClearLastReturnSpot();
                    }
                }
                else if (State == GodhomeRunState.PantheonBenchRest)
                {
                    // Do NOT auto-heal HP, Silk, or reset Lifeblood on entering the Rest Room!
                    // Sitting on the Bench behaves like a normal bench (heals red HP, refills tools, clears blue masks);
                    // soaking in GG_Spa's Hot Spring heals red HP & Silk without touching blue masks or refilling tools.
                    _satOnRestBenchInRoom = false;
                    ApplyRunBindingsToPlayer();
                    RestoreCarriedVitals();
                    if (_carriedBlueHealth > 0)
                    {
                        StartCoroutine(ReassertBlueHealthInRestRoomRoutine(_carriedBlueHealth));
                    }
                }

                // Never let HK1 scene names stay in PlayerData respawn fields after arriving!
                if (Hk1Bridge.IsHk1Scene(sceneName) && PlayerData.instance != null)
                {
                    var pdSafe = PlayerData.instance;
                    if (Hk1Bridge.IsHk1Scene(pdSafe.respawnScene))
                    {
                        pdSafe.respawnScene = GodhomeHubBuilder.HubSceneName;
                        pdSafe.respawnMarkerName = GodhomeHubBuilder.HubDefaultRespawnMarker;
                    }
                    if (Hk1Bridge.IsHk1Scene(pdSafe.nonLethalRespawnScene))
                    {
                        pdSafe.nonLethalRespawnScene = GodhomeHubBuilder.HubSceneName;
                        pdSafe.nonLethalRespawnMarker = GodhomeHubBuilder.HubDefaultRespawnMarker;
                    }
                }

                if (State == GodhomeRunState.IdleInHub)
                {
                    // Promote pending non-HK1 Pantheon Result Screen ONLY AFTER the boss scene has closed
                    // and we have cleanly entered the Hub!
                    if (_pendingPantheonResult != null)
                    {
                        ActivePantheonResult = _pendingPantheonResult;
                        ActivePantheonResultShownTime = Time.unscaledTime;
                        _pendingPantheonResult = null;
                    }

                    GodhomeBossMusic.OnReturnedToHubOrMenu();
                    var pdClean = PlayerData.instance;
                    if (pdClean != null)
                    {
                        pdClean.IsSilkSpoolBroken = false;
                        pdClean.HeroCorpseScene = "";
                        pdClean.HeroCorpseMoneyPool = 0;
                    }
                    RestoreCustomLoadoutStats();
                    ReplenishAllToolsFree();
                    HealHeroFull(respectMaskBinding: false);
                }

                // ONLY run cutscene/bind/water physics recovery when returning from a boss/rest OR when genuinely
                // stuck in a broken state — NEVER interrupt normal door/tube transitions (e.g. dropping down from
                // Song_Enclave_Tube, where zeroing velocity & clearing cState.transitioning bounces Hornet back up!).
                var hero = HeroController.instance;
                if (hero != null)
                {
                    bool genuinelyBroken =
                        hero.transform.position.y < -100f ||
                        (hero.cState != null && (hero.cState.isBinding || hero.cState.swimming || hero.cState.dead || hero.cState.hazardDeath));

                    if (returningFromBossOrRest || genuinelyBroken)
                    {
                        float tWait = 0f;
                        while (hero != null && hero.cState != null && hero.cState.transitioning && tWait < 1.2f)
                        {
                            yield return new WaitForSecondsRealtime(0.05f);
                            tWait += 0.05f;
                        }
                        if (hero != null)
                        {
                            // Always restore physics colliders, gravity, dead flags & camera focus (prevents post-death
                            // noclip & detached camera!), while preserving Bench Seating / Prostrate wake-up control lock!
                            bool keepHk1EntryPose = Hk1Bridge.IsHk1EntryPosePending ||
                                                    (PlayerData.instance != null && PlayerData.instance.atBench);
                            RecoverHeroFromCutsceneOrBind(hero, preserveControlAndAnim: keepHk1EntryPose);
                        }
                    }
                    else if (string.Equals(sceneName, Hk1Bridge.SceneRoof, StringComparison.OrdinalIgnoreCase))
                    {
                        // Let Hornet's upward bot1 shaft jump arc finish landing cleanly on the roof ledge FIRST
                        // (NEVER call RecoverHeroFromCutsceneOrBind / ResetVelocity mid-jump, which drops her back down!).
                        float tWait = 0f;
                        while (hero != null &&
                               ((GameManager.instance != null && GameManager.instance.IsInSceneTransition) ||
                                (hero.cState != null && hero.cState.transitioning)) &&
                               tWait < 1.8f)
                        {
                            yield return new WaitForSecondsRealtime(0.05f);
                            tWait += 0.05f;
                        }
                        yield return new WaitForSecondsRealtime(0.15f);
                        if (hero != null && !Hk1Bridge.IsAnyHk1ChallengeUiOpen() &&
                            string.Equals(GameManager.instance?.GetSceneNameString(), Hk1Bridge.SceneRoof, StringComparison.OrdinalIgnoreCase))
                        {
                            Hk1Bridge.ForceUnlockHeroCombatAndInput(hero);
                            GodhomePlugin.Log.LogInfo("[Godhome HK1] Unlocked hero controls, attack, spells & tools cleanly after landing in GG_Atrium_Roof.");
                        }
                    }
                }
                EnsureScreenFadedIn();
            }
            else if (State == GodhomeRunState.TransitioningToBoss && isTargetBossScene)
            {
                BeginActiveBossMonitoring();
            }

            // Always clear any lingering movement/jump/weakness debuffs (walk zone, maggots, frost, updraft,
            // conveyor, gravity scale, cutscene flags) that could carry over between Pantheon bosses!
            if (HeroController.instance != null)
            {
                SanitizeHeroMovementState(HeroController.instance);
            }

            // Force-refresh Silksong's FULL HUD (without healing if carrying over Pantheon vitals!)
            RefreshGodhomeHud(logDetails: true);
            yield return new WaitForSecondsRealtime(0.55f);
            if (IsGodhomeModeActive)
            {
                if (string.Equals(sceneName, "Tut_03", StringComparison.OrdinalIgnoreCase))
                {
                    SanitizeTut03FatigueObjects();
                }
                if (isTargetBossScene && State == GodhomeRunState.FightingBoss)
                {
                    // Do NOT re-run OpenAllBlockingDoorsInScene here at t=0.55s: boss entry triggers
                    // (such as Chef Lugoli's GONG HIT at t=0.50s) have ALREADY locked the arena gates!
                    ArenaEnhancements.FinalizeAfterEntry(SceneManager.GetActiveScene(), CurrentBoss);
                    if (CurrentBoss != null && CurrentBoss.Id == "tormented_trobbio")
                    {
                        EnsureTormentedTrobbioStageReady();
                    }
                    else if (CurrentBoss != null && CurrentBoss.Id == "pinstress")
                    {
                        EnsurePinstressArenaReady();
                    }
                    else if (CurrentBoss != null && CurrentBoss.Id == "lost_garmond")
                    {
                        EnsureLostGarmondArenaReady();
                    }
                    else if (CurrentBoss != null && CurrentBoss.Id == "captain_blueblood_final")
                    {
                        EnsureCaptainBluebloodHatcheryReady();
                    }
                }
                // Re-sanitize movement/gravity AFTER scene transition has fully finished (cState.transitioning == false!)
                if (HeroController.instance != null)
                {
                    SanitizeHeroMovementState(HeroController.instance);
                }
                // Failsafe: if a custom-fade arrival door (like Bay_Treasure_Island's door_arrive)
                // left the screen stuck in black after transition finished, fade it in cleanly!
                EnsureScreenFadedIn();
                RefreshGodhomeHud(logDetails: false);
            }
        }

        private static bool _hasBaselineHeroMovement;
        private static float _baseDefaultGravity;
        private static float _baseJumpSpeed;
        private static int _baseJumpSteps;
        private static int _baseJumpStepsMin;
        private static float _baseRunSpeed;
        private static float _baseWalkSpeed;

        private static readonly FieldInfo HeroExtraAirVelField = AccessTools.Field(typeof(HeroController), "extraAirMoveVelocities");
        private static readonly FieldInfo HeroUseUpdraftJumpField = AccessTools.Field(typeof(HeroController), "useUpdraftExitJumpSpeed");
        private static readonly FieldInfo HeroDashStabBounceField = AccessTools.Field(typeof(HeroController), "isDashStabBouncing");
        private static readonly FieldInfo HeroDoFullJumpField = AccessTools.Field(typeof(HeroController), "doFullJump");
        private static readonly MethodInfo HeroSetLockStatesMethod = AccessTools.Method(typeof(HeroController), "SetLockStates");
        private static readonly MethodInfo HeroOnInkEndedMethod = AccessTools.Method(typeof(HeroController), "OnInkEnded");
        private static readonly MethodInfo HeroUpdateConfigMethod = AccessTools.Method(typeof(HeroController), "UpdateConfig");
        private static readonly FieldInfo BattleSceneStartedCheckField = AccessTools.Field(typeof(BattleScene), "started");

        /// <summary>
        /// Clears any lingering environmental, physics, or status debuffs (walk zone, maggots, frost,
        /// updraft, wind, conveyor, salt, ink, altered gravity/drag, HeroLockStates, extraAirMoveVelocities,
        /// stun, weakened/cloakless crest, or altered jump/speed constants) between rooms/Pantheon fights
        /// so Hornet NEVER gets stuck with reduced jump height or slow movement!
        /// </summary>
        public static void SanitizeHeroMovementState(HeroController hero)
        {
            if (hero == null) return;

            var fixes = new List<string>();

            // 1. Capture clean baseline movement constants once, and restore if anything ever reduced them!
            try
            {
                if (!_hasBaselineHeroMovement && hero.DEFAULT_GRAVITY > 0.1f && hero.JUMP_SPEED > 1f && hero.JUMP_STEPS > 1)
                {
                    _baseDefaultGravity = hero.DEFAULT_GRAVITY;
                    _baseJumpSpeed = hero.JUMP_SPEED;
                    _baseJumpSteps = hero.JUMP_STEPS;
                    _baseJumpStepsMin = hero.JUMP_STEPS_MIN;
                    _baseRunSpeed = hero.RUN_SPEED;
                    _baseWalkSpeed = hero.WALK_SPEED;
                    _hasBaselineHeroMovement = true;
                }
                else if (_hasBaselineHeroMovement)
                {
                    if (!Mathf.Approximately(hero.DEFAULT_GRAVITY, _baseDefaultGravity))
                    {
                        fixes.Add($"DEFAULT_GRAVITY({hero.DEFAULT_GRAVITY:F2}->{_baseDefaultGravity:F2})");
                        hero.DEFAULT_GRAVITY = _baseDefaultGravity;
                    }
                    if (!Mathf.Approximately(hero.JUMP_SPEED, _baseJumpSpeed))
                    {
                        fixes.Add($"JUMP_SPEED({hero.JUMP_SPEED:F2}->{_baseJumpSpeed:F2})");
                        hero.JUMP_SPEED = _baseJumpSpeed;
                    }
                    if (hero.JUMP_STEPS != _baseJumpSteps)
                    {
                        fixes.Add($"JUMP_STEPS({hero.JUMP_STEPS}->{_baseJumpSteps})");
                        hero.JUMP_STEPS = _baseJumpSteps;
                    }
                    if (hero.JUMP_STEPS_MIN != _baseJumpStepsMin)
                    {
                        hero.JUMP_STEPS_MIN = _baseJumpStepsMin;
                    }
                    if (!Mathf.Approximately(hero.RUN_SPEED, _baseRunSpeed))
                    {
                        fixes.Add($"RUN_SPEED({hero.RUN_SPEED:F2}->{_baseRunSpeed:F2})");
                        hero.RUN_SPEED = _baseRunSpeed;
                    }
                    if (!Mathf.Approximately(hero.WALK_SPEED, _baseWalkSpeed))
                    {
                        hero.WALK_SPEED = _baseWalkSpeed;
                    }
                }
            }
            catch { }

            var pd = PlayerData.instance;
            if (pd != null)
            {
                pd.act3_wokeUp = true;
                pd.act3_enclaveWakeSceneCompleted = true;
                if (string.IsNullOrEmpty(pd.CurrentCrestID) ||
                    pd.CurrentCrestID == "Cloakless" ||
                    pd.CurrentCrestID == "Cursed")
                {
                    fixes.Add($"Crest({pd.CurrentCrestID}->Hunter)");
                    pd.CurrentCrestID = GlobalSettings.Gameplay.HunterCrest3 != null
                        ? GlobalSettings.Gameplay.HunterCrest3.name
                        : "Hunter";
                    try { HeroUpdateConfigMethod?.Invoke(hero, null); } catch { }
                }
                else
                {
                    try
                    {
                        if (hero.Config != null && hero.Config.ForceBareInventory)
                        {
                            fixes.Add("Config(ForceBareInventory->UpdateConfig)");
                            HeroUpdateConfigMethod?.Invoke(hero, null);
                        }
                    }
                    catch { }
                }
            }

            // 2. Clear native status debuffs, walk zone, water/spring state, and StatusVignette stacks
            try
            {
                if (hero.cState != null && hero.cState.inWalkZone) fixes.Add("inWalkZone");
                hero.SetWalkZone(false);
            }
            catch { }
            try
            {
                if (hero.cState != null && hero.cState.isMaggoted) fixes.Add("isMaggoted");
                hero.SetIsMaggoted(false);
                try { HeroResetMaggotCharmMethod?.Invoke(hero, null); } catch { }
                if (MaggotRegionInsideRegionsField?.GetValue(null) is System.Collections.IList mList && mList.Count > 0)
                    mList.Clear();
                ClearStaleSilkSpoolState(SilkSpool.Instance);
                SilkSpool.Instance?.RefreshSilk();
            }
            catch { }
            try { hero.SetFrostAmount(0f); } catch { }
            try { hero.ResetSaltEffect(); } catch { }
            try { hero.ResetUpdraft(); } catch { }
            try { HeroOnInkEndedMethod?.Invoke(hero, null); } catch { }
            try
            {
                StatusVignette.SetTempStatusSpeedModifier(StatusVignette.TempStatusTypes.Inked, 1f);
                StatusVignette.RemoveStatus(StatusVignette.StatusTypes.Maggoted);
                StatusVignette.RemoveStatus(StatusVignette.StatusTypes.InMaggotRegion);
                StatusVignette.RemoveStatus(StatusVignette.StatusTypes.InFrostWater);
                StatusVignette.RemoveStatus(StatusVignette.StatusTypes.Voided);
                StatusVignette.RemoveStatus(StatusVignette.StatusTypes.InCoalRegion);
            }
            catch { }
            try { Hk1SpringSurface.DropFeet(); } catch { }
            try { hero.IsStunned = false; } catch { }
            try { hero.ForceClampTerminalVelocity = false; } catch { }
            try { hero.conveyorSpeed = 0f; } catch { }
            try { hero.exitedSwimming = false; } catch { }
            try { hero.exitedSuperDashing = false; } catch { }
            try { hero.exitedQuake = false; } catch { }
            try { hero.exitedSprinting = false; } catch { }
            try { HeroUseUpdraftJumpField?.SetValue(hero, false); } catch { }
            try { HeroDashStabBounceField?.SetValue(hero, false); } catch { }
            try { HeroDoFullJumpField?.SetValue(hero, false); } catch { }

            try
            {
                if (HeroExtraAirVelField?.GetValue(hero) is System.Collections.IList airList && airList.Count > 0)
                {
                    fixes.Add($"extraAirMoveVelocities({airList.Count})");
                    airList.Clear();
                }
            }
            catch { }

            try
            {
                if (hero.cState != null)
                {
                    if (hero.cState.fakeHurt) fixes.Add("fakeHurt");
                    hero.cState.inWalkZone = false;
                    hero.cState.isMaggoted = false;
                    hero.cState.isFrosted = false;
                    hero.cState.inFrostRegion = false;
                    hero.cState.inWindRegion = false;
                    hero.cState.inUpdraft = false;
                    hero.cState.inAcid = false;
                    hero.cState.inSaltWater = false;
                    hero.cState.isSalted = false;
                    hero.cState.onConveyor = false;
                    hero.cState.onConveyorV = false;
                    hero.cState.inConveyorZone = false;
                    hero.cState.preventDash = false;
                    hero.cState.preventBackDash = false;
                    hero.cState.fakeHurt = false;
                    hero.cState.isInCutsceneMovement = false;
                    hero.cState.isCaptured = false;
                    hero.cState.isInCancelableFSMMove = false;
                    hero.cState.downSpikeRecovery = false;
                    hero.cState.mantleRecovery = false;
                    hero.cState.shuttleCock = false;
                    hero.cState.umbrellaFloating = false;
                    hero.cState.floating = false;
                    hero.cState.bouncing = false;
                    hero.cState.shroomBouncing = false;
                    hero.cState.willHardLand = false;
                }
            }
            catch { }

            // 3. Clear HeroLockStates (GravityLocked prevents AffectedByGravity from working!) and restore
            //    exact Rigidbody2D gravityScale & linearDamping in the right order!
            try
            {
                if (hero.HeroLockState != GlobalEnums.HeroLockStates.None)
                {
                    fixes.Add($"HeroLockState({hero.HeroLockState}->None)");
                    HeroSetLockStatesMethod?.Invoke(hero, new object[] { GlobalEnums.HeroLockStates.None });
                }
            }
            catch { }

            try
            {
                // NEVER re-enable gravity while Hornet is seated on a RestBench (otherwise she sinks through
                // the bench into the floor with only her head sticking out!).
                bool restingOnBench = PlayerData.instance != null && PlayerData.instance.atBench;
                if (!restingOnBench)
                {
                    var rb = (HeroRb2dField?.GetValue(hero) as Rigidbody2D) ?? hero.GetComponent<Rigidbody2D>();
                    if (rb != null)
                    {
                        if (rb.linearDamping > 0.001f)
                        {
                            fixes.Add($"linearDamping({rb.linearDamping:F2}->0)");
                            rb.linearDamping = 0f;
                        }
                        if (hero.DEFAULT_GRAVITY > 0.1f &&
                            Mathf.Abs(rb.gravityScale - hero.DEFAULT_GRAVITY) > 0.05f &&
                            (hero.cState == null || !hero.cState.transitioning))
                        {
                            fixes.Add($"gravityScale({rb.gravityScale:F2}->{hero.DEFAULT_GRAVITY:F2})");
                        }
                    }

                    // IMPORTANT: AffectedByGravity(true) FIRST, then ResetGravity() so rb2d.gravityScale = DEFAULT_GRAVITY!
                    hero.AffectedByGravity(true);
                    hero.ResetGravity();
                    if (rb != null && hero.DEFAULT_GRAVITY > 0.1f)
                    {
                        rb.gravityScale = hero.DEFAULT_GRAVITY;
                        rb.linearDamping = 0f;
                    }
                }
            }
            catch { }

            if (fixes.Count > 0)
            {
                GodhomePlugin.Log.LogInfo($"[Godhome] Sanitized lingering hero state: {string.Join(", ", fixes)}");
            }
        }

        private static CanvasGroup TryGetUiScreenFader()
        {
            try
            {
                if (UIManager.instance != null &&
                    UiScreenFaderField?.GetValue(UIManager.instance) is CanvasGroup cg)
                {
                    return cg;
                }
            }
            catch { }
            return null;
        }

        private static SpriteRenderer TryGetDistinctCameraFadeSprite()
        {
            try
            {
                var gm = GameManager.instance;
                var camFadeFsm = GameCameras.instance?.cameraFadeFSM;
                if (camFadeFsm != null && (gm == null || !ReferenceEquals(camFadeFsm, gm.screenFader_fsm)))
                {
                    var faderGo = camFadeFsm.FsmVariables?.GetFsmGameObject("Screen Fader")?.Value;
                    if (faderGo != null)
                        return faderGo.GetComponent<SpriteRenderer>();
                }
                var camCtrl = GameCameras.instance?.cameraController;
                if (camCtrl != null && CamCtrlFadeFsmField?.GetValue(camCtrl) is PlayMakerFSM ctrlFadeFsm &&
                    ctrlFadeFsm != null && !ReferenceEquals(ctrlFadeFsm, camFadeFsm) && (gm == null || !ReferenceEquals(ctrlFadeFsm, gm.screenFader_fsm)))
                {
                    var faderGo = ctrlFadeFsm.FsmVariables?.GetFsmGameObject("Screen Fader")?.Value;
                    if (faderGo != null)
                        return faderGo.GetComponent<SpriteRenderer>();
                }
                if (gm?.screenFader_fsm != null)
                {
                    var faderGo = gm.screenFader_fsm.FsmVariables?.GetFsmGameObject("Screen Fader")?.Value;
                    if (faderGo != null)
                        return faderGo.GetComponent<SpriteRenderer>();
                }
            }
            catch { }
            return null;
        }

        public static void EnsureScreenFadedIn(bool forceImmediateIfStuck = false, float minAlpha = 0.95f)
        {
            try
            {
                var gm = GameManager.instance;
                if (gm == null || gm.IsInSceneTransition || GameManager.IsWaitingForSceneReady)
                    return;
                if ((Instance != null && Instance._isStartingSceneTransition) ||
                    (GodhomeTransitionFx.Instance != null && GodhomeTransitionFx.Instance.IsTransitionActive))
                    return;

                float threshold = forceImmediateIfStuck ? Mathf.Min(minAlpha, 0.85f) : minAlpha;
                bool intervened = false;

                // Layer 1: ScreenFaderUtils (covers black, white, tinted, or stuck high-alpha fades!)
                Color cur = ScreenFaderUtils.GetColour();
                if (cur.a >= threshold)
                {
                    if (forceImmediateIfStuck)
                    {
                        ScreenFaderUtils.SetColour(Color.clear);
                    }
                    else
                    {
                        // Fade smoothly from current alpha to clear — NEVER call GameManager.FadeSceneIn(),
                        // which resets alpha back to 1.0 black and causes a black flash!
                        ScreenFaderUtils.Fade(cur, Color.clear, 0.30f);
                    }
                    intervened = true;
                }

                // Layer 2: UIManager.screenFader CanvasGroup blanker
                CanvasGroup uiFader = TryGetUiScreenFader();
                if (uiFader != null && uiFader.gameObject.activeInHierarchy && uiFader.alpha >= threshold)
                {
                    if (forceImmediateIfStuck)
                    {
                        try { UiSetScreenBlankerAlphaMethod?.Invoke(UIManager.instance, new object[] { 0f }); } catch { }
                        uiFader.alpha = 0f;
                    }
                    else
                    {
                        if (UiFadeScreenBlankerToMethod != null)
                            UiFadeScreenBlankerToMethod.Invoke(UIManager.instance, new object[] { 0f, 0.30f, 0f });
                        else
                            UIManager.instance?.FadeScreenIn();
                    }
                    intervened = true;
                }

                // Layer 3: Distinct cameraFadeFSM SpriteRenderer (if separate from GameManager.screenFader_fsm)
                SpriteRenderer camFadeSr = TryGetDistinctCameraFadeSprite();
                if (camFadeSr != null && camFadeSr.gameObject.activeInHierarchy && camFadeSr.color.a >= threshold)
                {
                    if (forceImmediateIfStuck)
                    {
                        camFadeSr.color = Color.clear;
                    }
                    else
                    {
                        GameCameras.instance?.cameraFadeFSM?.SendEvent("FADE IN");
                    }
                    intervened = true;
                }

                if (intervened)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Screen was stuck opaque after scene entry (force={forceImmediateIfStuck}) — clearing cleanly!");
                    var mainCam = GameCameras.instance?.mainCamera;
                    if (mainCam != null && !mainCam.enabled)
                    {
                        mainCam.enabled = true;
                    }
                    if (HeroController.instance != null && !Hk1Bridge.IsHk1EntryPosePending &&
                        (PlayerData.instance == null || !PlayerData.instance.atBench))
                    {
                        HeroController.instance.EnableRenderer();
                        HeroController.instance.RegainControl();
                        HeroController.instance.AcceptInput();
                        if (GameCameras.instance?.cameraController is CameraController camCtrl &&
                            camCtrl.mode == CameraController.CameraMode.FROZEN)
                        {
                            camCtrl.SetMode(CameraController.CameraMode.FOLLOWING);
                            camCtrl.PositionToHeroInstant(false);
                        }
                    }
                }
            }
            catch { }
        }

        private void UpdateStuckBlackScreenWatchdog()
        {
            var gm = GameManager.instance;
            if (!IsGodhomeModeActive ||
                gm == null ||
                gm.IsInSceneTransition ||
                GameManager.IsWaitingForSceneReady ||
                _isStartingSceneTransition ||
                gm.IsGamePaused() ||
                (GodhomeTransitionFx.Instance != null && GodhomeTransitionFx.Instance.IsTransitionActive) ||
                !IsInHubScene)
            {
                _stuckBlackTimer = 0f;
                _lastObservedFaderAlpha = 0f;
                _stuckBlackSoftAttempted = false;
                return;
            }

            string curScene = gm.GetSceneNameString() ?? "";
            if (!string.Equals(curScene, _lastWatchdogScene, StringComparison.Ordinal))
            {
                _lastWatchdogScene = curScene;
                _stuckBlackTimer = 0f;
                _lastObservedFaderAlpha = 0f;
                _stuckBlackSoftAttempted = false;
                return;
            }

            if (string.Equals(curScene, Hk1Bridge.SceneEndSequence, StringComparison.OrdinalIgnoreCase))
            {
                _stuckBlackTimer = 0f;
                _lastObservedFaderAlpha = 0f;
                _stuckBlackSoftAttempted = false;
                return;
            }

            var hero = HeroController.instance;
            if (hero != null && hero.cState != null &&
                (hero.cState.transitioning || hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning))
            {
                _stuckBlackTimer = 0f;
                _lastObservedFaderAlpha = 0f;
                _stuckBlackSoftAttempted = false;
                return;
            }

            try
            {
                var mainCam = GameCameras.instance?.mainCamera;
                if (mainCam != null && !mainCam.enabled)
                {
                    mainCam.enabled = true;
                    GodhomePlugin.Log.LogInfo($"[Godhome] Re-enabled disabled mainCamera in Hub scene '{curScene}'.");
                }

                float sfAlpha = ScreenFaderUtils.GetColour().a;
                CanvasGroup uiFader = TryGetUiScreenFader();
                float uiAlpha = (uiFader != null && uiFader.gameObject.activeInHierarchy) ? uiFader.alpha : 0f;
                SpriteRenderer camFadeSr = TryGetDistinctCameraFadeSprite();
                float camAlpha = (camFadeSr != null && camFadeSr.gameObject.activeInHierarchy) ? camFadeSr.color.a : 0f;

                float maxAlpha = Mathf.Max(sfAlpha, Mathf.Max(uiAlpha, camAlpha));
                if (maxAlpha < 0.85f)
                {
                    _stuckBlackTimer = 0f;
                    _stuckBlackSoftAttempted = false;
                    _lastObservedFaderAlpha = maxAlpha;
                    return;
                }

                // Never interrupt an authentic fade-in that is already actively progressing!
                if (maxAlpha < _lastObservedFaderAlpha - 0.005f)
                {
                    _lastObservedFaderAlpha = maxAlpha;
                    _stuckBlackTimer = 0f;
                    return;
                }

                _lastObservedFaderAlpha = maxAlpha;
                _stuckBlackTimer += Mathf.Min(Time.unscaledDeltaTime, 0.1f);

                if (_stuckBlackTimer >= 0.90f && !_stuckBlackSoftAttempted)
                {
                    _stuckBlackSoftAttempted = true;
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome] Hub screen stuck opaque (sf={sfAlpha:F2}, ui={uiAlpha:F2}, cam={camAlpha:F2}) — smoothly fading in!");
                    EnsureScreenFadedIn(forceImmediateIfStuck: false, minAlpha: 0.85f);
                }
                else if (_stuckBlackTimer >= 1.80f)
                {
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome] Hub screen still stuck after soft fade (sf={sfAlpha:F2}, ui={uiAlpha:F2}, cam={camAlpha:F2}) — forcing clear!");
                    EnsureScreenFadedIn(forceImmediateIfStuck: true, minAlpha: 0.85f);
                    _stuckBlackTimer = 0f;
                    _stuckBlackSoftAttempted = false;
                }
            }
            catch { }
        }

        /// <summary>
        /// Fully recovers Hornet if a boss victory or transition interrupted an interactive
        /// Bind / Ending / Cutscene animation (e.g. Grand Mother Silk's Death Sequence!).
        /// Restores BoxCollider2D, Rigidbody2D, Gravity, Layer, Parent, AnimationControl & Control
        /// so Hornet can NEVER clip through walls after returning to the Hub!
        /// </summary>
        public static void RecoverHeroFromCutsceneOrBind(HeroController hero, bool preserveControlAndAnim = false)
        {
            var pd = PlayerData.instance;
            if (pd != null)
            {
                pd.disablePause = false;
                pd.disableInventory = false;
                pd.disableSilkAbilities = false;
                pd.disableSaveQuit = false;
            }

            Time.timeScale = 1f;

            if (hero != null)
            {
                try { hero.SetHeroParent(null); } catch { }
                try { hero.transform.rotation = Quaternion.identity; } catch { }

                // Restore Player physics layer in case a cutscene/bind moved Hornet to a non-colliding layer
                try
                {
                    int playerLayer = LayerMask.NameToLayer("Player");
                    if (playerLayer >= 0 && hero.gameObject.layer != playerLayer)
                        hero.gameObject.layer = playerLayer;
                }
                catch { }

                // Restore HeroController's BoxCollider2D so Hornet NEVER walks through walls (noclip)!
                try
                {
                    if (HeroCol2dField?.GetValue(hero) is Collider2D mainCol && mainCol != null)
                    {
                        mainCol.enabled = true;
                        mainCol.isTrigger = false;
                    }
                    var directCol = hero.GetComponent<BoxCollider2D>();
                    if (directCol != null)
                    {
                        directCol.enabled = true;
                        directCol.isTrigger = false;
                    }
                }
                catch { }

                // Restore Rigidbody2D Dynamic simulation & gravity (skip gravity/bodyType override while resting on a bench!)
                bool onBenchNow = pd != null && pd.atBench;
                try
                {
                    var rb = (HeroRb2dField?.GetValue(hero) as Rigidbody2D) ?? hero.GetComponent<Rigidbody2D>();
                    if (rb != null)
                    {
                        rb.simulated = true;
                        if (!onBenchNow)
                        {
                            rb.bodyType = RigidbodyType2D.Dynamic;
                            rb.constraints = RigidbodyConstraints2D.FreezeRotation;
                        }
                        rb.linearVelocity = Vector2.zero;
                    }
                }
                catch { }

                try
                {
                    if (hero.cState != null)
                    {
                        hero.cState.isBinding = false;
                        hero.cState.transitioning = false;
                        hero.cState.floating = false;
                        hero.cState.dead = false;
                        hero.cState.hazardDeath = false;
                        hero.cState.hazardRespawning = false;
                        hero.cState.recoiling = false;
                        hero.cState.recoilFrozen = false;
                    }
                }
                catch { }

                // Restore CameraController focus ONLY if death/cutscene left camera FROZEN
                // (use PositionToHeroInstant so active CameraLockAreas frame the statue cleanly without jumping!).
                try
                {
                    var camCtrl = GameCameras.instance?.cameraController;
                    if (camCtrl != null && camCtrl.mode == CameraController.CameraMode.FROZEN)
                    {
                        camCtrl.SetMode(CameraController.CameraMode.FOLLOWING);
                        camCtrl.PositionToHeroInstant(false);
                    }
                }
                catch { }

                if (!onBenchNow)
                {
                    try { hero.AffectedByGravity(true); } catch { }
                    try { hero.TryRestoreGravity(); } catch { }
                    try { hero.ResetGravity(); } catch { }
                }
                try { hero.EndTakeNoDamage(); } catch { }
                try { hero.EnableRenderer(); } catch { }

                if (!preserveControlAndAnim)
                {
                    try { hero.StartAnimationControlToIdleForcePlay(); } catch { }
                    try { hero.StartAnimationControl(); } catch { }
                    try { hero.EnterWithoutInput(false); } catch { }
                    ForceExitWaterAndResetHeroState(hero, resetControl: true);
                }
                else
                {
                    ForceExitWaterAndResetHeroState(hero, resetControl: false);
                }
            }
        }

        private IEnumerator DelayedUncoverArenaMasksRoutine(string expectedScene)
        {
            yield return new WaitForSecondsRealtime(0.35f);
            if (!IsInGodhomeFight || CurrentBoss == null) yield break;
            var activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !string.Equals(activeScene.name, expectedScene, StringComparison.OrdinalIgnoreCase))
                yield break;
            ArenaEnhancements.UncoverArenaMasksAndLighting(activeScene);
        }

        /// <summary>
        /// Garmond & Zaza (Library_09): triggers CITADEL CHARGE from Dormant and auto-starts the spar
        /// silently in the background (no boss-load banner, never stuck in talk-only NPC state).
        /// </summary>
        private IEnumerator EnsureGarmondZazaArenaReadyRoutine()
        {
            static bool IsGarmondPreBattleState(string s)
            {
                return s == "Dormant" || s == "Citadel Charge" || s == "Citadel Skid" ||
                       s == "Citadel P" || s == "Cit WalkTo" || s == "Citadel Remeet" ||
                       s == "Cit NPC" || s == "Setup 1" || s == "Idle" ||
                       s == "Walk" || s == "Walk To";
            }

            static void DisableGarmondNpc(PlayMakerFSM npcFsm)
            {
                if (npcFsm == null) return;
                try
                {
                    foreach (var ib in npcFsm.gameObject.GetComponentsInChildren<InteractableBase>(true))
                        if (ib != null) ib.Deactivate(false);
                    foreach (var npc in npcFsm.gameObject.GetComponentsInChildren<NPCControlBase>(true))
                        if (npc != null) npc.enabled = false;
                    npcFsm.enabled = false;
                }
                catch { }
            }

            static void ForceStartGarmondBattle(PlayMakerFSM fighterFsm, PlayMakerFSM npcFsm, string reason)
            {
                DisableGarmondNpc(npcFsm);
                if (fighterFsm == null || fighterFsm.Fsm == null || !fighterFsm.Fsm.Initialized)
                    return;

                try
                {
                    var grb = fighterFsm.GetComponent<Rigidbody2D>();
                    if (grb != null) grb.linearVelocity = Vector2.zero;
                }
                catch { }

                try
                {
                    string curState = fighterFsm.ActiveStateName ?? "";
                    if (curState == "Cit NPC")
                    {
                        fighterFsm.SendEvent("BATTLE START");
                    }
                    else if (fighterFsm.Fsm.GetState("Cit NPC") != null)
                    {
                        fighterFsm.Fsm.SetState("Cit NPC");
                        fighterFsm.SendEvent("BATTLE START");
                    }

                    string afterState = fighterFsm.ActiveStateName ?? "";
                    if (IsGarmondPreBattleState(afterState))
                    {
                        if (fighterFsm.Fsm.GetState("Setup 2") != null)
                            fighterFsm.Fsm.SetState("Setup 2");
                        else if (fighterFsm.Fsm.GetState("Enemy Roar") != null)
                            fighterFsm.Fsm.SetState("Enemy Roar");
                    }
                    GodhomePlugin.Log.LogInfo($"[Godhome] Started Garmond & Zaza spar ({reason}) -> state='{fighterFsm.ActiveStateName}'.");
                }
                catch { }
            }

            bool sentCharge = false;
            bool acceptedDuel = false;
            bool patchedUnalert = false;
            float citNpcTimer = 0f;
            float introWalkTimer = 0f;
            int forceStartAttempts = 0;
            float elapsed = 0f;

            while (elapsed < 45f && IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == "garmond_zaza")
            {
                try
                {
                    var heroNow = HeroController.instance;
                    bool heroHazardRespawning = heroNow != null && heroNow.cState != null && heroNow.cState.hazardRespawning;

                    var allFsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    PlayMakerFSM fighterFsm = null;
                    PlayMakerFSM npcDialogueFsm = null;

                    foreach (var fsm in allFsms)
                    {
                        if (fsm == null || fsm.gameObject == null) continue;
                        string gn = fsm.gameObject.name;
                        if (gn == "Garmond Fighter" && string.Equals(fsm.FsmName, "Control", StringComparison.OrdinalIgnoreCase))
                            fighterFsm = fsm;
                        else if (gn == "Citadel Library NPC" && string.Equals(fsm.FsmName, "Dialogue", StringComparison.OrdinalIgnoreCase))
                            npcDialogueFsm = fsm;
                    }

                    if (fighterFsm != null && fighterFsm.Fsm != null && fighterFsm.Fsm.Initialized)
                    {
                        if (!patchedUnalert)
                        {
                            // Re-apply UNALERT redirects after template FSM Awake so spike drops never cancel the duel!
                            foreach (var pair in new[] { ("Check Spar Unalert", "Sing Capture?"), ("Check Spar Unalert 2", "Chase Target") })
                            {
                                var st = fighterFsm.Fsm.GetState(pair.Item1);
                                if (st?.Transitions != null)
                                {
                                    foreach (var tr in st.Transitions)
                                    {
                                        if (tr != null && tr.EventName == "UNALERT")
                                            tr.ToState = pair.Item2;
                                    }
                                }
                            }
                            patchedUnalert = true;
                        }

                        string stName = fighterFsm.ActiveStateName ?? "";
                        if (!sentCharge)
                        {
                            if (stName == "Dormant")
                            {
                                fighterFsm.SendEvent("CITADEL CHARGE");
                                sentCharge = true;
                                GodhomePlugin.Log.LogInfo("[Godhome] Triggered Garmond & Zaza CITADEL CHARGE from Dormant.");
                            }
                            else if (stName == "Citadel Charge" || stName == "Citadel Skid" || stName == "Citadel P" ||
                                     stName == "Cit WalkTo" || stName == "Citadel Remeet" || stName == "Cit NPC" ||
                                     stName == "Setup 1" || stName == "Idle" || stName == "Enemy Roar" || stName == "Setup 2")
                            {
                                sentCharge = true;
                            }
                        }

                        if (sentCharge && !acceptedDuel)
                        {
                            if (!string.IsNullOrEmpty(stName) && !IsGarmondPreBattleState(stName))
                            {
                                DisableGarmondNpc(npcDialogueFsm);
                                acceptedDuel = true;
                            }
                            else if (stName == "Cit NPC")
                            {
                                citNpcTimer += 0.12f;
                                if (citNpcTimer >= 0.24f && !heroHazardRespawning)
                                {
                                    ForceStartGarmondBattle(fighterFsm, npcDialogueFsm, "Cit NPC");
                                    citNpcTimer = 0f;
                                }
                            }
                            else
                            {
                                citNpcTimer = 0f;
                                if (!heroHazardRespawning)
                                {
                                    introWalkTimer += 0.12f;
                                    if (introWalkTimer >= 2.5f && forceStartAttempts < 6)
                                    {
                                        ForceStartGarmondBattle(fighterFsm, npcDialogueFsm, $"stuck-walk fallback from '{stName}'");
                                        introWalkTimer = 1.6f;
                                        forceStartAttempts++;
                                    }
                                }
                            }
                        }
                    }

                    if (npcDialogueFsm != null && npcDialogueFsm.gameObject.activeInHierarchy &&
                        npcDialogueFsm.Fsm != null && npcDialogueFsm.Fsm.Initialized &&
                        !acceptedDuel && !heroHazardRespawning)
                    {
                        string dlgState = npcDialogueFsm.ActiveStateName ?? "";
                        if (dlgState == "Idle" || dlgState == "Meet" || dlgState == "Convo" ||
                            dlgState == "Convo Check" || dlgState == "Offer" || dlgState == "Wait")
                        {
                            ForceStartGarmondBattle(fighterFsm, npcDialogueFsm, $"NPC '{dlgState}'");
                        }
                    }
                }
                catch { }

                if (sentCharge && acceptedDuel)
                {
                    // Because we bypassed Citadel Library NPC's dialogue (which normally relinquishes hero control
                    // before BATTLE START), enforce a clean Roar Lock while Garmond is in Enemy Roar so Hornet
                    // cannot move or slash during the roar animation, then restore control as soon as roar ends!
                    bool lockedForRoar = false;
                    float roarWatch = 0f;
                    float roarLockedTime = 0f;
                    while (roarWatch < 4.5f && IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == "garmond_zaza")
                    {
                        try
                        {
                            var f = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                                .FirstOrDefault(x => x != null && x.gameObject != null &&
                                                     x.gameObject.name == "Garmond Fighter" &&
                                                     string.Equals(x.FsmName, "Control", StringComparison.OrdinalIgnoreCase));
                            string cur = f != null ? (f.ActiveStateName ?? "") : "";
                            bool inRoar = cur == "Enemy Roar" ||
                                          (cur.IndexOf("Roar", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                           cur.IndexOf("End", StringComparison.OrdinalIgnoreCase) < 0);

                            var h = HeroController.instance;
                            bool heroRespawning = h != null && h.cState != null && h.cState.hazardRespawning;
                            if (heroRespawning)
                            {
                                // Never fight spike hazard respawn control recovery
                            }
                            else if (inRoar)
                            {
                                if (h != null)
                                {
                                    if (!h.controlReqlinquished)
                                        h.RelinquishControl();
                                    var rb = h.GetComponent<Rigidbody2D>();
                                    if (rb != null)
                                        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
                                }
                                lockedForRoar = true;
                                roarLockedTime += 0.05f;
                                if (roarLockedTime >= 2.4f)
                                {
                                    if (h != null && h.controlReqlinquished) h.RegainControl();
                                    yield break;
                                }
                            }
                            else if (lockedForRoar)
                            {
                                if (h != null && h.controlReqlinquished)
                                    h.RegainControl();
                                yield break;
                            }
                            else if (cur == "Chase Target" || cur == "Roar End 2" || cur == "Roar End")
                            {
                                yield break;
                            }
                        }
                        catch { }

                        yield return new WaitForSecondsRealtime(0.05f);
                        roarWatch += 0.05f;
                    }

                    if (lockedForRoar)
                    {
                        try
                        {
                            var h = HeroController.instance;
                            if (h != null && h.controlReqlinquished) h.RegainControl();
                        }
                        catch { }
                    }
                    yield break;
                }

                yield return new WaitForSecondsRealtime(0.12f);
                elapsed += 0.12f;
            }
        }

        /// <summary>
        /// Shakra (Greymoor_08 + additive Greymoor_08_mapper):
        /// - Patches ALL Dialogue choice branches (Yes/No/Accept/Decline/Convo Check) -> Start Battle so even if
        ///   a prompt is ever answered Yes OR No, the spar ALWAYS starts!
        /// - Waits for Attack Enemies to genuinely reach Idle (never skipping unknown init states!), fires BATTLE HERO,
        ///   confirms she actually entered combat (with a direct Battle Cry Start fallback if needed), and closes Dialogue cleanly!
        /// </summary>
        private IEnumerator EnsureShakraArenaReadyRoutine()
        {
            bool patchedDlg = false;
            bool startedFight = false;
            bool closedDlg = false;
            float idleRetryTimer = 0f;
            float elapsed = 0f;

            while (elapsed < 18f && IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == "shakra")
            {
                try
                {
                    var allFsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    PlayMakerFSM attackFsm = null;
                    PlayMakerFSM dlgFsm = null;

                    foreach (var fsm in allFsms)
                    {
                        if (fsm == null || fsm.gameObject == null) continue;
                        if (fsm.gameObject.name != "Mapper Spar NPC") continue;
                        if (string.Equals(fsm.FsmName, "Attack Enemies", StringComparison.OrdinalIgnoreCase))
                            attackFsm = fsm;
                        else if (string.Equals(fsm.FsmName, "Dialogue", StringComparison.OrdinalIgnoreCase))
                            dlgFsm = fsm;
                    }

                    // 1. Patch Dialogue FSM so Init -> Idle, Convo Check -> End Dialogue 2, AND ANY Yes/No choice -> End Dialogue 2 / Start Battle!
                    if (dlgFsm != null && dlgFsm.Fsm != null && dlgFsm.Fsm.Initialized)
                    {
                        if (!patchedDlg)
                        {
                            var initSt = dlgFsm.Fsm.GetState("Init");
                            if (initSt?.Transitions != null)
                            {
                                foreach (var tr in initSt.Transitions)
                                    if (tr != null && tr.EventName == "FINISHED") tr.ToState = "Idle";
                            }

                            string battleTarget = dlgFsm.Fsm.GetState("End Dialogue 2") != null ? "End Dialogue 2" : "Start Battle";
                            foreach (var st in dlgFsm.Fsm.States)
                            {
                                if (st == null || st.Transitions == null) continue;
                                if (st.Name == "Convo Check")
                                {
                                    foreach (var tr in st.Transitions)
                                        if (tr != null && !string.IsNullOrEmpty(tr.EventName)) tr.ToState = battleTarget;
                                }
                                else
                                {
                                    // Redirect ANY Yes / No / Decline / Refuse / Cancel choice straight to battle!
                                    foreach (var tr in st.Transitions)
                                    {
                                        if (tr == null || string.IsNullOrEmpty(tr.EventName)) continue;
                                        if (tr.EventName.Equals("YES", StringComparison.OrdinalIgnoreCase) ||
                                            tr.EventName.Equals("NO", StringComparison.OrdinalIgnoreCase) ||
                                            tr.EventName.Equals("DECLINE", StringComparison.OrdinalIgnoreCase) ||
                                            tr.EventName.Equals("REFUSE", StringComparison.OrdinalIgnoreCase) ||
                                            tr.EventName.Equals("CANCEL", StringComparison.OrdinalIgnoreCase))
                                        {
                                            tr.ToState = battleTarget;
                                        }
                                    }
                                }
                            }
                            patchedDlg = true;
                        }

                        string dState = dlgFsm.ActiveStateName ?? "";
                        if (!closedDlg && (dState == "Start Away" || dState == "Away"))
                        {
                            dlgFsm.Fsm.SetState("Idle");
                        }
                    }

                    // 2. Drive Attack Enemies cleanly into combat (NEVER skip unknown startup states!)
                    if (attackFsm != null && attackFsm.Fsm != null && attackFsm.Fsm.Initialized && !startedFight)
                    {
                        string aState = attackFsm.ActiveStateName ?? "";
                        bool inCombat =
                            aState.IndexOf("Battle Cry", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Target Hero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Chase", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Throw", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Dash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Slash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Charge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            aState.IndexOf("Attack", StringComparison.OrdinalIgnoreCase) >= 0;

                        if (inCombat)
                        {
                            startedFight = true;
                            GodhomePlugin.Log.LogInfo($"[Godhome] Shakra entered active combat (Attack Enemies state='{aState}').");
                        }
                        else if (aState == "Start Away" || aState == "Away" || aState == "Hide" || aState == "Hidden")
                        {
                            attackFsm.Fsm.SetState("Idle");
                        }
                        else if (aState == "Idle")
                        {
                            attackFsm.SendEvent("BATTLE HERO");
                            idleRetryTimer += 0.08f;
                            if (idleRetryTimer >= 0.45f)
                            {
                                // Direct fallback if BATTLE HERO event was absorbed during entry
                                var cry = attackFsm.Fsm.GetState("Battle Cry Start");
                                if (cry != null)
                                {
                                    attackFsm.Fsm.SetState("Battle Cry Start");
                                    GodhomePlugin.Log.LogInfo("[Godhome] Forced Shakra Attack Enemies -> Battle Cry Start.");
                                }
                            }
                        }
                        else if (elapsed >= 0.9f && attackFsm.Fsm.GetState("Idle") != null)
                        {
                            // If stuck in any other pre-idle setup state after 0.9s, force Idle -> BATTLE HERO!
                            attackFsm.Fsm.SetState("Idle");
                        }
                    }

                    // 3. ONLY AFTER Shakra is genuinely in combat, disable her NPC/dialogue interaction and jump
                    //    Dialogue DIRECTLY to Start Battle (NEVER Convo Check — which opens a dialogue box while she attacks!).
                    if (startedFight && !closedDlg && dlgFsm != null && dlgFsm.Fsm != null && dlgFsm.Fsm.Initialized)
                    {
                        try
                        {
                            foreach (var ib in dlgFsm.gameObject.GetComponentsInChildren<InteractableBase>(true))
                                if (ib != null) ib.Deactivate(false);
                            foreach (var npc in dlgFsm.gameObject.GetComponentsInChildren<NPCControlBase>(true))
                                if (npc != null) npc.enabled = false;
                        }
                        catch { }

                        if (dlgFsm.Fsm.GetState("Start Battle") != null)
                        {
                            dlgFsm.Fsm.SetState("Start Battle");
                        }
                        else
                        {
                            dlgFsm.enabled = false;
                        }
                        closedDlg = true;

                        // Guarantee Hornet is NOT stuck in a dialogue prompt, WITHOUT breaking an active Battle Cry Roar Lock!
                        try
                        {
                            DialogueBox.EndConversation();
                        }
                        catch { }
                        string shakraState = attackFsm != null ? (attackFsm.ActiveStateName ?? "") : "";
                        bool shakraRoaring = shakraState.IndexOf("Battle Cry", StringComparison.OrdinalIgnoreCase) >= 0;
                        var hero = HeroController.instance;
                        if (!shakraRoaring && hero != null && (hero.controlReqlinquished || !hero.acceptingInput))
                        {
                            try
                            {
                                hero.StartAnimationControl();
                                hero.RegainControl();
                                hero.AcceptInput();
                            }
                            catch { }
                        }
                        GodhomePlugin.Log.LogInfo("[Godhome] Shakra spar active & Dialogue jumped directly to Start Battle (zero dialogue box).");
                    }
                }
                catch { }

                if (startedFight && closedDlg)
                    yield break;

                yield return new WaitForSecondsRealtime(0.08f);
                elapsed += 0.08f;
            }
        }

        /// <summary>
        /// Triggers clean arena entry events for bosses whose direct door_dreamEnter spawn skips a corridor trigger,
        /// gong, shrine interaction, dialogue, or dormant wake state (Sister Splinter, Disgraced Chef, First Sinner,
        /// Bell Eater, Pinstress, Huge Flea, Fourth Chorus, Summoned Saviour, Grand Mother Silk, Karmelita).
        /// </summary>
        private IEnumerator EnsureGenericBossEntryTriggersRoutine(BossEntry boss)
        {
            if (boss == null) yield break;
            string id = boss.Id;

            if (id == "disgraced_chef")
            {
                // Let Kitchen Pipe Gong::Gong Hit Reaction cleanly lock the kitchen gates AND start Battle Scene!
                yield return new WaitForSecondsRealtime(0.50f);
                if (IsInGodhomeFight && CurrentBoss?.Id == id)
                {
                    try { EventRegister.SendEvent("GONG HIT"); } catch { }
                }
                // Gentle fallback ONLY if GONG HIT wasn't received yet after 1.6s
                yield return new WaitForSecondsRealtime(1.60f);
                if (IsInGodhomeFight && CurrentBoss?.Id == id)
                {
                    try
                    {
                        var bScenes = FindObjectsByType<BattleScene>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                        bool anyStarted = false;
                        foreach (var bs in bScenes)
                        {
                            if (bs != null && BattleSceneStartedCheckField != null && (bool)BattleSceneStartedCheckField.GetValue(bs))
                            {
                                anyStarted = true;
                                break;
                            }
                        }
                        if (!anyStarted)
                        {
                            EventRegister.SendEvent("GONG HIT");
                            GodhomePlugin.Log.LogInfo("[Godhome] Re-sent GONG HIT fallback for Disgraced Chef Lugoli.");
                        }
                    }
                    catch { }
                }
                yield break;
            }

            if (id == "crawfather")
            {
                // Room_CrowCourt_02's Battle Start FSM is triggered naturally (and via ReplayOverlappingFsmEnterTriggersRoutine).
                // NEVER prematurely call BattleScene.StartBattle() at 2.2s while Crawfather is still doing his
                // judge-podium gavel slam intro — that interrupts the podium sequence and traps him on the podium!
                yield break;
            }

            if (id == "lace_tower")
            {
                // Wait until Hornet is in position inside Song_Tower_01, disable any stray Lace Corpse,
                // and wake Lace Boss2 New::Control cleanly from 'Start Battle Wait' via 'BATTLE START REFIGHT'!
                float waitHero = 0f;
                while (waitHero < 2.5f && IsInGodhomeFight && CurrentBoss?.Id == id)
                {
                    if (HeroController.instance != null && HeroController.instance.isHeroInPosition)
                        break;
                    yield return null;
                    waitHero += Time.unscaledDeltaTime;
                }
                yield return new WaitForSecondsRealtime(0.25f);
                if (!IsInGodhomeFight || CurrentBoss?.Id != id) yield break;

                PlayMakerFSM laceCtrl = null;
                try
                {
                    var activeSc = SceneManager.GetActiveScene();
                    foreach (var root in activeSc.GetRootGameObjects())
                    {
                        if (root == null) continue;
                        foreach (var tf in root.GetComponentsInChildren<Transform>(true))
                        {
                            if (tf == null) continue;
                            string tn = tf.name ?? "";
                            if (tn.IndexOf("Corpse", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                tn.IndexOf("Lace", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                tf.gameObject.activeSelf)
                            {
                                tf.gameObject.SetActive(false);
                                GodhomePlugin.Log.LogInfo($"[Godhome] Disabled stray '{tn}' in Song_Tower_01.");
                            }
                            if ((tn == "Boss Scene" || tn == "Lace Boss2 New") && !tf.gameObject.activeSelf)
                            {
                                tf.gameObject.SetActive(true);
                            }
                        }
                    }

                    var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    foreach (var fsm in fsms)
                    {
                        if (fsm == null || fsm.gameObject == null || fsm.Fsm == null) continue;
                        if (string.Equals(fsm.gameObject.name, "Lace Boss2 New", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(fsm.FsmName, "Control", StringComparison.OrdinalIgnoreCase))
                        {
                            laceCtrl = fsm;
                            string st = fsm.ActiveStateName ?? "";
                            if (st.Equals("Start Battle Wait", StringComparison.OrdinalIgnoreCase) ||
                                st.Equals("Idle", StringComparison.OrdinalIgnoreCase) ||
                                st.Equals("Dormant", StringComparison.OrdinalIgnoreCase))
                            {
                                fsm.SendEvent("BATTLE START REFIGHT");
                                if (string.Equals(fsm.ActiveStateName, st, StringComparison.OrdinalIgnoreCase))
                                    fsm.SendEvent("BATTLE START FIRST");
                                GodhomePlugin.Log.LogInfo(
                                    $"[Godhome] Woke Lace (The Cradle) from '{st}' -> '{fsm.ActiveStateName}'.");
                            }
                            break;
                        }
                    }
                }
                catch { }

                // Fallback: if Lace is STILL in Start Battle Wait after 0.45s, jump straight into Refight Wake!
                yield return new WaitForSecondsRealtime(0.45f);
                if (IsInGodhomeFight && CurrentBoss?.Id == id && laceCtrl != null && laceCtrl.Fsm != null)
                {
                    try
                    {
                        if (string.Equals(laceCtrl.ActiveStateName, "Start Battle Wait", StringComparison.OrdinalIgnoreCase) &&
                            laceCtrl.Fsm.GetState("Refight Wake") != null)
                        {
                            laceCtrl.Fsm.SetState("Refight Wake");
                            GodhomePlugin.Log.LogInfo("[Godhome] Forced Lace (The Cradle) -> 'Refight Wake'.");
                        }
                    }
                    catch { }
                }
                yield break;
            }

            if (id == "great_conchflies")
            {
                // Coral_11 requires blackThreadWorld=false and coralDrillerSoloReady=false so
                // 'Black Thread States Thread Only Variant/Normal World/Boss Scene::Control' wakes
                // cleanly in Restart Ready. Verify after entry and nudge if still waiting.
                yield return new WaitForSecondsRealtime(1.25f);
                if (!IsInGodhomeFight || CurrentBoss?.Id != id) yield break;
                try
                {
                    bool drillerActive = false;
                    foreach (var hm in HealthManager.EnumerateActiveEnemies())
                    {
                        if (hm != null && hm.gameObject.activeInHierarchy &&
                            hm.gameObject.name.IndexOf("Driller", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            drillerActive = true;
                            break;
                        }
                    }

                    if (!drillerActive)
                    {
                        var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                        foreach (var fsm in fsms)
                        {
                            if (fsm == null || fsm.gameObject == null) continue;
                            if (fsm.gameObject.name == "Boss Scene" &&
                                string.Equals(fsm.FsmName, "Control", StringComparison.OrdinalIgnoreCase))
                            {
                                Transform parent = fsm.transform.parent;
                                if (parent != null && !parent.gameObject.activeSelf &&
                                    parent.name.IndexOf("Normal World", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    parent.gameObject.SetActive(true);
                                }
                                if (!fsm.gameObject.activeSelf)
                                    fsm.gameObject.SetActive(true);

                                string st = fsm.ActiveStateName ?? "";
                                if (st == "Restart Ready" || st == "Idle" || st == "Dormant" || st == "Ready")
                                {
                                    fsm.SendEvent("ENTER");
                                    fsm.SendEvent("TRIGGER ENTER");
                                    GodhomePlugin.Log.LogInfo(
                                        $"[Godhome] Nudged Great Conchflies Boss Scene::Control from '{st}' -> '{fsm.ActiveStateName}'.");
                                }
                            }
                        }
                    }
                }
                catch { }
                yield break;
            }

            if (id != "sister_splinter" && id != "first_sinner" && id != "bell_eater" &&
                id != "huge_flea" && id != "fourth_chorus" && id != "pinstress" &&
                id != "summoned_saviour" && id != "grand_mother_silk" && id != "karmelita")
                yield break;

            float elapsed = 0f;
            float maxWait = id == "pinstress" ? 12f : 7f;
            bool done = false;
            bool gmsStarted = false;
            bool pinstressWoke = false;
            while (elapsed < maxWait && !done && IsInGodhomeFight && CurrentBoss?.Id == id)
            {
                try
                {
                    if (id == "huge_flea")
                    {
                        var gf = GameObject.Find("Giant Flea Scene/Giant Flea");
                        if (gf != null && !gf.activeSelf) gf.SetActive(true);
                        done = gf != null;
                    }
                    else if (id == "fourth_chorus")
                    {
                        var lp = GameObject.Find("Boss Scene/Lava Plats");
                        if (lp != null && !lp.activeSelf) lp.SetActive(true);
                        done = lp != null;
                    }
                    else
                    {
                        var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                        foreach (var fsm in fsms)
                        {
                            if (fsm == null || fsm.gameObject == null || fsm.Fsm == null || !fsm.Fsm.Initialized) continue;
                            string gn = fsm.gameObject.name;
                            string fn = fsm.FsmName ?? "";
                            string st = fsm.ActiveStateName ?? "";

                            if (id == "sister_splinter" && gn == "Boss Scene" && fn == "Battle Control")
                            {
                                fsm.SendEvent("ENTER");
                                done = true;
                                break;
                            }
                            if (id == "first_sinner" && gn == "Shrine First Weaver" && fn == "Inspection")
                            {
                                if (st == "Idle")
                                {
                                    fsm.SendEvent("INTERACT");
                                }
                                else if (st == "Bind Ready" || st == "Bind Prompt")
                                {
                                    fsm.Fsm.SetState("Bind Start");
                                    done = true;
                                    break;
                                }
                                else if (st == "Bind Start" || st == "Shoot Down" || st == "Intro Land")
                                {
                                    done = true;
                                    break;
                                }
                            }
                            if (id == "summoned_saviour" && gn == "Steel Servant Scene" && fn == "Control")
                            {
                                if (st == "Idle")
                                {
                                    fsm.SendEvent("ENTER");
                                    done = true;
                                    break;
                                }
                                else if (st == "Capture")
                                {
                                    fsm.Fsm.SetState("Summon Start");
                                    done = true;
                                    break;
                                }
                            }
                            if (id == "grand_mother_silk" && gn == "Intro Sequence" && fn == "First Challenge")
                            {
                                if (!gmsStarted && st == "Idle")
                                {
                                    fsm.SendEvent("CHALLENGE START");
                                    gmsStarted = true;
                                }
                                else if (st == "Challenge Cam")
                                {
                                    fsm.SendEvent("CHALLENGE");
                                    done = true;
                                    break;
                                }
                            }
                            if (id == "karmelita" && gn == "Hunter Queen Boss" && fn == "Control" && st == "BG Dance")
                            {
                                // Ensure Challenge Region is disabled and Battle Roar End / Battle Dance jump straight into Launch In Antic (update BOTH ToState AND ToFsmState!)
                                var launchState = fsm.Fsm.GetState("Launch In Antic");
                                if (launchState != null)
                                {
                                    foreach (var sName in new[] { "Battle Roar End", "Battle Dance" })
                                    {
                                        var fromSt = fsm.Fsm.GetState(sName);
                                        if (fromSt?.Transitions == null) continue;
                                        foreach (var tr in fromSt.Transitions)
                                        {
                                            if (tr != null && tr.EventName == "FINISHED")
                                            {
                                                tr.ToState = "Launch In Antic";
                                                tr.ToFsmState = launchState;
                                            }
                                        }
                                    }
                                }
                                var challengeRegion = GameObject.Find("Challenge Region");
                                if (challengeRegion != null) challengeRegion.SetActive(false);

                                fsm.SendEvent("CHALLENGE");
                                done = true;
                                break;
                            }
                            if (id == "bell_eater" && gn == "Centipede Control" && fn == "Control" && st == "Dormant")
                            {
                                fsm.SendEvent("ENTER");
                                done = true;
                                break;
                            }
                            if (id == "pinstress" && gn == "NPC" && fn == "NPC Control")
                            {
                                if (st == "Snow Sleep" && !pinstressWoke)
                                {
                                    fsm.SendEvent("TEST");
                                    pinstressWoke = true;
                                    GodhomePlugin.Log.LogInfo("[Godhome] Woke Pinstress from Snow Sleep (TEST).");
                                }
                                else if (st == "Meet Ready" || st == "Idle")
                                {
                                    fsm.Fsm.SetState("Accept");
                                    done = true;
                                    GodhomePlugin.Log.LogInfo("[Godhome] Auto-accepted Pinstress spar -> Battle Start.");
                                    break;
                                }
                                else if (st == "Accept" || st == "Battle Start")
                                {
                                    done = true;
                                    break;
                                }
                            }
                        }
                    }
                }
                catch { }

                yield return new WaitForSecondsRealtime(0.12f);
                elapsed += 0.12f;
            }
        }

        /// <summary>
        /// Pinstress's Peak_07 room checks blackThreadWorld, visitedIceCore, and her quest state
        /// before activating "Pinstress Scene" vs "No Pinstress Scene". Ensure "Pinstress Scene"
        /// is active so she is always ready to spar!
        /// </summary>
        private static void EnsurePinstressArenaReady()
        {
            try
            {
                int triggered = 0;
                var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var fsm in fsms)
                {
                    if (fsm == null) continue;
                    string st = fsm.ActiveStateName ?? "";
                    if (st.Equals("No Pinstress", StringComparison.OrdinalIgnoreCase) ||
                        st.Equals("Check", StringComparison.OrdinalIgnoreCase))
                    {
                        if (fsm.Fsm != null && fsm.Fsm.HasEvent("PINSTRESS"))
                        {
                            fsm.SendEvent("PINSTRESS");
                            triggered++;
                        }
                    }
                }

                var allTransforms = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var t in allTransforms)
                {
                    if (t == null || t.gameObject == null) continue;
                    if (t.name.Equals("Pinstress Scene", StringComparison.OrdinalIgnoreCase) && !t.gameObject.activeSelf)
                    {
                        t.gameObject.SetActive(true);
                        triggered++;
                    }
                    else if (t.name.Equals("No Pinstress Scene", StringComparison.OrdinalIgnoreCase) && t.gameObject.activeSelf)
                    {
                        t.gameObject.SetActive(false);
                        triggered++;
                    }
                }

                if (triggered > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Activated Pinstress arena scene in Peak_07 ({triggered} action(s)).");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsurePinstressArenaReady warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Ensures Lost Garmond's "Garmond Black Threaded Scene" in Coral_33 is active!
        /// </summary>
        private static void EnsureLostGarmondArenaReady()
        {
            try
            {
                int activated = 0;
                var allTransforms = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var t in allTransforms)
                {
                    if (t == null || t.gameObject == null) continue;
                    if (t.name.IndexOf("Garmond Black Threaded", StringComparison.OrdinalIgnoreCase) >= 0 && !t.gameObject.activeSelf)
                    {
                        t.gameObject.SetActive(true);
                        activated++;
                    }
                }
                if (activated > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Activated Lost Garmond scene object(s) in Coral_33 ({activated}).");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsureLostGarmondArenaReady warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Tormented Trobbio's stage FSM in Library_13 checks a FullQuestBase quest state
        /// (NotTracked -> "Preparing Stage", Tracked -> "TROBBIO" -> "Trobbio Ready 2").
        /// Ensure the stage advances into "TROBBIO" so Tormented Trobbio always spawns!
        /// </summary>
        private static void EnsureTormentedTrobbioStageReady()
        {
            try
            {
                int triggered = 0;
                var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var fsm in fsms)
                {
                    if (fsm == null) continue;
                    string st = fsm.ActiveStateName ?? "";
                    if (st.IndexOf("Preparing Stage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        st.IndexOf("Check Quest", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        fsm.SendEvent("TROBBIO");
                        triggered++;
                    }
                }
                if (triggered > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Sent 'TROBBIO' event to {triggered} Library_13 stage FSM(s) to wake Tormented Trobbio.");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsureTormentedTrobbioStageReady warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Ensures Captain Blueblood's final arena (Bay_Treasure_Island) activates Boss Scene, starts the fight
        /// cleanly without trapping Hornet inside Final Intro NPC's cutscene control-lock ('Catch Hero'), and
        /// guarantees full movement/combat/input control as soon as Captain Blueblood begins fighting!
        /// </summary>
        private IEnumerator EnsureCaptainBluebloodHatcheryReadyRoutine()
        {
            EnsureCaptainBluebloodHatcheryReady();
            var oceanHazard = ActivateHatcheryOcean();

            bool triggeredIntro = false;
            float triggeredAt = -1f;
            bool unlockedControlOnce = false;
            float elapsed = 0f;

            while (elapsed < 14f && IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == "captain_blueblood_final")
            {
                try
                {
                    PlayMakerFSM introNpc = null;
                    var allFsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    foreach (var fsm in allFsms)
                    {
                        if (fsm == null || fsm.gameObject == null || fsm.Fsm == null || !fsm.Fsm.Initialized) continue;
                        if (introNpc == null && fsm.gameObject.name == "Final Intro NPC" &&
                            string.Equals(fsm.FsmName, "Control", StringComparison.OrdinalIgnoreCase))
                        {
                            introNpc = fsm;
                        }
                    }

                    // Skip the climb. Let Init resolve its references and End place the
                    // native visuals and current at the scene's own Top Y.
                    if (oceanHazard != null && oceanHazard.isActiveAndEnabled && oceanHazard.Fsm.Initialized)
                    {
                        string oState = oceanHazard.ActiveStateName ?? "";
                        if ((oState == "Rise" || oState == "Rise Fast") && oceanHazard.Fsm.GetState("End") != null)
                        {
                            oceanHazard.Fsm.SetState("End");
                        }
                    }

                    if (introNpc != null)
                    {
                        string st = introNpc.ActiveStateName ?? "";
                        if (!triggeredIntro)
                        {
                            if (st == "Idle")
                            {
                                // Prefer jumping straight past Catch Hero if Encountered / Battle Start exists;
                                // otherwise enter Catch Hero and immediately monitor & restore hero control!
                                if (introNpc.Fsm.GetState("Encountered") != null)
                                {
                                    introNpc.Fsm.SetState("Encountered");
                                    triggeredIntro = true;
                                    triggeredAt = elapsed;
                                    GodhomePlugin.Log.LogInfo("[Godhome] Auto-triggered Captain Blueblood (Hatchery Rock) via Final Intro NPC -> Encountered.");
                                }
                                else if (introNpc.Fsm.GetState("Catch Hero") != null)
                                {
                                    introNpc.Fsm.SetState("Catch Hero");
                                    triggeredIntro = true;
                                    triggeredAt = elapsed;
                                    GodhomePlugin.Log.LogInfo("[Godhome] Auto-triggered Captain Blueblood (Hatchery Rock) via Final Intro NPC -> Catch Hero.");
                                }
                            }
                            else if (st == "Catch Hero" || st == "Encountered" || st == "Encountered 2" || st == "Battle Start")
                            {
                                triggeredIntro = true;
                                triggeredAt = elapsed;
                            }
                        }
                        else if (st == "Catch Hero" && elapsed - triggeredAt >= 1.2f)
                        {
                            // Catch Hero is stuck waiting for Hornet to walk to a cutscene point — advance straight to Battle Start / Encountered!
                            if (introNpc.Fsm.GetState("Battle Start") != null)
                                introNpc.Fsm.SetState("Battle Start");
                            else if (introNpc.Fsm.GetState("Encountered") != null)
                                introNpc.Fsm.SetState("Encountered");
                        }
                    }

                    // Check if Captain Blueblood's boss HealthManager is active in the arena
                    bool bossActive = false;
                    foreach (var hm in HealthManager.EnumerateActiveEnemies())
                    {
                        if (hm != null && hm.gameObject.activeInHierarchy && !hm.GetIsDead() && GetInitHp(hm) >= 200)
                        {
                            bossActive = true;
                            break;
                        }
                    }

                    // Restore Hornet's movement/combat control as soon as the boss is active OR 0.6s after intro trigger!
                    var hero = HeroController.instance;
                    if (hero != null && hero.cState != null && !hero.cState.dead && !hero.cState.hazardDeath && !hero.cState.hazardRespawning &&
                        (bossActive || (triggeredIntro && elapsed - triggeredAt >= 0.6f)))
                    {
                        bool locked =
                            hero.controlReqlinquished ||
                            !hero.acceptingInput ||
                            hero.enterWithoutInput ||
                            hero.IsInputBlocked() ||
                            hero.transitionState != GlobalEnums.HeroTransitionState.WAITING_TO_TRANSITION ||
                            (hero.cState != null && (hero.cState.isInCutsceneMovement || hero.cState.inWalkZone));

                        if (locked)
                        {
                            try { DialogueBox.EndConversation(); } catch { }
                            Hk1Bridge.ForceUnlockHeroCombatAndInput(hero);
                            SanitizeHeroMovementState(hero);
                            if (!unlockedControlOnce)
                            {
                                unlockedControlOnce = true;
                                GodhomePlugin.Log.LogInfo(
                                    $"[Godhome] Restored Hornet controls in Captain Blueblood (Hatchery Rock) (bossActive={bossActive}, npcState='{introNpc?.ActiveStateName ?? "none"}').");
                            }
                        }
                        else if (bossActive && elapsed - triggeredAt >= 2.0f)
                        {
                            yield break;
                        }
                    }
                }
                catch { }

                yield return new WaitForSecondsRealtime(0.12f);
                elapsed += 0.12f;
            }
        }

        private SurfaceWaterRegion _hatcheryWater;
        private Collider2D _hatcheryCollider;

        private PlayMakerFSM ActivateHatcheryOcean()
        {
            _hatcheryWater = null;
            _hatcheryCollider = null;
            try
            {
                var scene = SceneManager.GetSceneByName("Bay_Treasure_Island");
                if (!scene.IsValid() || !scene.isLoaded) return null;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name != "Scene States") continue;
                    var ocean = root.transform.Find("Storm/Ocean Rise Control/Ocean Parent Hazard");
                    if (ocean == null || !ocean.parent.gameObject.activeInHierarchy) continue;
                    var control = ocean.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Control");
                    var surface = ocean.Find("Surface Water Region");
                    if (control == null || surface == null) continue;
                    _hatcheryWater = surface.GetComponent<SurfaceWaterRegion>();
                    _hatcheryCollider = surface.GetComponent<Collider2D>();
                    var camera = ocean.Find("Cam Controller");
                    if (camera != null) camera.gameObject.SetActive(false);
                    ocean.gameObject.SetActive(true);
                    return control;
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome] Hatchery ocean activation failed: {ex.Message}");
            }
            GodhomePlugin.Log.LogWarning("[Godhome] Hatchery ocean unavailable, keeping fall rescue.");
            return null;
        }

        private bool HatcheryCurrentCoversArena()
        {
            if (_hatcheryWater == null || !_hatcheryWater.isActiveAndEnabled || !_hatcheryWater.IsFlowHazard ||
                _hatcheryCollider == null || !_hatcheryCollider.enabled) return false;
            var bounds = _hatcheryCollider.bounds;
            return bounds.min.x <= 282f && bounds.max.x >= 306f && bounds.max.y > 50f && bounds.max.y < 57.5f;
        }

        /// <summary>
        /// In Abersham the Insatiable's arena (Bay_Island_Pillars, deck around y=175.5),
        /// if Hornet falls far below the pillars, smoothly returns her back up onto the platform
        /// like a hazard respawn WITHOUT dealing any damage!
        /// </summary>
        private IEnumerator MonitorAbershamFallRescueRoutine()
        {
            const float defaultSafeX = 103.0f;
            const float defaultSafeY = 175.5f;
            const float fallThresholdY = 156.0f;

            float lastSafeX = defaultSafeX;
            float lastSafeY = defaultSafeY;
            float lastRescueTime = -10f;

            while (IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == "abersham")
            {
                yield return new WaitForSecondsRealtime(0.15f);
                if (!IsInGodhomeFight || CurrentBoss == null || CurrentBoss.Id != "abersham") yield break;

                try
                {
                    var hero = HeroController.instance;
                    if (hero == null || hero.cState == null || hero.cState.dead || hero.cState.hazardRespawning)
                        continue;

                    Vector3 hPos = hero.transform.position;
                    if (hero.cState.onGround && hPos.y >= 170.0f && hPos.y <= 192.0f)
                    {
                        lastSafeX = hPos.x;
                        lastSafeY = hPos.y;
                    }
                    else if (hPos.y < fallThresholdY && Time.unscaledTime - lastRescueTime >= 1.2f)
                    {
                        lastRescueTime = Time.unscaledTime;
                        ForceExitWaterAndResetHeroState(hero, resetControl: false);
                        hero.transform.position = new Vector3(lastSafeX, lastSafeY + 2.0f, hPos.z);
                        var rb = hero.GetComponent<Rigidbody2D>();
                        if (rb != null) rb.linearVelocity = Vector2.zero;
                        // Brief 0.75s grace invulnerability upon returning to the platform — ZERO damage!
                        _bossEntryInvulnUntil = Mathf.Max(_bossEntryInvulnUntil, Time.unscaledTime + 0.75f);
                        GodhomePlugin.Log.LogInfo(
                            $"[Godhome] Safely returned Hornet to Abersham platform (no damage): ({hPos.x:F1}, {hPos.y:F1}) -> ({lastSafeX:F1}, {lastSafeY + 2.0f:F1}).");
                    }
                }
                catch { }
            }
        }

        private IEnumerator MonitorCaptainBluebloodBoundsRoutine(string bossId)
        {
            bool isFinal = bossId == "captain_blueblood_final";
            float defaultAnchorX = isFinal ? 298.0f : 132.0f;
            float defaultFloorY = isFinal ? 57.5f : 10.6f;

            bool capturedDeckAnchor = false;
            float deckAnchorX = defaultAnchorX;
            float deckFloorY = defaultFloorY;
            float outOfBoundsSeconds = 0f;
            float lastHeroHazardRescueTime = -10f;
            int rescueCount = 0;

            while (IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == bossId)
            {
                yield return new WaitForSecondsRealtime(0.20f);
                if (!IsInGodhomeFight || CurrentBoss == null || CurrentBoss.Id != bossId) yield break;

                try
                {
                    // In Bay_Treasure_Island (Hatchery Rock), if Hornet falls off the rock edge below the arena deck
                    // where the ocean hazard did not rise, cleanly hazard-respawn her back onto the deck instead of
                    // letting her fall into the pit or get trapped/drowned under the rising ocean!
                    bool nativeCurrent = isFinal && HatcheryCurrentCoversArena();
                    if (isFinal && !nativeCurrent)
                    {
                        var heroChk = HeroController.instance;
                        if (heroChk != null && heroChk.cState != null && !heroChk.cState.dead &&
                            !heroChk.cState.hazardDeath && !heroChk.cState.hazardRespawning)
                        {
                            Vector3 hPos = heroChk.transform.position;
                            if (hPos.y < deckFloorY - 7.5f && Time.unscaledTime - lastHeroHazardRescueTime >= 1.5f)
                            {
                                lastHeroHazardRescueTime = Time.unscaledTime;
                                ForceExitWaterAndResetHeroState(heroChk, resetControl: false);
                                float safeHeroX = Mathf.Clamp(deckAnchorX - 6.0f, 282f, 306f);
                                heroChk.transform.position = new Vector3(safeHeroX, deckFloorY + 2.6f, hPos.z);
                                var hrb = heroChk.GetComponent<Rigidbody2D>();
                                if (hrb != null) hrb.linearVelocity = Vector2.zero;

                                if (!IsInvulnerableNow)
                                {
                                    int dmg = CurrentDifficulty == BossDifficulty.Radiant ? 99 : 1;
                                    try
                                    {
                                        heroChk.TakeDamage(
                                            heroChk.gameObject,
                                            GlobalEnums.CollisionSide.bottom,
                                            dmg,
                                            GlobalEnums.HazardType.SPIKES,
                                            GlobalEnums.DamagePropertyFlags.None);
                                    }
                                    catch { }
                                }
                                GodhomePlugin.Log.LogInfo(
                                    $"[Godhome] Rescued Hornet from Hatchery Rock ocean pit ({hPos.x:F1}, {hPos.y:F1}) -> ({safeHeroX:F1}, {deckFloorY + 2.6f:F1}).");
                            }
                        }
                    }

                    HealthManager bossHm = null;
                    foreach (var hm in HealthManager.EnumerateActiveEnemies())
                    {
                        if (hm == null || !hm.gameObject.activeInHierarchy || hm.GetIsDead() || hm.hp <= 0) continue;
                        if (GetInitHp(hm) >= 200)
                        {
                            bossHm = hm;
                            break;
                        }
                    }

                    if (bossHm == null)
                    {
                        outOfBoundsSeconds = 0f;
                        continue;
                    }

                    Vector3 bPos = bossHm.transform.position;

                    // Capture a verified on-deck anchor once Captain Blueblood is fighting on the arena floor
                    if (!capturedDeckAnchor &&
                        bPos.y >= defaultFloorY - 2.5f && bPos.y <= defaultFloorY + 18f &&
                        Mathf.Abs(bPos.x - defaultAnchorX) <= 35f)
                    {
                        deckAnchorX = bPos.x;
                        deckFloorY = Mathf.Max(defaultFloorY, bPos.y - 1.5f);
                        capturedDeckAnchor = true;
                    }

                    // Leave normal falls to the current. Only rescue the captain
                    // if he has gone right through the entire water volume.
                    float minSafeY = nativeCurrent ? _hatcheryCollider.bounds.min.y - 2f : deckFloorY - 6.5f;
                    float minSafeX = deckAnchorX - 42f;
                    float maxSafeX = deckAnchorX + 42f;

                    bool outOfBounds = bPos.y < minSafeY || bPos.x < minSafeX || bPos.x > maxSafeX;
                    if (!outOfBounds)
                    {
                        outOfBoundsSeconds = 0f;
                        continue;
                    }

                    outOfBoundsSeconds += 0.25f;
                    if (outOfBoundsSeconds >= 1.6f)
                    {
                        outOfBoundsSeconds = 0f;
                        rescueCount++;

                        // Pick a rescue X on the arena deck safely away from Hornet so he never telefrags the player
                        float rescueX = deckAnchorX;
                        var hero = HeroController.instance;
                        if (hero != null)
                        {
                            float hx = hero.transform.position.x;
                            if (Mathf.Abs(rescueX - hx) < 4.5f)
                            {
                                rescueX = (hx >= deckAnchorX) ? (deckAnchorX - 6.0f) : (deckAnchorX + 6.0f);
                            }
                        }
                        float rescueY = deckFloorY + 3.5f;

                        bossHm.transform.position = new Vector3(rescueX, rescueY, bPos.z);
                        var rb = bossHm.GetComponent<Rigidbody2D>();
                        if (rb != null)
                        {
                            rb.linearVelocity = Vector2.zero;
                        }

                        // Nudge any FSM stuck waiting for water/fall recovery back into active combat on repeated rescues
                        if (rescueCount >= 2)
                        {
                            foreach (var fsm in bossHm.GetComponents<PlayMakerFSM>())
                            {
                                if (fsm == null || fsm.Fsm == null || !fsm.Fsm.Initialized) continue;
                                string st = fsm.ActiveStateName ?? "";
                                if (st.IndexOf("Death", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                if (st.IndexOf("Fall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    st.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    st.IndexOf("Submerge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    st.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    st.IndexOf("Offscreen", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    if (fsm.Fsm.GetState("Idle") != null)
                                        fsm.Fsm.SetState("Idle");
                                    else
                                        fsm.SendEvent("LAND");
                                }
                            }
                        }

                        GodhomePlugin.Log.LogInfo(
                            $"[Godhome] Rescued Captain Blueblood ({bossId}) from void ({bPos.x:F1}, {bPos.y:F1}) -> ({rescueX:F1}, {rescueY:F1}).");
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// Plasmalax (Bay_Island_Basement): the deep water pool at x=274..348 has NO layer-8 terrain under it,
        /// so Silksong's FindGroundPoint can drop Hornet beneath the arena on spawn. Reposition her cleanly right
        /// above the water surface (288.0, 8.2) if she spawned below y=3.5 or outside the pool bounds!
        /// </summary>
        private IEnumerator EnsurePlasmalaxSpawnAboveWaterRoutine()
        {
            float elapsed = 0f;
            while (elapsed < 1.6f && IsInGodhomeFight && CurrentBoss != null && CurrentBoss.Id == "plasmalax")
            {
                var hero = HeroController.instance;
                if (hero != null)
                {
                    Vector3 p = hero.transform.position;
                    if (p.y < 3.5f || p.x < 273f || p.x > 349f || p.y > 30f)
                    {
                        hero.transform.position = new Vector3(288.0f, 8.2f, p.z);
                        var rb = hero.GetComponent<Rigidbody2D>();
                        if (rb != null) rb.linearVelocity = Vector2.zero;
                        GodhomePlugin.Log.LogInfo($"[Godhome] Repositioned Hornet above Plasmalax water pool from ({p.x:F1}, {p.y:F1}) -> (288.0, 8.2).");
                    }
                }
                yield return new WaitForSecondsRealtime(0.08f);
                elapsed += 0.08f;
            }
        }

        private static void EnsureCaptainBluebloodHatcheryReady()
        {
            try
            {
                int activated = 0;
                var allTransforms = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var t in allTransforms)
                {
                    if (t == null || t.gameObject == null) continue;
                    if (string.Equals(t.name, "Boss Scene", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t.name, "Refight Intro Blocker", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!t.gameObject.activeSelf)
                        {
                            t.gameObject.SetActive(true);
                            activated++;
                        }
                    }
                }
                if (activated > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Activated {activated} Bay_Treasure_Island boss trigger object(s) for Captain Blueblood.");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsureCaptainBluebloodHatcheryReady warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Skull Tyrant (Invasion) loads additively in Bonetown_boss and waits in 'Invade Ready'
        /// for the 'BENCHREST' event before charging in from the right. Wait briefly for Bonetown_boss
        /// to finish loading and fire 'BENCHREST' cleanly!
        /// </summary>
        private IEnumerator EnsureSkullTyrantInvasionReadyRoutine()
        {
            float elapsed = 0f;
            while (elapsed < 4.5f && CurrentBoss != null && CurrentBoss.Id == "skull_tyrant_invasion")
            {
                bool sent = false;
                try
                {
                    var allFsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    foreach (var fsm in allFsms)
                    {
                        if (fsm == null || fsm.gameObject == null) continue;
                        if (!string.Equals(fsm.gameObject.name, "Skull King", StringComparison.OrdinalIgnoreCase))
                            continue;

                        // Ensure parent 'Boss Scene' and Skull King itself are active
                        Transform p = fsm.transform.parent;
                        if (p != null && !p.gameObject.activeSelf)
                            p.gameObject.SetActive(true);
                        if (!fsm.gameObject.activeSelf)
                            fsm.gameObject.SetActive(true);

                        if (string.Equals(fsm.FsmName, "Behaviour", StringComparison.OrdinalIgnoreCase))
                        {
                            string st = fsm.ActiveStateName ?? "";
                            if (st.Equals("Invade Ready", StringComparison.OrdinalIgnoreCase) ||
                                st.Equals("Init", StringComparison.OrdinalIgnoreCase))
                            {
                                fsm.SendEvent("BENCHREST");
                                sent = true;
                                GodhomePlugin.Log.LogInfo($"[Godhome] Sent 'BENCHREST' to Skull Tyrant (Invasion) Behaviour FSM (state='{st}').");
                            }
                            else if (!string.IsNullOrEmpty(st))
                            {
                                // Already woken up and charging!
                                sent = true;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"EnsureSkullTyrantInvasionReadyRoutine warning: {ex.Message}");
                }

                if (sent) yield break;
                yield return new WaitForSecondsRealtime(0.15f);
                elapsed += 0.15f;
            }
        }

        private static bool IsWard02ArenaExitHatch(GameObject go)
        {
            if (go == null) return false;

            Transform cur = go.transform;
            while (cur != null)
            {
                string n = cur.name ?? "";
                if (n.IndexOf("return", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                cur = cur.parent;
            }

            foreach (var fsm in go.GetComponentsInParent<PlayMakerFSM>(true))
            {
                if (fsm != null && string.Equals(fsm.FsmName, "Open At Battle End", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (fsm != null && string.Equals(fsm.FsmName, "Open At Battle End", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static readonly FieldInfo GateIsClosedField = AccessTools.Field(typeof(Gate), "isClosed");
        private static readonly FieldInfo LeverTk2dGatesField = AccessTools.Field(typeof(Lever_tk2d), "connectedGates");
        private static readonly FieldInfo LeverTk2dFsmGatesField = AccessTools.Field(typeof(Lever_tk2d), "fsmGates");

        private static bool IsPartOfBattleScene(GameObject go)
        {
            if (go == null) return false;
            if (go.GetComponentInParent<BattleScene>() != null) return true;
            Transform cur = go.transform;
            while (cur != null)
            {
                string n = cur.name ?? "";
                if (n.IndexOf("Battle", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                cur = cur.parent;
            }
            return false;
        }

        /// <summary>
        /// Automatically opens every locked/one-way/lever/trapdoor entrance gate in the current boss room
        /// so Hornet is NEVER blocked behind a one-way door (like Trobbio, Lace, Savage Beastfly, etc.).
        /// Boss-arena battle lock-in gates (BattleScene children, Dust_Chef, Room_CrowCourt_02) are NEVER touched!
        /// </summary>
        private static void OpenAllBlockingDoorsInScene(string sceneName)
        {
            // Dust_Chef (Chef Lugoli), Room_CrowCourt_02 (Crawfather), & Cog_Dancers (Cogwork Dancers)
            // spawn Hornet directly inside the open boss arena via door_dreamEnter; pulling levers/gates
            // inside those rooms either opens arena lock-in gates or raises the Cog_Dancers Melody Lift!
            if (string.Equals(sceneName, "Dust_Chef", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sceneName, "Room_CrowCourt_02", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sceneName, "Cog_Dancers", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sceneName, "Coral_11", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(sceneName, "Song_Tower_01", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                int openedCount = 0;

                // 1. Pull every non-stage, non-battle Lever as if already activated from start (opens linked one-way doors!)
                var levers = FindObjectsByType<Lever>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var lever in levers)
                {
                    if (lever == null || IsPartOfBattleScene(lever.gameObject)) continue;
                    string ln = lever.gameObject.name;
                    if (ln.IndexOf("Stage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ln.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    try
                    {
                        lever.SetActivated(true);
                        openedCount++;
                    }
                    catch { }
                }

                // 2. Open all non-battle gates linked to Lever_tk2d switches
                var tkLevers = FindObjectsByType<Lever_tk2d>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var tkLever in tkLevers)
                {
                    if (tkLever == null || IsPartOfBattleScene(tkLever.gameObject)) continue;
                    try
                    {
                        if (LeverTk2dGatesField?.GetValue(tkLever) is Array gatesArr)
                        {
                            foreach (var gObj in gatesArr)
                            {
                                if (gObj is Gate g && g != null && !IsPartOfBattleScene(g.gameObject))
                                {
                                    g.Opened();
                                    openedCount++;
                                }
                            }
                        }
                        if (LeverTk2dFsmGatesField?.GetValue(tkLever) is Array fsmArr)
                        {
                            foreach (var fObj in fsmArr)
                            {
                                if (fObj is PlayMakerFSM fsm && fsm != null && !IsPartOfBattleScene(fsm.gameObject))
                                {
                                    fsm.SendEvent("OPEN");
                                    fsm.SendEvent("OPENED");
                                    fsm.SendEvent("ACTIVATE");
                                    openedCount++;
                                }
                            }
                        }
                    }
                    catch { }
                }

                // 3. Open every non-battle Gate that is currently CLOSED at scene entry (one-way/shortcut/locked doors!)
                var gates = FindObjectsByType<Gate>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var gate in gates)
                {
                    if (gate == null || gate.gameObject == null || IsPartOfBattleScene(gate.gameObject)) continue;
                    string gn = gate.gameObject.name;
                    if (gn.IndexOf("battle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        gn.IndexOf("boss", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    try
                    {
                        bool isClosed = GateIsClosedField != null && (bool)GateIsClosedField.GetValue(gate);
                        if (isClosed)
                        {
                            gate.Opened();
                            openedCount++;
                        }
                    }
                    catch { }
                }

                // 4. Permanently open all non-battle one-way TempGates (pressure-plate gates)
                var tempGates = FindObjectsByType<TempGate>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var tg in tempGates)
                {
                    if (tg == null || IsPartOfBattleScene(tg.gameObject)) continue;
                    try
                    {
                        tg.SetBroken();
                        openedCount++;
                    }
                    catch { }
                }

                // 5. Open closed Trapdoors (skip Library_13 where Trapdoors are Trobbio's boss stage;
                //    in Ward_02, OPEN the entrance pit hatch while keeping the small arena EXIT hatch CLOSED!)
                bool isWard02 = string.Equals(sceneName, "Ward_02", StringComparison.OrdinalIgnoreCase);
                if (!string.Equals(sceneName, "Library_13", StringComparison.OrdinalIgnoreCase))
                {
                    var trapdoors = FindObjectsByType<Trapdoor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                    foreach (var td in trapdoors)
                    {
                        if (td == null || td.IsOpen) continue;
                        if (isWard02 && IsWard02ArenaExitHatch(td.gameObject)) continue;
                        try
                        {
                            td.SetOpened();
                            td.OpenDoorCustomSilent(1);
                            openedCount++;
                        }
                        catch { }
                    }
                }

                // 5b. Open any UnlockablePropBase (including Ward_02's entrance hatch/keyhole, while skipping
                //     battle gates and Ward_02's small post-boss arena exit hatch!)
                var unlockables = FindObjectsByType<UnlockablePropBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var prop in unlockables)
                {
                    if (prop == null || prop.gameObject == null) continue;
                    string pn = prop.gameObject.name;
                    if (pn.IndexOf("battle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        pn.IndexOf("boss", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    if (isWard02 && IsWard02ArenaExitHatch(prop.gameObject))
                        continue;
                    if (!isWard02 &&
                        (pn.IndexOf("hatch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         pn.IndexOf("trapdoor", StringComparison.OrdinalIgnoreCase) >= 0))
                        continue;
                    try
                    {
                        prop.Opened();
                        openedCount++;
                    }
                    catch { }
                }

                // 6. Catch any PlayMaker-only locked/one-way/shortcut gates (e.g. "One Way", "Gate", "Door", Ward_02 keyhole)
                //    AND breakable walls inside boss rooms (always broken so nothing blocks movement!)
                var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var fsm in fsms)
                {
                    if (fsm == null || fsm.gameObject == null) continue;
                    if (isWard02 && IsWard02ArenaExitHatch(fsm.gameObject)) continue;
                    // NEVER open gates belonging to a BattleScene (like Chef Lugoli's arena gates in Dust_Chef!)
                    if (fsm.GetComponentInParent<BattleScene>() != null) continue;
                    string n = fsm.gameObject.name;
                    string fn = fsm.FsmName ?? "";
                    string st = fsm.ActiveStateName ?? "";

                    // Breakable walls & vine walls inside boss rooms (skip boss floors, platforms, cages, pillars, bells!)
                    bool isMossVineWall = n.IndexOf("Moss Vine Cluster", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                          fn.Equals("Control", StringComparison.OrdinalIgnoreCase);
                    if (isMossVineWall && fsm.Fsm != null && fsm.Fsm.GetState("Activated") != null && st != "Activated")
                    {
                        try
                        {
                            fsm.Fsm.SetState("Activated");
                            openedCount++;
                        }
                        catch { }
                        continue;
                    }

                    bool looksLikeBreakableWall =
                        (n.IndexOf("Breakable Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Break Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("BreakWall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Secret Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Crumbled Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Breakable_Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         fn.IndexOf("breakable_wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         fn.IndexOf("Breakable Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         fn.IndexOf("break_wall", StringComparison.OrdinalIgnoreCase) >= 0) &&
                        n.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) < 0 &&
                        n.IndexOf("Platform", StringComparison.OrdinalIgnoreCase) < 0 &&
                        n.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) < 0;

                    if (looksLikeBreakableWall)
                    {
                        try
                        {
                            if (fsm.Fsm != null && fsm.Fsm.GetState("Activated") != null)
                                fsm.Fsm.SetState("Activated");
                            else if (fsm.Fsm != null && fsm.Fsm.GetState("Broken") != null)
                                fsm.Fsm.SetState("Broken");
                            fsm.SendEvent("BREAK");
                            fsm.SendEvent("BROKEN");
                            fsm.gameObject.SetActive(false);
                            openedCount++;
                        }
                        catch { }
                        continue;
                    }

                    bool isDustChef = string.Equals(sceneName, "Dust_Chef", StringComparison.OrdinalIgnoreCase);
                    bool looksLikeBlockingDoor =
                        (n.IndexOf("One Way", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("OneWay", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Shortcut", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Toll", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Locked", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Keyhole", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         n.IndexOf("Lever Gate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         (isWard02 && n.IndexOf("slide_hatch", StringComparison.OrdinalIgnoreCase) >= 0) ||
                         (!isDustChef &&
                          n.IndexOf("Gate", StringComparison.OrdinalIgnoreCase) >= 0 &&
                          n.IndexOf("Battle", StringComparison.OrdinalIgnoreCase) < 0 &&
                          n.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) < 0)) &&
                        (st.IndexOf("Closed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         st.IndexOf("Locked", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         st.IndexOf("Idle", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (looksLikeBlockingDoor)
                    {
                        try
                        {
                            fsm.SendEvent("OPEN");
                            fsm.SendEvent("OPENED");
                            fsm.SendEvent("UNLOCK");
                            openedCount++;
                        }
                        catch { }
                    }
                }

                // 7. Break any hit-breakable wall components (Breakable) inside boss rooms
                //    (calling BreakSelf / SetAlreadyBroken triggers linked Remasker/lighting unlocks cleanly!)
                var breakables = FindObjectsByType<Breakable>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var br in breakables)
                {
                    if (br == null || br.gameObject == null) continue;
                    string bn = br.gameObject.name;
                    bool isWallOrBarrier =
                        (bn.IndexOf("Wall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bn.IndexOf("Barrier", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bn.IndexOf("Vine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bn.IndexOf("Secret", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bn.IndexOf("Door", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         bn.IndexOf("Block", StringComparison.OrdinalIgnoreCase) >= 0) &&
                        bn.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) < 0 &&
                        bn.IndexOf("Platform", StringComparison.OrdinalIgnoreCase) < 0 &&
                        bn.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) < 0 &&
                        bn.IndexOf("Bell", StringComparison.OrdinalIgnoreCase) < 0 &&
                        bn.IndexOf("Cage", StringComparison.OrdinalIgnoreCase) < 0 &&
                        br.GetComponentInParent<HealthManager>() == null;

                    if (!isWallOrBarrier) continue;

                    try
                    {
                        var setBroken = AccessTools.Method(typeof(Breakable), "SetAlreadyBroken");
                        var breakSelf = AccessTools.Method(typeof(Breakable), "BreakSelf");
                        if (setBroken != null) setBroken.Invoke(br, null);
                        else if (breakSelf != null) breakSelf.Invoke(br, null);
                        else br.SendMessage("BreakSelf", SendMessageOptions.DontRequireReceiver);
                        openedCount++;
                    }
                    catch { }
                }

                if (openedCount > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Auto-opened {openedCount} blocking door/lever/gate objects in '{sceneName}'.");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"OpenAllBlockingDoorsInScene warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Disables opening-tutorial weakness / collapse / fatigue audio & trigger objects in Tut_03
        /// so Hornet fights Moss Mother at full strength with zero fatigue/dizzy effects.
        /// </summary>
        private static void SanitizeTut03FatigueObjects()
        {
            try
            {
                var pd = PlayerData.instance;
                if (pd != null)
                {
                    pd.completedTutorial = true;
                    pd.bindCutscenePlayed = true;
                    pd.SeenBindPrompt = true;
                    pd.encounteredMossMother = true;
                }

                int disabledCount = 0;
                var allObjects = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var t in allObjects)
                {
                    if (t == null || t.gameObject == null) continue;
                    string n = t.name;
                    if (n.IndexOf("Weak Hornet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Collapse Area", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Weakness", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Weak Idle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Bind Prompt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Bind Tutorial", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Tutorial Collapse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Mr Mushroom", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Partner NPC", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (t.gameObject.activeSelf)
                        {
                            t.gameObject.SetActive(false);
                            disabledCount++;
                        }
                    }
                }

                // Hide any NPCs standing in Moss Mother's Tut_03 arena (e.g. Mr. Mushroom / Chapel NPC)
                var npcs = FindObjectsByType<NPCControlBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var npc in npcs)
                {
                    if (npc != null && npc.gameObject != null && npc.gameObject.activeSelf)
                    {
                        npc.gameObject.SetActive(false);
                        disabledCount++;
                    }
                }

                // Also stop any PlayMakerFSM on scene objects currently running a "Weak" or "Collapse" state
                var fsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var fsm in fsms)
                {
                    if (fsm == null) continue;
                    string st = fsm.ActiveStateName ?? "";
                    string fn = fsm.FsmName ?? "";
                    if (st.IndexOf("Weak", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        st.IndexOf("Collapse", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Weak", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        fn.IndexOf("Collapse", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (fsm.gameObject != HeroController.instance?.gameObject)
                        {
                            fsm.enabled = false;
                            disabledCount++;
                        }
                    }
                }

                if (disabledCount > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome] Disabled {disabledCount} Tut_03 fatigue/weakness triggers.");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"SanitizeTut03FatigueObjects warning: {ex.Message}");
            }
        }

        private void Update()
        {
            if (ActiveBanner != null && Time.unscaledTime >= ActiveBanner.ExpireTime)
            {
                ActiveBanner = null;
            }

            if (!IsGodhomeModeActive)
            {
                if (ToolItemManager.IsInfiniteToolUseEnabled)
                    ToolItemManager.IsInfiniteToolUseEnabled = false;
                if (CheatManager.Invincibility != CheatManager.InvincibilityStates.Off)
                    CheatManager.Invincibility = CheatManager.InvincibilityStates.Off;
                return;
            }

            // Tools replenish for FREE at Hub/Bench/fresh fight start, but consume charges NORMALLY
            // during active boss fights AND inside Pantheon Rest Rooms (prevents infinite Plasmium Phial spam)!
            bool allowInfiniteTools = GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value &&
                                      !IsInGodhomeFight &&
                                      State != GodhomeRunState.PantheonBenchRest;
            if (ToolItemManager.IsInfiniteToolUseEnabled != allowInfiniteTools)
            {
                ToolItemManager.IsInfiniteToolUseEnabled = allowInfiniteTools;
            }

            // Sync Silksong's NATIVE full invincibility for God Mode / Test Mode!
            // IMPORTANT: Use CheatManager.Invincibility = FullInvincible ONLY — NEVER set
            // PlayerData.isInvincible = true, because SurfaceWaterRegion checks pd.isInvincible
            // and makes Hornet fall straight through water instead of swimming!
            var pd = PlayerData.instance;
            bool godMode = IsGodModeEnabled;
            var desiredInvinc = godMode ? CheatManager.InvincibilityStates.FullInvincible : CheatManager.InvincibilityStates.Off;
            if (CheatManager.Invincibility != desiredInvinc)
            {
                CheatManager.Invincibility = desiredInvinc;
            }
            if (pd != null)
            {
                if (pd.isInvincible)
                    pd.isInvincible = false;

                // Keep Act 3 wake flags true so Act 3 weakness/exhaustion debuff NEVER activates!
                if (!pd.act3_wokeUp) pd.act3_wokeUp = true;
                if (!pd.act3_enclaveWakeSceneCompleted) pd.act3_enclaveWakeSceneCompleted = true;

                // Keep infinite Rosaries & Shell Shards topped up
                if (GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value)
                {
                    if (pd.geo < 999999) pd.geo = 999999;
                    if (pd.ShellShards < 9999) pd.ShellShards = 9999;
                }
            }

            // Secret Developer Mode unlock: press F2 5 times in a row (within 2.0s between presses)
            bool shortcutsEnabled = !ChallengeArenaEditor.BlocksShortcuts;
            if (shortcutsEnabled && Input.GetKeyDown(KeyCode.F2))
            {
                float now = Time.unscaledTime;
                if (now - _devF2LastTime <= 2.0f) _devF2Streak++;
                else _devF2Streak = 1;
                _devF2LastTime = now;

                if (_devF2Streak >= 5)
                {
                    _devF2Streak = 0;
                    if (DeveloperModeEnabled) DisableDeveloperMode();
                    else EnableDeveloperMode();
                }
            }

            // God Mode hotkey ONLY active when Developer Mode is enabled!
            if (shortcutsEnabled && DeveloperModeEnabled && Input.GetKeyDown(GodhomePlugin.ToggleGodModeKey.Value))
            {
                ToggleGodMode();
            }

            // Emergency abort back to Godhome Atrium
            // Recover stuck input if Hornet fell off the bottom of HK1 Godhome
            Hk1Bridge.UpdateInputWatch();

            if (shortcutsEnabled && Input.GetKeyDown(GodhomePlugin.QuickReturnHubKey.Value) &&
                !GodhomePauseMenu.IsCapturingKey &&
                !IsGameActuallyPaused())
            {
                string curSceneName = GameManager.instance != null ? (GameManager.instance.GetSceneNameString() ?? "") : "";
                if (!string.IsNullOrEmpty(curSceneName) &&
                    !string.Equals(curSceneName, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                {
                    // Emergency unstuck / return-to-bench hotkey: works everywhere in Godhome
                    // (boss arenas, Pantheons, HK1 Godhome rooms, AND built-in Song_Enclave)!
                    AbortToHub("Returned to Godhome Atrium", skipTransitionFx: false);
                }
            }

            // Failsafe: if we finished transitioning into the target boss scene, guarantee monitoring starts!
            // Guard with !_isStartingSceneTransition so restarting the SAME boss scene never flips to FightingBoss
            // BEFORE BeginSceneTransition actually reloads the scene!
            if (State == GodhomeRunState.TransitioningToBoss && !_isStartingSceneTransition && CurrentBoss != null &&
                GameManager.instance != null && !GameManager.instance.IsInSceneTransition &&
                string.Equals(GameManager.instance.GetSceneNameString(), CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase))
            {
                BeginActiveBossMonitoring();
            }

            // Sustained watchdog for stuck opaque/black screen in Hub scenes (both HK1 ON and HK1 OFF)
            UpdateStuckBlackScreenWatchdog();

            if (State != GodhomeRunState.FightingBoss || CurrentBoss == null) return;

            // Never let a stray WalkArea / weakened walk-zone flag persist during an active boss fight!
            var liveHero = HeroController.instance;
            if (liveHero != null && liveHero.cState != null && liveHero.cState.inWalkZone)
            {
                try { liveHero.SetWalkZone(false); } catch { }
            }

            FightElapsed += Time.deltaTime;
            RunElapsed += Time.deltaTime;

            if (FightElapsed >= 1.6f)
            {
                GodhomeBossMusic.EnsureFallbackMusicIfSilent(CurrentBoss);
            }

            EnforceLiveSilkRules();
            ScanAndScaleBosses();

            if (CheckBossVictory())
            {
                OnCurrentBossDefeated();
            }
        }

        public void ToggleGodMode()
        {
            if (!DeveloperModeEnabled) return;
            var progress = CurrentProgress;
            if (progress == null) return;
            progress.GodModeInvulnerable = !progress.GodModeInvulnerable;
            GodhomeStorage.Save(progress);

            bool on = progress.GodModeInvulnerable;
            CheatManager.Invincibility = on ? CheatManager.InvincibilityStates.FullInvincible : CheatManager.InvincibilityStates.Off;
            if (PlayerData.instance != null)
                PlayerData.instance.isInvincible = false;

            ShowBanner(
                on ? "GOD MODE ENABLED" : "GOD MODE DISABLED",
                on ? "Invulnerability active." : "Normal combat damage restored.",
                "",
                on ? new Color(0.98f, 0.84f, 0.42f) : new Color(0.85f, 0.85f, 0.88f),
                2.0f);
        }

        // ==================== FULL HUD & CIRCULAR BIND ORB REFRESH ====================

        public void RefreshGodhomeHud(bool logDetails = false)
        {
            try
            {
                var pd = PlayerData.instance;
                if (pd == null) return;

                // Ensure all HUD-gating PlayerData flags are unlocked
                pd.showHealthUI = true;
                pd.bindCutscenePlayed = true;
                pd.completedTutorial = true;
                pd.enteredTutorialFirstTime = true;
                pd.entered_Tut01b = true;
                pd.isFirstGame = false;
                pd.openingCreditsPlayed = true;
                pd.IsSilkSpoolBroken = false;
                pd.showGeoUI = !GodhomePlugin.HideCurrencyHudInGodhome.Value;

                // Ensure HUD is never globally hidden, while STRICTLY preserving the player's
                // Game Options -> HUD Appearance (Small / Large) preference (NEVER touch HudGlobalHide.IsReduced!)
                HudGlobalHide.IsHidden = false;

                bool preserveVitalsNow = IsInGodhomeFight || State == GodhomeRunState.PantheonBenchRest;
                if (pd.maxHealthBase < 4) pd.maxHealthBase = Mathf.Clamp(CurrentProgress.CustomMaxHealth, 4, 10);
                if (pd.maxHealth < 4) pd.maxHealth = pd.maxHealthBase;
                if (!preserveVitalsNow)
                {
                    if (pd.health <= 0 || pd.health < pd.maxHealth)
                        pd.health = pd.maxHealth;
                }
                else if (pd.health <= 0)
                {
                    pd.health = 1;
                }

                int expectedSilkMax = IsSilkBindingActiveNow ? 9 : 18;
                if (pd.silkMax != expectedSilkMax) pd.silkMax = expectedSilkMax;
                int effectiveMaxSilk = IsSilkBindingActiveNow ? 9 : Mathf.Max(expectedSilkMax, pd.CurrentSilkMax);
                if (!preserveVitalsNow && pd.silk < effectiveMaxSilk) pd.silk = effectiveMaxSilk;
                else if (pd.silk > effectiveMaxSilk) pd.silk = effectiveMaxSilk;
                if (IsSilkBindingActiveNow)
                    pd.silkRegenMax = Mathf.Min(pd.silkRegenMax, 1);
                else if (!CurrentProgress.UsingImportedPlayerSave && pd.silkRegenMax < 3)
                    pd.silkRegenMax = 3;

                // Ensure valid Crest is equipped
                if (string.IsNullOrEmpty(pd.CurrentCrestID) ||
                    pd.CurrentCrestID == "Cloakless" ||
                    pd.CurrentCrestID == "Cursed")
                {
                    string fallbackCrest = "Hunter";
                    try
                    {
                        if (GlobalSettings.Gameplay.HunterCrest3 != null)
                            fallbackCrest = GlobalSettings.Gameplay.HunterCrest3.name;
                    }
                    catch { }
                    try { ToolItemManager.SetEquippedCrest(fallbackCrest); } catch { }
                }
                try { ToolItemManager.RefreshEquippedState(); } catch { }

                // 1. Slide HUD Canvas IN via GameCameras
                var gc = GameCameras.instance;
                if (gc != null)
                {
                    try
                    {
                        if (gc.hudCamera != null && !gc.hudCamera.gameObject.activeSelf)
                            gc.hudCamera.gameObject.SetActive(true);

                        if (gc.hudCanvasSlideOut != null)
                        {
                            if (!gc.hudCanvasSlideOut.gameObject.activeSelf)
                                gc.hudCanvasSlideOut.gameObject.SetActive(true);
                            gc.hudCanvasSlideOut.SendEvent("IN");
                        }
                        gc.HUDIn();
                    }
                    catch { }

                    // 2. Wake up the circular Soul/Bind Orb FSM (WITHOUT force-enabling hidden child overlays!)
                    try
                    {
                        if (gc.soulOrbFSM != null)
                        {
                            if (!gc.soulOrbFSM.gameObject.activeSelf)
                                gc.soulOrbFSM.gameObject.SetActive(true);
                            gc.soulOrbFSM.SendEvent("MP GAIN");
                            gc.soulOrbFSM.SendEvent("HUD IN");
                        }

                        if (gc.soulVesselFSM != null)
                        {
                            if (!gc.soulVesselFSM.gameObject.activeSelf)
                                gc.soulVesselFSM.gameObject.SetActive(true);
                            gc.soulVesselFSM.SendEvent("HUD IN");
                        }
                    }
                    catch { }

                    // 3. Redraw Silk Spool bar (clear any stale SilkUsingFlags so the last notch never gets stuck flashing!)
                    try
                    {
                        var spool = gc.silkSpool != null ? gc.silkSpool : SilkSpool.Instance;
                        if (spool != null)
                        {
                            if (!spool.gameObject.activeSelf)
                                spool.gameObject.SetActive(true);
                            ClearStaleSilkSpoolState(spool);
                            spool.DrawSpool();
                            spool.RefreshSilk();
                        }
                    }
                    catch { }
                }

                // 4. Wake the circular Bind Orb & Crest Emblem HUD FSM ("First Pause" -> "SHOW HP" -> "Appear" -> "BIND ACTIVE" -> "Bind Full")!
                var orbFrames = FindObjectsByType<BindOrbHudFrame>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var orbFrame in orbFrames)
                {
                    if (orbFrame == null) continue;
                    try
                    {
                        Transform t = orbFrame.transform;
                        while (t != null && t.parent != null)
                        {
                            if (!t.gameObject.activeSelf)
                                t.gameObject.SetActive(true);
                            if (t.name.Contains("Hud") || t.name.Contains("HUD"))
                                break;
                            t = t.parent;
                        }

                        orbFrame.gameObject.SetActive(true);

                        // Enable ONLY the BindOrbHudFrame's own MeshRenderer (NOT hidden cursed/extra child sprites!)
                        var ownMr = orbFrame.GetComponent<MeshRenderer>();
                        if (ownMr != null) ownMr.enabled = true;

                        // Wake the parent/sibling Bind Orb FSM from "First Pause" via "SHOW HP" & "BIND ACTIVE"
                        if (orbFrame.transform.parent != null)
                        {
                            foreach (var fsm in orbFrame.transform.parent.GetComponentsInChildren<PlayMakerFSM>(true))
                            {
                                if (fsm == null) continue;
                                string st = fsm.ActiveStateName ?? "";
                                if (st.IndexOf("First Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    st.IndexOf("Appear Pause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    st.IndexOf("Pause", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    fsm.SendEvent("SHOW HP");
                                }
                                if (pd.silk >= 9)
                                {
                                    fsm.SendEvent("BIND ACTIVE");
                                }
                            }

                            // Ensure the circular "Orb" sibling MeshRenderer is enabled too
                            var orbSibling = orbFrame.transform.parent.Find("Orb");
                            if (orbSibling != null)
                            {
                                orbSibling.gameObject.SetActive(true);
                                var orbMr = orbSibling.GetComponent<MeshRenderer>();
                                if (orbMr != null) orbMr.enabled = true;
                            }
                        }

                        // Ensure BindOrbHudFrame is active WITHOUT clobbering isActive = false while a Crest
                        // animRoutine (Reaper/Hunter/Wanderer/etc.) is already running!
                        // Setting isActive = false while animRoutine != null causes AlreadyAppeared() to early-return,
                        // leaving isActive stuck at false and preventing Crest visuals from updating until reload!
                        bool wasOrbActive = BindOrbIsActiveField != null && BindOrbIsActiveField.GetValue(orbFrame) is bool b && b;
                        if (!wasOrbActive)
                        {
                            BindOrbHudFrame.ForceNextInstant = true;
                            orbFrame.AlreadyAppeared();
                            bool stillInactive = BindOrbIsActiveField != null && BindOrbIsActiveField.GetValue(orbFrame) is bool b2 && !b2;
                            if (stillInactive)
                            {
                                BindOrbIsActiveField?.SetValue(orbFrame, true);
                                BindOrbRefreshMethod?.Invoke(orbFrame, new object[] { true, false });
                            }
                        }
                        else
                        {
                            BindOrbRefreshMethod?.Invoke(orbFrame, new object[] { true, false });
                        }
                    }
                    catch { }
                }

                // 5. Ensure ToolItemManager is Active and ALL ToolHudIcons (Red Tools + Silk Skill) are visible on HUD!
                //    During a Pantheon run, suppress ResetAllCrestState so Hunter's Crest focus stack & all other
                //    Crest states (Reaper, Wanderer, Seafarer, Beast Rage) are preserved seamlessly between bosses!
                int toolIconCount = 0;
                bool suppressCrestReset = ShouldPreserveCrestStateNow ||
                    (ActivePantheon != null && State == GodhomeRunState.FightingBoss && !_forcingFreshStartReset);
                if (suppressCrestReset) IsSuppressingCrestReset = true;
                try
                {
                    ToolItemManager.SetActiveState(ToolsActiveStates.Active, true);
                    ToolItemManager.SendEquippedChangedEvent(true);
                    ToolItemManager.ReportAllBoundAttackToolsUpdated();

                    var toolIcons = FindObjectsByType<ToolHudIcon>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    toolIconCount = toolIcons.Length;
                    foreach (var icon in toolIcons)
                    {
                        if (icon == null) continue;
                        // Ensure ancestor container inside HUD is active (without forcing icon itself active if no tool bound)
                        Transform p = icon.transform.parent;
                        while (p != null)
                        {
                            if (!p.gameObject.activeSelf)
                                p.gameObject.SetActive(true);
                            if (p.name.Contains("Hud") || p.name.Contains("HUD"))
                                break;
                            p = p.parent;
                        }
                        icon.UpdateDisplayInstant();
                    }
                }
                catch (Exception tex)
                {
                    GodhomePlugin.Log.LogWarning($"ToolHudIcon sync warning: {tex.Message}");
                }
                finally
                {
                    if (suppressCrestReset) IsSuppressingCrestReset = false;
                }

                // 6. Refresh Health Masks & Silk on HeroController
                var hero = HeroController.instance;
                if (hero != null)
                {
                    try
                    {
                        if (!IsInGodhomeFight && State != GodhomeRunState.PantheonBenchRest)
                        {
                            hero.CharmUpdate();
                            hero.MaxHealthInstant();
                            hero.RefillSilkToMaxSilent();
                        }
                        else
                        {
                            EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                        }
                    }
                    catch { }
                }

                // 7. Broadcast all Silksong HUD sync events
                bool suppressEqReset = ShouldPreserveCrestStateNow ||
                    (ActivePantheon != null && State == GodhomeRunState.FightingBoss && !_forcingFreshStartReset);
                if (suppressEqReset) IsSuppressingCrestReset = true;
                try
                {
                    EventRegister.SendEvent(EventRegisterEvents.SpoolUnbroken);
                    EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                    EventRegister.SendEvent(EventRegisterEvents.HudFrameChanged);
                    EventRegister.SendEvent(EventRegisterEvents.EquipsChangedEvent);
                    if (!IsInGodhomeFight && State != GodhomeRunState.PantheonBenchRest && !ShouldPreserveBlueHealthNow)
                    {
                        EventRegister.SendEvent(EventRegisterEvents.HeroHealedToMax);
                    }

                    PlayMakerFSM.BroadcastEvent("HUD IN");
                    PlayMakerFSM.BroadcastEvent("SHOW HP");
                    PlayMakerFSM.BroadcastEvent("MAX HP UP");
                    if (pd.silk >= 9)
                    {
                        PlayMakerFSM.BroadcastEvent("BIND ACTIVE");
                    }
                    if (!IsInGodhomeFight && State != GodhomeRunState.PantheonBenchRest && !ShouldPreserveBlueHealthNow)
                    {
                        PlayMakerFSM.BroadcastEvent("HERO HEALED FULL");
                    }
                }
                catch { }
                finally
                {
                    if (suppressEqReset) IsSuppressingCrestReset = false;
                }

                // 8. Hide/restore excess HUD mask slots (so Barbed Bracelet / Fractured Mask overlays never linger on removed Mask Binding hearts!)
                SyncHudMaskSlotVisibility(
                    IsMaskBindingActiveNow ? 5 : pd.maxHealth,
                    maskBindingActive: IsMaskBindingActiveNow);

                // Ensure any active Blue Lifeblood masks render cleanly IN FRONT of the red health HUD!
                if (pd.healthBlue > 0 || BlueHealth.ActiveCount > 0)
                {
                    BringBlueHealthMasksToFront();
                }

                // 9. Hide Rosary & Shell Shard counters on HUD if configured
                try
                {
                    if (GodhomePlugin.HideCurrencyHudInGodhome.Value)
                    {
                        CurrencyCounter.HideForced(CurrencyType.Money);
                        CurrencyCounter.HideForced(CurrencyType.Shard);
                    }
                }
                catch { }

                if (logDetails)
                {
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome HUD Sync] HP={pd.health}/{pd.maxHealth} (+{pd.healthBlue} blue), Silk={pd.silk}/{pd.silkMax}, Crest='{pd.CurrentCrestID}', OrbFrames={orbFrames.Length}, ToolIcons={toolIconCount}, ToolState={ToolItemManager.ActiveState}");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"RefreshGodhomeHud warning: {ex.Message}");
            }
        }

        // ==================== LAUNCH HALL OF GODS / PANTHEON ====================

        public void StartHallOfGodsFight(BossEntry boss, BossDifficulty difficulty, bool fromHk1WorldInteract = false)
        {
            if (boss == null || GameManager.instance == null || _isStartingSceneTransition) return;

            // When launched from the F6 menu (NOT an HK1 Hall of Gods statue), clear LastReturnSpot so
            // dying or winning returns Hornet to her saved Godhome Spawn Bench instead of a statue!
            if (Hk1Bridge.IsHk1GodhomeActive && !fromHk1WorldInteract)
            {
                Hk1Bridge.ClearLastReturnSpot();
            }

            ActivePantheon = null;
            ActiveBindings = PantheonBindings.None;
            CurrentPantheonBossIndex = -1;
            CurrentDifficulty = difficulty;
            RunElapsed = 0f;
            TookDamageInRun = false;
            _preserveVitalsForNextBoss = false;

            SavePreRunStats();
            LaunchBossScene(boss, preserveVitals: false);
        }

        public void StartPantheon(PantheonEntry pantheon, PantheonBindings bindings, bool fromHk1WorldInteract = false, int startBossIndex = 0)
        {
            if (pantheon == null || pantheon.BossIds == null || pantheon.BossIds.Length == 0 || _isStartingSceneTransition)
                return;

            // Strict progression lock: P4 requires P1–P3; P5 requires P1–P4!
            if (!PantheonCatalog.IsPantheonUnlocked(pantheon.Id, CurrentProgress))
            {
                string req = pantheon.Id == "pantheon_5"
                    ? GodhomeLocale.T("LOCK_REQ_P5")
                    : GodhomeLocale.T("LOCK_REQ_P4");
                ShowBanner("PANTHEON LOCKED", req, "", new Color(0.92f, 0.36f, 0.38f), 3.0f);
                return;
            }

            // When launched from the F6 menu, return to the saved Godhome Spawn Bench;
            // when launched from an HK1 Pantheon Door, keep the door return spot!
            if (Hk1Bridge.IsHk1GodhomeActive && !fromHk1WorldInteract)
            {
                Hk1Bridge.ClearLastReturnSpot();
            }

            int clampedStart = DeveloperModeEnabled
                ? Mathf.Clamp(startBossIndex, 0, pantheon.BossIds.Length - 1)
                : 0;

            ActivePantheon = pantheon;
            ActiveBindings = bindings;
            CurrentDifficulty = BossDifficulty.Attuned;
            CurrentPantheonBossIndex = clampedStart;
            PantheonActiveCrestId = PlayerData.instance != null ? (PlayerData.instance.CurrentCrestID ?? "") : "";
            RunElapsed = 0f;
            TookDamageInRun = false;
            _preserveVitalsForNextBoss = false;

            SavePreRunStats();

            var firstBoss = BossCatalog.GetById(pantheon.BossIds[clampedStart]);
            if (firstBoss == null)
            {
                GodhomePlugin.Log.LogError($"Start boss ID '{pantheon.BossIds[clampedStart]}' not found in catalog.");
                return;
            }

            LaunchBossScene(firstBoss, preserveVitals: false);
        }

        public void ContinuePantheonFromRest()
        {
            if (State != GodhomeRunState.PantheonBenchRest || ActivePantheon == null || _isStartingSceneTransition)
                return;

            if (CurrentPantheonBossIndex < 0 || CurrentPantheonBossIndex >= ActivePantheon.BossIds.Length)
            {
                ReturnToHub(PantheonBenchRest: false);
                return;
            }

            var nextBoss = BossCatalog.GetById(ActivePantheon.BossIds[CurrentPantheonBossIndex]);
            if (nextBoss == null)
            {
                ReturnToHub(PantheonBenchRest: false);
                return;
            }

            // Leaving the Pantheon Rest Room -> NEVER grant free HP, Silk, or Lifeblood!
            // Carry Hornet's exact current red HP, blue Lifeblood masks, Silk, and Crest stack straight into the next boss.

            // Release any HK1 GG_Spa exit-door control locks (EnterWithoutInput / RelinquishControl / transitionState)
            // BEFORE loading the next boss so Hornet arrives with 100% responsive controls!
            Hk1Bridge.ReleaseHeroFromHk1Fsm();
            if (HeroController.instance != null)
            {
                Hk1Bridge.ForceUnlockHeroCombatAndInput(HeroController.instance);
            }

            // Refresh active crest ID after rest bench (in case the player swapped crests at the rest bench!)
            PantheonActiveCrestId = PlayerData.instance != null ? (PlayerData.instance.CurrentCrestID ?? "") : "";
            LaunchBossScene(nextBoss, preserveVitals: true);
        }

        public void AbortToHub(string reason, bool skipTransitionFx = true)
        {
            if (_isStartingSceneTransition) return;
            if (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsTestPlay)
            {
                ChallengeRoomRunner.Instance.StopTestAndReturnToEditor();
                return;
            }
            StopAllCoroutines();
            ChallengeArenaEditor.Instance?.NotifyAbortingToHub();
            ChallengeRoomRunner.Instance?.NotifyAbortingToHub();
            ChallengeBrowserUI.Instance?.Close();
            GodhomeUI.Instance?.SetMenuOpen(false);
            ActivePantheon = null;
            ActiveBindings = PantheonBindings.None;
            CurrentBoss = null;
            CurrentPantheonBossIndex = -1;
            _preserveVitalsForNextBoss = false;
            _carriedLifebloodOverdose = false;
            _lastHandledSceneKey = null;
            ActivePantheonResult = null;
            _pendingPantheonResult = null;
            GodhomeBossMusic.HoldFinalBossMusic(false);
            try { BossSequenceController.Reset(); } catch { }
            Hk1Bridge.ReleaseHeroFromHk1Fsm();
            Hk1Bridge.ClearSpaSetup();
            Hk1Bridge.ClearLastReturnSpot();
            if (PlayerData.instance != null && PlayerData.instance.atBench)
                PlayerData.instance.atBench = false;
            RestoreCustomLoadoutStats();
            ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: skipTransitionFx);
        }

        private void LaunchBossScene(BossEntry boss, bool preserveVitals)
        {
            CurrentBoss = boss;
            State = GodhomeRunState.TransitioningToBoss;
            GodhomeBossMusic.OnFightStarting(boss);
            FightElapsed = 0f;
            TookDamageInFight = false;
            _sawActiveBossInScene = false;
            _sawBossHealthManagerDeath = false;
            _lastVictoryWasFallbackTimer = false;
            _allBossesDeadTimer = 0f;
            _scaledHealthManagers.Clear();
            _preserveVitalsForNextBoss = preserveVitals;

            if (preserveVitals && PlayerData.instance != null)
            {
                bool inOverdose = HeroController.SilentInstance != null && HeroController.SilentInstance.IsInLifebloodState;
                if (inOverdose) _carriedLifebloodOverdose = true;
                _carriedHealth = Mathf.Max(1, PlayerData.instance.health);
                _carriedBlueHealth = (inOverdose || _carriedLifebloodOverdose) ? 0 : Mathf.Max(0, PlayerData.instance.healthBlue);
                _carriedSilk = Mathf.Max(0, PlayerData.instance.silk);
                GodhomePlugin.Log.LogInfo($"[Godhome] Carrying over Pantheon vitals -> HP={_carriedHealth} (+{_carriedBlueHealth} blue), Silk={_carriedSilk}, Overdose={_carriedLifebloodOverdose}");
            }
            else
            {
                _carriedLifebloodOverdose = false;
            }

            PreparePlayerDataForBoss(boss);
            ApplyRunBindingsToPlayer();

            if (!preserveVitals)
            {
                // Fresh start (Pantheon Boss #1 or individual Hall of Gods boss):
                // Always begin with 0 Silk, 0 Lifeblood, and 0 Crest stacks!
                // CLEAR EFFECTS INSTANT recycles active Cogflies. The same native
                // call ends quickening, nail imbuements and Lifeblood before refill.
                try { HeroController.instance?.ClearEffectsInstant(); }
                catch (Exception ex) { GodhomePlugin.Log.LogWarning($"[Godhome] Pre-fight effect cleanup: {ex.Message}"); }
                ResetVitalsAndCrestForFreshFightStart();
                ReplenishAllToolsFree();
                HealHeroFull(respectMaskBinding: true);
                ClearSilkForFightStart();
            }
            else
            {
                RestoreCarriedVitals();
            }

            string entryGate = ResolveBestEntryGate(boss);
            GodhomePlugin.Log.LogInfo(
                $"[Godhome] Loading boss '{boss.DisplayName}' -> Scene='{boss.SceneName}', Gate='{entryGate}', Diff={CurrentDifficulty}, Bindings={ActiveBindings}, PreserveVitals={preserveVitals}");

            BeginSafeSceneTransition(boss.SceneName, entryGate);
        }

        /// <summary>
        /// Refreshes carried-over HP, Lifeblood, and Silk right before leaving a boss room
        /// so any Bind/Heal finished after boss death or during the white transition is 100% preserved!
        /// </summary>
        public void RefreshCarriedVitalsSnapshot()
        {
            if (!_preserveVitalsForNextBoss || PlayerData.instance == null) return;
            var pd = PlayerData.instance;
            bool inOverdose = HeroController.SilentInstance != null && HeroController.SilentInstance.IsInLifebloodState;
            if (inOverdose) _carriedLifebloodOverdose = true;
            _carriedHealth = Mathf.Max(1, pd.health);
            _carriedBlueHealth = (inOverdose || _carriedLifebloodOverdose) ? 0 : Mathf.Max(0, pd.healthBlue);
            _carriedSilk = Mathf.Max(0, pd.silk);
        }

        private void BeginActiveBossMonitoring()
        {
            State = GodhomeRunState.FightingBoss;
            FightElapsed = 0f;
            _sceneEnteredTime = Time.time;
            _bossEntryInvulnUntil = Mathf.Max(_bossEntryInvulnUntil, Time.unscaledTime + 1.0f);
            _sawActiveBossInScene = false;
            _sawBossHealthManagerDeath = false;
            _lastVictoryWasFallbackTimer = false;
            _allBossesDeadTimer = 0f;

            // Clear ONLY lingering GG_Spa exit gate locks when controlReqlinquished is FALSE —
            // NEVER forcibly unlock during an active Boss Roar Lock!
            var heroStart = HeroController.instance;
            if (heroStart != null && !heroStart.controlReqlinquished &&
                (heroStart.enterWithoutInput || !heroStart.acceptingInput))
            {
                try
                {
                    heroStart.EnterWithoutInput(false);
                    heroStart.AcceptInput();
                }
                catch { }
            }

            try { GameManager.instance?.ForceCurrentSceneIsMemory(true); } catch { }

            ApplyRunBindingsToPlayer();

            if (_preserveVitalsForNextBoss)
            {
                // Preserve exact HP, Lifeblood, and Silk carried over from previous Pantheon boss / Rest Bench!
                RestoreCarriedVitals();
                int keepBlue = _carriedBlueHealth;
                _preserveVitalsForNextBoss = false;
                if (keepBlue > 0)
                {
                    StartCoroutine(ReassertBlueHealthAfterEntryRoutine(keepBlue));
                }
            }
            else
            {
                // Fresh start (Hall of Gods or Pantheon Boss #1):
                // Start with full red HP, 0 Silk, 0 Lifeblood, and 0 Crest stacks!
                ResetVitalsAndCrestForFreshFightStart();
                HealHeroFull(respectMaskBinding: true);
                ClearSilkForFightStart();
            }
        }

        private IEnumerator ReassertBlueHealthInRestRoomRoutine(int targetBlue)
        {
            if (targetBlue <= 0) yield break;

            yield return new WaitForSecondsRealtime(0.15f);
            if (State == GodhomeRunState.PantheonBenchRest && !_satOnRestBenchInRoom && !IsHeroCurrentlyAtBench())
            {
                int desired = Mathf.Max(targetBlue, PlayerData.instance != null ? PlayerData.instance.healthBlue : 0);
                SyncBlueHealthHudToTarget(desired);
            }

            yield return new WaitForSecondsRealtime(0.55f);
            if (State == GodhomeRunState.PantheonBenchRest && !_satOnRestBenchInRoom && !IsHeroCurrentlyAtBench())
            {
                int desired = Mathf.Max(targetBlue, PlayerData.instance != null ? PlayerData.instance.healthBlue : 0);
                SyncBlueHealthHudToTarget(desired);
            }
        }

        public void EnsureBlueHealthVisualsAfterBenchHeal()
        {
            if (!ShouldPreserveBlueHealthNow || PlayerData.instance == null) return;
            int keep = Mathf.Max(0, PlayerData.instance.healthBlue);
            if (keep > 0)
            {
                SyncBlueHealthHudToTarget(keep);
            }
        }

        private void ResetVitalsAndCrestForFreshFightStart()
        {
            _forcingFreshStartReset = true;
            try
            {
                _carriedBlueHealth = 0;
                _carriedLifebloodOverdose = false;
                if (GameManager.instance != null) GameManager.instance.QueuedBlueHealth = 0;
                var pd = PlayerData.instance;
                if (pd != null)
                {
                    pd.healthBlue = 0;
                    pd.silk = 0;
                }
                var hero = HeroController.instance;
                if (hero != null)
                {
                    try { hero.ResetLifebloodState(); } catch { }
                    try { hero.UpdateBlueHealth(); } catch { }
                    try { hero.ResetAllCrestState(); } catch { }
                }
                try { EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth); } catch { }
            }
            catch { }
            finally
            {
                _forcingFreshStartReset = false;
            }
        }

        internal void FadeChallengeMusic()
        {
            StartCoroutine(FadeOutFinalBossMusicAfterTinkRoutine(0f, 1.2f, false));
        }

        private IEnumerator FadeOutFinalBossMusicAfterTinkRoutine(float delayAfterTink, float fadeDuration, bool releaseFinalHold = true)
        {
            var am = GameManager.instance?.AudioManager;
            MusicCue origCue = am != null ? am.CurrentMusicCue : null;

            try
            {
                float waited = 0f;
                while (waited < delayAfterTink)
                {
                    if (!IsGameActuallyPaused())
                    {
                        waited += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                    }
                    yield return null;
                }

                var activeFades = new List<(AudioSource src, float origVol, AudioClip origClip)>();
                try
                {
                    am = GameManager.instance?.AudioManager;
                    if (am != null && AudioManagerMusicSourcesField?.GetValue(am) is AudioSource[] mSrcs)
                    {
                        for (int i = 0; i < mSrcs.Length; i++)
                        {
                            var src = mSrcs[i];
                            if (src != null && src.isPlaying && !src.mute && src.volume > 0.0001f)
                            {
                                activeFades.Add((src, src.volume, src.clip));
                            }
                        }
                    }
                }
                catch { }

                if (activeFades.Count == 0) yield break;

                float dur = Mathf.Max(0.2f, fadeDuration);
                float elapsed = 0f;
                while (elapsed < dur)
                {
                    if (!IsGameActuallyPaused())
                    {
                        elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                    }
                    float mult = 1f - Mathf.Clamp01(elapsed / dur);
                    for (int i = activeFades.Count - 1; i >= 0; i--)
                    {
                        var item = activeFades[i];
                        if (item.src == null ||
                            (am != null && origCue != null && am.CurrentMusicCue != origCue) ||
                            item.src.clip != item.origClip)
                        {
                            activeFades.RemoveAt(i);
                            continue;
                        }
                        try { item.src.volume = item.origVol * mult; } catch { }
                    }
                    yield return null;
                }

                for (int i = 0; i < activeFades.Count; i++)
                {
                    var item = activeFades[i];
                    if (item.src == null ||
                        (am != null && origCue != null && am.CurrentMusicCue != origCue) ||
                        item.src.clip != item.origClip)
                        continue;
                    try
                    {
                        item.src.Stop();
                        item.src.volume = item.origVol;
                    }
                    catch { }
                }
            }
            finally
            {
                if (releaseFinalHold) GodhomeBossMusic.HoldFinalBossMusic(false);
                try
                {
                    am = GameManager.instance?.AudioManager;
                    if (am != null && origCue != null && am.CurrentMusicCue == origCue)
                    {
                        am.StopAndClearMusic();
                    }
                }
                catch { }
            }
        }

        private void ClearSilkForFightStart()
        {
            var pd = PlayerData.instance;
            if (pd == null) return;
            pd.silk = 0;
            try
            {
                if (HeroController.instance != null)
                    AccessTools.Method(typeof(HeroController), "ResetSilkRegen")?.Invoke(HeroController.instance, null);
                ClearStaleSilkSpoolState(SilkSpool.Instance);
                SilkSpool.Instance?.DrawSpool();
                SilkSpool.Instance?.RefreshSilk();
                if (_carriedLifebloodOverdose && HeroController.instance != null && !HeroController.instance.IsInLifebloodState)
                {
                    try { HeroController.instance.EnterLifebloodStateQuick(); } catch { }
                }
            }
            catch { }
        }

        private IEnumerator ReassertBlueHealthAfterEntryRoutine(int targetBlue)
        {
            if (targetBlue <= 0) yield break;

            // Sync both right after boss entry AND after RefreshGodhomeHud finishes (~0.65s)
            // so Silksong's HUD ALWAYS displays and preserves every Lifeblood mask from the Rest Room!
            yield return new WaitForSecondsRealtime(0.12f);
            if (State == GodhomeRunState.FightingBoss && !TookDamageInFight)
            {
                SyncBlueHealthHudToTarget(targetBlue);
            }

            yield return new WaitForSecondsRealtime(0.55f);
            if (State == GodhomeRunState.FightingBoss && !TookDamageInFight)
            {
                SyncBlueHealthHudToTarget(targetBlue);
            }
        }

        private void SyncBlueHealthHudToTarget(int targetBlue)
        {
            var pd = PlayerData.instance;
            if (pd == null || targetBlue <= 0) return;

            targetBlue = Mathf.Clamp(targetBlue, 0, MaxSafeBlueHealth);
            int visibleBlue = BlueHealth.ActiveCount;
            if (pd.healthBlue == targetBlue && visibleBlue == targetBlue)
            {
                BringBlueHealthMasksToFront();
                return;
            }

            if (_blueHealthSyncCoroutine != null)
            {
                try { StopCoroutine(_blueHealthSyncCoroutine); } catch { }
                _blueHealthSyncCoroutine = null;
            }
            _blueHealthSyncCoroutine = StartCoroutine(SyncBlueHealthHudRoutine(targetBlue));
        }

        /// <summary>
        /// Frame-paced Lifeblood HUD rebuild: Silksong's Health HUD PlayMakerFSM processes at most ONE
        /// ADD BLUE HEALTH event per frame and caps cleanly at 8 normal blue masks (9+ enters Overdose).
        /// Waiting 2 frames per pulse guarantees every carried blue mask spawns cleanly with zero HUD desync!
        /// </summary>
        private IEnumerator SyncBlueHealthHudRoutine(int targetBlue)
        {
            var pd = PlayerData.instance;
            targetBlue = Mathf.Clamp(targetBlue, 0, MaxSafeBlueHealth);
            if (pd == null || targetBlue <= 0)
            {
                _blueHealthSyncCoroutine = null;
                yield break;
            }

            int hudBefore = BlueHealth.ActiveCount;
            IsAddingGodhomeBlueHealth = true;
            try
            {
                // Clear any stuck QueuedBlueHealth so Silksong's HUD & Plasmium Phial never lock up!
                if (GameManager.instance != null) GameManager.instance.QueuedBlueHealth = 0;

                // Suppress refill chime SFX so restoring carried Lifeblood on room entry is silent!
                HeroController.instance?.SuppressRefillSound(targetBlue + 4);

                if (BlueHealth.ActiveCount > targetBlue)
                {
                    pd.healthBlue = 0;
                    EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth);
                    yield return null;
                    yield return null;
                }

                int safety = 0;
                int maxSteps = targetBlue + 4;
                while (BlueHealth.ActiveCount < targetBlue && safety < maxSteps)
                {
                    if (!ShouldPreserveBlueHealthNow || (State == GodhomeRunState.FightingBoss && TookDamageInFight))
                        break;

                    safety++;
                    int beforeStep = BlueHealth.ActiveCount;
                    pd.healthBlue = beforeStep;
                    HeroController.instance?.SuppressRefillSound(2);
                    EventRegister.SendEvent(EventRegisterEvents.AddBlueHealth);
                    // Wait 2 frames so Silksong's Health FSM returns to Idle and catches the next pulse cleanly!
                    yield return null;
                    yield return null;
                    BringBlueHealthMasksToFront();

                    // If Silksong's HUD stopped spawning masks (pool full), stop cleanly without phantom counts!
                    if (BlueHealth.ActiveCount <= beforeStep && safety >= 2)
                        break;
                }

                if (ShouldPreserveBlueHealthNow && !(State == GodhomeRunState.FightingBoss && TookDamageInFight))
                {
                    // Keep PlayerData.healthBlue strictly aligned with live HUD BlueHealth.ActiveCount (no phantom blue HP!)
                    pd.healthBlue = Mathf.Clamp(BlueHealth.ActiveCount, 0, MaxSafeBlueHealth);
                    BringBlueHealthMasksToFront();
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome] Restored Pantheon Lifeblood -> healthBlue={pd.healthBlue}, ActiveCount={BlueHealth.ActiveCount} (target={targetBlue}, hudBefore={hudBefore})");
                }
            }
            finally
            {
                IsAddingGodhomeBlueHealth = false;
                _blueHealthSyncCoroutine = null;
            }
        }

        /// <summary>
        /// Ensures active Blue Lifeblood masks render strictly IN FRONT of Silksong's red health HUD slots
        /// (both closer in Z to HudCamera and with higher Renderer sortingOrder) so they never tuck behind hearts/frames!
        /// </summary>
        public static void BringBlueHealthMasksToFront()
        {
            try
            {
                var blueMasks = FindObjectsByType<BlueHealth>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                if (blueMasks == null || blueMasks.Length == 0) return;

                float minHealthZ = 0f;
                int maxHealthOrder = 0;
                bool foundRef = false;

                Transform healthParent = blueMasks[0].transform.parent;
                if (healthParent != null)
                {
                    for (int i = 0; i < healthParent.childCount; i++)
                    {
                        var child = healthParent.GetChild(i);
                        if (child == null || child.GetComponent<BlueHealth>() != null) continue;
                        float cz = child.localPosition.z;
                        if (!foundRef || cz < minHealthZ)
                        {
                            minHealthZ = cz;
                            foundRef = true;
                        }
                        foreach (var r in child.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r != null && r.sortingOrder > maxHealthOrder)
                                maxHealthOrder = r.sortingOrder;
                        }
                    }
                }

                float targetZ = (foundRef ? minHealthZ : 0f) - 0.25f;
                int targetOrder = Mathf.Max(maxHealthOrder + 25, 40);

                foreach (var bh in blueMasks)
                {
                    if (bh == null) continue;
                    var lp = bh.transform.localPosition;
                    if (lp.z > targetZ)
                    {
                        bh.transform.localPosition = new Vector3(lp.x, lp.y, targetZ);
                    }
                    bh.transform.SetAsLastSibling();
                    foreach (var r in bh.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r == null) continue;
                        if (r.sortingOrder < targetOrder)
                            r.sortingOrder = targetOrder;
                    }
                }
            }
            catch { }
        }

        private void RestoreCarriedVitals()
        {
            var pd = PlayerData.instance;
            if (pd == null) return;

            int maxHp = ActiveBindings.HasFlag(PantheonBindings.Mask) ? 5 : _savedMaxHealth;
            int maxSilk = ActiveBindings.HasFlag(PantheonBindings.Silk) ? 9 : Mathf.Max(_savedSilkMax, pd.CurrentSilkMax);

            pd.maxHealth = maxHp;
            pd.maxHealthBase = maxHp;
            if (_carriedHealth > 0)
                pd.health = Mathf.Clamp(_carriedHealth, 1, maxHp);
            pd.healthBlue = Mathf.Max(0, _carriedBlueHealth);
            if (_carriedSilk >= 0)
                pd.silk = Mathf.Clamp(_carriedSilk, 0, maxSilk);

            try
            {
                EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                if (_carriedBlueHealth > 0)
                {
                    SyncBlueHealthHudToTarget(_carriedBlueHealth);
                }
                else
                {
                    EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth);
                }
                ClearStaleSilkSpoolState(SilkSpool.Instance);
                SilkSpool.Instance?.DrawSpool();
                SilkSpool.Instance?.RefreshSilk();
                if (_carriedLifebloodOverdose && HeroController.instance != null && !HeroController.instance.IsInLifebloodState)
                {
                    try { HeroController.instance.EnterLifebloodStateQuick(); } catch { }
                }
            }
            catch { }
        }

        // ==================== VICTORY & DEFEAT ====================

        /// <summary>
        /// Called from HealthManager.SendDeathEvent / SetDead / SetIsDead(true) hooks whenever an enemy truly dies.
        /// Distinguishes genuine boss kills (hp <= 0 / isDead) from temporary dives, burrows, or teleports!
        /// </summary>
        public void NotifyBossEnemyDied(HealthManager hm)
        {
            if (State != GodhomeRunState.FightingBoss || CurrentBoss == null || hm == null) return;
            var gm = GameManager.instance;
            if (gm == null || !string.Equals(gm.GetSceneNameString(), CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase))
                return;

            // Only count genuine deaths (hp <= 0 or isDead == true) — never stuns or phase retreats!
            if (hm.hp > 0 && !hm.GetIsDead())
                return;

            int minBossHp = (CurrentBoss.Id == "moss_mother" || CurrentBoss.Id == "moss_mother_duo") ? 100 : 150;
            int initHp = GetInitHp(hm);
            if (initHp >= minBossHp)
            {
                _sawActiveBossInScene = true;
                _sawBossHealthManagerDeath = true;
            }
        }

        private bool CheckBossVictory()
        {
            if (Time.time - _sceneEnteredTime < 2.0f) return false;

            // Never detect victory if Hornet walked out into an adjacent room!
            var gm = GameManager.instance;
            if (gm == null || CurrentBoss == null ||
                !string.Equals(gm.GetSceneNameString(), CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var pd = PlayerData.instance;
            if (pd != null && !string.IsNullOrEmpty(CurrentBoss.DefeatedFlag))
            {
                try
                {
                    if (pd.GetBool(CurrentBoss.DefeatedFlag))
                    {
                        _lastVictoryWasFallbackTimer = false;
                        return true;
                    }
                }
                catch { }
            }

            // Boss-specific reliable death sequence detectors (throttled & cached for ZERO FPS impact!):
            // 1. Grand Mother Silk: end cleanly as soon as her Death Sequence starts (BEFORE the interactive
            //    ending Bind cutscene traps/alters Hornet's state and breaks the transfer back to Hub!)
            if (CurrentBoss.Id == "grand_mother_silk")
            {
                if (Time.unscaledTime >= _nextSpecialBossCheckTime)
                {
                    _nextSpecialBossCheckTime = Time.unscaledTime + 0.25f;
                    if (CheckGrandMotherSilkDefeated())
                    {
                        _lastVictoryWasFallbackTimer = false;
                        return true;
                    }
                }
                return false;
            }

            // 2. Bell Eater: Silksong doesn't set UnlockedFastTravelTeleport until AFTER playing Needolin on Bell Beast;
            //    detect Bell Eater's death directly via cached Centipede Control FSMs (throttled every 0.25s -> ZERO lag!)
            if (CurrentBoss.Id == "bell_eater")
            {
                if (Time.unscaledTime >= _nextSpecialBossCheckTime)
                {
                    _nextSpecialBossCheckTime = Time.unscaledTime + 0.25f;
                    if (CheckBellEaterDefeated())
                    {
                        _lastVictoryWasFallbackTimer = false;
                        return true;
                    }
                }
                return false;
            }

            // Bosses with explicit UseDefeatedFlagOnly (Forebrothers, Great Conchflies, Grand Mother Silk, Plasmidia)
            // MUST wait for their verified DefeatedFlag so multi-boss waves or underwater dives never end early!
            if (CurrentBoss.UseDefeatedFlagOnly)
            {
                return false;
            }

            bool anyBossAlive = false;
            foreach (var hm in HealthManager.EnumerateActiveEnemies())
            {
                if (hm == null || !hm.gameObject.activeInHierarchy) continue;
                int initHp = GetInitHp(hm);
                if (initHp >= 120 || hm.hp >= 120)
                {
                    if (!hm.GetIsDead() && hm.hp > 0)
                    {
                        _sawActiveBossInScene = true;
                        anyBossAlive = true;
                        break;
                    }
                    else
                    {
                        // Boss HealthManager is still in scene and genuinely dead (isDead or hp <= 0)
                        _sawActiveBossInScene = true;
                        _sawBossHealthManagerDeath = true;
                    }
                }
            }

            // For bosses with a DefeatedFlag (like Bell Beast, First Sinner, Karmelita, Widow, Phantom, Unravelled,
            // Clover Dancers, Cogwork Dancers), REQUIRE a genuine HealthManager death (_sawBossHealthManagerDeath)
            // before falling back to the no-active-boss timer — this prevents burrowing/teleporting bosses from
            // ever falsely ending mid-fight while guaranteeing victory even when DefeatedFlag waits for a cutscene!
            bool allowFallbackTimer = string.IsNullOrEmpty(CurrentBoss.DefeatedFlag)
                ? _sawActiveBossInScene
                : _sawBossHealthManagerDeath;

            if (allowFallbackTimer && !anyBossAlive)
            {
                _allBossesDeadTimer += Time.deltaTime;
                float requiredDelay = string.IsNullOrEmpty(CurrentBoss.DefeatedFlag) ? 4.5f : 3.8f;
                if (_allBossesDeadTimer >= requiredDelay)
                {
                    _lastVictoryWasFallbackTimer = true;
                    return true;
                }
            }
            else
            {
                _allBossesDeadTimer = 0f;
            }

            return false;
        }

        private bool CheckGrandMotherSilkDefeated()
        {
            try
            {
                // Cache relevant FSMs once (instead of scanning every frame!)
                if (!_cachedSpecialBossFsmsReady)
                {
                    _cachedSpecialBossFsms.Clear();
                    var allFsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    foreach (var fsm in allFsms)
                    {
                        if (fsm == null || fsm.gameObject == null || fsm.Fsm == null) continue;
                        // Strictly match Silk Boss's Phase Control FSM so no phase-1 / sub-object FSM ever fires early!
                        if (fsm.gameObject.name.IndexOf("Silk Boss", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            string.Equals(fsm.FsmName, "Phase Control", StringComparison.OrdinalIgnoreCase) &&
                            fsm.Fsm.GetState("Death Hit") != null)
                        {
                            _cachedSpecialBossFsms.Add(fsm);
                        }
                    }
                    _cachedSpecialBossFsmsReady = _cachedSpecialBossFsms.Count > 0;
                }

                for (int i = 0; i < _cachedSpecialBossFsms.Count; i++)
                {
                    var fsm = _cachedSpecialBossFsms[i];
                    if (fsm == null || !fsm.isActiveAndEnabled) continue;
                    string st = fsm.ActiveStateName ?? "";
                    if (st.Equals("Death Hit", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private bool CheckBellEaterDefeated()
        {
            try
            {
                // Cache Centipede Control / Bell Eater FSMs ONCE instead of scanning hundreds of scene FSMs every frame!
                if (!_cachedSpecialBossFsmsReady)
                {
                    _cachedSpecialBossFsms.Clear();
                    var allFsms = FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    foreach (var fsm in allFsms)
                    {
                        if (fsm == null || fsm.gameObject == null || fsm.Fsm == null) continue;
                        string goName = fsm.gameObject.name;
                        if (goName.IndexOf("Centipede", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            (fsm.Fsm.GetState("Death Head Roar") != null ||
                             fsm.Fsm.GetState("Bellbeast Jumps In") != null ||
                             fsm.Fsm.GetState("Final Explode Pause") != null))
                        {
                            _cachedSpecialBossFsms.Add(fsm);
                        }
                    }
                    _cachedSpecialBossFsmsReady = _cachedSpecialBossFsms.Count > 0;
                }

                for (int i = 0; i < _cachedSpecialBossFsms.Count; i++)
                {
                    var fsm = _cachedSpecialBossFsms[i];
                    if (fsm == null || !fsm.isActiveAndEnabled) continue;
                    string st = fsm.ActiveStateName ?? "";
                    if (st.Equals("Death Head Roar", StringComparison.OrdinalIgnoreCase) ||
                        st.Equals("Bellbeast Jumps In", StringComparison.OrdinalIgnoreCase) ||
                        st.Equals("Final Explode Pause", StringComparison.OrdinalIgnoreCase) ||
                        st.Equals("Death", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void AbortGrandMotherSilkBindCutscene()
        {
            try
            {
                string[] names = { "Death Sequence", "Death Sequence Cursed", "Death Silk", "Death Silk Embrace" };
                foreach (var n in names)
                {
                    var obj = GameObject.Find(n);
                    if (obj != null)
                    {
                        foreach (var fsm in obj.GetComponentsInChildren<PlayMakerFSM>(true))
                        {
                            if (fsm != null) fsm.enabled = false;
                        }
                        obj.SetActive(false);
                    }
                }
            }
            catch { }
        }

        private void OnCurrentBossDefeated()
        {
            if (State != GodhomeRunState.FightingBoss) return;
            State = GodhomeRunState.BossVictoryDelay;
            StartCoroutine(BossVictorySequence());
        }

        private static bool IsGameActuallyPaused()
        {
            var gm = GameManager.instance;
            if (gm != null && gm.IsGamePaused()) return true;
            var ui = UIManager.instance;
            if (ui != null && ui.uiState == GlobalEnums.UIState.PAUSED) return true;
            return false;
        }

        /// <summary>
        /// Waits for post-kill death animation time while RESPECTING player Pause (ESC):
        /// NEVER checks UIManager.menuState == PAUSE_MENU (which stays sticky after unpausing!).
        /// </summary>
        private static IEnumerator WaitForVictoryDelayRespectingPause(float seconds)
        {
            float waited = 0f;
            while (waited < seconds)
            {
                if (!IsGameActuallyPaused())
                {
                    waited += Time.unscaledDeltaTime;
                }
                yield return null;
            }
            while (IsGameActuallyPaused())
            {
                yield return null;
            }
        }

        private IEnumerator BossVictorySequence()
        {
            var defeatedBoss = CurrentBoss;
            float clearTime = FightElapsed;
            bool hitless = !TookDamageInFight;

            GodhomePlugin.Log.LogInfo($"[Godhome] Boss defeated: {defeatedBoss.DisplayName} in {clearTime:F2}s (Hitless={hitless})");

            // If this boss has an ending/bind cutscene (like Grand Mother Silk), IMMEDIATELY stop
            // its Death Sequence / Bind FSMs BEFORE waiting so the ending cutscene NEVER grabs Hornet
            // or disables her BoxCollider2D / physics!
            if (defeatedBoss != null && defeatedBoss.Id == "grand_mother_silk")
            {
                AbortGrandMotherSilkBindCutscene();
                RecoverHeroFromCutsceneOrBind(HeroController.instance);
            }

            // Smart post-kill cooldown:
            // - Standard flag bosses -> 5.0s for full death animation
            // - Terminal/cutscene-interrupted bosses (Grand Mother Silk, Huge Flea) -> 2.4s breathing room (never instant!)
            // - Fallback-timer bosses ALREADY waited 3.8-4.5s -> short 0.5s cooldown
            float postDeathDelay;
            if (defeatedBoss != null && (defeatedBoss.Id == "grand_mother_silk" || defeatedBoss.Id == "huge_flea"))
            {
                postDeathDelay = 2.4f;
            }
            else if (!_lastVictoryWasFallbackTimer && defeatedBoss != null && !string.IsNullOrEmpty(defeatedBoss.DefeatedFlag))
            {
                postDeathDelay = 5.0f;
            }
            else
            {
                postDeathDelay = 0.5f;
            }

            if (ActivePantheon == null)
            {
                GodhomeBossMusic.HoldFinalBossMusic(true);
                yield return StartCoroutine(WaitForVictoryDelayRespectingPause(postDeathDelay));
                if (State != GodhomeRunState.BossVictoryDelay ||
                    (HeroController.instance != null && HeroController.instance.cState.dead))
                    yield break;

                RecordHallOfGodsVictory(defeatedBoss, CurrentDifficulty, clearTime);
                RecoverHeroFromCutsceneOrBind(HeroController.instance);
                CurrentBoss = null;
                RestoreCustomLoadoutStats();
                ReturnToHub(PantheonBenchRest: false);
                yield break;
            }

            int finishedIdx = CurrentPantheonBossIndex;
            int nextIdx = finishedIdx + 1;

            if (nextIdx >= ActivePantheon.BossIds.Length)
            {
                var finishedPantheon = ActivePantheon;
                var finishedBindings = ActiveBindings;
                float finishedTime = RunElapsed;

                GodhomeBossMusic.HoldFinalBossMusic(true);
                yield return StartCoroutine(WaitForVictoryDelayRespectingPause(Mathf.Max(2.2f, postDeathDelay)));
                if (State != GodhomeRunState.BossVictoryDelay ||
                    (HeroController.instance != null && HeroController.instance.cState.dead))
                    yield break;

                bool finishedHitless = !TookDamageInRun;

                // Snapshot previous Pantheon record BEFORE recording this clear so HK1's authentic
                // GG_End_Sequence animates newly earned binding seals properly!
                var existingRec = CurrentProgress?.GetOrCreatePantheon(finishedPantheon.Id);
                var prevSnapshot = existingRec != null
                    ? new PantheonRecord
                    {
                        PantheonId = existingRec.PantheonId,
                        Cleared = existingRec.Cleared,
                        AllBindingsCleared = existingRec.AllBindingsCleared,
                        HitlessCleared = existingRec.HitlessCleared,
                        NeedleBindingCleared = existingRec.NeedleBindingCleared,
                        MaskBindingCleared = existingRec.MaskBindingCleared,
                        SilkBindingCleared = existingRec.SilkBindingCleared,
                        ToolsBindingCleared = existingRec.ToolsBindingCleared
                    }
                    : null;

                RecordPantheonVictory(finishedPantheon, finishedBindings, finishedTime, finishedHitless);
                string crestId = PlayerData.instance?.CurrentCrestID ?? "Hunter";

                bool useNativeHk1EndSequence = Hk1Bridge.PrepareEndSequenceBeforeLoad(
                    finishedPantheon, finishedBindings, finishedTime, finishedHitless, prevSnapshot);

                if (!useNativeHk1EndSequence)
                {
                    // Queue result UI so it ONLY appears AFTER the boss scene has completely closed!
                    _pendingPantheonResult = new PantheonResultData
                    {
                        RomanNumeral = finishedPantheon.RomanNumeral,
                        PantheonName = finishedPantheon.DisplayName,
                        BossesDefeated = finishedPantheon.BossIds.Length,
                        TotalTime = finishedTime,
                        Bindings = finishedBindings,
                        Hitless = finishedHitless,
                        CrestName = crestId
                    };
                }

                RecoverHeroFromCutsceneOrBind(HeroController.instance);
                ActivePantheon = null;
                ActiveBindings = PantheonBindings.None;
                CurrentBoss = null;
                CurrentPantheonBossIndex = -1;
                RestoreCustomLoadoutStats();

                if (useNativeHk1EndSequence)
                {
                    State = GodhomeRunState.ReturningToHub;
                    try { GameManager.instance?.ForceCurrentSceneIsMemory(false); } catch { }
                    BeginSafeSceneTransition(Hk1Bridge.SceneEndSequence, "", isPantheonFinal: true, skipTransitionFx: false);
                }
                else
                {
                    ReturnToHub(PantheonBenchRest: false, isPantheonFinal: true);
                }
                yield break;
            }

            bool isBenchStop = ActivePantheon.BenchAfterIndices != null &&
                               ActivePantheon.BenchAfterIndices.Contains(finishedIdx);

            if (isBenchStop)
            {
                GodhomeBossMusic.OnFightVictory(defeatedBoss, null, isBenchNext: true);
                GodhomeBossMusic.HoldFinalBossMusic(true);
                yield return StartCoroutine(WaitForVictoryDelayRespectingPause(postDeathDelay));
                if (State != GodhomeRunState.BossVictoryDelay ||
                    (HeroController.instance != null && HeroController.instance.cState.dead))
                    yield break;

                CurrentPantheonBossIndex = nextIdx;
                CurrentBoss = null;
                ReturnToHub(PantheonBenchRest: true);
                yield break;
            }

            var nextBoss = BossCatalog.GetById(ActivePantheon.BossIds[nextIdx]);
            GodhomeBossMusic.OnFightVictory(defeatedBoss, nextBoss, isBenchStop);
            yield return StartCoroutine(WaitForVictoryDelayRespectingPause(postDeathDelay));
            if (State != GodhomeRunState.BossVictoryDelay ||
                (HeroController.instance != null && HeroController.instance.cState.dead))
                yield break;

            CurrentPantheonBossIndex = nextIdx;

            if (nextBoss != null)
            {
                // Preserve exact HP & Silk into the next consecutive Pantheon boss!
                // Refresh active crest ID after rest bench (in case the player swapped crests at the rest bench!)
                PantheonActiveCrestId = PlayerData.instance != null ? (PlayerData.instance.CurrentCrestID ?? "") : "";
                LaunchBossScene(nextBoss, preserveVitals: true);
            }
            else
            {
                ReturnToHub(PantheonBenchRest: false);
            }
        }

        /// <summary>
        /// Real Silksong Non-Lethal Dream Death:
        /// HeroController.Die(nonLethal: true) runs naturally, playing Hornet's 100% authentic death animation
        /// & dream white fade (ZERO Silk Cocoon, ZERO broken Silk Spool, ZERO item loss, ZERO red banner!).
        /// When Die() finishes and initiates respawn, Hk1BridgePatches seamlessly routes straight to the exact
        /// HK1 Statue / Pantheon Door / Atrium Bench (or Song_Enclave when HK1 is disabled).
        /// </summary>
        public void PrepareForRealGodhomeDeath()
        {
            bool isChallengeFight = ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying;
            if (!isChallengeFight &&
                State != GodhomeRunState.FightingBoss &&
                State != GodhomeRunState.TransitioningToBoss &&
                State != GodhomeRunState.BossVictoryDelay)
                return;

            string defeatedSource = isChallengeFight
                ? $"Challenge '{ChallengeRoomRunner.Instance.ActiveChallenge?.Name ?? "?"}'"
                : $"'{CurrentBoss?.DisplayName ?? "?"}'";
            GodhomePlugin.Log.LogInfo($"[Godhome] Hornet defeated by {defeatedSource} — playing real non-lethal dream death animation.");

            StopAllCoroutines();
            if (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying)
                ChallengeRoomRunner.Instance.OnHeroDiedInChallenge();
            State = GodhomeRunState.ReturningToHub;
            ActivePantheon = null;
            ActiveBindings = PantheonBindings.None;
            CurrentBoss = null;
            CurrentPantheonBossIndex = -1;
            _preserveVitalsForNextBoss = false;
            _carriedLifebloodOverdose = false;
            _pendingPantheonResult = null;
            ActiveBanner = null;
            GodhomeBossMusic.HoldFinalBossMusic(false);
            GodhomeBossMusic.OnReturnedToHubOrMenu();
            MuteActiveBossAudioSources();

            var pd = PlayerData.instance;
            if (pd != null)
            {
                pd.respawnScene = GodhomeHubBuilder.HubSceneName;
                pd.respawnMarkerName = GodhomeHubBuilder.HubDefaultRespawnMarker;
                pd.respawnType = 0;
                pd.tempRespawnScene = "";
                pd.tempRespawnMarker = "";
                pd.tempRespawnType = 0;
                pd.nonLethalRespawnScene = GodhomeHubBuilder.HubSceneName;
                pd.nonLethalRespawnMarker = GodhomeHubBuilder.HubDefaultRespawnMarker;
                pd.nonLethalRespawnType = 0;
                pd.IsSilkSpoolBroken = false;
                pd.HeroCorpseScene = "";
                pd.HeroCorpseMoneyPool = 0;
            }

            try { GameManager.instance?.ForceCurrentSceneIsMemory(true); } catch { }
            StartCoroutine(RealDreamDeathFailsafeRoutine());
        }

        private IEnumerator RealDreamDeathFailsafeRoutine()
        {
            // Let Silksong's real HeroController.Die(nonLethal: true) animation & white dream fade finish naturally!
            float elapsed = 0f;
            while (elapsed < 5.5f)
            {
                var pd = PlayerData.instance;
                if (pd != null)
                {
                    pd.IsSilkSpoolBroken = false;
                    pd.HeroCorpseScene = "";
                    pd.HeroCorpseMoneyPool = 0;
                }
                if (State == GodhomeRunState.IdleInHub || IsInHubScene)
                    yield break;
                yield return new WaitForSecondsRealtime(0.15f);
                elapsed += 0.15f;
            }

            // Safety fallback ONLY if a boss arena somehow suppressed native respawn after Die()
            if (State == GodhomeRunState.ReturningToHub && !IsInHubScene && !_isStartingSceneTransition &&
                GameManager.instance != null && !GameManager.instance.IsInSceneTransition && !GameManager.IsWaitingForSceneReady)
            {
                var hero = HeroController.instance;
                if (hero != null)
                    ForceExitWaterAndResetHeroState(hero, resetControl: true);
                RestoreCustomLoadoutStats();
                ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: false);
            }
        }

        // ==================== SCALING, BINDINGS & FULL UNLOCKS ====================

        private void ScanAndScaleBosses()
        {
            // Pantheon V bosses have Ascended-level HP (HP ONLY — enemy damage remains normal 1x!)
            bool isPantheon5 = ActivePantheon != null &&
                               string.Equals(ActivePantheon.Id, "pantheon_5", StringComparison.OrdinalIgnoreCase);
            float hpMult = CurrentDifficulty switch
            {
                BossDifficulty.Ascended => GodhomePlugin.AscendedHpMultiplier.Value,
                BossDifficulty.Radiant => GodhomePlugin.RadiantHpMultiplier.Value,
                _ => isPantheon5 ? GodhomePlugin.AscendedHpMultiplier.Value : 1.0f
            };

            if (Mathf.Approximately(hpMult, 1.0f)) return;

            foreach (var hm in HealthManager.EnumerateActiveEnemies())
            {
                if (hm == null || hm.GetIsDead()) continue;
                int id = hm.GetInstanceID();
                if (_scaledHealthManagers.Contains(id)) continue;

                _scaledHealthManagers.Add(id);
                int origInit = GetInitHp(hm);
                if (origInit >= 100 || hm.hp >= 100)
                {
                    hm.hp = Mathf.RoundToInt(hm.hp * hpMult);
                    SetInitHp(hm, Mathf.RoundToInt(origInit * hpMult));
                }
            }
        }

        private void EnforceLiveSilkRules()
        {
            var pd = PlayerData.instance;
            if (pd == null) return;

            if (ActiveBindings.HasFlag(PantheonBindings.Silk))
            {
                if (pd.silk > 9)
                {
                    pd.silk = 9;
                }
            }
            else if (DeveloperModeEnabled && DevInfiniteSilk)
            {
                int effectiveMax = Mathf.Max(9, pd.CurrentSilkMax);
                if (pd.silk < effectiveMax)
                {
                    pd.silk = effectiveMax;
                }
            }
        }

        private void SavePreRunStats()
        {
            var prog = CurrentProgress;
            _savedMaxHealth = Mathf.Clamp(prog.CustomMaxHealth, 4, 10);
            _savedNeedleUpgrade = Mathf.Clamp(prog.CustomNeedleUpgrade, 0, 4);
            _savedSilkMax = 18;
            _savedSilkRegenMax = PlayerData.instance != null ? Mathf.Clamp(PlayerData.instance.silkRegenMax, 0, 3) : 3;
        }

        private readonly HashSet<GameObject> _hiddenMaskSlots = new HashSet<GameObject>();

        private static readonly FieldInfo SilkSpoolUsingListField =
            AccessTools.Field(typeof(SilkSpool), "usingSilk");
        private static readonly FieldInfo SilkSpoolWasUsingChunkField =
            AccessTools.Field(typeof(SilkSpool), "wasUsingChunk");
        private static readonly FieldInfo SilkChunkIsUsingField =
            AccessTools.Field(typeof(SilkChunk), "isUsing");
        private static readonly FieldInfo SilkChunkIsUsingAcidField =
            AccessTools.Field(typeof(SilkChunk), "isUsingAcid");
        private static readonly FieldInfo SilkChunkIsMaggotedField =
            AccessTools.Field(typeof(SilkChunk), "isMaggoted");
        private static readonly FieldInfo SilkChunkQueuedUseStartField =
            AccessTools.Field(typeof(SilkChunk), "queuedUseStart");
        private static readonly FieldInfo SilkChunkMaggotEffectField =
            AccessTools.Field(typeof(SilkChunk), "maggotUseEffect");
        private static readonly FieldInfo SilkChunkAcidEffectField =
            AccessTools.Field(typeof(SilkChunk), "acidUseEffect");
        private static readonly FieldInfo SilkChunkVoidEffectField =
            AccessTools.Field(typeof(SilkChunk), "voidUseEffect");
        private static readonly FieldInfo SilkChunkWispEffectField =
            AccessTools.Field(typeof(SilkChunk), "wispUseEffect");
        private static readonly FieldInfo SilkChunkDrainEffectField =
            AccessTools.Field(typeof(SilkChunk), "drainEffect");
        private static readonly FieldInfo SilkChunkCursedEffectField =
            AccessTools.Field(typeof(SilkChunk), "cursedBurstEffect");
        private static readonly MethodInfo SilkChunkPlayIdleMethod =
            AccessTools.Method(typeof(SilkChunk), "PlayIdle");
        private static readonly MethodInfo ToolItemManagerUpdateToolCapMethod =
            AccessTools.Method(typeof(ToolItemManager), "UpdateToolCap");
        private static readonly MethodInfo HeroResetMaggotCharmMethod =
            AccessTools.Method(typeof(HeroController), "ResetMaggotCharm");
        private static readonly FieldInfo MaggotRegionInsideRegionsField =
            AccessTools.Field(typeof(MaggotRegion), "_insideRegions");

        public static void ResetMaggotCharmSafe(HeroController hero)
        {
            if (hero == null) return;
            try { HeroResetMaggotCharmMethod?.Invoke(hero, null); } catch { }
        }
        private static readonly FieldInfo AudioManagerAtmosSourcesField =
            AccessTools.Field(typeof(AudioManager), "atmosSources");
        private static readonly FieldInfo AudioManagerMusicSourcesField =
            AccessTools.Field(typeof(AudioManager), "musicSources");

        /// <summary>
        /// Clears any stale SilkUsingFlags / wasUsingChunk / SilkChunk maggot/acid/drain particle loops
        /// left over from silk skills, binds, Chef Lugoli maggots, or drain hazards across scene transitions
        /// so no silk notch stays stuck flashing or playing maggot-eating effects!
        /// </summary>
        public static void ClearStaleSilkSpoolState(SilkSpool spool)
        {
            if (spool == null) return;
            try
            {
                if (SilkSpoolUsingListField?.GetValue(spool) is System.Collections.IList usingList && usingList.Count > 0)
                {
                    usingList.Clear();
                }
                SilkSpoolWasUsingChunkField?.SetValue(spool, null);
                SilkSpool.EndSilkAudio();
                AccessTools.Method(typeof(SilkSpool), "CancelMossChunk")?.Invoke(spool, null);
                try { spool.SetRegen(0, false); } catch { }

                foreach (var chunk in spool.GetComponentsInChildren<SilkChunk>(true))
                {
                    if (chunk == null) continue;
                    try { SilkChunkPlayIdleMethod?.Invoke(chunk, null); } catch { }
                    try { (SilkChunkMaggotEffectField?.GetValue(chunk) as PlayParticleEffects)?.StopParticleSystems(); } catch { }
                    try { (SilkChunkAcidEffectField?.GetValue(chunk) as PlayParticleEffects)?.StopParticleSystems(); } catch { }
                    try { (SilkChunkVoidEffectField?.GetValue(chunk) as PlayParticleEffects)?.StopParticleSystems(); } catch { }
                    try { (SilkChunkWispEffectField?.GetValue(chunk) as PlayParticleEffects)?.StopParticleSystems(); } catch { }
                    try { (SilkChunkDrainEffectField?.GetValue(chunk) as PlayParticleEffects)?.StopParticleSystems(); } catch { }
                    try { (SilkChunkCursedEffectField?.GetValue(chunk) as PlayParticleEffects)?.StopParticleSystems(); } catch { }
                    try { SilkChunkIsUsingField?.SetValue(chunk, false); } catch { }
                    try { SilkChunkIsUsingAcidField?.SetValue(chunk, false); } catch { }
                    try { SilkChunkIsMaggotedField?.SetValue(chunk, false); } catch { }
                    try { SilkChunkQueuedUseStartField?.SetValue(chunk, null); } catch { }
                    try { SilkChunkPlayIdleMethod?.Invoke(chunk, null); } catch { }
                }
            }
            catch { }
        }

        private static bool ShouldPreserveAudioSourceDuringTransition(AudioSource src, HashSet<AudioSource> amMusicSet)
        {
            if (src == null || src.gameObject == null) return true;
            if (GodhomeTransitionFx.Instance != null && GodhomeTransitionFx.Instance.IsOwnAudioSource(src)) return true;
            if (src.GetComponentInParent<UIManager>() != null) return true;

            // Preserve Godhome transition bell chimes & Godhome controllers
            string goName = src.gameObject.name ?? "";
            string rootName = src.transform.root != null ? (src.transform.root.name ?? "") : goName;
            if (goName.IndexOf("Godhome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rootName.IndexOf("Godhome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                goName.IndexOf("gg_battle_transitions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                rootName.IndexOf("gg_battle_transitions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (src.clip != null && src.clip.name.IndexOf("gg_room_transition", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;

            // Preserve AudioManager music channels if GodhomeBossMusic is continuing across fights or holding final-boss music!
            if (amMusicSet != null && amMusicSet.Contains(src) &&
                (GodhomeBossMusic.IsContinuingAcrossNext || GodhomeBossMusic.IsHoldingFinalBossMusic))
                return true;

            return false;
        }

        /// <summary>
        /// Called ONLY AFTER the transition white-flash has completely closed the outgoing scene!
        /// Smoothly fades out any lingering outgoing scene SFX, pooled DontDestroyOnLoad AudioPlayerOneShot
        /// clips, AudioManager atmos drones, and non-continuing boss chords over fadeDuration, then stops them
        /// and restores their original volume so ObjectPool sources are never left muted — while NEVER touching
        /// GodhomeTransitionFx's own tink chime!
        /// </summary>
        private IEnumerator FadeOutOutgoingAudioAfterCoverRoutine(string outgoingSceneName, float fadeDuration)
        {
            var activeFades = new List<(AudioSource src, float origVol, AudioClip origClip, bool isMusic, bool isAtmos)>();
            var seen = new HashSet<int>();
            var amMusicSet = new HashSet<AudioSource>();
            var amAtmosSet = new HashSet<AudioSource>();
            var am = GameManager.instance?.AudioManager;
            MusicCue origMusicCue = am != null ? am.CurrentMusicCue : null;
            AtmosCue origAtmosCue = am != null ? am.CurrentAtmosCue : null;

            try
            {
                if (am != null && AudioManagerMusicSourcesField?.GetValue(am) is AudioSource[] mSrcs)
                {
                    foreach (var ms in mSrcs)
                        if (ms != null) amMusicSet.Add(ms);
                }

                if (am != null && AudioManagerAtmosSourcesField?.GetValue(am) is AudioSource[] aSrcsInit)
                {
                    foreach (var asrc in aSrcsInit)
                        if (asrc != null) amAtmosSet.Add(asrc);
                }

                var sources = FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                for (int i = 0; i < sources.Length; i++)
                {
                    var src = sources[i];
                    if (src == null || !src.isPlaying || src.mute || src.volume <= 0.0001f) continue;

                    int id = src.GetInstanceID();
                    if (!seen.Add(id)) continue;

                    string scName = src.gameObject.scene.name ?? "";
                    bool isDdol = string.Equals(scName, "DontDestroyOnLoad", StringComparison.OrdinalIgnoreCase);
                    bool isOutgoing = !string.IsNullOrEmpty(outgoingSceneName) &&
                                      string.Equals(scName, outgoingSceneName, StringComparison.OrdinalIgnoreCase);
                    bool isOutgoingAdditive = !string.IsNullOrEmpty(outgoingSceneName) &&
                                              scName.StartsWith(outgoingSceneName + "_", StringComparison.OrdinalIgnoreCase);

                    if (!isOutgoing && !isOutgoingAdditive && !isDdol)
                        continue;

                    if (ShouldPreserveAudioSourceDuringTransition(src, amMusicSet))
                        continue;

                    activeFades.Add((src, src.volume, src.clip, amMusicSet.Contains(src), amAtmosSet.Contains(src)));
                }

                if (am != null && AudioManagerAtmosSourcesField?.GetValue(am) is AudioSource[] aSrcs)
                {
                    for (int i = 0; i < aSrcs.Length; i++)
                    {
                        var src = aSrcs[i];
                        if (src == null || !src.isPlaying || src.mute || src.volume <= 0.0001f) continue;
                        if (!seen.Add(src.GetInstanceID())) continue;
                        activeFades.Add((src, src.volume, src.clip, amMusicSet.Contains(src), true));
                    }
                }
            }
            catch { }

            if (activeFades.Count == 0) yield break;

            float dur = Mathf.Max(0.25f, fadeDuration);
            float elapsed = 0f;
            while (elapsed < dur)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                float mult = 1f - Mathf.Clamp01(elapsed / dur);
                for (int i = activeFades.Count - 1; i >= 0; i--)
                {
                    var item = activeFades[i];
                    if (item.src == null)
                    {
                        activeFades.RemoveAt(i);
                        continue;
                    }
                    if (item.isMusic)
                    {
                        bool musicChanged = GodhomeBossMusic.IsContinuingAcrossNext ||
                                            (am != null && am.CurrentMusicCue != origMusicCue) ||
                                            item.src.clip != item.origClip;
                        if (musicChanged)
                        {
                            try { GodhomeBossMusic.SyncSilksongMusicSliderAndBalance(am, am != null && GodhomeBossMusic.IsSwapCue(am.CurrentMusicCue)); } catch { }
                            activeFades.RemoveAt(i);
                            continue;
                        }
                    }
                    if (item.isAtmos)
                    {
                        bool atmosChanged = (am != null && am.CurrentAtmosCue != origAtmosCue) ||
                                            item.src.clip != item.origClip;
                        if (atmosChanged)
                        {
                            try { item.src.volume = item.origVol; } catch { }
                            activeFades.RemoveAt(i);
                            continue;
                        }
                    }
                    try { item.src.volume = item.origVol * mult; } catch { }
                }
                yield return null;
            }

            for (int i = 0; i < activeFades.Count; i++)
            {
                var item = activeFades[i];
                if (item.src == null) continue;
                if (item.isMusic)
                {
                    bool musicChanged = GodhomeBossMusic.IsContinuingAcrossNext ||
                                        (am != null && am.CurrentMusicCue != origMusicCue) ||
                                        item.src.clip != item.origClip;
                    if (musicChanged)
                    {
                        try { GodhomeBossMusic.SyncSilksongMusicSliderAndBalance(am, am != null && GodhomeBossMusic.IsSwapCue(am.CurrentMusicCue)); } catch { }
                        continue;
                    }
                }
                if (item.isAtmos)
                {
                    bool atmosChanged = (am != null && am.CurrentAtmosCue != origAtmosCue) ||
                                        item.src.clip != item.origClip;
                    if (atmosChanged)
                    {
                        try { item.src.volume = item.origVol; } catch { }
                        continue;
                    }
                }
                try
                {
                    item.src.Stop();
                    // CRITICAL: Restore original volume after Stop() so ObjectPool / AudioManager sources aren't left muted!
                    item.src.volume = item.origVol;
                }
                catch { }
            }
        }

        /// <summary>
        /// Mutes/stops AudioSources belonging to the currently loaded boss scene(s) (including additive sub-scenes
        /// like Greymoor_08_mapper) when dying or returning to Godhome so boss attack SFX never replay during fade-out!
        /// </summary>
        private static void MuteActiveBossAudioSources()
        {
            try
            {
                var heroTf = HeroController.instance != null ? HeroController.instance.transform : null;
                var sources = FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var src in sources)
                {
                    if (src == null || src.gameObject == null) continue;
                    var sc = src.gameObject.scene;
                    if (!sc.IsValid() || string.IsNullOrEmpty(sc.name)) continue;
                    if (string.Equals(sc.name, "DontDestroyOnLoad", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Hk1Bridge.IsHk1Scene(sc.name) || string.Equals(sc.name, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (heroTf != null && (src.transform == heroTf || src.transform.IsChildOf(heroTf))) continue;

                    string rootName = src.transform.root != null ? src.transform.root.name : src.gameObject.name;
                    if (rootName.IndexOf("Godhome", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rootName.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rootName.IndexOf("GameManager", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    // A pooled hit source can outlive the room. Stop the outgoing
                    // clip without permanently muting subsequent users of the source.
                    if (src.isPlaying) src.Stop();
                }
            }
            catch { }
        }

        /// <summary>
        /// Immediately re-enforces Mask Binding HUD slot hiding (Barbed Bracelet thorns, Fractured Mask, etc.)
        /// whenever Silksong's HUD FSM processes HealthUpdate / CharmIndicatorCheck / EquipsChanged events!
        /// </summary>
        public void EnforceMaskBindingHudSlots()
        {
            if (!IsMaskBindingActiveNow) return;
            if (Time.unscaledTime < _nextMaskHudEnforceTime) return;
            _nextMaskHudEnforceTime = Time.unscaledTime + 0.04f;
            SyncHudMaskSlotVisibility(5, maskBindingActive: true);
        }

        private static int TryParseTrailingSlotIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            int end = name.Length - 1;
            while (end >= 0 && (name[end] == ')' || name[end] == ' ')) end--;
            if (end < 0 || !char.IsDigit(name[end])) return -1;
            int start = end;
            while (start > 0 && char.IsDigit(name[start - 1])) start--;
            if (int.TryParse(name.Substring(start, end - start + 1), out int idx) && idx >= 1 && idx <= 20)
                return idx;
            return -1;
        }

        private static bool IsBarbedOrCharmOverlayName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Barbed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Thorn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Wire", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Bracelet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Spike", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Fractur", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Hides excess HUD mask slots AND any Barbed Bracelet / Fractured Mask / charm overlay visuals
        /// beyond maxVisibleMasks (4 during Mask Binding) using Silksong's native 'health_display' FSM
        /// ('Health Number') + HUD sibling/position checks, and restores every hidden object cleanly afterward!
        /// </summary>
        private void SyncHudMaskSlotVisibility(int maxVisibleMasks, bool maskBindingActive)
        {
            try
            {
                if (!maskBindingActive)
                {
                    if (_hiddenMaskSlots.Count > 0)
                    {
                        foreach (var go in _hiddenMaskSlots)
                        {
                            if (go != null) go.SetActive(true);
                        }
                        _hiddenMaskSlots.Clear();
                    }
                    return;
                }

                Transform healthContainer = null;
                float maxAllowedWorldX = float.MinValue;
                var slotObjectsHandled = new HashSet<GameObject>();

                // Scope strictly to the HUD root (~80 objects) instead of scanning all 15,000+ scene Transforms/FSMs!
                Transform hudRoot = null;
                var gc = GameCameras.instance;
                if (gc != null)
                {
                    if (gc.hudCanvasSlideOut != null) hudRoot = gc.hudCanvasSlideOut.transform;
                    else if (gc.hudCamera != null) hudRoot = gc.hudCamera.transform;
                }
                if (hudRoot == null) return;

                // 1. Primary authoritative lookup: every Silksong red mask slot owns a 'health_display' PlayMakerFSM
                //    with an FsmInt 'Health Number' (1..10) — catches slots & ALL child Barbed/Fractured visuals regardless of name!
                var allFsms = hudRoot.GetComponentsInChildren<PlayMakerFSM>(true);
                foreach (var fsm in allFsms)
                {
                    if (fsm == null || fsm.gameObject == null) continue;
                    if (!string.Equals(fsm.FsmName, "health_display", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fsm.GetComponent<BlueHealth>() != null || fsm.GetComponentInParent<BlueHealth>() != null) continue;

                    var numVar = fsm.FsmVariables?.FindFsmInt("Health Number");
                    int slotIndex = numVar != null ? numVar.Value : TryParseTrailingSlotIndex(fsm.gameObject.name);
                    if (slotIndex < 1 || slotIndex > 20) continue;

                    if (healthContainer == null && fsm.transform.parent != null)
                        healthContainer = fsm.transform.parent;

                    slotObjectsHandled.Add(fsm.gameObject);
                    if (slotIndex > maxVisibleMasks)
                    {
                        if (fsm.gameObject.activeSelf)
                        {
                            fsm.gameObject.SetActive(false);
                            _hiddenMaskSlots.Add(fsm.gameObject);
                        }
                    }
                    else
                    {
                        if (_hiddenMaskSlots.Remove(fsm.gameObject))
                            fsm.gameObject.SetActive(true);
                        if (fsm.transform.position.x > maxAllowedWorldX)
                            maxAllowedWorldX = fsm.transform.position.x;
                    }
                }

                // 2. Fallback + sibling Barbed Bracelet / Thorn / Wire / Fractured overlay sweep under HudCanvas only
                var transforms = hudRoot.GetComponentsInChildren<Transform>(true);
                foreach (var tf in transforms)
                {
                    if (tf == null || tf.gameObject == null) continue;
                    if (slotObjectsHandled.Contains(tf.gameObject)) continue;
                    if (tf.GetComponent<BlueHealth>() != null || tf.GetComponentInParent<BlueHealth>() != null) continue;

                    string n = tf.name ?? "";
                    string parentName = tf.parent != null ? (tf.parent.name ?? "") : "";
                    bool underHealth = (healthContainer != null && (tf.parent == healthContainer || tf.IsChildOf(healthContainer))) ||
                                       string.Equals(parentName, "Health", StringComparison.OrdinalIgnoreCase);
                    bool underHud = underHealth ||
                                    parentName.IndexOf("Hud", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    (tf.root != null && tf.root.name.IndexOf("Hud", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!underHud) continue;

                    // Standard numbered red mask slots ("Health 5".."Health 10", "Health (5)", etc.)
                    if (underHealth && n.StartsWith("Health", StringComparison.OrdinalIgnoreCase) &&
                        n.IndexOf("Blue", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        int slotIndex = TryParseTrailingSlotIndex(n);
                        if (slotIndex >= 1 && slotIndex <= 20)
                        {
                            if (slotIndex > maxVisibleMasks)
                            {
                                if (tf.gameObject.activeSelf)
                                {
                                    tf.gameObject.SetActive(false);
                                    _hiddenMaskSlots.Add(tf.gameObject);
                                }
                            }
                            else
                            {
                                if (_hiddenMaskSlots.Remove(tf.gameObject))
                                    tf.gameObject.SetActive(true);
                                if (tf.position.x > maxAllowedWorldX)
                                    maxAllowedWorldX = tf.position.x;
                            }
                            continue;
                        }
                    }

                    // Dedicated Barbed Bracelet / Thorn / Wire / Fractured overlays outside health_display
                    if (IsBarbedOrCharmOverlayName(n))
                    {
                        int overlayIdx = TryParseTrailingSlotIndex(n);
                        bool exceedsByIndex = overlayIdx > maxVisibleMasks;
                        bool exceedsByPosition = overlayIdx < 0 && maxAllowedWorldX > float.MinValue * 0.5f &&
                                                 tf.position.x > maxAllowedWorldX + 0.28f;

                        if (exceedsByIndex || exceedsByPosition)
                        {
                            if (tf.gameObject.activeSelf)
                            {
                                tf.gameObject.SetActive(false);
                                _hiddenMaskSlots.Add(tf.gameObject);
                            }
                        }
                        else if (overlayIdx >= 1 && overlayIdx <= maxVisibleMasks && _hiddenMaskSlots.Remove(tf.gameObject))
                        {
                            tf.gameObject.SetActive(true);
                        }
                    }
                }
            }
            catch { }
        }

        private void ApplyRunBindingsToPlayer()
        {
            var pd = PlayerData.instance;
            if (pd == null) return;

            bool maskBound = ActiveBindings.HasFlag(PantheonBindings.Mask);
            int targetHealth = maskBound ? 5 : _savedMaxHealth;
            pd.maxHealth = targetHealth;
            pd.maxHealthBase = targetHealth;
            pd.health = Mathf.Min(pd.health, targetHealth);
            if (pd.health <= 0) pd.health = targetHealth;

            pd.nailUpgrades = ActiveBindings.HasFlag(PantheonBindings.Needle) ? 0 : _savedNeedleUpgrade;
            pd.ToolKitUpgrades = Mathf.Clamp(CurrentProgress.CustomToolKitUpgrade, 0, 4);
            pd.ToolPouchUpgrades = Mathf.Clamp(CurrentProgress.CustomToolPouchUpgrade, 0, 4);
            try { ToolItemManagerUpdateToolCapMethod?.Invoke(null, null); } catch { }
            bool silkBound = ActiveBindings.HasFlag(PantheonBindings.Silk);
            pd.silkMax = silkBound ? 9 : _savedSilkMax;
            pd.silkRegenMax = silkBound ? Mathf.Min(1, Mathf.Max(0, _savedSilkRegenMax)) : _savedSilkRegenMax;
            pd.silk = Mathf.Min(pd.silk, silkBound ? 9 : Mathf.Max(pd.silkMax, pd.CurrentSilkMax));

            SyncHudMaskSlotVisibility(targetHealth, maskBound);
            bool suppressReset = ShouldPreserveCrestStateNow ||
                (ActivePantheon != null && State == GodhomeRunState.FightingBoss && !_forcingFreshStartReset);
            if (suppressReset) IsSuppressingCrestReset = true;
            try
            {
                EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                ToolItemManager.SendEquippedChangedEvent(true);
            }
            catch { }
            finally
            {
                if (suppressReset) IsSuppressingCrestReset = false;
            }
        }

        public static void RefreshToolUpgradeCaps(bool refillTools = true)
        {
            try
            {
                ToolItemManagerUpdateToolCapMethod?.Invoke(null, null);
                var allTools = ToolItemManager.GetAllTools();
                if (allTools != null)
                {
                    foreach (var tool in allTools)
                    {
                        if (tool == null || !tool.IsUnlocked) continue;
                        int cap = ToolItemManager.GetToolStorageAmount(tool);
                        if (cap <= 0) continue;
                        var data = tool.SavedData;
                        if (data.AmountLeft > cap)
                        {
                            data.AmountLeft = cap;
                            tool.SavedData = data;
                        }
                    }
                }
                if (refillTools)
                {
                    ReplenishAllToolsFree();
                }
                ToolItemManager.ReportAllBoundAttackToolsUpdated();
            }
            catch { }
        }

        public void RestoreCustomLoadoutStats()
        {
            var pd = PlayerData.instance;
            if (pd == null || !IsGodhomeModeActive) return;

            var prog = CurrentProgress;
            int maxHp = Mathf.Clamp(prog.CustomMaxHealth, 4, 10);
            pd.maxHealth = maxHp;
            pd.maxHealthBase = maxHp;
            pd.health = maxHp;
            pd.prevHealth = maxHp;
            pd.silkMax = 18;
            pd.silkRegenMax = CurrentProgress.UsingImportedPlayerSave ? _savedSilkRegenMax : 3;
            pd.IsSilkSpoolBroken = false;
            pd.nailUpgrades = Mathf.Clamp(prog.CustomNeedleUpgrade, 0, 4);
            pd.ToolKitUpgrades = Mathf.Clamp(prog.CustomToolKitUpgrade, 0, 4);
            pd.ToolPouchUpgrades = Mathf.Clamp(prog.CustomToolPouchUpgrade, 0, 4);
            RefreshToolUpgradeCaps(refillTools: !IsInGodhomeFight && !IsToolsBindingActiveNow);
            pd.blackThreadWorld = false;
            pd.act3_wokeUp = true;
            pd.act3_enclaveWakeSceneCompleted = true;
            pd.act3MapUpdated = true;
            pd.visitedRuinedCradle = true;

            // Restore key world progression & skill flags in case a boss temporarily toggled them
            // (e.g. Widow, Lace 1, Moorwing, First Sinner, Bell Eater)
            pd.bellShrineBoneForest = true;
            pd.bellShrineWilds = true;
            pd.bellShrineGreymoor = true;
            pd.bellShrineShellwood = true;
            pd.bellShrineBellhart = true;
            pd.bellShrineEnclave = true;
            pd.visitedBellhart = true;
            pd.visitedBellhartSaved = true;
            pd.hasSilkBomb = true;
            pd.upgradedSeafarerCrest = true;
            pd.UnlockedFastTravelTeleport = true;

            SyncHudMaskSlotVisibility(maxHp, maskBindingActive: false);
            try
            {
                EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                ToolItemManager.SendEquippedChangedEvent(true);
            }
            catch { }
        }

        private void RestorePlayerForRest()
        {
            ReplenishAllToolsFree();
            HealHeroFull(respectMaskBinding: true);
            RefillSilkForFightStart();
        }

        public void EnsureFullGodhomeLoadout(bool forceUnlockAll = false)
        {
            // If the player imported their own personal Silksong save, NEVER overwrite their unlocked Crests/Tools
            // (so locked items like Plasmium Phial or Flea Brew are NEVER accidentally granted)!
            if (!forceUnlockAll && CurrentProgress != null && CurrentProgress.UsingImportedPlayerSave)
            {
                RestoreCustomLoadoutStats();
                ReplenishAllToolsFree();
                try { ToolItemManager.RefreshEquippedState(); } catch { }
                return;
            }

            try
            {
                var pd = PlayerData.instance;
                if (pd != null)
                {
                    GodhomeSaveModePatches.ApplyAllGodhomePlayerDataFlags(pd, resetStatsToMax: false);
                }

                // Unlock all playable Crests (excluding Cloakless & Cursed) + EVERY Memory Locket slot!
                var allCrests = ToolItemManager.GetAllCrests();
                if (allCrests != null)
                {
                    foreach (var crest in allCrests)
                    {
                        if (crest == null) continue;
                        string cname = crest.name ?? "";
                        if (cname.Equals("Cloakless", StringComparison.OrdinalIgnoreCase) ||
                            cname.Equals("Cursed", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        try
                        {
                            if (!crest.IsUnlocked)
                                crest.Unlock();

                            var saveData = crest.SaveData;
                            saveData.IsUnlocked = true;
                            saveData.DisplayNewIndicator = false;

                            var crestSlots = crest.Slots;
                            if (crestSlots != null && crestSlots.Length > 0)
                            {
                                saveData.Slots ??= new List<ToolCrestsData.SlotData>();
                                while (saveData.Slots.Count < crestSlots.Length)
                                    saveData.Slots.Add(new ToolCrestsData.SlotData());

                                for (int i = 0; i < crestSlots.Length; i++)
                                {
                                    var slotData = saveData.Slots[i];
                                    slotData.IsUnlocked = true;
                                    saveData.Slots[i] = slotData;
                                }
                            }

                            crest.SaveData = saveData;
                        }
                        catch (Exception cex)
                        {
                            GodhomePlugin.Log.LogWarning($"Unlocking crest '{cname}' warning: {cex.Message}");
                        }
                    }
                }

                if (pd != null)
                {
                    pd.UnlockedExtraBlueSlot = true;
                    pd.UnlockedExtraYellowSlot = true;
                    pd.HasBoundCrestUpgrader = true;

                    try
                    {
                        if (GlobalSettings.Gameplay.HunterCrest3 != null &&
                            (string.IsNullOrEmpty(pd.CurrentCrestID) || pd.CurrentCrestID == "Hunter"))
                        {
                            ToolItemManager.SetEquippedCrest(GlobalSettings.Gameplay.HunterCrest3.name);
                        }
                    }
                    catch { }
                }

                ToolItemManager.UnlockAllTools();

                if (GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value)
                {
                    ToolItemManager.IsInfiniteToolUseEnabled = true;
                }

                ReplenishAllToolsFree();
                RestoreCustomLoadoutStats();
                ToolItemManager.RefreshEquippedState();
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsureFullGodhomeLoadout partial warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Safe non-recursive tool storage refill (called from TryReplenishTools_Postfix).
        /// </summary>
        public static void TopUpToolStorageWithoutRecursion()
        {
            if (_isReplenishingTools || !GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value) return;
            _isReplenishingTools = true;
            try
            {
                var allTools = ToolItemManager.GetAllTools();
                if (allTools != null)
                {
                    foreach (var tool in allTools)
                    {
                        if (tool == null) continue;
                        // NEVER touch or refill tools the player has NOT unlocked (protects imported saves' Plasmium Phial / Flea Brew!)
                        if (!tool.IsUnlocked) continue;
                        int cap = ToolItemManager.GetToolStorageAmount(tool);
                        if (cap > 0)
                        {
                            int cur = tool.GetSavedAmount();
                            if (cur < cap)
                                tool.CollectFree(cap - cur);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"TopUpToolStorage warning: {ex.Message}");
            }
            finally
            {
                _isReplenishingTools = false;
            }
        }

        /// <summary>
        /// Full free tool replenishment with strict re-entrancy protection (ZERO StackOverflow!).
        /// </summary>
        public static void ReplenishAllToolsFree()
        {
            if (_isReplenishingTools || !GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value) return;
            if (Instance != null && Instance.IsToolsBindingActiveNow) return;
            _isReplenishingTools = true;
            try
            {
                var allTools = ToolItemManager.GetAllTools();
                if (allTools != null)
                {
                    foreach (var tool in allTools)
                    {
                        if (tool == null) continue;
                        // NEVER touch or refill tools the player has NOT unlocked (protects imported saves' Plasmium Phial / Flea Brew!)
                        if (!tool.IsUnlocked) continue;
                        int cap = ToolItemManager.GetToolStorageAmount(tool);
                        if (cap > 0)
                        {
                            int cur = tool.GetSavedAmount();
                            if (cur < cap)
                                tool.CollectFree(cap - cur);
                        }
                    }
                }

                ToolItemManager.TryReplenishTools(true, ToolItemManager.ReplenishMethod.BenchSilent);
                ToolItemManager.ReportAllBoundAttackToolsUpdated();
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"Free tool replenish warning: {ex.Message}");
            }
            finally
            {
                _isReplenishingTools = false;
            }
        }

        private void HealHeroFull(bool respectMaskBinding)
        {
            var pd = PlayerData.instance;
            int savedBlue = (pd != null && ShouldPreserveBlueHealthNow) ? Mathf.Max(0, pd.healthBlue) : 0;
            if (pd != null)
            {
                int target = (respectMaskBinding && ActiveBindings.HasFlag(PantheonBindings.Mask))
                    ? 5
                    : pd.maxHealth;
                pd.maxHealth = target;
                pd.maxHealthBase = target;
                pd.health = target;
            }
            try
            {
                if (savedBlue > 0)
                {
                    // MaxHealthKeepBlue refills red masks WITHOUT calling UpdateBlueHealth or destroying blue masks!
                    HeroController.instance?.MaxHealthKeepBlue();
                    if (pd != null) pd.healthBlue = savedBlue;
                    EventRegister.SendEvent(EventRegisterEvents.HealthUpdate);
                }
                else
                {
                    HeroController.instance?.MaxHealthInstant();
                    HeroController.instance?.RefillHealthToMax();
                }
            }
            catch { }
        }

        private void RefillSilkForFightStart()
        {
            var pd = PlayerData.instance;
            if (pd == null) return;
            pd.silk = ActiveBindings.HasFlag(PantheonBindings.Silk) ? 9 : Mathf.Max(pd.silkMax, pd.CurrentSilkMax);
            try
            {
                HeroController.instance?.RefillSilkToMaxSilent();
                ClearStaleSilkSpoolState(SilkSpool.Instance);
                SilkSpool.Instance?.DrawSpool();
                SilkSpool.Instance?.RefreshSilk();
                if (_carriedLifebloodOverdose && HeroController.instance != null && !HeroController.instance.IsInLifebloodState)
                {
                    try { HeroController.instance.EnterLifebloodStateQuick(); } catch { }
                }
            }
            catch { }
        }

        // ==================== SAFE UNPAUSED SCENE TRANSITION ====================

        private void PreparePlayerDataForBoss(BossEntry boss)
        {
            var pd = PlayerData.instance;
            if (pd == null) return;

            pd.blackThreadWorld = boss.RequiresAct3World;
            pd.act3_wokeUp = true;
            pd.act3_enclaveWakeSceneCompleted = true;
            pd.act3MapUpdated = true;
            pd.visitedRuinedCradle = true;

            if (boss.Id == "moorwing")
            {
                // Ensure Caravan hasn't moved to Greymoor so Greymoor_08_boss loads Moorwing!
                try { pd.CaravanTroupeLocation = CaravanTroupeLocations.Bone; } catch { }
            }
            else if (boss.Id == "garmond_zaza")
            {
                // Exact Library_09 spar prerequisites so Garmond Scene activates cleanly!
                TrySetPlayerDataBool(pd, "blackThreadWorld", false);
                TrySetPlayerDataBool(pd, "garmondInLibrary", true);
                TrySetPlayerDataBool(pd, "garmondWillAidInForumBattle", false);
                TrySetPlayerDataBool(pd, "garmondInEnclave", false);
                TrySetPlayerDataBool(pd, "garmondLibrarySeen", false);
                TrySetPlayerDataBool(pd, "garmondLibraryDefeatedHornet", false);
            }
            else if (boss.Id == "lace_tower")
            {
                // Ensure Song_Tower_01 loads the live Act II Lace duel rather than a post-defeat corpse state!
                try { pd.laceCorpsePosX = 0f; } catch { }
                try { pd.laceCorpseScaleX = 0f; } catch { }
            }

            if (!string.IsNullOrEmpty(boss.DefeatedFlag))
            {
                TrySetPlayerDataBool(pd, boss.DefeatedFlag, false);
            }

            if (boss.ExtraFlagsToResetFalse != null)
            {
                foreach (var f in boss.ExtraFlagsToResetFalse)
                    TrySetPlayerDataBool(pd, f, false);
            }

            if (boss.ExtraFlagsToSetTrue != null)
            {
                foreach (var f in boss.ExtraFlagsToSetTrue)
                    TrySetPlayerDataBool(pd, f, true);
            }

            // Accept required Act 3 / Boss Quests silently
            if (boss.Id == "tormented_trobbio")
            {
                EnsureBossQuestActive("Trobbio", "Tormented", "Pain");
            }
            else if (boss.Id == "pinstress")
            {
                EnsureBossQuestActive("Pinstress");
            }
            else if (boss.Id == "savage_beastfly_2")
            {
                EnsureBossQuestActive("Beastfly", "BoneFlyer", "Savage");
            }
            else if (boss.Id == "lost_garmond")
            {
                EnsureBossQuestActive("Garmond", "Hero's Call", "Call");
            }

            ClearScenePersistentData(boss.SceneName);
            if (!string.IsNullOrEmpty(boss.ForceAdditiveScene))
            {
                ClearScenePersistentData(boss.ForceAdditiveScene);
            }
        }

        private static void EnsureBossQuestActive(params string[] nameKeywords)
        {
            try
            {
                var allQuests = QuestManager.GetAllQuests();
                if (allQuests == null) return;
                foreach (var q in allQuests)
                {
                    if (q == null) continue;
                    string qn = q.name ?? "";
                    bool match = false;
                    foreach (var kw in nameKeywords)
                    {
                        if (qn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            match = true;
                            break;
                        }
                    }
                    if (!match) continue;

                    if (q is FullQuestBase fq && !fq.IsAccepted && !fq.IsCompleted)
                    {
                        fq.BeginQuest(null, showPrompt: false);
                        GodhomePlugin.Log.LogInfo($"[Godhome] Silently accepted required boss quest '{qn}'.");
                    }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsureBossQuestActive warning: {ex.Message}");
            }
        }

        private static void TrySetPlayerDataBool(PlayerData pd, string flagName, bool value)
        {
            try
            {
                pd.SetBool(flagName, value);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"Could not set PlayerData.{flagName} = {value}: {ex.Message}");
            }
        }

        private static void ClearScenePersistentData(string sceneName)
        {
            try
            {
                var sd = SceneData.instance;
                if (sd == null) return;

                RemoveSceneFromCollection(sd.PersistentBools, sceneName);
                RemoveSceneFromCollection(sd.PersistentInts, sceneName);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ClearScenePersistentData({sceneName}) warning: {ex.Message}");
            }
        }

        private static void RemoveSceneFromCollection(object collection, string sceneName)
        {
            if (collection == null) return;
            var scenesField = AccessTools.Field(collection.GetType(), "scenes");
            if (scenesField == null) return;
            if (scenesField.GetValue(collection) is IDictionary dict)
            {
                var keysToRemove = new List<object>();
                foreach (var k in dict.Keys)
                {
                    if (k is string s && string.Equals(s, sceneName, StringComparison.OrdinalIgnoreCase))
                        keysToRemove.Add(k);
                }
                foreach (var k in keysToRemove)
                    dict.Remove(k);
            }
        }

        private static string ResolveBestEntryGate(BossEntry boss)
        {
            // Explicit special door gates (e.g. Song_Tower_01 "door" lift, Bay_Treasure_Island "door_fastTravelExit")
            // must be honored directly even if SceneTeleportMap omits them!
            if (!string.IsNullOrEmpty(boss.PreferredGate) &&
                (boss.PreferredGate == "door" || boss.PreferredGate.StartsWith("door_", StringComparison.OrdinalIgnoreCase)))
            {
                return boss.PreferredGate;
            }

            try
            {
                var map = SceneTeleportMap.GetTeleportMap();
                if (map != null && map.TryGetValue(boss.SceneName, out var info) && info != null)
                {
                    if (info.TransitionGates != null && info.TransitionGates.Count > 0)
                    {
                        if (!string.IsNullOrEmpty(boss.PreferredGate) && info.TransitionGates.Contains(boss.PreferredGate))
                            return boss.PreferredGate;

                        // Prefer standard walkable entrance gates (avoid submarine & cutscene/memory-end black-fade doors!)
                        string[] priority = { "top1", "left1", "right1", "bot1", "door1", "door_fastTravelExit", "door_arrive", "left2", "right2" };
                        foreach (var p in priority)
                        {
                            if (info.TransitionGates.Contains(p))
                                return p;
                        }
                        foreach (var g in info.TransitionGates)
                        {
                            if (g != null &&
                                g.IndexOf("sub", StringComparison.OrdinalIgnoreCase) < 0 &&
                                g.IndexOf("memoryEnd", StringComparison.OrdinalIgnoreCase) < 0 &&
                                g.IndexOf("cinematic", StringComparison.OrdinalIgnoreCase) < 0 &&
                                g.IndexOf("cutscene", StringComparison.OrdinalIgnoreCase) < 0)
                                return g;
                        }
                        return info.TransitionGates[0];
                    }

                    if (info.RespawnPoints != null && info.RespawnPoints.Count > 0)
                        return info.RespawnPoints[0];
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"SceneTeleportMap lookup warning for {boss.SceneName}: {ex.Message}");
            }

            return string.IsNullOrEmpty(boss.PreferredGate) ? "left1" : boss.PreferredGate;
        }

        public void ReturnToHub(bool PantheonBenchRest, bool isPantheonFinal = false, bool skipTransitionFx = false)
        {
            MuteActiveBossAudioSources();
            HasRefilledToolsInCurrentRestRoom = false;
            if (PantheonBenchRest && PlayerData.instance != null)
            {
                // Preserve exact HP, blue Lifeblood masks (capped safely at 8), and Silk when entering the Pantheon Rest Room!
                bool inOverdose = HeroController.SilentInstance != null && HeroController.SilentInstance.IsInLifebloodState;
                if (inOverdose) _carriedLifebloodOverdose = true;
                _carriedHealth = Mathf.Max(1, PlayerData.instance.health);
                _carriedBlueHealth = (inOverdose || _carriedLifebloodOverdose) ? 0 : Mathf.Clamp(PlayerData.instance.healthBlue, 0, MaxSafeBlueHealth);
                _carriedSilk = Mathf.Max(0, PlayerData.instance.silk);
                _preserveVitalsForNextBoss = true;
                GodhomePlugin.Log.LogInfo(
                    $"[Godhome] Entering Pantheon Rest Room with exact vitals -> HP={_carriedHealth} (+{_carriedBlueHealth} blue), Silk={_carriedSilk}, Overdose={_carriedLifebloodOverdose}");
            }
            else
            {
                _carriedBlueHealth = 0;
                _carriedLifebloodOverdose = false;
                if (GameManager.instance != null) GameManager.instance.QueuedBlueHealth = 0;
            }
            State = PantheonBenchRest ? GodhomeRunState.PantheonBenchRest : GodhomeRunState.ReturningToHub;
            try { GameManager.instance?.ForceCurrentSceneIsMemory(false); } catch { }

            if (Hk1Bridge.IsHk1GodhomeActive)
            {
                if (PantheonBenchRest && Hk1Bridge.TryLocateScene(Hk1Bridge.SceneSpa) != null)
                {
                    Hk1Bridge.PrepareSpaBeforeLoad();
                    BeginSafeSceneTransition(Hk1Bridge.SceneSpa, "door_dreamEnter", isPantheonFinal, skipTransitionFx);
                    return;
                }
                Hk1Bridge.ClearSpaSetup();

                // If returning from a Hall of Gods Statue or Pantheon Door fight, wake Hornet up
                // right in front of THAT exact Statue or Pantheon Door! Otherwise spawn at GG_Atrium's central RestBench.
                // NOTE: LastReturnSpot is cleared upon arriving in the HK1 hub scene (not beforehand) so retries keep it!
                if (!string.IsNullOrEmpty(Hk1Bridge.LastReturnScene) &&
                    !string.IsNullOrEmpty(Hk1Bridge.LastReturnGate) &&
                    Hk1Bridge.TryLocateScene(Hk1Bridge.LastReturnScene) != null)
                {
                    BeginSafeSceneTransition(Hk1Bridge.LastReturnScene, Hk1Bridge.LastReturnGate, isPantheonFinal, skipTransitionFx);
                    return;
                }

                var defaultHub = Hk1Bridge.GetDefaultHk1HubSpawn();
                BeginSafeSceneTransition(defaultHub.Scene, defaultHub.Gate, isPantheonFinal, skipTransitionFx);
                return;
            }

            string hubGate = ResolveHubEntryGate();
            BeginSafeSceneTransition(GodhomeHubBuilder.HubSceneName, hubGate, isPantheonFinal, skipTransitionFx);
        }

        private static string ResolveHubEntryGate()
        {
            // Always prefer returning straight to the main RestBench marker in Song_Enclave!
            try
            {
                var map = SceneTeleportMap.GetTeleportMap();
                if (map != null && map.TryGetValue(GodhomeHubBuilder.HubSceneName, out var info) && info != null)
                {
                    if (info.RespawnPoints != null && info.RespawnPoints.Count > 0)
                    {
                        if (info.RespawnPoints.Contains(GodhomeHubBuilder.HubDefaultRespawnMarker))
                            return GodhomeHubBuilder.HubDefaultRespawnMarker;
                        return info.RespawnPoints[0];
                    }
                    if (info.TransitionGates != null && info.TransitionGates.Count > 0)
                        return info.TransitionGates[0];
                }
            }
            catch { }
            return GodhomeHubBuilder.HubDefaultRespawnMarker;
        }

        /// <summary>
        /// Safely unpauses the game (closing the Pause Menu & restoring Time.timeScale = 1)
        /// BEFORE calling GameManager.BeginSceneTransition so scene loads NEVER freeze!
        /// </summary>
        public void BeginCustomChallengeTransition(string sceneName, string entryGate, bool skipTransitionFx = false)
        {
            StartCoroutine(CoverChallengeRoutine(sceneName, entryGate));
        }

        private IEnumerator CoverChallengeRoutine(string sceneName, string entryGate)
        {
            if (ChallengeCurtain.Instance != null) yield return ChallengeCurtain.Instance.FadeToWhite();
            yield return new WaitForSecondsRealtime(0.18f);
            if (ChallengeRoomRunner.Instance?.IsPlaying != true && ChallengeArenaEditor.Instance?.IsEditing != true)
            {
                ChallengeCurtain.Instance?.Reveal();
                yield break;
            }
            // The vault defers release while an outgoing fight is still visible.
            ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
            BeginSafeSceneTransition(sceneName, entryGate, isPantheonFinal: false, skipTransitionFx: true);
        }

        private void BeginSafeSceneTransition(string sceneName, string entryGate, bool isPantheonFinal = false, bool skipTransitionFx = false)
        {
            StartCoroutine(SafeSceneTransitionRoutine(sceneName, entryGate, isPantheonFinal, skipTransitionFx));
        }

        /// <summary>
        /// Cleanly exits HeroWaterController swimming mode, resets physics/gravity/states,
        /// and optionally restores full movement control so Hornet NEVER arrives at the
        /// Godhome Atrium Bench stuck swimming or uncontrollable after dying in water!
        /// </summary>
        public static void ForceExitWaterAndResetHeroState(HeroController hero, bool resetControl)
        {
            if (hero == null) return;

            try
            {
                var wc = hero.WaterCtrl;
                if (wc != null)
                {
                    wc.StopRoarLock();
                    if (wc.IsInWater || (hero.cState != null && hero.cState.swimming))
                    {
                        wc.ExitWaterRegion(false);
                        wc.ExitWaterRegionIfInside();
                    }
                    wc.OnNextSceneLoaded();
                }
            }
            catch { }

            try { hero.NotSwimming(); } catch { }
            try { hero.ResetSaltEffect(); } catch { }
            try { hero.CancelAttack(); } catch { }
            try { hero.CancelSuperDash(); } catch { }
            try { hero.CancelDamageRecoil(); } catch { }

            try
            {
                if (hero.cState != null)
                {
                    hero.cState.swimming = false;
                    hero.cState.inSaltWater = false;
                    hero.cState.dead = false;
                    hero.cState.hazardDeath = false;
                    hero.cState.hazardRespawning = false;
                    hero.cState.recoiling = false;
                    hero.cState.recoilFrozen = false;
                }
            }
            catch { }

            if (PlayerData.instance == null || !PlayerData.instance.atBench)
            {
                try { hero.ResetGravity(); } catch { }
            }
            try { hero.ResetVelocity(); } catch { }

            if (resetControl)
            {
                try { hero.ResetState(); } catch { }
                try { hero.ResetSceneExitedStates(); } catch { }
                try { hero.RegainControl(); } catch { }
                try { hero.AcceptInput(); } catch { }
            }
        }

        private static GatePosition? InferLeaveDirectionForEntryGate(string entryGate)
        {
            if (string.IsNullOrEmpty(entryGate)) return null;
            string g = entryGate.ToLowerInvariant();
            if (g.StartsWith("right")) return GatePosition.left;
            if (g.StartsWith("left")) return GatePosition.right;
            if (g.StartsWith("top")) return GatePosition.bottom;
            if (g.StartsWith("bot")) return GatePosition.top;
            if (g.StartsWith("door")) return GatePosition.door;
            return null;
        }

        private IEnumerator SafeSceneTransitionRoutine(string sceneName, string entryGate, bool isPantheonFinal = false, bool skipTransitionFx = false)
        {
            _isStartingSceneTransition = true;
            var vault = ChallengeEnemyVault.Instance;
            if (vault != null && vault.HasPendingUnloads)
                yield return vault.WaitForSceneCleanup();

            // Close Godhome overlay first
            GodhomeUI.Instance?.SetMenuOpen(false);

            var gm = GameManager.instance;
            var ui = UIManager.instance;

            if (gm == null)
            {
                _isStartingSceneTransition = false;
                yield break;
            }

            // ONLY run Pause Menu close if the Pause Menu is genuinely open (NEVER rely on sticky
            // ui.menuState == MainMenuState.PAUSE_MENU which remains set even after unpausing!)
            if (IsGameActuallyPaused())
            {
                GodhomePlugin.Log.LogInfo("[Godhome] Game was paused — safely unpausing before scene transition...");
                try { ui?.UIClosePauseMenu(); } catch { }
                try
                {
                    AccessTools.Method(typeof(GameManager), "SetPausedState")?.Invoke(gm, new object[] { false });
                    gm.isPaused = false;
                    ui?.SetState(GlobalEnums.UIState.PLAYING);
                    gm.actorSnapshotUnpaused?.TransitionTo(0f);
                }
                catch { }
                Time.timeScale = 1f;
                yield return new WaitForSecondsRealtime(0.18f);
            }
            else if (Time.timeScale < 0.99f)
            {
                Time.timeScale = 1f;
            }

            string outgoingScene = SceneManager.GetActiveScene().name ?? "";

            bool startedFinalMusicFade = false;

            // Guarantee audio mixer & UI state are completely unpaused right before PlayTransitionOut
            // so an async PauseGameToggle coroutine can never mute the Godhome transition tink chime!
            try
            {
                gm.isPaused = false;
                if (ui != null && ui.uiState == GlobalEnums.UIState.PAUSED)
                    ui.SetState(GlobalEnums.UIState.PLAYING);
                gm.actorSnapshotUnpaused?.TransitionTo(0f);
            }
            catch { }
            if (Time.timeScale < 0.99f) Time.timeScale = 1f;

            // Play the authentic Hollow Knight Godhome white-flash & bell chime transition ONLY for boss/pantheon transitions!
            // Boss death audio & the tink bell chime ring completely untouched until the screen is fully closed.
            if (!skipTransitionFx &&
                GodhomePlugin.EnableGodhomeTransitionFx != null &&
                GodhomePlugin.EnableGodhomeTransitionFx.Value &&
                GodhomeTransitionFx.Instance != null)
            {
                bool isHubTarget = string.Equals(sceneName, GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) ||
                                   Hk1Bridge.IsHk1Scene(sceneName);
                bool isStatueReturn = !isPantheonFinal && isHubTarget && ActivePantheon == null;
                bool covered = false;
                GodhomeTransitionFx.Instance.PlayTransitionOut(isPantheonFinal, () => covered = true, isStatueReturn);
                if (GodhomeBossMusic.IsHoldingFinalBossMusic)
                {
                    startedFinalMusicFade = true;
                    StartCoroutine(FadeOutFinalBossMusicAfterTinkRoutine(1.0f, 2.0f));
                }
                float fxWait = 0f;
                while (!covered && fxWait < 4.2f)
                {
                    fxWait += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            if (GodhomeBossMusic.IsHoldingFinalBossMusic && !startedFinalMusicFade)
            {
                StartCoroutine(FadeOutFinalBossMusicAfterTinkRoutine(1.0f, 2.0f));
            }

            // Start fading out any lingering outgoing-scene / pooled DontDestroyOnLoad / atmos audio
            // ONLY AFTER the outgoing scene is completely covered/closed (never touching the tink bell chime!)
            StartCoroutine(FadeOutOutgoingAudioAfterCoverRoutine(outgoingScene, 0.55f));

            // CRITICAL FIX: Re-snapshot Hornet's HP, Lifeblood, and Silk RIGHT BEFORE leaving the scene
            // so any Bind/Heal completed after boss death or during the white-flash transition is 100% preserved!
            RefreshCarriedVitalsSnapshot();

            // Ensure Time.timeScale is 1, exit any swimming state, and ensure Hornet isn't stuck with blocked input
            Time.timeScale = 1f;
            try
            {
                if (HeroController.instance != null)
                {
                    ForceExitWaterAndResetHeroState(HeroController.instance, resetControl: false);
                    AccessTools.Method(typeof(HeroController), "UnPauseInput")?.Invoke(HeroController.instance, null);
                    HeroController.instance.AcceptInput();
                }
            }
            catch { }

            gm.RespawningHero = false;

            var info = new GameManager.SceneLoadInfo
            {
                SceneName = sceneName,
                EntryGateName = entryGate,
                HeroLeaveDirection = InferLeaveDirectionForEntryGate(entryGate),
                EntryDelay = 0f,
                Visualization = GameManager.SceneLoadVisualizations.Default,
                // Skip heavy synchronous Resources.UnloadUnusedAssets() sweeps during active Pantheon transitions
                // to keep boss-to-boss transitions locked at high FPS without momentary drops!
                AlwaysUnloadUnusedAssets = !Hk1Bridge.IsHk1Scene(sceneName) && ActivePantheon == null,
                WaitForSceneTransitionCameraFade = true
            };

            gm.BeginSceneTransition(info);

            // Safety unlock if scene load somehow fails to trigger sceneLoaded
            yield return new WaitForSecondsRealtime(4f);
            _isStartingSceneTransition = false;
        }

        // ==================== PROGRESS RECORDING ====================

        private void RecordHallOfGodsVictory(BossEntry boss, BossDifficulty difficulty, float time)
        {
            var progress = CurrentProgress;
            var rec = progress.GetOrCreateBoss(boss.Id);

            if (difficulty >= BossDifficulty.Attuned)
            {
                rec.AttunedCleared = true;
                if (difficulty == BossDifficulty.Attuned && (rec.BestAttunedTime < 0 || time < rec.BestAttunedTime))
                    rec.BestAttunedTime = time;
            }
            if (difficulty >= BossDifficulty.Ascended)
            {
                rec.AscendedCleared = true;
                if (difficulty == BossDifficulty.Ascended && (rec.BestAscendedTime < 0 || time < rec.BestAscendedTime))
                    rec.BestAscendedTime = time;
            }
            if (difficulty == BossDifficulty.Radiant)
            {
                rec.RadiantCleared = true;
                if (rec.BestRadiantTime < 0 || time < rec.BestRadiantTime)
                    rec.BestRadiantTime = time;
            }

            GodhomeStorage.Save(progress);
        }

        private void RecordPantheonVictory(PantheonEntry pantheon, PantheonBindings bindings, float totalTime, bool hitless)
        {
            var progress = CurrentProgress;
            var rec = progress.GetOrCreatePantheon(pantheon.Id);

            rec.Cleared = true;
            if (hitless) rec.HitlessCleared = true;
            if (bindings == PantheonBindings.All) rec.AllBindingsCleared = true;
            if (bindings.HasFlag(PantheonBindings.Needle)) rec.NeedleBindingCleared = true;
            if (bindings.HasFlag(PantheonBindings.Mask)) rec.MaskBindingCleared = true;
            if (bindings.HasFlag(PantheonBindings.Silk)) rec.SilkBindingCleared = true;
            if (bindings.HasFlag(PantheonBindings.Tools)) rec.ToolsBindingCleared = true;
            if (rec.BestTime < 0 || totalTime < rec.BestTime) rec.BestTime = totalTime;

            GodhomeStorage.Save(progress);
        }

        // ==================== UI HELPERS ====================

        public void ShowBanner(string title, string subtitle, string detail, Color accent, float durationSeconds)
        {
            ActiveBanner = new RunResultBanner
            {
                Title = title,
                Subtitle = subtitle,
                Detail = detail,
                AccentColor = accent,
                ExpireTime = Time.unscaledTime + durationSeconds
            };
        }

        public static Color GetDifficultyColor(BossDifficulty diff)
        {
            return diff switch
            {
                BossDifficulty.Radiant => new Color(1.0f, 0.92f, 0.42f),
                BossDifficulty.Ascended => new Color(0.95f, 0.68f, 0.30f),
                _ => new Color(0.85f, 0.85f, 0.88f)
            };
        }

        public static string FormatTime(float seconds)
        {
            if (seconds < 0) return "--:--";
            int mins = Mathf.FloorToInt(seconds / 60f);
            float secs = seconds - mins * 60f;
            return $"{mins:00}:{secs:00.00}";
        }
    }
}
