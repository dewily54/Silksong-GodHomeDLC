// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HutongGames.PlayMaker;
using SilkSongGodHome.Data;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Core
{
    /// <summary>
    /// PlayMaker action injected at the start of terminal boss death states (e.g. Grand Mother Silk's
    /// Death Hit, Phantom's Death Explode, Huge Flea's Stun, Shakra's Defeat Start, Garmond & Zaza's Death Hit).
    /// Immediately reports victory to GodhomeManager and strips outgoing/global transitions upon entry
    /// so post-fight ending cutscenes NEVER lock Hornet into Kinematic physics or corrupt colliders!
    /// </summary>
    public sealed class TerminalBossDeathAction : FsmStateAction
    {
        public bool CutOutgoingTransitions = true;
        private bool _fired;

        public static void Install(FsmState state, bool cutOutgoing = true)
        {
            if (state == null) return;
            if (state.Actions != null && state.Actions.Any(a => a is TerminalBossDeathAction))
                return;

            var action = new TerminalBossDeathAction { CutOutgoingTransitions = cutOutgoing };
            var existing = state.Actions ?? Array.Empty<FsmStateAction>();
            var updated = new FsmStateAction[existing.Length + 1];
            updated[0] = action;
            Array.Copy(existing, 0, updated, 1, existing.Length);
            state.Actions = updated;

            if (cutOutgoing)
            {
                state.Transitions = Array.Empty<FsmTransition>();
            }
        }

        public override void OnEnter()
        {
            if (!_fired)
            {
                _fired = true;
                if (CutOutgoingTransitions && Fsm != null)
                {
                    Fsm.GlobalTransitions = Array.Empty<FsmTransition>();
                }
                GodhomeManager.Instance?.NotifyTerminalBossVictory();
            }
            Finish();
        }
    }

    /// <summary>
    /// Modular Godhome Boss Arena enhancements inspired by Silksong's native BossSceneController
    /// and HK1 Godhome arena preparation:
    /// - Runtime 'door_dreamEnter' creation for bosses in large/multi-purpose rooms (6 extra bosses)
    /// - Pre-boss trash wave skipping (Lugoli, Broodmother, Groal, Crawfather, Unravelled, Karmelita)
    /// - Terminal death state hooks (Grand Mother Silk, Phantom, Huge Flea, Shakra, Garmond & Zaza)
    /// - Arena side-exit sealing & unrelated interactable disabling
    /// - Native BossSceneController activation (suppresses Rosary/Shard/pickup drops in fights)
    /// </summary>
    public static class ArenaEnhancements
    {
        public const string DreamEnterGateName = "door_dreamEnter";
        private const int TerrainLayer = 8;

        private static readonly FieldInfo BscDoTransitionField = AccessTools.Field(typeof(BossSceneController), "doTransition");
        private static readonly FieldInfo BscRestoreBindingsField = AccessTools.Field(typeof(BossSceneController), "restoreBindingsOnDestroy");
        private static readonly FieldInfo SalcSceneNameField = AccessTools.Field(typeof(SceneAdditiveLoadConditional), "sceneNameToLoad");
        private static readonly FieldInfo SalcAltSceneNameField = AccessTools.Field(typeof(SceneAdditiveLoadConditional), "altSceneNameToLoad");

        /// <summary>
        /// Called inside SceneManager.sceneLoaded (before EnterHero runs!) for bosses with HasCustomDreamEntry.
        /// Spawns a non-interactable 'door_dreamEnter' TransitionPoint + HazardRespawnMarker right inside the arena!
        /// </summary>
        public static void PrepareOnSceneLoaded(Scene scene, BossEntry boss)
        {
            if (!scene.IsValid() || boss == null) return;

            try
            {
                bool isMainBossScene = string.Equals(scene.name, boss.SceneName, StringComparison.OrdinalIgnoreCase);

                if (isMainBossScene && boss.HasCustomDreamEntry)
                {
                    CreateRuntimeDreamEntryDoor(scene, boss);
                }

                // Skip pre-boss trash waves right when the scene loads (before BattleScene.Start runs!)
                SkipPreBossWaves(scene, boss);

                // Activate inactive required arena objects BEFORE Hornet enters (e.g. Fourth Chorus Lava Plats!)
                if (boss.Id == "fourth_chorus")
                {
                    ActivateNamedObjectInScene(scene, "Lava Plats");
                }
                else if (boss.Id == "huge_flea")
                {
                    ActivateNamedObjectInScene(scene, "Giant Flea");
                }

                // Apply boss-specific FSM patches & terminal death hooks
                ApplyBossFsmPatches(scene, boss);

                // Attach native BossSceneController on main scene so pickups/currency drops are suppressed cleanly
                if (isMainBossScene)
                {
                    AttachNativeBossSceneController(scene);
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ArenaEnhancements.PrepareOnSceneLoaded warning ({scene.name}): {ex.Message}");
            }
        }

        /// <summary>
        /// Called after scene transition finishes inside the boss arena to seal exits,
        /// disable unrelated interactables, and re-apply any late-loaded additive FSM patches.
        /// </summary>
        public static void FinalizeAfterEntry(Scene scene, BossEntry boss)
        {
            if (!scene.IsValid() || boss == null) return;

            try
            {
                SkipPreBossWaves(scene, boss);
                if (boss.Id == "fourth_chorus")
                {
                    ActivateNamedObjectInScene(scene, "Lava Plats");
                    for (int i = 0; i < SceneManager.sceneCount; i++)
                    {
                        var s = SceneManager.GetSceneAt(i);
                        if (s.IsValid() && s.isLoaded) ActivateNamedObjectInScene(s, "Lava Plats");
                    }
                }
                ApplyBossFsmPatches(scene, boss);
                SealArenaExitsAndInteractables(scene, boss);
                UncoverArenaMasksAndLighting(scene);

                // Remove any WalkArea triggers inside boss arenas so Hornet is NEVER forced into slow walk-zone mode!
                try
                {
                    var walkAreas = UnityEngine.Object.FindObjectsByType<WalkArea>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    foreach (var wa in walkAreas)
                    {
                        if (wa != null)
                        {
                            wa.enabled = false;
                            UnityEngine.Object.Destroy(wa);
                        }
                    }
                }
                catch { }

                // If Hornet landed directly inside a BattleScene trigger via custom dream entry, nudge it once!
                // NEVER force-start:
                // - karmelita (starts 4 pre-boss ant waves instead of skipping straight to Karmelita)
                // - disgraced_chef (MUST start via Kitchen Pipe Gong 'GONG HIT' so arena gates lock cleanly!)
                // - crawfather (MUST start via Battle Scene/Battle Start FSM so courtroom door closes AND Wave 6 spawns cleanly!)
                if (boss.HasCustomDreamEntry &&
                    boss.Id != "karmelita" &&
                    boss.Id != "disgraced_chef" &&
                    boss.Id != "crawfather")
                {
                    TriggerOverlappingBattleScenes(scene);
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ArenaEnhancements.FinalizeAfterEntry warning ({scene.name}): {ex.Message}");
            }
        }

        private static void CreateRuntimeDreamEntryDoor(Scene scene, BossEntry boss)
        {
            // Avoid duplicates
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root != null && root.name == DreamEnterGateName)
                    return;
            }

            var go = new GameObject(DreamEnterGateName);
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = new Vector3(boss.DreamDoorX, boss.DreamDoorY, 0f);

            var tp = go.AddComponent<TransitionPoint>();
            tp.isADoor = true;
            tp.isInactive = true;
            tp.dontWalkOutOfDoor = true;
            tp.alwaysEnterRight = boss.DreamFaceRight;
            tp.alwaysEnterLeft = !boss.DreamFaceRight;
            tp.targetScene = "";
            tp.entryPoint = "";

            // Hazard respawn marker child so spikes/lava respawn Hornet safely inside the arena
            var hrmGo = new GameObject("HazardRespawnMarker");
            hrmGo.transform.SetParent(go.transform, false);
            hrmGo.transform.localPosition = Vector3.zero;
            var hrm = hrmGo.AddComponent<HazardRespawnMarker>();
            tp.respawnMarker = hrm;

            go.SetActive(true);
            GodhomePlugin.Log.LogInfo(
                $"[Godhome Arena] Created runtime '{DreamEnterGateName}' at ({boss.DreamDoorX:F1}, {boss.DreamDoorY:F1}) in '{scene.name}' for {boss.DisplayName}.");
        }

        private static void AttachNativeBossSceneController(Scene scene)
        {
            if (BossSceneController.Instance != null) return;

            try
            {
                var go = new GameObject("Godhome_NativeBossSceneController");
                go.SetActive(false);
                SceneManager.MoveGameObjectToScene(go, scene);

                var bsc = go.AddComponent<BossSceneController>();
                bsc.doTransitionIn = false;
                bsc.doTransitionOut = false;
                BscDoTransitionField?.SetValue(bsc, false);
                BscRestoreBindingsField?.SetValue(bsc, false);

                // Keep BossLevel = 0 here so Silksong does NOT double-scale damage on top of our Ascended/Radiant patch!
                BossSceneController.SetupEvent = ctrl =>
                {
                    if (ctrl == null) return;
                    ctrl.BossLevel = 0;
                    ctrl.doTransitionIn = false;
                    ctrl.doTransitionOut = false;
                    BscDoTransitionField?.SetValue(ctrl, false);
                    BscRestoreBindingsField?.SetValue(ctrl, false);
                };

                go.SetActive(true);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"AttachNativeBossSceneController warning: {ex.Message}");
            }
        }

        private static void ActivateNamedObjectInScene(Scene scene, string objectName)
        {
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(objectName)) return;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null) continue;
                foreach (var tf in root.GetComponentsInChildren<Transform>(true))
                {
                    if (tf != null && string.Equals(tf.name, objectName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!tf.gameObject.activeSelf)
                        {
                            tf.gameObject.SetActive(true);
                            GodhomePlugin.Log.LogInfo($"[Godhome Arena] Activated '{objectName}' in '{scene.name}'.");
                        }
                    }
                }
            }
        }

        private static void SkipPreBossWaves(Scene scene, BossEntry boss)
        {
            if (boss.SkipWavePaths == null || boss.SkipWavePaths.Length == 0) return;

            int skipped = 0;
            var skipSet = new HashSet<string>(boss.SkipWavePaths, StringComparer.OrdinalIgnoreCase);

            var battleScenes = UnityEngine.Object.FindObjectsByType<BattleScene>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var bs in battleScenes)
            {
                if (bs == null || bs.waves == null || bs.waves.Count == 0) continue;

                var toRemove = new List<BattleWave>();
                for (int i = 0; i < bs.waves.Count; i++)
                {
                    var w = bs.waves[i];
                    if (w == null) continue;
                    string fullPath = GetHierarchyPath(w.transform);
                    bool match = skipSet.Contains(fullPath) || skipSet.Any(p => fullPath.EndsWith(p, StringComparison.OrdinalIgnoreCase));
                    if (match)
                    {
                        toRemove.Add(w);
                    }
                }

                // Safety: never remove ALL waves from a BattleScene!
                if (toRemove.Count > 0 && toRemove.Count < bs.waves.Count)
                {
                    foreach (var w in toRemove)
                    {
                        bs.waves.Remove(w);
                        // Disable all children inside the skipped wave AND deactivate the wave object itself
                        // (prevents skipped Wave Starter FSMs / trash minions from interfering with the boss wave!)
                        foreach (Transform child in w.transform)
                        {
                            if (child != null && child.gameObject.activeSelf)
                                child.gameObject.SetActive(false);
                        }
                        if (w.gameObject.activeSelf)
                            w.gameObject.SetActive(false);
                        skipped++;
                    }
                }
            }

            if (skipped > 0)
            {
                GodhomePlugin.Log.LogInfo($"[Godhome Arena] Skipped {skipped} pre-boss trash wave(s) for {boss.DisplayName}.");
            }
        }

        private static void ApplyBossFsmPatches(Scene scene, BossEntry boss)
        {
            var fsms = UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var fsm in fsms)
            {
                if (fsm == null || fsm.Fsm == null || fsm.gameObject == null) continue;
                string path = GetHierarchyPath(fsm.transform);
                string fn = fsm.FsmName ?? "";

                switch (boss.Id)
                {
                    case "moss_mother":
                        // Pre-break Moss Vine Cluster entrance walls so Tut_03 is immediately lit and open!
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            (fsm.gameObject.name == "Moss Vine Cluster" || fsm.gameObject.name == "Moss Vine Cluster (1)"))
                        {
                            if (fsm.Fsm.GetState("Activated") != null)
                            {
                                fsm.Fsm.StartState = "Activated";
                                if (fsm.Fsm.Initialized) fsm.Fsm.SetState("Activated");
                            }
                        }
                        break;

                    case "moss_mother_duo":
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            fsm.gameObject.name == "Moss Vine Cluster (2)")
                        {
                            if (fsm.Fsm.GetState("Activated") != null)
                            {
                                fsm.Fsm.StartState = "Activated";
                                if (fsm.Fsm.Initialized) fsm.Fsm.SetState("Activated");
                            }
                        }
                        break;

                    case "grand_mother_silk":
                        if (fn.Equals("Phase Control", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Silk Boss", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            var deathHit = fsm.Fsm.GetState("Death Hit");
                            if (deathHit != null) TerminalBossDeathAction.Install(deathHit, cutOutgoing: true);
                        }
                        if (fsm.gameObject.name == "Challenge Region")
                        {
                            fsm.gameObject.SetActive(false);
                        }
                        break;

                    case "summoned_saviour":
                        // Skip Steel Servant intro dialogue straight into Summon Start!
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            fsm.gameObject.name == "Steel Servant Scene")
                        {
                            RedirectTransition(fsm.Fsm, "Init", "COMPLETED", "Idle");
                            RedirectTransition(fsm.Fsm, "Idle", "ENTER", "Summon Start");
                        }
                        break;

                    case "first_sinner":
                        // Auto-run the Bind sequence immediately without requiring the player to hold Bind!
                        if (fn.Equals("Inspection", StringComparison.OrdinalIgnoreCase) &&
                            fsm.gameObject.name == "Shrine First Weaver")
                        {
                            RedirectTransition(fsm.Fsm, "Bind Prepare Refight", "FINISHED", "Bind Start");
                        }
                        break;

                    case "widow":
                        // Skip mashing Bind at the end of Widow straight into Final Bind Burst!
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            fsm.gameObject.name == "Spinner Boss")
                        {
                            RedirectTransition(fsm.Fsm, "Hornet Connect", "FINISHED", "Final Bind Burst");
                        }
                        break;

                    case "phantom":
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Phantom", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Skip final parry tutorial & auto-equip reward: jump FINAL BLOCK -> Death Explode and end cleanly!
                            RedirectTransition(fsm.Fsm, null, "FINAL BLOCK", "Death Explode");
                            var deathExplode = fsm.Fsm.GetState("Death Explode");
                            if (deathExplode != null) TerminalBossDeathAction.Install(deathExplode, cutOutgoing: true);
                        }
                        else if (fn.Equals("Death Control", StringComparison.OrdinalIgnoreCase) &&
                                 path.IndexOf("Phantom", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            RedirectTransition(fsm.Fsm, "Idle", "ZERO HP", "Send");
                        }
                        break;

                    case "unravelled":
                        // Skip pre-boss husk wave straight to The Unravelled (P3 Pause)!
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.EndsWith("Boss Scene", StringComparison.OrdinalIgnoreCase))
                        {
                            RedirectTransition(fsm.Fsm, "Encountered Start", "FINISHED", "P3 Pause");
                            RedirectTransition(fsm.Fsm, "Boss Title", "FINISHED", "P3 Pause");
                            var deathExplode = fsm.Fsm.GetState("Death Explode");
                            if (deathExplode != null) TerminalBossDeathAction.Install(deathExplode, cutOutgoing: false);
                        }
                        break;

                    case "great_conchflies":
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.EndsWith("Boss Scene", StringComparison.OrdinalIgnoreCase))
                        {
                            var killFinal = fsm.Fsm.GetState("Kill Final Driller");
                            if (killFinal != null) TerminalBossDeathAction.Install(killFinal, cutOutgoing: false);
                        }
                        break;

                    case "savage_beastfly_2":
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            fsm.gameObject.name.IndexOf("Bone Flyer Giant", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!fsm.Fsm.Initialized)
                            {
                                try { fsm.Fsm.InitData(); } catch { }
                            }
                            var rematchReady = fsm.Fsm.GetState("Rematch Ready");
                            if (rematchReady != null)
                            {
                                if (!rematchReady.ActionsLoaded || rematchReady.Actions == null || rematchReady.Actions.Length == 0)
                                {
                                    try { rematchReady.LoadActions(); } catch { }
                                }

                                var acts = rematchReady.Actions;
                                if (acts != null && acts.Length > 1)
                                {
                                    int alertIdx = -1;
                                    for (int i = 0; i < acts.Length - 1; i++)
                                    {
                                        if (acts[i] != null &&
                                            acts[i].GetType().Name.IndexOf("CheckAlertRange", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            alertIdx = i;
                                            break;
                                        }
                                    }
                                    if (alertIdx >= 0)
                                    {
                                        var reordered = new FsmStateAction[acts.Length];
                                        int dst = 0;
                                        for (int i = 0; i < acts.Length; i++)
                                        {
                                            if (i != alertIdx) reordered[dst++] = acts[i];
                                        }
                                        reordered[dst] = acts[alertIdx];
                                        rematchReady.Actions = reordered;
                                        GodhomePlugin.Log.LogInfo(
                                            $"[Godhome Arena] Reordered 'Rematch Ready' on '{fsm.gameObject.name}' (moved {acts[alertIdx].GetType().Name} from [{alertIdx}] to [{dst}]).");
                                    }
                                }
                            }

                            // Belt-and-suspenders: ensure Final Slam is true so Choice can never fall into Ant_19's DOOR SLAM loop
                            // or re-trigger Intro Roar + DisplayBossTitle mid-fight!
                            var finalSlamVar = fsm.FsmVariables?.FindFsmBool("Final Slam");
                            if (finalSlamVar != null) finalSlamVar.Value = true;
                        }
                        break;

                    case "karmelita":
                        // Skip the 4 pre-boss hunter dance waves straight into Karmelita!
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Hunter Queen", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            RedirectTransition(fsm.Fsm, "Battle Roar End", "FINISHED", "Launch In Antic");
                            RedirectTransition(fsm.Fsm, "Battle Dance", "FINISHED", "Launch In Antic");
                        }
                        if (fsm.gameObject.name == "Challenge Region")
                        {
                            fsm.gameObject.SetActive(false);
                        }
                        // Belt-and-suspenders: disable the pre-boss minion BattleScene so zero ant waves can ever spawn!
                        if (fsm.gameObject.name == "Battle Scene" &&
                            path.IndexOf("Boss Scene", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            var bs = fsm.GetComponent<BattleScene>();
                            if (bs != null) bs.enabled = false;
                        }
                        break;

                    case "captain_blueblood_final":
                        // Ensure Ocean Parent Hazard rises cleanly without stalling free-camera mode!
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Ocean Parent Hazard", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            RedirectTransition(fsm.Fsm, "Init", "FINISHED", "Rise Fast");
                            var camCtrl = fsm.transform.Find("Cam Controller");
                            if (camCtrl != null) camCtrl.gameObject.SetActive(false);
                        }
                        break;

                    case "garmond_zaza":
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Garmond Fighter", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Prevent walking/falling out of spar range from cancelling the duel
                            RedirectTransition(fsm.Fsm, "Check Spar Unalert", "UNALERT", "Sing Capture?");
                            RedirectTransition(fsm.Fsm, "Check Spar Unalert 2", "UNALERT", "Chase Target");
                            var deathHit = fsm.Fsm.GetState("Death Hit");
                            if (deathHit != null) TerminalBossDeathAction.Install(deathHit, cutOutgoing: false);
                        }
                        break;

                    case "shakra":
                        if (fn.Equals("Dialogue", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Mapper Spar NPC", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Patch Init -> Idle BEFORE Start() runs so Shakra NEVER goes away to wait for the call bell!
                            RedirectTransition(fsm.Fsm, "Init", "FINISHED", "Idle");
                            RedirectTransition(fsm.Fsm, "Convo Check", "MEET", "End Dialogue 2");
                            RedirectTransition(fsm.Fsm, "Convo Check", "REOFFER", "End Dialogue 2");
                            RedirectTransition(fsm.Fsm, "Convo Check", "RESPAWNED", "End Dialogue 2");
                            RedirectTransition(fsm.Fsm, "Convo Check", "SHAKRA DEFEATED", "End Dialogue 2");
                        }
                        else if (fn.Equals("Attack Enemies", StringComparison.OrdinalIgnoreCase) &&
                                 path.IndexOf("Mapper Spar NPC", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            var defStart = fsm.Fsm.GetState("Defeat Start");
                            if (defStart != null) TerminalBossDeathAction.Install(defStart, cutOutgoing: false);
                        }
                        break;

                    case "huge_flea":
                        if (fn.Equals("Control", StringComparison.OrdinalIgnoreCase) &&
                            path.IndexOf("Giant Flea", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!fsm.gameObject.activeSelf) fsm.gameObject.SetActive(true);
                            var stun = fsm.Fsm.GetState("Stun");
                            if (stun != null) TerminalBossDeathAction.Install(stun, cutOutgoing: false);
                        }
                        break;
                }
            }
        }

        private static void SealArenaExitsAndInteractables(Scene scene, BossEntry boss)
        {
            int sealedExits = 0;

            // 1. Seal all scene edge TransitionPoints (except our own door_dreamEnter) with invisible walls
            var transitions = UnityEngine.Object.FindObjectsByType<TransitionPoint>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var tp in transitions)
            {
                if (tp == null || tp.gameObject == null) continue;
                if (tp.gameObject.name == DreamEnterGateName) continue;
                if (string.Equals(tp.gameObject.scene.name, Hub.GodhomeHubBuilder.HubSceneName, StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    if (tp.isADoor)
                    {
                        tp.SetIsInactive(true);
                        sealedExits++;
                    }
                    else
                    {
                        var col = tp.GetComponent<Collider2D>();
                        if (col != null && col.enabled && col.isTrigger)
                        {
                            Bounds b = col.bounds;
                            col.enabled = false;

                            // Place a thin invisible terrain wall where the exit trigger was so Hornet stays in-arena
                            if (b.size.x > 0.1f && b.size.y > 0.1f && tp.transform.Find("GodhomeExitSealWall") == null)
                            {
                                var wall = new GameObject("GodhomeExitSealWall");
                                wall.transform.SetParent(tp.transform, false);
                                wall.transform.position = b.center;
                                wall.layer = TerrainLayer;
                                var box = wall.AddComponent<BoxCollider2D>();
                                box.size = new Vector2(Mathf.Max(0.6f, b.size.x), Mathf.Max(0.6f, b.size.y));
                                box.isTrigger = false;
                            }
                            sealedExits++;
                        }
                    }
                }
                catch { }
            }

            // 2. Disable unrelated RestBenches/chests/NPCs in boss arenas (preserve boss-owned interactables & First Sinner shrine!)
            bool keepShrine = boss.Id == "first_sinner" || boss.Id == "pinstress" || boss.Id == "shakra" || boss.Id == "garmond_zaza";
            if (!keepShrine)
            {
                var interactables = UnityEngine.Object.FindObjectsByType<InteractableBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var inter in interactables)
                {
                    if (inter == null || inter.gameObject == null) continue;
                    if (inter is TransitionPoint) continue;
                    string n = inter.gameObject.name ?? "";
                    if (n.IndexOf("Challenge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Shrine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Silk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Bind", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    if (inter.GetComponentInParent<HealthManager>() != null) continue;

                    try { inter.Deactivate(false); } catch { }
                }
            }

            if (sealedExits > 0)
            {
                GodhomePlugin.Log.LogInfo($"[Godhome Arena] Sealed {sealedExits} exit(s) in '{scene.name}'.");
            }
        }

        private static readonly FieldInfo BattleSceneStartedField =
            AccessTools.Field(typeof(BattleScene), "started");
        private static readonly MethodInfo Trigger2dEventEnterMethod =
            AccessTools.Method(typeof(HutongGames.PlayMaker.Actions.Trigger2dEvent), "TriggerEnter2D");

        private static bool IsFsmEnterListener(FsmStateAction a)
        {
            if (a == null || !a.Enabled) return false;
            if (a is HutongGames.PlayMaker.Actions.Trigger2dEvent t)
                return t.trigger == Trigger2DType.OnTriggerEnter2D;
            return a is HutongGames.PlayMaker.Actions.Trigger2dEventLayer l &&
                   l.trigger == PlayMakerUnity2d.Trigger2DType.OnTriggerEnter2D;
        }

        /// <summary>
        /// Replays OnTriggerEnter2D for any overlapping PlayMaker Trigger2dEvent / Trigger2dEventLayer
        /// actions once Hornet is in position inside a custom door_dreamEnter arena (e.g. Cogwork Dancers'
        /// Dancer Control or Crawfather's Battle Start). Solves missed trigger entries when spawning
        /// directly inside a boss arena trigger box before its FSM enters its waiting state!
        /// </summary>
        public static System.Collections.IEnumerator ReplayOverlappingFsmEnterTriggersRoutine(BossEntry boss)
        {
            if (boss == null || !boss.HasCustomDreamEntry) yield break;
            if (boss.Id == "karmelita" || boss.Id == "shakra" || boss.Id == "garmond_zaza" ||
                boss.Id == "disgraced_chef" || boss.Id == "captain_blueblood_final")
                yield break;

            var mgr = GodhomeManager.Instance;
            if (mgr == null) yield break;
            string bossId = boss.Id;

            float waitPos = 0f;
            while (waitPos < 6f && mgr.IsInGodhomeFight && mgr.CurrentBoss?.Id == bossId)
            {
                var h = HeroController.instance;
                if (h != null && h.isHeroInPosition)
                    break;
                yield return null;
                waitPos += Time.unscaledDeltaTime;
            }

            var fired = new HashSet<FsmStateAction>();
            var hits = new List<Collider2D>();
            var touching = new HashSet<GameObject>();
            var filter = new ContactFilter2D { useTriggers = true };

            float watchLeft = 3.2f;
            while (watchLeft > 0f && mgr.IsInGodhomeFight && mgr.CurrentBoss?.Id == bossId)
            {
                yield return new WaitForFixedUpdate();
                watchLeft -= Time.fixedDeltaTime;

                var hero = HeroController.instance;
                if (hero == null || !hero.isHeroInPosition) continue;
                var heroCol = hero.GetComponent<Collider2D>();
                if (heroCol == null) continue;

                try
                {
                    hits.Clear();
                    touching.Clear();
                    heroCol.Overlap(filter, hits);
                    for (int i = 0; i < hits.Count; i++)
                    {
                        var c = hits[i];
                        if (c == null || !c.enabled || !c.isTrigger) continue;
                        string sName = c.gameObject.scene.name;
                        if (!string.Equals(sName, boss.SceneName, StringComparison.OrdinalIgnoreCase) &&
                            (string.IsNullOrEmpty(boss.ForceAdditiveScene) ||
                             !string.Equals(sName, boss.ForceAdditiveScene, StringComparison.OrdinalIgnoreCase)))
                            continue;

                        touching.Add(c.gameObject);
                        if (c.attachedRigidbody != null)
                            touching.Add(c.attachedRigidbody.gameObject);
                    }

                    if (touching.Count == 0) continue;

                    var fsms = UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                    for (int i = 0; i < fsms.Length; i++)
                    {
                        var pm = fsms[i];
                        if (pm == null || !pm.isActiveAndEnabled || pm.Fsm == null || pm.Fsm.Finished || pm.Fsm.ActiveState == null)
                            continue;

                        string pmScene = pm.gameObject.scene.name;
                        if (!string.Equals(pmScene, boss.SceneName, StringComparison.OrdinalIgnoreCase) &&
                            (string.IsNullOrEmpty(boss.ForceAdditiveScene) ||
                             !string.Equals(pmScene, boss.ForceAdditiveScene, StringComparison.OrdinalIgnoreCase)))
                            continue;

                        var st = pm.Fsm.ActiveState;
                        var actions = st.Actions;
                        if (actions == null) continue;

                        for (int j = 0; j < actions.Length; j++)
                        {
                            var a = actions[j];
                            if (!IsFsmEnterListener(a) || fired.Contains(a)) continue;

                            GameObject target = a is HutongGames.PlayMaker.Actions.Trigger2dEvent t
                                ? pm.Fsm.GetOwnerDefaultTarget(t.gameObject)
                                : pm.gameObject;
                            if (target == null || !touching.Contains(target)) continue;

                            fired.Add(a);
                            if (a is HutongGames.PlayMaker.Actions.Trigger2dEvent te)
                            {
                                Trigger2dEventEnterMethod?.Invoke(te, new object[] { heroCol });
                            }
                            else
                            {
                                a.DoTriggerEnter2D(heroCol);
                            }

                            GodhomePlugin.Log.LogInfo(
                                $"[Godhome Arena] Replayed FSM TriggerEnter2D on '{pm.gameObject.name}::{pm.FsmName}' [{st.Name}] -> '{pm.ActiveStateName}' in '{pmScene}'.");

                            if (pm.Fsm == null || pm.Fsm.ActiveState != st)
                                break;
                        }
                    }
                }
                catch { }
            }
        }

        private static void TriggerOverlappingBattleScenes(Scene scene)
        {
            var hero = HeroController.instance;
            if (hero == null) return;
            var heroCol = hero.GetComponent<Collider2D>();
            if (heroCol == null) return;

            Vector3 heroPos = hero.transform.position;
            var battleScenes = UnityEngine.Object.FindObjectsByType<BattleScene>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var bs in battleScenes)
            {
                if (bs == null || !bs.isActiveAndEnabled) continue;

                bool overlaps = false;
                foreach (var c in bs.GetComponentsInChildren<Collider2D>(false))
                {
                    if (c != null && c.enabled && c.isTrigger &&
                        (c.bounds.Intersects(heroCol.bounds) ||
                         c.bounds.Contains(new Vector3(heroPos.x, heroPos.y, c.bounds.center.z))))
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (!overlaps) continue;

                try
                {
                    AccessTools.Method(typeof(BattleScene), "OnTriggerEnter2D")?.Invoke(bs, new object[] { heroCol });
                }
                catch { }

                // If BattleScene STILL hasn't started (e.g. Tut_03 Moss Mother door staying open when spawning inside!),
                // invoke StartBattle() directly so arena gates lock immediately!
                try
                {
                    bool alreadyStarted = BattleSceneStartedField != null && (bool)BattleSceneStartedField.GetValue(bs);
                    if (!alreadyStarted)
                    {
                        bs.StartBattle();
                        GodhomePlugin.Log.LogInfo($"[Godhome Arena] Directly started overlapping BattleScene '{bs.name}' in '{scene.name}'.");
                    }
                }
                catch { }
            }
        }

        private static void RedirectTransition(Fsm fsm, string fromStateName, string eventName, string toStateName)
        {
            if (fsm == null || string.IsNullOrEmpty(eventName) || string.IsNullOrEmpty(toStateName)) return;
            var target = fsm.GetState(toStateName);
            if (target == null) return;

            if (string.IsNullOrEmpty(fromStateName))
            {
                // Global transitions
                if (fsm.GlobalTransitions != null)
                {
                    foreach (var tr in fsm.GlobalTransitions)
                    {
                        if (tr != null && string.Equals(tr.EventName, eventName, StringComparison.OrdinalIgnoreCase))
                        {
                            tr.ToState = toStateName;
                            tr.ToFsmState = target;
                        }
                    }
                }
                return;
            }

            var st = fsm.GetState(fromStateName);
            if (st == null || st.Transitions == null) return;
            foreach (var tr in st.Transitions)
            {
                if (tr != null && string.Equals(tr.EventName, eventName, StringComparison.OrdinalIgnoreCase))
                {
                    tr.ToState = toStateName;
                    tr.ToFsmState = target;
                }
            }
        }

        private static string GetHierarchyPath(Transform t)
        {
            if (t == null) return "";
            var stack = new Stack<string>();
            while (t != null)
            {
                stack.Push(t.name);
                t = t.parent;
            }
            return string.Join("/", stack);
        }

        private static readonly FieldInfo RemaskerInverseField =
            AccessTools.Field(typeof(Remasker), "inverse");
        private static readonly FieldInfo RemaskerIsCoveredField =
            AccessTools.Field(typeof(Remasker), "isCovered");
        private static readonly MethodInfo RemaskerStopFadeMethod =
            AccessTools.Method(typeof(Remasker), "StopFadeWatchRoutine");
        private static readonly FieldInfo DarknessRegionLevelField =
            AccessTools.Field(typeof(DarknessRegion), "darknessLevel");

        /// <summary>
        /// Uncovers foreground black room masks (Remasker, MaskerBlackout, unmasker FSMs) and clears
        /// pitch-black cave DarknessRegions when Hornet spawns directly inside a boss arena via door_dreamEnter
        /// (skipping corridor unmask/light triggers!).
        /// </summary>
        public static void UncoverArenaMasksAndLighting(Scene scene, bool localOnly = false)
        {
            try
            {
                var hero = HeroController.instance;
                Vector3 heroPos = hero != null ? hero.transform.position : Vector3.zero;
                int uncoveredMasks = 0;

                // 1. Force-uncover any covered non-inverted Remasker overlapping or close to Hornet's arena!
                var remaskers = UnityEngine.Object.FindObjectsByType<Remasker>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var rm in remaskers)
                {
                    if (rm == null || (localOnly && rm.gameObject.scene != scene)) continue;
                    bool isInverse = RemaskerInverseField != null && (bool)RemaskerInverseField.GetValue(rm);
                    if (isInverse) continue;

                    bool overlapsArena = false;
                    var cols = rm.GetComponentsInChildren<Collider2D>(true);
                    if (cols != null && cols.Length > 0)
                    {
                        foreach (var c in cols)
                        {
                            if (c == null) continue;
                            Bounds b = c.bounds;
                            if (b.size.sqrMagnitude > 0.01f)
                            {
                                Bounds expanded = new Bounds(b.center, b.size + new Vector3(28f, 24f, 20f));
                                if (expanded.Contains(new Vector3(heroPos.x, heroPos.y, b.center.z)))
                                {
                                    overlapsArena = true;
                                    break;
                                }
                            }
                        }
                    }
                    else if (Vector2.Distance(rm.transform.position, heroPos) <= 45f)
                    {
                        overlapsArena = true;
                    }

                    bool isCovered = RemaskerIsCoveredField != null && (bool)RemaskerIsCoveredField.GetValue(rm);
                    if (overlapsArena && (isCovered || !rm.ForceUncovered))
                    {
                        rm.ForceUncovered = true;
                        try { RemaskerStopFadeMethod?.Invoke(rm, null); } catch { }
                        // Also clear any black cover renderers directly under this Remasker so it never lingers dark
                        foreach (var sr in rm.GetComponentsInChildren<SpriteRenderer>(true))
                        {
                            if (sr != null && sr.color.a > 0.02f)
                                sr.color = new Color(sr.color.r, sr.color.g, sr.color.b, 0f);
                        }
                        uncoveredMasks++;
                    }
                }

                // 2. Clear any MaskerBlackout overlapping the arena
                var blackouts = UnityEngine.Object.FindObjectsByType<MaskerBlackout>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var mb in blackouts)
                {
                    if (mb == null || (localOnly && mb.gameObject.scene != scene)) continue;
                    bool near = Vector2.Distance(mb.transform.position, heroPos) <= 45f;
                    foreach (var c in mb.GetComponentsInChildren<Collider2D>(true))
                    {
                        if (c != null && c.bounds.size.sqrMagnitude > 0.01f &&
                            c.bounds.Contains(new Vector3(heroPos.x, heroPos.y, c.bounds.center.z)))
                        {
                            near = true;
                            break;
                        }
                    }
                    if (near)
                    {
                        mb.gameObject.SetActive(false);
                        uncoveredMasks++;
                    }
                }

                // 3. Trigger any PlayMaker "unmasker" FSMs covering the arena
                var allFsms = UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var fsm in allFsms)
                {
                    if (fsm == null || (localOnly && fsm.gameObject.scene != scene) || !string.Equals(fsm.FsmName, "unmasker", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (Vector2.Distance(fsm.transform.position, heroPos) <= 40f)
                    {
                        fsm.SendEvent("UNCOVER");
                        uncoveredMasks++;
                    }
                }

                // 4. Neutralize pitch-dark DarknessRegion / CustomSceneManager.darknessLevel >= 2 so boss arenas are clearly visible!
                bool clearedDarkness = false;
                var darkRegions = UnityEngine.Object.FindObjectsByType<DarknessRegion>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var dr in darkRegions)
                {
                    if (dr == null || (localOnly && dr.gameObject.scene != scene)) continue;
                    int lvl = DarknessRegionLevelField != null ? (int)DarknessRegionLevelField.GetValue(dr) : 2;
                    if (lvl >= 1)
                    {
                        bool near = Vector2.Distance(dr.transform.position, heroPos) <= 50f;
                        foreach (var c in dr.GetComponentsInChildren<Collider2D>(true))
                        {
                            if (c != null && c.bounds.size.sqrMagnitude > 0.01f &&
                                c.bounds.Contains(new Vector3(heroPos.x, heroPos.y, c.bounds.center.z)))
                            {
                                near = true;
                                break;
                            }
                        }
                        if (near)
                        {
                            dr.gameObject.SetActive(false);
                            clearedDarkness = true;
                        }
                    }
                }

                var csm = UnityEngine.Object.FindFirstObjectByType<CustomSceneManager>();
                if (csm != null && (!localOnly || csm.gameObject.scene == scene) && csm.darknessLevel >= 2)
                {
                    csm.darknessLevel = 0;
                    clearedDarkness = true;
                }

                if (hero != null && hero.vignetteFSM != null)
                {
                    var dInt = hero.vignetteFSM.FsmVariables?.FindFsmInt("Darkness Level");
                    if (dInt != null && (dInt.Value >= 2 || (clearedDarkness && dInt.Value > 0)))
                    {
                        dInt.Value = 0;
                        hero.vignetteFSM.SendEvent("SCENE RESET");
                        clearedDarkness = true;
                    }
                }

                if (uncoveredMasks > 0 || clearedDarkness)
                {
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome Arena] Uncovered {uncoveredMasks} arena mask(s) (clearedDarkness={clearedDarkness}) in '{scene.name}'.");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"UncoverArenaMasksAndLighting warning ({scene.name}): {ex.Message}");
            }
        }

        /// <summary>
        /// Checks whether an additive boss sub-scene MUST be force-loaded for the current Godhome boss fight
        /// (e.g. Greymoor_08_mapper for Shakra, Bone_05_boss for Bell Beast, Ward_02_boss for The Unravelled).
        /// </summary>
        public static bool ShouldForceAdditiveLoader(SceneAdditiveLoadConditional loader)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !mgr.IsInGodhomeFight || mgr.CurrentBoss == null || loader == null) return false;
            string want = mgr.CurrentBoss.ForceAdditiveScene;
            if (string.IsNullOrEmpty(want)) return false;

            string mainScene = SalcSceneNameField?.GetValue(loader) as string ?? "";
            return string.Equals(mainScene, want, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Checks whether an additive sub-scene should be blocked during the current Godhome boss fight
        /// (e.g. Greymoor_08_boss during Shakra so Moorwing does not interrupt the duel!).
        /// </summary>
        public static bool ShouldBlockAdditiveLoader(SceneAdditiveLoadConditional loader)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !mgr.IsInGodhomeFight || mgr.CurrentBoss == null) return false;
            var blocked = mgr.CurrentBoss.BlockedAdditiveScenes;
            if (blocked == null || blocked.Length == 0 || loader == null) return false;

            string mainScene = SalcSceneNameField?.GetValue(loader) as string ?? "";
            string altScene = SalcAltSceneNameField?.GetValue(loader) as string ?? "";

            foreach (var b in blocked)
            {
                if (string.Equals(mainScene, b, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(altScene, b, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }

    [HarmonyPatch]
    public static class ArenaEnhancementPatches
    {
        /// <summary>
        /// Suppress zone/area title banners (e.g. "Greymoor", "Bone Bottom") when entering boss arenas
        /// or Pantheon rest rooms in Godhome Mode — Boss Title cards remain 100% intact!
        /// </summary>
        [HarmonyPatch(typeof(AreaTitleController), nameof(AreaTitleController.Play))]
        [HarmonyPrefix]
        public static bool AreaTitleController_Play_Prefix()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && GodhomeManager.IsGodhomeModeActive &&
                (mgr.IsInGodhomeFight || mgr.State == GodhomeRunState.PantheonBenchRest))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Force-load required additive boss sub-scenes (e.g. Greymoor_08_mapper for Shakra!) and
        /// block conflicting additive sub-scenes (e.g. Greymoor_08_boss during Shakra's duel).
        /// </summary>
        [HarmonyPatch(typeof(SceneAdditiveLoadConditional), "TryTestLoad")]
        [HarmonyPrefix]
        public static bool SceneAdditiveLoadConditional_TryTestLoad_Prefix(
            SceneAdditiveLoadConditional __instance,
            ref bool __result,
            ref bool ___loadAlt)
        {
            if (__instance != null && Challenge.ChallengeEnemyVault.IsDonor(__instance.gameObject.scene))
            {
                __result = false;
                return false;
            }
            if (ArenaEnhancements.ShouldForceAdditiveLoader(__instance))
            {
                ___loadAlt = false;
                __result = true;
                return false;
            }
            if (ArenaEnhancements.ShouldBlockAdditiveLoader(__instance))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}
