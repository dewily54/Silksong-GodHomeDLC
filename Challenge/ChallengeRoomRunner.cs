// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SilkSongGodHome.Audio;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Challenge
{
    /// <summary>
    /// Runs custom Challenge Rooms directly on Silksong's authentic BattleScene + BattleWave engine:
    /// - Reuses the arena's real BattleScene (gates, camera locks, Start Range silk intro, battle start audio,
    ///   final-kill FreezeMoment slow-mo, FanfareEnemyBattleClear, and BG OPEN gate release).
    /// - Uses the arena's wave timing, but only the editor's spawn drivers activate enemies.
    /// - Wave completion is tracked strictly via root wave enemy HealthManagers (never child summons/projectiles).
    /// </summary>
    public class ChallengeRoomRunner : MonoBehaviour
    {
        public static ChallengeRoomRunner Instance { get; private set; }

        private static readonly FieldInfo BsStartedField = AccessTools.Field(typeof(BattleScene), "started");
        private static readonly FieldInfo BsCompletedField = AccessTools.Field(typeof(BattleScene), "completed");
        private static readonly FieldInfo BsLoopsUntilDeactivateField = AccessTools.Field(typeof(BattleScene), "loopsUntilDeactivate");
        private static readonly FieldInfo BsBoxColField = AccessTools.Field(typeof(BattleScene), "boxCollider2D");
        private static readonly FieldInfo BsPolyColField = AccessTools.Field(typeof(BattleScene), "polygonCollider2D");
        private static readonly FieldInfo BwClearDropsField = AccessTools.Field(typeof(BattleWave), "clearDeathDrops");
        private static readonly FieldInfo BwInitField = AccessTools.Field(typeof(BattleWave), "init");
        private static readonly FieldInfo BwChildCountField = AccessTools.Field(typeof(BattleWave), "childCount");

        public bool IsPlaying { get; private set; }
        public bool IsTestPlay => IsPlaying && _returnToEditorOnFinish;
        public BossDifficulty CurrentDifficulty { get; private set; } = BossDifficulty.Attuned;
        public CustomChallengeRoomData ActiveChallenge { get; private set; }
        public BattleScene ActiveBattleScene { get; private set; }

        private bool _awaitingSceneLoad;
        private bool _battleSceneReady;
        private bool _returnToEditorOnFinish;
        private bool _usedRecommendedLoadout;
        private bool _tookDamage;
        private bool _startRequested;
        private ChallengeWaveProgress _progress = new ChallengeWaveProgress();
        private int _totalWaves;
        private int _firstTestWave;
        private Scene _arenaScene;
        private bool _loadingWave;
        private Bounds _waveBounds;
        private readonly Dictionary<BattleWave, int> _deferred = new Dictionary<BattleWave, int>();
        private float _elapsed;

        private sealed class TrackedWaveEnemy
        {
            public GameObject Go;
            public HealthManager Hm;
            public int RootId;
            public CustomWaveSpawnDriver Driver;
            public bool Reinforcement;
            public float OobTimer;
            public bool PulledBackOnce;
        }

        private readonly List<BattleWave> _customWaves = new List<BattleWave>();
        private readonly List<List<TrackedWaveEnemy>> _waveEnemies = new List<List<TrackedWaveEnemy>>();

        private void Awake()
        {
            Instance = this;
            gameObject.AddComponent<ChallengeCurtain>();
        }

        public bool AllowNativeBattleSceneExecution(BattleScene bs)
        {
            return IsPlaying && _battleSceneReady && bs != null && bs == ActiveBattleScene;
        }

        // DoStartBattle waits for battleStartPause before setting "started". During
        // that pause the trigger, intro FSM and fallback can all request wave zero.
        public bool TryRequestBattleStart(BattleScene bs)
        {
            if (!AllowNativeBattleSceneExecution(bs) || _startRequested) return false;
            _startRequested = true;
            return true;
        }

        public void NotifyChallengeEnemyDied(HealthManager hm)
        {
            if (!IsPlaying || !_progress.Active || hm == null) return;
            if (hm.name == "ChallengeEnemy_Hunter Queen" || hm.name == "ChallengeEnemy_Cloverstag White")
                ChallengeCurtain.Instance?.Defeat(hm.transform.position);
            var driver = hm.GetComponent<CustomWaveSpawnDriver>();
            if (driver != null && driver.Encounter == null) driver.Retire();
            _progress.ConfirmDeath(hm.GetInstanceID());
        }

        public bool TryEndCustomWave(BattleScene bs)
        {
            // Native child-count checks can fire during the next wave's start delay.
            // Allow exactly one WaveEnd per cleared wave, including the final one.
            if (!AllowNativeBattleSceneExecution(bs) || bs.currentWave != _progress.Index ||
                !_progress.TryEnd()) return false;
            bs.currentEnemies = 0;
            // Keep the custom theme until the clear banner and victory pause finish.
            if (_progress.Index == _totalWaves - 1) bs.musicCueEnd = null;
            return true;
        }

        private static bool IsPreparedPair(List<ChallengeEnemySpawn> group) =>
            group?.Count == 1 && group[0]?.JournalId == ChallengeDancerSpec.Cogwork;

        private IEnumerator LoadNextWave(BattleWave wave, int idx, int original)
        {
            _loadingWave = true;
            ActiveBattleScene.currentEnemies = 1;
            var vault = ChallengeEnemyVault.Instance;
            var room = ActiveChallenge;
            var roster = _waveEnemies[idx];
            if (room.Waves.Count > 20)
            {
                yield return vault.TrimDonors(room, original);
                if (!IsPlaying || ActiveChallenge != room || ActiveBattleScene == null || wave == null) yield break;
            }
            yield return vault.EnsureRoomDonorsLoaded(room, original, true);
            if (!IsPlaying || ActiveChallenge != room || ActiveBattleScene == null || wave == null) yield break;
            foreach (var spawn in room.Waves[original].Spawns)
            {
                var go = vault.PrepareEnemyInBattleWave(wave, ActiveBattleScene, spawn, CurrentDifficulty, _waveBounds);
                var driver = go != null ? go.GetComponent<CustomWaveSpawnDriver>() : null;
                var hm = go != null ? go.GetComponent<HealthManager>() ?? go.GetComponentInChildren<HealthManager>(true) : null;
                if (driver == null || (hm == null && driver.Encounter == null))
                {
                    GodhomePlugin.Log.LogWarning($"[ChallengeForge] W{original + 1}: failed to prepare {spawn?.JournalId}");
                    GodhomeManager.Instance?.ShowBanner("ENCOUNTER UNAVAILABLE", spawn?.JournalId, $"Wave {original + 1}", Color.white, 2f);
                    yield return new WaitForSecondsRealtime(2);
                    if (IsPlaying && ActiveChallenge == room) FinishAndExitChallenge();
                    yield break;
                }
                roster.Add(new TrackedWaveEnemy
                {
                    Go = go, Hm = hm, Driver = driver, RootId = driver.Encounter != null ? go.GetInstanceID() : hm.GetInstanceID(),
                    Reinforcement = spawn.Reinforcement
                });
                yield return null;
                if (!IsPlaying || ActiveChallenge != room || ActiveBattleScene == null || wave == null) yield break;
            }
            _deferred.Remove(wave);
            _loadingWave = false;
            StartCustomWave(wave);
        }

        public void StartCustomWave(BattleWave wave)
        {
            if (!_battleSceneReady || wave == null || ActiveBattleScene == null) return;
            int idx = _customWaves.IndexOf(wave);
            if (idx < 0) return;
            if (_loadingWave || _progress.Active || idx != _progress.Index + 1) return;
            if (_deferred.TryGetValue(wave, out int original))
            {
                StartCoroutine(LoadNextWave(wave, idx, original));
                return;
            }
            var enemies = _waveEnemies[idx];
            var opening = new List<int>();
            var reserves = new List<int>();
            foreach (var enemy in enemies)
                (enemy.Reinforcement ? reserves : opening).Add(enemy.RootId);
            if (!_progress.TryBegin(idx, opening, reserves)) return;

            ActiveBattleScene.currentEnemies = _progress.Remaining;
            if (idx == 0) GodhomeBossMusic.BeginChallengeMusic(ActiveBattleScene);
            GodhomeManager.Instance?.ShowBanner(
                ChallengeArenaEditor.GuideText("WAVE", "DALGA", "波次") + $" {_firstTestWave + idx + 1} / {_firstTestWave + _customWaves.Count}",
                ActiveChallenge.Name,
                "",
                new Color(0.98f, 0.84f, 0.42f),
                2.0f);

            LaunchWaveGroup(enemies, reinforcements: opening.Count == 0);
        }

        private static void LaunchWaveGroup(List<TrackedWaveEnemy> enemies, bool reinforcements)
        {
            // Start each driver's delay only once its group is released.
            foreach (var enemy in enemies)
            {
                if (enemy.Reinforcement != reinforcements) continue;
                if (enemy.Driver != null)
                    ChallengeEnemyVault.Instance.LaunchCustomWaveDriver(enemy.Driver);
            }
        }

        public void StartChallenge(
            CustomChallengeRoomData data,
            BossDifficulty difficulty,
            bool useRecommendedLoadout,
            bool returnToEditorOnFinish = false, int startWave = 0)
        {
            if (data == null || IsPlaying) return;
            var arena = ChallengeArenaCatalog.GetByIdOrScene(data.ArenaId, data.ArenaSceneName);
            if (arena == null)
            {
                GodhomeManager.Instance?.ShowBanner(data.Name, ChallengeArenaCatalog.Unavailable, "", ChallengeArenaEditor.BossYellow, 4f);
                return;
            }
            ChallengeEnemyVault.Instance?.EnsureJournalCatalog();
            string issue = ChallengeEnemySources.PlacementIssue(data, Mathf.Max(0, startWave), ChallengeArenaEditor.UnsupportedBossText);
            if (issue != null)
            {
                GodhomeManager.Instance?.ShowBanner(data.Name, issue, "", ChallengeArenaEditor.BossYellow, 4f);
                return;
            }
            ActiveChallenge = data.Clone();
            _arenaScene = default;
            ActiveChallenge.EnsureDefaults();
            _firstTestWave = returnToEditorOnFinish ? Mathf.Clamp(startWave, 0, ActiveChallenge.Waves.Count - 1) : 0;
            _deferred.Clear();
            _loadingWave = false;
            CurrentDifficulty = difficulty;
            _returnToEditorOnFinish = returnToEditorOnFinish;
            _usedRecommendedLoadout = useRecommendedLoadout && ActiveChallenge.RecommendedLoadout != null && ActiveChallenge.RecommendedLoadout.Enabled;
            _tookDamage = false;
            _progress = new ChallengeWaveProgress();
            _startRequested = false;
            _totalWaves = ActiveChallenge.Waves.Count - _firstTestWave;
            _elapsed = 0f;
            _battleSceneReady = false;
            ActiveBattleScene = null;
            _customWaves.Clear();
            _waveEnemies.Clear();

            ChallengeBrowserUI.Instance?.Close();
            Time.timeScale = 1f;

            if (Hk1.Hk1Bridge.IsHk1GodhomeActive && Hk1.Hk1Bridge.IsCurrentlyInHk1Scene())
            {
                string curHk1 = SceneManager.GetActiveScene().name;
                if (Hk1.Hk1Bridge.IsHk1BenchRoom(curHk1))
                    Hk1.Hk1Bridge.SetLastReturnSpot(curHk1, Hk1.Hk1Bridge.AtriumArriveMarker);
                else
                    Hk1.Hk1Bridge.SetLastReturnSpot(Hk1.Hk1Bridge.SceneAtrium, Hk1.Hk1Bridge.AtriumArriveMarker);
            }

            ClearActiveTools();
            IsPlaying = true;
            _awaitingSceneLoad = true;

            ActiveChallenge.ArenaId = arena.Id;
            ActiveChallenge.ArenaSceneName = arena.SceneName;
            GodhomeManager.Instance?.BeginCustomChallengeTransition(arena.SceneName, arena.EntryGate, skipTransitionFx: returnToEditorOnFinish);
        }

        public void OnArenaSceneLoaded(Scene scene)
        {
            if (!IsPlaying || ActiveChallenge == null) return;
            if (_battleSceneReady && ActiveBattleScene != null && scene == ActiveBattleScene.gameObject.scene)
                return;
            bool isMain = string.Equals(scene.name, ActiveChallenge.ArenaSceneName, StringComparison.OrdinalIgnoreCase);
            if (isMain && _awaitingSceneLoad) _arenaScene = scene;
            bool isSub = scene.name.StartsWith(ActiveChallenge.ArenaSceneName + "_", StringComparison.OrdinalIgnoreCase);
            if (!isMain && !isSub)
            {
                if (!_awaitingSceneLoad &&
                    (string.Equals(scene.name, Hub.GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase) ||
                     Hk1.Hk1Bridge.IsHk1Scene(scene.name) ||
                     string.Equals(scene.name, "Menu_Title", StringComparison.OrdinalIgnoreCase)))
                {
                    NotifyAbortingToHub();
                }
                return;
            }

            // CRITICAL: Clear BattleScene save-completion bools on Frame 0 BEFORE BattleScene.Start() runs
            // so a 100% Godhome save NEVER causes BattleScene.Start() to mark the arena completed = true
            // or hide activeBeforeBattle (such as High Halls Forum's Start Range silk-intro trigger)!
            ChallengeEnemyVault.ClearBattleSceneSaveBools(scene);
            // The hero may already be inside Start Range while donors load.
            // Interrupting the silk intro after it starts can lose its ROAR EXIT.
            if (scene.name == "Hang_04_boss" && ActiveChallenge.HeroStart != null)
            {
                foreach (var root in scene.GetRootGameObjects())
                foreach (var bs in root.GetComponentsInChildren<BattleScene>(true))
                {
                    if (bs.name != "Battle Scene") continue;
                    var trigger = FindPreBattleIntroTrigger(bs);
                    if (trigger != null)
                    {
                        trigger.enabled = false;
                        trigger.gameObject.SetActive(false);
                    }
                    bs.transform.Find("Wake Threads")?.gameObject.SetActive(false);
                }
            }
            if (scene.name == "Slab_16b") ActivateSlabEncounter(scene);
            ChallengeEnemyVault.Instance?.HarvestSceneNow(scene, scene.name);
            // Do this before Start, including for additive scenes loaded after setup.
            // Keep the original wave lists until we have selected the main encounter.
            DisableArenaEnemies(scene, disableExits: _battleSceneReady);

            if (isMain && _awaitingSceneLoad)
            {
                _awaitingSceneLoad = false;
                StartCoroutine(SetupAndRunNativeBattleSceneRoutine(scene));
            }
        }

        // The campaign selector is above BattleScene. Resetting its child alone
        // leaves the whole encounter inactive on saves with Broodmother defeated.
        internal static void ActivateSlabEncounter(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "Broodmother Scene Control") continue;
                var battle = root.transform.Find("Broodmother Scene");
                var aftermath = root.transform.Find("Broodmother Defeated Scene");
                if (battle == null || aftermath == null) continue;
                // This scene-local selector only switches the two story variants.
                foreach (var selector in root.GetComponents<MonoBehaviour>())
                    if (selector != null) selector.enabled = false;
                aftermath.gameObject.SetActive(false);
                root.SetActive(true);
                battle.gameObject.SetActive(true);
                return;
            }
        }

        internal static Vector3 ResolveHeroStart(Bounds bounds, ChallengeHeroStart start, Vector3 fallback)
        {
            if (start == null)
                return FindSafeArenaFloorAtX(bounds, bounds.center.x - Mathf.Min(4f, bounds.size.x * 0.18f), fallback);
            var p = new Vector3(Mathf.Clamp(start.X, bounds.min.x + 1f, bounds.max.x - 1f),
                Mathf.Clamp(start.Y, bounds.min.y + 1f, bounds.max.y - 1f), fallback.z);
            foreach (var wall in Physics2D.OverlapBoxAll(p, new Vector2(0.75f, 1.9f), 0f, 1 << 8))
                if (wall != null && !wall.isTrigger)
                    return FindSafeArenaFloorAtX(bounds, p.x, fallback);
            return p;
        }

        private static Vector3 FindSafeArenaFloorAtX(Bounds bounds, float desiredX, Vector3 fallback)
        {
            float clampedX = Mathf.Clamp(desiredX, bounds.min.x + 2.0f, bounds.max.x - 2.0f);
            float[] xCandidates =
            {
                clampedX,
                clampedX - 1.8f,
                clampedX + 1.8f,
                bounds.center.x - 3f,
                bounds.center.x,
                bounds.center.x + 3f
            };
            float originY = Mathf.Min(bounds.max.y - 1.5f, bounds.center.y + 4f);
            float dist = bounds.size.y + 16f;
            int terrainMask = 1 << 8;

            for (int c = 0; c < xCandidates.Length; c++)
            {
                float px = xCandidates[c];
                var hits = Physics2D.RaycastAll(new Vector2(px, originY), Vector2.down, dist, terrainMask);
                if (hits == null || hits.Length == 0) continue;

                bool found = false;
                float bestY = float.MinValue;
                for (int h = 0; h < hits.Length; h++)
                {
                    var hit = hits[h];
                    if (hit.collider == null || !hit.collider.enabled || hit.collider.isTrigger) continue;
                    if (hit.point.y <= bounds.center.y + 1.5f && hit.point.y > bestY)
                    {
                        bestY = hit.point.y;
                        found = true;
                    }
                }
                if (found)
                    return new Vector3(px, bestY + 1.25f, fallback.z);
            }

            return new Vector3(clampedX, bounds.min.y + 3.0f, fallback.z);
        }

        // A scene may contain other encounters (e.g. the Black Thread variant in Ant_04_mid).
        // Only bind the original encounter for this room. Never manufacture a trigger or gates.
        private static BattleScene ResolveMasterBattleScene(ChallengeArenaEntry arena, out List<BattleScene> secondary)
        {
            secondary = new List<BattleScene>();
            BattleScene master = null;
            if (arena == null) return null;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded || (scene.name != arena.SceneName &&
                    !scene.name.StartsWith(arena.SceneName + "_", StringComparison.OrdinalIgnoreCase))) continue;
                foreach (var root in scene.GetRootGameObjects())
                foreach (var bs in root.GetComponentsInChildren<BattleScene>(true))
                {
                    if (bs == null) continue;
                    if (scene.name == arena.BattleSceneName && bs.name == arena.BattleObjectName &&
                        bs.waves != null && bs.waves.Count >= 2 && bs.gates != null)
                    {
                        if (master != null) return null;
                        master = bs;
                    }
                    else secondary.Add(bs);
                }
            }
            return master;
        }

        /// <summary>
        /// Checks whether masterBs has a dedicated pre-battle intro trigger child (such as High Halls Forum's "Start Range"
        /// that plays the silk-strand haunting intro and then calls BattleScene.StartBattle()).
        /// </summary>
        private static Collider2D FindPreBattleIntroTrigger(BattleScene masterBs)
        {
            if (masterBs == null) return null;
            foreach (var fsm in masterBs.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (fsm == null || fsm.gameObject == null || fsm.gameObject == masterBs.gameObject)
                    continue;
                if (fsm.GetComponentInParent<BattleWave>(true) != null)
                    continue;
                if (masterBs.gates != null && fsm.transform.IsChildOf(masterBs.gates.transform))
                    continue;
                if (masterBs.camLocks != null && fsm.transform.IsChildOf(masterBs.camLocks.transform))
                    continue;
                string gn = fsm.gameObject.name ?? "";
                if (gn.IndexOf("Start Range", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    gn.IndexOf("Wake Scene", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    gn.IndexOf("Start Trigger", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var col = fsm.GetComponent<Collider2D>();
                    if (col != null) return col;
                }
            }
            return null;
        }

        private static void SanitizeArenaAroundMasterBattleScene(string baseArenaSceneName, List<BattleScene> secondaryList)
        {
            for (int i = 0; i < secondaryList.Count; i++)
            {
                var sec = secondaryList[i];
                if (sec == null) continue;
                sec.enabled = false;
                sec.gameObject.SetActive(false);
            }

            for (int sIdx = 0; sIdx < SceneManager.sceneCount; sIdx++)
            {
                Scene s = SceneManager.GetSceneAt(sIdx);
                if (!s.IsValid() || !s.isLoaded) continue;
                if (!string.Equals(s.name, baseArenaSceneName, StringComparison.OrdinalIgnoreCase) &&
                    !s.name.StartsWith(baseArenaSceneName + "_", StringComparison.OrdinalIgnoreCase))
                    continue;

                DisableArenaEnemies(s, disableExits: true);
            }
        }

        private static void DisableArenaEnemies(Scene scene, bool disableExits)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                foreach (var bs in root.GetComponentsInChildren<BattleScene>(true))
                {
                    if (bs == null || bs.waves == null) continue;
                    foreach (var wave in bs.waves)
                        if (wave != null && wave.gameObject != bs.gameObject)
                            wave.gameObject.SetActive(false);
                }
                foreach (var sp in root.GetComponentsInChildren<EnemySpawner>(true))
                {
                    if (sp == null) continue;
                    sp.enabled = false;
                    sp.gameObject.SetActive(false);
                }
                foreach (var hm in root.GetComponentsInChildren<HealthManager>(true))
                {
                    if (hm != null) hm.gameObject.SetActive(false);
                }
                if (!disableExits) continue;
                foreach (var tp in root.GetComponentsInChildren<TransitionPoint>(true))
                {
                    if (tp == null) continue;
                    var col = tp.GetComponent<Collider2D>();
                    if (col != null) col.enabled = false;
                }
            }
        }

        private static void IsolateOriginalWaves(BattleScene battle)
        {
            // An intro or an event register can still hold a direct reference to a
            // vanilla wave after the list is replaced. Keep those objects alive for
            // the references, but outside the active hierarchy for this scene only.
            if (battle.waves == null || battle.waves.Count == 0) return;
            var originalWaves = new GameObject("Godhome_InactiveOriginalWaves");
            originalWaves.SetActive(false);
            originalWaves.transform.SetParent(battle.transform, false);
            foreach (var wave in battle.waves)
            {
                if (wave == null || battle.transform.IsChildOf(wave.transform)) continue;
                wave.transform.SetParent(originalWaves.transform, true);
            }
        }

        private void CheckForumEntryControl(Scene scene)
        {
            // Only the custom start skips the native roar. Never unlock a live
            // wave, a menu, or a player action such as binding or damage recoil.
            if (scene.name != "Hang_04" || ActiveChallenge?.HeroStart == null ||
                _progress.Index >= 0 || !ChallengeSceneSafety.Ready(scene) ||
                GameManager.instance.isPaused || UI.GodhomeUI.Instance?.IsMenuOpen == true) return;
            var hero = HeroController.instance;
            var state = hero.cState;
            if (state.dead || state.hazardDeath || state.hazardRespawning ||
                state.isBinding || state.recoiling || state.recoilFrozen) return;
            if (UI.GodhomeUI.Instance != null) hero.RemoveInputBlocker(UI.GodhomeUI.Instance);
            if (!hero.controlReqlinquished && !hero.enterWithoutInput && hero.acceptingInput) return;
            hero.StopRoarLock();
            hero.EnterWithoutInput(false);
            if (hero.controlReqlinquished) hero.RegainControl();
            hero.AcceptInput();
        }

        private Vector3? _entryHold;
        internal ChallengeComboContact ComboGuard { get; private set; }

        private void LateUpdate()
        {
            var hero = HeroController.instance;
            if (!_entryHold.HasValue || !IsPlaying || hero == null || GameManager.instance == null ||
                GameManager.instance.IsInSceneTransition) return;
            hero.transform.position = _entryHold.Value;
            var body = hero.GetComponent<Rigidbody2D>();
            if (body != null) body.linearVelocity = Vector2.zero;
        }

        private IEnumerator SetupAndRunNativeBattleSceneRoutine(Scene scene)
        {
            yield return ChallengeSceneSafety.WaitForEntry(scene);
            if (!IsPlaying || ActiveChallenge == null) yield break;
            if (!ChallengeSceneSafety.Ready(scene))
            {
                GodhomePlugin.Log.LogWarning("[ChallengeForge] Arena entry did not complete. Cancelling the run.");
                NotifyAbortingToHub();
                if (scene.isLoaded) GodhomeManager.Instance?.ReturnToHub(false, false);
                yield break;
            }

            var entryPos = HeroController.instance.transform.position;
            _entryHold = ResolveHeroStart(ChallengeEnemyVault.GetArenaCameraBounds(scene, entryPos, ActiveChallenge),
                ActiveChallenge.HeroStart, entryPos);
            DisableArenaEnemies(scene, disableExits: true);
            if (IsTestPlay) GodhomeManager.EnsureScreenFadedIn(forceImmediateIfStuck: false);

            var vault = ChallengeEnemyVault.Instance;
            if (vault != null)
            {
                vault.HarvestSceneNow(scene, scene.name);
                yield return vault.EnsureArenaSubScenesLoadedRoutine(ActiveChallenge.ArenaSceneName, forEditor: false);

                yield return vault.EnsureRoomDonorsLoaded(ActiveChallenge, _firstTestWave, ActiveChallenge.Waves.Count > 8 || IsTestPlay);
                // Build the large paired controller behind the entrance curtain.
                for (int i = _firstTestWave + 1; ActiveChallenge != null && i < ActiveChallenge.Waves.Count; i++)
                {
                    var group = ActiveChallenge.Waves[i].Spawns;
                    if (!IsPreparedPair(group)) continue;
                    yield return vault.EnsureEnemyLoaded(ChallengeDancerSpec.Cogwork, group[0].DonorScene);
                    break;
                }
            }

            if (!ChallengeSceneSafety.Ready(scene)) yield return ChallengeSceneSafety.WaitForEntry(scene);
            _entryHold = null;
            if (!IsPlaying || ActiveChallenge == null) yield break;
            if (!ChallengeSceneSafety.Ready(scene))
            {
                NotifyAbortingToHub();
                if (scene.isLoaded) GodhomeManager.Instance?.ReturnToHub(false, false);
                yield break;
            }
            var hero = HeroController.instance;
            var pd = PlayerData.instance;
            if (pd != null)
            {
                pd.health = pd.maxHealth;
                pd.silk = 0;
            }
            if (hero != null)
            {
                GodhomeManager.RecoverHeroFromCutsceneOrBind(hero);
                try { hero.RegainControl(); hero.AcceptInput(); } catch { }
            }
            if (_usedRecommendedLoadout)
                ChallengeLoadoutHelper.ApplyRecommendedLoadoutTemporarily(ActiveChallenge.RecommendedLoadout);
            GodhomeManager.ReplenishAllToolsFree();
            GodhomeManager.Instance?.RefreshGodhomeHud(logDetails: false);

            Bounds bounds = ChallengeEnemyVault.GetArenaCameraBounds(scene, hero != null ? hero.transform.position : Vector3.zero, ActiveChallenge);
            float killFloorY = bounds.min.y - 30f;
            _waveBounds = bounds;

            var arena = ChallengeArenaCatalog.GetByIdOrScene(ActiveChallenge.ArenaId, ActiveChallenge.ArenaSceneName);
            BattleScene masterBs = ResolveMasterBattleScene(arena, out var secondaryList);
            if (masterBs == null)
            {
                GodhomePlugin.Log.LogError($"[ChallengeForge] Missing native encounter or gates in {scene.name}.");
                FinishAndExitChallenge();
                yield break;
            }
            ActiveBattleScene = masterBs;
            SanitizeArenaAroundMasterBattleScene(ActiveChallenge.ArenaSceneName, secondaryList);
            if (scene.name == "Slab_16b") ActivateSlabEncounter(scene);
            masterBs.StopAllCoroutines();
            IsolateOriginalWaves(masterBs);

            // Restore fresh pre-battle state on masterBs (crucial on 100% Godhome saves where campaign flags are true!)
            ChallengeEnemyVault.StripConditionalDisablersFromHierarchy(masterBs.gameObject);
            masterBs.gameObject.SetActive(true);
            masterBs.enabled = true;
            masterBs.setPDBoolOnEnd = "";
            masterBs.setExtraPDBoolOnEnd = "";
            masterBs.garbageCollectOnEnd = false;
            masterBs.currentWave = 0;
            masterBs.currentEnemies = 0;
            // Use one countdown, independent of the donor arena's intro clip.
            masterBs.battleStartPause = 0f;
            masterBs.battleStartClipPause = 0f;
            masterBs.enemiesToNext = 0;
            try { BsStartedField?.SetValue(masterBs, false); } catch { }
            try { BsCompletedField?.SetValue(masterBs, false); } catch { }
            if (masterBs.activeBeforeBattle != null)
            {
                ChallengeEnemyVault.StripConditionalDisablersFromHierarchy(masterBs.activeBeforeBattle);
                masterBs.activeBeforeBattle.SetActive(true);
            }
            if (masterBs.activeAfterBattle != null) masterBs.activeAfterBattle.SetActive(false);
            if (masterBs.inactiveAfterBattle != null) masterBs.inactiveAfterBattle.SetActive(true);
            if (masterBs.activeDuringBattle != null)
            {
                ChallengeEnemyVault.StripConditionalDisablersFromHierarchy(masterBs.activeDuringBattle);
                masterBs.activeDuringBattle.SetActive(false);
            }
            if (masterBs.gates != null) masterBs.gates.SetActive(true);

            // Ensure High Halls "Wake Threads" child under masterBs is free of campaign save-disablers and active if needed
            Transform wakeThreads = masterBs.transform.Find("Wake Threads");
            if (wakeThreads != null)
            {
                ChallengeEnemyVault.StripConditionalDisablersFromHierarchy(wakeThreads.gameObject);
                wakeThreads.gameObject.SetActive(ActiveChallenge.HeroStart == null);
            }

            var bsBox = (BsBoxColField?.GetValue(masterBs) as BoxCollider2D) ?? masterBs.GetComponent<BoxCollider2D>();
            var bsPoly = (BsPolyColField?.GetValue(masterBs) as PolygonCollider2D) ?? masterBs.GetComponent<PolygonCollider2D>();
            if (bsBox != null) bsBox.enabled = true;
            if (bsPoly != null) bsPoly.enabled = true;

            // Keep the native cue and snapshot available for live mode changes.
            GodhomeBossMusic.OnFightStarting(null);

            // 2. Position Hornet inside the arena on a solid floor:
            // If the arena has a dedicated pre-battle intro trigger (like High Halls Forum's "Start Range" silk intro),
            // place Hornet just to the entry side of that trigger so standing still spawns nothing, and walking forward
            // triggers the real silk intro -> masterBs.StartBattle()!
            Collider2D introTriggerCol = FindPreBattleIntroTrigger(masterBs);
            // A custom position may be past the walk-in trigger. Use the same
            // automatic battle start as arenas without an entrance sequence.
            var start = ActiveChallenge.HeroStart;
            if (start != null && introTriggerCol != null)
            {
                introTriggerCol.enabled = false;
                introTriggerCol.gameObject.SetActive(false);
                introTriggerCol = null;
            }
            float introTriggerMinX = float.MaxValue;
            if (introTriggerCol != null)
            {
                introTriggerCol.gameObject.SetActive(true);
                introTriggerCol.enabled = true;
                foreach (var tfsm in introTriggerCol.GetComponentsInChildren<PlayMakerFSM>(true))
                    if (tfsm != null) tfsm.enabled = true;
                Physics2D.SyncTransforms();
                Bounds tb = introTriggerCol.bounds;
                introTriggerMinX = tb.size.x > 0.1f ? tb.min.x : (introTriggerCol.transform.position.x - 2.0f);
            }

            if (masterBs.gates != null)
            {
                foreach (var gfsm in masterBs.gates.GetComponentsInChildren<PlayMakerFSM>(true))
                    if (gfsm != null) gfsm.enabled = true;
            }

            float spawnHeroX = introTriggerCol != null
                ? Mathf.Max(bounds.min.x + 2.4f, introTriggerMinX - 2.6f)
                : (bounds.center.x - Mathf.Min(4.0f, bounds.size.x * 0.18f));

            if (hero != null)
            {
                Vector3 safePos = start == null
                    ? FindSafeArenaFloorAtX(bounds, spawnHeroX, hero.transform.position)
                    : ResolveHeroStart(bounds, start, hero.transform.position);
                hero.transform.position = safePos;
                var rb = hero.GetComponent<Rigidbody2D>();
                if (rb != null) rb.linearVelocity = Vector2.zero;
                if (hero.cState != null) hero.cState.onGround = false;
                GodhomeManager.RecoverHeroFromCutsceneOrBind(hero);
                try { hero.RegainControl(); hero.AcceptInput(); } catch { }
                if (start == null || start.FacingRight) hero.FaceRight();
                else hero.FaceLeft();
                var camCtrl = GameCameras.instance?.cameraController;
                if (camCtrl != null)
                {
                    camCtrl.SetMode(CameraController.CameraMode.FOLLOWING);
                    camCtrl.PositionToHeroInstant(false);
                }
            }

            // 3. Build real BattleWave objects & populate every wave's enemies under masterBs
            float sliceStart = Time.realtimeSinceStartup;
            if (IsTestPlay && hero != null)
            {
                _entryHold = hero.transform.position;
                yield return null;
                if (!IsPlaying || ActiveChallenge == null || masterBs == null || !scene.isLoaded) yield break;
                sliceStart = Time.realtimeSinceStartup;
            }
            for (int w = _firstTestWave; w < ActiveChallenge.Waves.Count; w++)
            {
                var waveData = ActiveChallenge.Waves[w];
                if (waveData?.Spawns == null || waveData.Spawns.Count == 0)
                    continue;

                var waveGo = new GameObject($"Godhome_CustomWave_{_customWaves.Count + 1}");
                waveGo.transform.SetParent(masterBs.transform, false);
                waveGo.transform.localPosition = Vector3.zero;

                var bw = waveGo.AddComponent<BattleWave>();
                bw.startDelay = _customWaves.Count == 0 ? 3f : 0.85f;
                bw.remainingEnemyToEnd = 0;
                bw.activateEnemiesOnStart = false;
                try { BwClearDropsField?.SetValue(bw, true); } catch { }

                var roster = new List<TrackedWaveEnemy>();
                if (_customWaves.Count > 0 && (ActiveChallenge.Waves.Count > 8 || IsTestPlay) && !IsPreparedPair(waveData.Spawns))
                {
                    _deferred[bw] = w;
                    _customWaves.Add(bw);
                    _waveEnemies.Add(roster);
                    continue;
                }
                if (vault != null)
                {
                    for (int s = 0; s < waveData.Spawns.Count; s++)
                    {
                        if (IsTestPlay && Time.realtimeSinceStartup - sliceStart >= 0.004f)
                        {
                            yield return null;
                            if (!IsPlaying || ActiveChallenge == null || masterBs == null || !scene.isLoaded) yield break;
                            sliceStart = Time.realtimeSinceStartup;
                        }
                        GameObject enemyGo = vault.PrepareEnemyInBattleWave(bw, masterBs, waveData.Spawns[s], CurrentDifficulty, bounds);
                        if (enemyGo == null && (IsTestPlay || ChallengeDancerSpec.NeedsLayout(waveData.Spawns[s]?.JournalId) ||
                            ChallengeEnemySources.Unsupported(waveData.Spawns[s]?.JournalId)))
                        {
                            // Never silently skip a required encounter or award a clear for it.
                            Destroy(waveGo);
                            LiftTransitionVeilCleanly();
                            GodhomeManager.Instance?.ShowBanner("ENCOUNTER UNAVAILABLE", waveData.Spawns[s].JournalId,
                                $"Check wave {w + 1} in the editor", new Color(1f, 0.65f, 0.4f), 3f);
                            yield return new WaitForSecondsRealtime(2f);
                            if (IsPlaying) FinishAndExitChallenge();
                            yield break;
                        }
                        if (enemyGo != null)
                        {
                            var hm = enemyGo.GetComponent<HealthManager>() ?? enemyGo.GetComponentInChildren<HealthManager>(true);
                            var driver = enemyGo.GetComponent<CustomWaveSpawnDriver>();
                            if (driver == null || (hm == null && driver.Encounter == null))
                            {
                                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Invalid enemy '{enemyGo.name}' in wave {w + 1}.");
                                Destroy(enemyGo);
                                continue;
                            }
                            roster.Add(new TrackedWaveEnemy
                            {
                                Go = enemyGo, Hm = hm, RootId = driver.Encounter != null ? enemyGo.GetInstanceID() : hm.GetInstanceID(), Driver = driver,
                                Reinforcement = driver.Spawn.Reinforcement
                            });
                        }
                    }
                }

                if (roster.Count == 0)
                {
                    Destroy(waveGo);
                    continue;
                }

                _customWaves.Add(bw);
                _waveEnemies.Add(roster);
            }

            _entryHold = null;
            _totalWaves = _customWaves.Count;
            if (_totalWaves == 0)
            {
                LiftTransitionVeilCleanly();
                GodhomeManager.Instance?.ShowBanner("EMPTY CHALLENGE", ActiveChallenge.Name, "No valid enemy spawns found", new Color(1f, 0.65f, 0.4f), 2.5f);
                yield return new WaitForSecondsRealtime(1.8f);
                FinishAndExitChallenge();
                yield break;
            }

            // Wire custom waves into masterBs (all wave enemies stay inactive until BattleWave.WaveStarted fires!)
            masterBs.waves = new List<BattleWave>(_customWaves);
            for (int i = 0; i < _customWaves.Count; i++)
            {
                var bw = _customWaves[i];
                try { BwInitField?.SetValue(bw, false); } catch { }
                try { BwChildCountField?.SetValue(bw, -1); } catch { }
                bw.Init(masterBs);
            }
            try { BsLoopsUntilDeactivateField?.SetValue(masterBs, 0); } catch { }

            if (hero != null)
            {
                if (ComboGuard == null) ComboGuard = gameObject.AddComponent<ChallengeComboContact>();
                ComboGuard.Begin(hero);
            }
            // The kitchen's lever gate listens for the gong's BATTLE LOCK event,
            // whereas ordinary battle gates receive BG CLOSE from BattleScene.
            if (scene.name == "Dust_Chef")
            {
                foreach (var gate in masterBs.gates.GetComponentsInChildren<Gate>(true))
                {
                    gate.gameObject.SetActive(true);
                    gate.ForceClose();
                }
            }
            _battleSceneReady = true;
            CheckForumEntryControl(scene);
            ChallengeCurtain.Instance?.Reveal();

            // Lift white transition veil cleanly now that arena & Hornet are positioned
            LiftTransitionVeilCleanly();

            yield return null;
            if (!IsPlaying || ActiveChallenge == null || masterBs == null) yield break;

            int startHp = pd != null ? pd.health : 5;

            if (introTriggerCol != null)
            {
                GodhomeManager.Instance?.ShowBanner(
                    ActiveChallenge.Name,
                    $"{CurrentDifficulty}  •  {_totalWaves} Waves",
                    "Step forward into the arena to begin",
                    new Color(0.98f, 0.84f, 0.42f),
                    2.6f);
            }
            else
            {
                GodhomeManager.Instance?.ShowBanner(
                    "PREPARE",
                    ActiveChallenge.Name,
                    $"{CurrentDifficulty}  •  {_totalWaves} Waves",
                    new Color(0.98f, 0.84f, 0.42f),
                    2.0f);
                if (!IsPlaying || masterBs == null) yield break;
                if (!_startRequested)
                {
                    masterBs.StartBattle();
                }
            }

            // 4. Monitor native BattleScene until completion!
            bool heroEnteredIntroTrigger = false;
            float postTriggerTimer = 0f;
            float firstWaveWait = 0f;
            bool checkedEntry = false;
            while (IsPlaying && masterBs != null)
            {
                if (!IsStillInActiveArena(scene))
                {
                    NotifyAbortingToHub();
                    yield break;
                }

                if (!checkedEntry && firstWaveWait >= 0.35f)
                {
                    checkedEntry = true;
                    CheckForumEntryControl(scene);
                }
                if (pd != null && pd.health < startHp)
                    _tookDamage = true;

                bool started = BsStartedField?.GetValue(masterBs) is bool sVal && sVal;
                bool completed = BsCompletedField?.GetValue(masterBs) is bool cVal && cVal;

                if (!started && !_startRequested && introTriggerCol != null && HeroController.instance != null)
                {
                    if (!heroEnteredIntroTrigger && HeroController.instance.transform.position.x >= introTriggerMinX + 0.35f)
                        heroEnteredIntroTrigger = true;

                    if (heroEnteredIntroTrigger)
                    {
                        postTriggerTimer += Time.deltaTime;
                        bool inIntroRoarLock = HeroController.instance.controlReqlinquished;
                        float timeout = inIntroRoarLock ? 5.5f : 2.2f;
                        if (postTriggerTimer >= timeout)
                        {
                            if (HeroController.instance.controlReqlinquished)
                            {
                                GodhomeManager.RecoverHeroFromCutsceneOrBind(HeroController.instance);
                                try { HeroController.instance.RegainControl(); HeroController.instance.AcceptInput(); } catch { }
                            }
                            masterBs.StartBattle();
                        }
                    }
                }

                if (_startRequested && _progress.Index < 0 && !_loadingWave &&
                    (firstWaveWait += Time.deltaTime) > 12f)
                {
                    GodhomePlugin.Log.LogError($"[ChallengeForge] Native battle failed to launch wave 1 in {scene.name}.");
                    FinishAndExitChallenge();
                    yield break;
                }
                if (started)
                {
                    _elapsed += Time.deltaTime;
                    GodhomeBossMusic.CheckChallengeMusic();
                }

                if (started && _progress.Active)
                {
                    foreach (var tr in _waveEnemies[_progress.Index])
                    {
                        if (tr.Reinforcement && _progress.Pending > 0) continue;
                        if (tr.Driver != null && tr.Driver.Encounter != null)
                        {
                            // A dancer's ZERO HP is also its phase transition.
                            if (tr.Driver.Encounter.Complete) _progress.ConfirmDeath(tr.RootId);
                            continue;
                        }
                        // Some enemies disappear without sending a death event. Merely
                        // being inactive is normal for delayed, burrowing or teleporting enemies.
                        if (tr.Go == null || tr.Hm == null || tr.Hm.isDead || tr.Hm.hp <= 0)
                        {
                            if (tr.Driver != null) tr.Driver.Retire();
                            _progress.ConfirmDeath(tr.RootId);
                            continue;
                        }
                        if (!tr.Go.activeInHierarchy) continue;

                        Vector3 pos = tr.Go.transform.position;
                        if (pos.y < killFloorY)
                        {
                            try { tr.Hm.Die(null, AttackTypes.Generic, true); } catch { }
                            continue;
                        }

                        bool oob = pos.x < bounds.min.x - 28f || pos.x > bounds.max.x + 28f ||
                                   pos.y < bounds.min.y - 28f || pos.y > bounds.max.y + 34f;
                        if (oob)
                        {
                            tr.OobTimer += Time.deltaTime;
                            if (!tr.PulledBackOnce && tr.OobTimer >= 2.0f)
                            {
                                tr.PulledBackOnce = true;
                                Vector3 safeBack = FindSafeArenaFloorAtX(bounds, bounds.center.x, pos);
                                tr.Go.transform.position = new Vector3(safeBack.x, safeBack.y, 0f);
                                var erb = tr.Go.GetComponent<Rigidbody2D>();
                                if (erb != null) erb.linearVelocity = Vector2.zero;
                            }
                            else if (tr.OobTimer >= 12.0f)
                            {
                                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Killing permanently OOB enemy '{tr.Go.name}' so wave can progress.");
                                try { tr.Hm.Die(null, AttackTypes.Generic, true); } catch { }
                            }
                        }
                        else
                        {
                            tr.OobTimer = 0f;
                        }
                    }
                    int pending = _progress.Pending;
                    if (_progress.TryReleaseReinforcements())
                    {
                        LaunchWaveGroup(_waveEnemies[_progress.Index], reinforcements: true);
                    }
                    masterBs.currentEnemies = _progress.Remaining;
                    if (_progress.Active && _progress.Remaining == 0)
                        masterBs.WaveEnd();
                }

                if (completed)
                    break;

                yield return null;
            }

            if (!IsPlaying || ActiveChallenge == null) yield break;
            // Leaving for the menu can unload the additive BattleScene first.
            // Do not start a second scene transition while the game tears down.
            if (masterBs == null && (!scene.isLoaded || GameManager.instance == null ||
                GameManager.instance.IsInSceneTransition))
            {
                NotifyAbortingToHub();
                yield break;
            }
            if (masterBs == null || _progress.Active || _progress.Index != _totalWaves - 1)
            {
                GodhomePlugin.Log.LogWarning("[ChallengeForge] Arena ended before the last custom wave cleared.");
                FinishAndExitChallenge();
                yield break;
            }

            // Keep the arena and its music intact for the victory pause.
            string detail = $"{CurrentDifficulty}  •  {GodhomeManager.FormatTime(_elapsed)}{(_tookDamage ? "" : "  •  HITLESS")}";
            GodhomeManager.Instance?.ShowBanner(ChallengeArenaEditor.GuideText("CHALLENGE CLEARED", "ARENA TAMAMLANDI", "挑战完成"),
                ActiveChallenge.Name, detail, new Color(1.0f, 0.90f, 0.42f), 5.0f);
            yield return new WaitForSecondsRealtime(5f);
            if (!IsPlaying) yield break;
            GodhomeBossMusic.EndChallengeMusic();
            GodhomeBossMusic.OnReturnedToHubOrMenu();
            GodhomeManager.Instance?.FadeChallengeMusic();
            if (ChallengeCurtain.Instance != null) yield return ChallengeCurtain.Instance.FadeToWhite();
            yield return new WaitForSecondsRealtime(0.75f);
            if (!IsPlaying) yield break;

            FinishAndExitChallenge();
        }

        private static void LiftTransitionVeilCleanly()
        {
            try
            {
                if (UIManager.instance != null && UIManager.instance.uiState == GlobalEnums.UIState.PAUSED)
                    UIManager.instance.SetState(GlobalEnums.UIState.PLAYING);
                GameManager.instance?.actorSnapshotUnpaused?.TransitionTo(0f);
            }
            catch { }
            UI.GodhomeTransitionFx.Instance?.PlayTransitionIn();
            GodhomeManager.EnsureScreenFadedIn(forceImmediateIfStuck: false);
        }

        private void FinishAndExitChallenge()
        {
            var draftCopy = ActiveChallenge != null ? ActiveChallenge.Clone() : null;
            bool backToEditor = _returnToEditorOnFinish;
            CleanupAfterRun();

            if (backToEditor && draftCopy != null)
            {
                ChallengeArenaEditor.Instance?.EnterEditor(draftCopy, fromTest: true);
            }
            else
            {
                ChallengeCurtain.Instance?.HoldUntilHub();
                ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
                GodhomeManager.Instance?.ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: true);
            }
        }

        public void OnHeroDiedInChallenge()
        {
            if (!IsPlaying) return;
            StopAllCoroutines();
            bool backToEditor = _returnToEditorOnFinish;
            var draftCopy = ActiveChallenge != null ? ActiveChallenge.Clone() : null;
            CleanupAfterRun();
            if (backToEditor && draftCopy != null)
            {
                ChallengeArenaEditor.Instance?.EnterEditor(draftCopy, fromTest: true);
            }
            else
            {
                ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
            }
        }

        public void NotifyAbortingToHub()
        {
            if (!IsPlaying && !_awaitingSceneLoad) return;
            StopAllCoroutines();
            CleanupAfterRun();
            ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
        }

        private bool IsStillInActiveArena(Scene arenaScene)
        {
            if (ActiveChallenge == null || !arenaScene.IsValid() || !arenaScene.isLoaded)
                return false;
            if (!IsTestPlay && HeroController.instance != null && HeroController.instance.cState != null && HeroController.instance.cState.dead)
                return false;
            string curScene = GameManager.instance?.GetSceneNameString() ?? "";
            if (!string.IsNullOrEmpty(curScene) &&
                !string.Equals(curScene, ActiveChallenge.ArenaSceneName, StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        private static void ClearActiveTools()
        {
            try { HeroController.instance?.ClearEffectsInstant(); }
            catch (Exception ex) { GodhomePlugin.Log.LogWarning($"[ChallengeForge] Tool cleanup failed: {ex.Message}"); }
        }

        private void CleanupAfterRun()
        {
            ClearActiveTools();
            ChallengeEnemyVault.Instance?.KeepUntilSceneCloses(_arenaScene);
            _arenaScene = default;
            if (ComboGuard != null) ComboGuard.enabled = false;
            _deferred.Clear();
            _loadingWave = false;
            ChallengeCurtain.Instance?.Reveal();
            _entryHold = null;
            GodhomeBossMusic.EndChallengeMusic();
            IsPlaying = false;
            _awaitingSceneLoad = false;
            _battleSceneReady = false;

            if (ActiveBattleScene != null)
            {
                try { ActiveBattleScene.StopAllCoroutines(); } catch { }
                BsStartedField?.SetValue(ActiveBattleScene, false);
                try { ActiveBattleScene.enabled = false; } catch { }
            }
            ActiveBattleScene = null;

            // Waves are children of the arena BattleScene. Let Unity unload
            // them with that scene, including the last frame of dream death.
            _customWaves.Clear();
            _waveEnemies.Clear();

            if (_usedRecommendedLoadout)
            {
                _usedRecommendedLoadout = false;
                ChallengeLoadoutHelper.RestoreSavedLoadoutIfNeeded();
            }
        }

        private void Update()
        {
            if (!IsTestPlay) return;

            var pd = PlayerData.instance;
            if (pd != null && pd.health < pd.maxHealth)
            {
                pd.health = pd.maxHealth;
                try { HeroController.instance?.MaxHealthInstant(); } catch { }
            }

            if (GameManager.instance != null && GameManager.instance.IsGamePaused())
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        public void StopTestAndReturnToEditor()
        {
            if (!IsPlaying) return;
            StopAllCoroutines();
            GodhomeBossMusic.OnReturnedToHubOrMenu();
            var draftCopy = ActiveChallenge != null ? ActiveChallenge.Clone() : null;
            CleanupAfterRun();
            Time.timeScale = 1f;

            if (draftCopy != null)
            {
                ChallengeArenaEditor.Instance?.EnterEditor(draftCopy, fromTest: true);
            }
            else
            {
                ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
                GodhomeManager.Instance?.ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false);
            }
        }

        private void OnGUI()
        {
            if (!IsPlaying || ActiveChallenge == null) return;
            if (!IsTestPlay && GodhomePlugin.HideLegacyGuiHints) return;
            ChallengeSilksongTheme.EnsureStyles();

            bool showStop = IsTestPlay;
            float w = 390f;
            float btnW = showStop ? 186f : 0f;
            float totalW = showStop ? (w + 10f + btnW) : w;
            float startX = (Screen.width - totalW) * 0.5f;

            Rect r = new Rect(startX, 12f, w, 32f);
            string left = _progress.Pending > 0
                ? $"{_progress.Remaining - _progress.Pending} (+{_progress.Pending})"
                : _progress.Remaining.ToString();
            GUI.Box(r, $"WAVE {_firstTestWave + Mathf.Max(1, _progress.Index + 1)}/{_firstTestWave + _totalWaves}   •   LEFT: {left}   •   {GodhomeManager.FormatTime(_elapsed)}", ChallengeSilksongTheme.HudPill);
            GUI.DrawTexture(new Rect(r.x + 18f, r.y, r.width - 36f, 1.5f), ChallengeSilksongTheme.TaperedRuleTex);
            GUI.DrawTexture(new Rect(r.x + 18f, r.yMax - 1.5f, r.width - 36f, 1.5f), ChallengeSilksongTheme.TaperedGoldRuleTex);

            if (showStop)
            {
                Rect br = new Rect(r.xMax + 10f, 12f, btnW, 32f);
                if (GUI.Button(br, "Stop Test → Editor", ChallengeSilksongTheme.PillActive))
                {
                    UI.GodhomePauseMenu.HideAllScreensInstant();
                    try { UIManager.instance?.UIClosePauseMenu(); } catch { }
                    StopTestAndReturnToEditor();
                }
            }
        }
    }
}
