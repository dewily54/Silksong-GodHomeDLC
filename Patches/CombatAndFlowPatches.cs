// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using HarmonyLib;
using SilkSongGodHome.Challenge;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.UI;
using SilkSongGodHome.Util;
using UnityEngine;

namespace SilkSongGodHome.Patches
{
    /// <summary>
    /// Enforces Godhome difficulty scaling (Ascended 2x damage, Radiant 1-hit death),
    /// Silksong Bindings (Needle / Mask / Silk / Tools), non-lethal Godhome death return,
    /// infinite Rosaries/Shards/Tools, clean HUD currency hiding, and mouse cursor unlock
    /// whenever the Godhome Sanctuary Menu is open.
    /// </summary>
    [HarmonyPatch]
    public static class CombatAndFlowPatches
    {
        /// <summary>
        /// Silksong loads Addressables scenes additively (not LoadSceneMode.Single),
        /// so hooking GameManager.FinishedEnteringScene guarantees our Godhome Manager
        /// and Hub Builder fire on EVERY single room entry (initial load, bosses, Hub)!
        /// </summary>
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.FinishedEnteringScene))]
        [HarmonyPostfix]
        public static void GameManager_FinishedEnteringScene_Postfix(GameManager __instance)
        {
            if (__instance == null) return;
            string sceneName = __instance.GetSceneNameString();
            if (string.IsNullOrEmpty(sceneName)) return;

            GodhomeManager.Instance?.NotifyEnteredScene(sceneName);
            SilkSongGodHome.Hub.GodhomeHubBuilder.Instance?.NotifyEnteredScene(sceneName);
        }

        private static readonly System.Reflection.FieldInfo InputHandlerControllerPressedField =
            AccessTools.Field(typeof(InputHandler), "_controllerPressed");
        private static Vector3 _lastPauseMousePos;
        private static readonly System.Reflection.FieldInfo UiManagerIsFadingMenuField =
            AccessTools.Field(typeof(UIManager), "isFadingMenu");

        /// <summary>
        /// Keep the mouse cursor visible and unlocked whenever the Godhome Menu or native
        /// Godhome Pause/Options screens are open, so mouse hover/click/scroll ALWAYS works!
        /// </summary>
        [HarmonyPatch(typeof(InputHandler), "SetCursorEnabled")]
        [HarmonyPrefix]
        public static void InputHandler_SetCursorEnabled_Prefix(ref bool isEnabled)
        {
            isEnabled = ResolveCursorVisible(isEnabled);
        }

        /// <summary>
        /// F6 IMGUI menu: always mouse-driven (cursor visible). Any other menu (vanilla or Godhome Settings):
        /// keyboard/gamepad navigation hides the cursor, only REAL mouse movement shows it.
        /// </summary>
        private static bool ResolveCursorVisible(bool requested)
        {
            if (ChallengeArenaEditor.WantsEditorCursor) return true;
            if (GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen)
                return true;

            if (GodhomeCursorState.KeyboardMode)
                return false;

            if (GodhomePauseMenu.IsAnyGodhomeScreenOpen)
                return true;

            return requested;
        }

        [HarmonyPatch(typeof(InputHandler), "SetCursorVisible")]
        [HarmonyPrefix]
        public static void InputHandler_SetCursorVisible_Prefix(ref bool value)
        {
            value = ResolveCursorVisible(value);
        }

        // InputHandler.Update starts this coroutine directly, bypassing UIManager.
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.PauseGameToggle), new[] { typeof(bool) })]
        [HarmonyPrefix]
        public static bool GameManager_PauseGameToggle_Prefix(ref IEnumerator __result)
        {
            if (!ChallengeArenaEditor.TryHandleSpawnBack()) return true;
            __result = EmptyCoroutine();
            return false;
        }

        /// <summary>
        /// Immediately unlock mouse cursor and UI pointer input in Pause Menu / Godhome Screens
        /// when the user moves or clicks the mouse (even if WASD was held before pressing ESC).
        /// </summary>
        [HarmonyPatch(typeof(InputHandler), "Update")]
        [HarmonyPostfix]
        public static void InputHandler_Update_PauseMouseUnlock_Postfix(InputHandler __instance)
        {
            if (__instance == null) return;
            if (ChallengeArenaEditor.WantsEditorCursor)
            {
                ChallengeArenaEditor.ShowEditorCursor();
                return;
            }
            GodhomeCursorState.Tick();
            var gm = GameManager.instance;

            // Mouse mode in ANY menu (main menu Options, Godhome Settings, pause menu...): ALWAYS re-enable pointer input.
            // Entering Godhome Settings with the keyboard turns allowMouseInput off; when returning to the vanilla Options
            // screen nobody turned it back on, so the cursor appeared but hover/click did nothing.
            if (!GodhomeCursorState.KeyboardMode)
            {
                bool inMenuContext = gm == null || !gm.IsGameplayScene() || gm.isPaused ||
                                     GodhomePauseMenu.IsAnyGodhomeScreenOpen;
                if (inMenuContext)
                {
                    var uimGlobal = UIManager.instance;
                    if (uimGlobal != null && uimGlobal.inputModule != null && !uimGlobal.inputModule.allowMouseInput)
                        uimGlobal.inputModule.allowMouseInput = true;
                    if (Cursor.lockState != CursorLockMode.None)
                        Cursor.lockState = CursorLockMode.None;
                }
            }
            bool inPauseOrGodhomeUi =
                GodhomePauseMenu.IsAnyGodhomeScreenOpen ||
                (GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen) ||
                (gm != null && gm.isPaused);

            if (!inPauseOrGodhomeUi)
            {
                _lastPauseMousePos = Input.mousePosition;
                return;
            }

            // NOTE: while the cursor is Locked, Input.mousePosition never changes — use raw mouse axes too!
            Vector3 curPos = Input.mousePosition;
            float axisX = 0f, axisY = 0f;
            try
            {
                axisX = Input.GetAxisRaw("mouse x");
                axisY = Input.GetAxisRaw("mouse y");
            }
            catch { }
            bool mouseActivity = false;
            if (_lastPauseMousePos == Vector3.zero)
            {
                _lastPauseMousePos = curPos;
            }
            else
            {
                mouseActivity = (curPos - _lastPauseMousePos).sqrMagnitude > 25.0f ||
                                Mathf.Abs(axisX) > 0.08f || Mathf.Abs(axisY) > 0.08f ||
                                Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) ||
                                Mathf.Abs(Input.mouseScrollDelta.y) > 0.05f;
                if (mouseActivity) _lastPauseMousePos = curPos;
            }

            // Vanilla PauseGameToggle calls StopUIInput() AFTER the pause menu starts opening; on the very first pause
            // after loading a save this could leave allowMouseInput=false until a keyboard submit re-ran StartUIInput.
            // Once the pause menu is fully shown (not mid-fade), keep mouse UI input enabled.
            bool pauseMenuSettled = false;
            try
            {
                var uimChk = UIManager.instance;
                if (gm != null && gm.isPaused && uimChk != null && uimChk.pauseMenuScreen != null &&
                    uimChk.pauseMenuScreen.gameObject.activeInHierarchy)
                {
                    bool fading = UiManagerIsFadingMenuField != null && UiManagerIsFadingMenuField.GetValue(uimChk) is bool f && f;
                    var cg = uimChk.pauseMenuScreen.ScreenCanvasGroup;
                    pauseMenuSettled = !fading && (cg == null || (cg.alpha > 0.95f && cg.interactable));
                }
            }
            catch { }

            // Keyboard / gamepad mode in ANY menu: keep Silksong's own state machine in sync so the cursor stays hidden
            // and stationary-mouse hover can never hijack keyboard navigation.
            if (GodhomeCursorState.KeyboardMode && !(GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen))
            {
                try { InputHandlerControllerPressedField?.SetValue(null, true); } catch { }
                if (Cursor.visible) Cursor.visible = false;
                var uimKb = UIManager.instance;
                if (uimKb != null && uimKb.inputModule != null && uimKb.inputModule.allowMouseInput)
                    uimKb.inputModule.allowMouseInput = false;
                return;
            }

            // Mouse mode: GodhomeMenuInputGuard handles Godhome screens; vanilla menus continue below.
            if (GodhomePauseMenu.IsAnyGodhomeScreenOpen)
            {
                try { InputHandlerControllerPressedField?.SetValue(null, false); } catch { }
                if (!Cursor.visible) Cursor.visible = true;
                var uimMs = UIManager.instance;
                if (uimMs != null && uimMs.inputModule != null && !uimMs.inputModule.allowMouseInput)
                    uimMs.inputModule.allowMouseInput = true;
                return;
            }

            if (mouseActivity || pauseMenuSettled ||
                (GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen))
            {
                // Only force the mouse cursor visible on ACTUAL mouse movement/clicks (or when the mouse-driven
                // F6 IMGUI menu is open) — keep cursor hidden during keyboard/controller menu navigation!
                bool forceCursor = mouseActivity || (GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen);
                try
                {
                    if (forceCursor && InputHandlerControllerPressedField != null &&
                        InputHandlerControllerPressedField.GetValue(null) is bool cp && cp)
                    {
                        InputHandlerControllerPressedField.SetValue(null, false);
                    }
                }
                catch { }

                if (forceCursor && (!Cursor.visible || Cursor.lockState != CursorLockMode.None))
                {
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;
                }

                var uim = UIManager.instance;
                if (uim != null && uim.inputModule != null)
                {
                    bool kbMode = InputHandlerControllerPressedField != null &&
                                  InputHandlerControllerPressedField.GetValue(null) is bool cpNow && cpNow;
                    if (forceCursor && !uim.inputModule.allowMouseInput)
                    {
                        uim.inputModule.allowMouseInput = true;
                    }
                    else if (!forceCursor && !kbMode && pauseMenuSettled && !uim.inputModule.allowMouseInput)
                    {
                        uim.inputModule.allowMouseInput = true;
                    }
                }
            }
        }

        /// <summary>
        /// Runs right after screen fade-out, BEFORE the new scene loads additively:
        /// 1. Cleanly exits swimming/water controller state so Hornet NEVER arrives at the Hub
        ///    bench stuck in swimming mode after dying in water!
        /// 2. When transitioning into a boss scene, temporarily parks Hornet far off-screen
        ///    (-9999, -9999) until EnterScene places her at the entrance gate. This prevents
        ///    Hornet's leftover Cog_Bench coordinates (e.g. x=0..24, y=8.6) from overlapping a
        ///    boss arena's Trigger2D collider (like Plasmidia's Refight Range!) on Frame 0!
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.LeavingScene))]
        [HarmonyPostfix]
        public static void HeroController_LeavingScene_Postfix(HeroController __instance)
        {
            var mgr = GodhomeManager.Instance;
            if (__instance == null || mgr == null || !GodhomeManager.IsGodhomeModeActive) return;

            // Preserve our 13 extra Workshop statues in the session pool BEFORE GG_Workshop unloads!
            if (Hk1.Hk1Bridge.IsHk1GodhomeActive &&
                string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Hk1.Hk1Bridge.SceneWorkshop, System.StringComparison.OrdinalIgnoreCase))
            {
                Hk1.Hk1WorkshopStatues.ParkExtraStatuesBeforeLeavingWorkshop();
            }

            GodhomeManager.ForceExitWaterAndResetHeroState(__instance, resetControl: false);
            GodhomeManager.SanitizeHeroMovementState(__instance);

            if (mgr.State == GodhomeRunState.TransitioningToBoss)
            {
                // Final snapshot right as Hornet leaves the old boss room so a late Bind is NEVER lost!
                mgr.RefreshCarriedVitalsSnapshot();
                try
                {
                    __instance.transform.position = new Vector3(-9999f, -9999f, __instance.transform.position.z);
                    var rb = __instance.GetComponent<Rigidbody2D>();
                    if (rb != null) rb.linearVelocity = Vector2.zero;
                }
                catch { }
            }
        }

        /// <summary>
        /// In God Mode / Test Mode, prevent bosses/enemies/hazards from grabbing Hornet
        /// (fixes Phantom parry, Lace parry, animated grab combos, and worm-spike physics bugs!).
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.CanBeGrabbed), new System.Type[] { typeof(bool) })]
        [HarmonyPostfix]
        public static void HeroController_CanBeGrabbed_Postfix(ref bool __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsGodModeEnabled)
            {
                __result = false;
            }
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.CanBeBarnacleGrabbed))]
        [HarmonyPostfix]
        public static void HeroController_CanBeBarnacleGrabbed_Postfix(ref bool __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsGodModeEnabled)
            {
                __result = false;
            }
        }

        /// <summary>
        /// Block animated/cinematic special damage (Phantom parry, Lace parry, steam, multi-hit specials)
        /// when God Mode / Test Mode is enabled!
        /// </summary>
        [HarmonyPatch(typeof(HeroController), "DoSpecialDamage")]
        [HarmonyPrefix]
        public static bool HeroController_DoSpecialDamage_Prefix()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsGodModeEnabled)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// In God Mode / Test Mode, block ALL incoming hits at the HeroBox entry point BEFORE any
        /// DamageHero, damages_hero FSM, Phantom steam, worm spike, recoil, stun, or DieFromHazard
        /// callback can trigger and leave Hornet stuck/bugged!
        /// </summary>
        [HarmonyPatch(typeof(HeroBox), nameof(HeroBox.CheckForDamage))]
        [HarmonyPrefix]
        public static bool HeroBox_CheckForDamage_Prefix()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInvulnerableNow)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HeroBox), nameof(HeroBox.TakeDamageFromDamager))]
        [HarmonyPrefix]
        public static bool HeroBox_TakeDamageFromDamager_Prefix()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInvulnerableNow)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Block direct hazard deaths when God Mode OR 2s entry / victory transition invulnerability is active,
        /// AND immediately restore Hornet's control/gravity/recoil flags so she NEVER gets stuck!
        /// </summary>
        [HarmonyPatch(typeof(HeroController), "DieFromHazard")]
        [HarmonyPrefix]
        public static bool HeroController_DieFromHazard_Prefix(HeroController __instance, ref IEnumerator __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInvulnerableNow)
            {
                if (__instance != null)
                {
                    try
                    {
                        if (__instance.cState != null)
                        {
                            __instance.cState.hazardDeath = false;
                            __instance.cState.hazardRespawning = false;
                            __instance.cState.recoiling = false;
                            __instance.cState.recoilFrozen = false;
                            __instance.cState.dead = false;
                        }
                        __instance.IsStunned = false;
                        __instance.AffectedByGravity(true);
                        __instance.ResetGravity();
                        __instance.RegainControl();
                        __instance.StartAnimationControl();
                    }
                    catch { }
                }
                __result = EmptyCoroutine();
                return false;
            }
            return true;
        }

        private static bool ShouldAllowBattleScene(BattleScene instance)
        {
            if (ChallengeArenaEditor.Instance != null && ChallengeArenaEditor.Instance.IsEditing)
                return false;
            if (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying)
                return ChallengeRoomRunner.Instance.AllowNativeBattleSceneExecution(instance);
            return true;
        }

        [HarmonyPatch(typeof(BattleScene), "OnTriggerEnter2D")]
        [HarmonyPrefix]
        public static bool BattleScene_OnTriggerEnter2D_Prefix(BattleScene __instance)
        {
            return ShouldAllowBattleScene(__instance);
        }

        [HarmonyPatch(typeof(BattleScene), nameof(BattleScene.StartBattle))]
        [HarmonyPrefix]
        public static bool BattleScene_StartBattle_Prefix(BattleScene __instance)
        {
            return ShouldAllowBattleScene(__instance);
        }

        [HarmonyPatch(typeof(BattleScene), nameof(BattleScene.DoStartBattle))]
        [HarmonyPrefix]
        public static bool BattleScene_DoStartBattle_Prefix(BattleScene __instance, ref IEnumerator __result)
        {
            var runner = ChallengeRoomRunner.Instance;
            if (ShouldAllowBattleScene(__instance) &&
                (runner == null || !runner.IsPlaying || runner.TryRequestBattleStart(__instance)))
                return true;

            __result = EmptyCoroutine();
            return false;
        }

        [HarmonyPatch(typeof(BattleScene), nameof(BattleScene.LockInBattle))]
        [HarmonyPrefix]
        public static bool BattleScene_LockInBattle_Prefix(BattleScene __instance)
        {
            return ShouldAllowBattleScene(__instance);
        }

        [HarmonyPatch(typeof(BattleWave), nameof(BattleWave.WaveStarted))]
        [HarmonyPrefix]
        public static bool BattleWave_WaveStarted_Prefix(BattleWave __instance)
        {
            var runner = ChallengeRoomRunner.Instance;
            if (runner == null || !runner.IsPlaying) return true;
            // Native WaveStarted increments the counter and sends BATTLE START even
            // to inactive children. The custom drivers own both timing and activation.
            runner.StartCustomWave(__instance);
            return false;
        }

        [HarmonyPatch(typeof(BattleScene), nameof(BattleScene.WaveEnd))]
        [HarmonyPrefix]
        public static bool BattleScene_WaveEnd_Prefix(BattleScene __instance)
        {
            var runner = ChallengeRoomRunner.Instance;
            if (runner == null || !runner.IsPlaying || __instance != runner.ActiveBattleScene) return true;
            return runner.TryEndCustomWave(__instance);
        }

        private static bool IsActiveChallengeFight() =>
            ChallengeRoomRunner.Instance != null &&
            ChallengeRoomRunner.Instance.IsPlaying &&
            !ChallengeRoomRunner.Instance.IsTestPlay;

        private static BossDifficulty GetEffectiveDifficulty(GodhomeManager mgr)
        {
            if (ChallengeRoomRunner.Instance != null && ChallengeRoomRunner.Instance.IsPlaying)
                return ChallengeRoomRunner.Instance.CurrentDifficulty;
            return mgr.CurrentDifficulty;
        }

        private static bool IsRadiantFightActive()
        {
            var mgr = GodhomeManager.Instance;
            return mgr != null &&
                   (mgr.IsInGodhomeFight || IsActiveChallengeFight()) &&
                   GetEffectiveDifficulty(mgr) == BossDifficulty.Radiant &&
                   !mgr.IsInvulnerableNow;
        }

        /// <summary>
        /// Intercept incoming damage during active Godhome fights (and God Mode Test Mode):
        /// - If God Mode is enabled, Silksong's native CheatManager.Invincibility = FullInvincible
        ///   + PlayerData.isInvincible already cleanly blocks damage, grabs, and hazard physics bugs!
        /// - Respects HeroController.CanTakeDamage() so i-frames/parries/evades are NEVER falsely penalized
        /// - Marks hitless flag as broken only on real hits
        /// - Scales damage for Ascended (2x) and Radiant (strict 1-hit lethal)
        /// - Sets HazardDamageOverride so vanilla hazard/Flame/Void switches never clamp 9999 back to 1 or 2!
        /// - Actual 0-HP death is intercepted cleanly in HeroController_Die_Prefix!
        /// </summary>
        private static bool IsChallengeTestPlayActive() =>
            Challenge.ChallengeRoomRunner.Instance != null && Challenge.ChallengeRoomRunner.Instance.IsTestPlay;

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.TakeDamage))]
        [HarmonyPrefix]
        public static bool HeroController_TakeDamage_Prefix(
            HeroController __instance,
            GameObject go,
            CollisionSide damageSide,
            ref int damageAmount,
            HazardType hazardType,
            ref DamagePropertyFlags damagePropertyFlags)
        {
            if (go != null && Challenge.ChallengeRoomRunner.Instance?.IsPlaying == true)
            {
                var arriving = go.GetComponentInParent<Challenge.CustomWaveSpawnDriver>();
                if (arriving != null && Time.time < arriving.SafeUntil) return false;
            }
            // Keep the native hit, recoil and recovery. Only TakeHealth is
            // suppressed in Test Play, so red and blue masks are untouched.
            if (IsChallengeTestPlayActive()) return true;

            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInvulnerableNow)
            {
                damageAmount = 0;
                return false;
            }

            if (mgr == null || (!mgr.IsInGodhomeFight && !IsActiveChallengeFight())) return true;
            if (damageAmount <= 0) return true;
            if (hazardType == HazardType.RESPAWN_PIT) return true;
            if (__instance == null || !__instance.CanTakeDamage()) return true;

            mgr.TookDamageInFight = true;
            mgr.TookDamageInRun = true;

            BossDifficulty effDiff = GetEffectiveDifficulty(mgr);
            if (effDiff == BossDifficulty.Radiant)
            {
                // Radiant: strict 1-hit lethal — prevent vanilla hazard/Flame/Void damage overrides
                // from reducing 9999 back down to 1 or 2!
                damageAmount = 9999;
                damagePropertyFlags |= DamagePropertyFlags.HazardDamageOverride;
                return true;
            }
            else if (effDiff == BossDifficulty.Ascended)
            {
                int baseDmg = damageAmount;
                if ((damagePropertyFlags & DamagePropertyFlags.HazardDamageOverride) == 0)
                {
                    if (hazardType == HazardType.LAVA || hazardType == HazardType.STEAM)
                        baseDmg = 2;
                    else if (hazardType == HazardType.SPIKES ||
                             hazardType == HazardType.ACID ||
                             hazardType == HazardType.COAL ||
                             hazardType == HazardType.ZAP ||
                             hazardType == HazardType.COAL_SPIKES)
                        baseDmg = 1;
                    else if ((damagePropertyFlags & (DamagePropertyFlags.Flame | DamagePropertyFlags.Void)) != 0)
                        baseDmg = 2;
                }
                damageAmount = Mathf.Max(2, baseDmg * 2);
                damagePropertyFlags |= DamagePropertyFlags.HazardDamageOverride;
            }

            // Do NOT trigger early defeat here on Attuned/Ascended! Let Silksong subtract HP cleanly
            // (preserving Fractured Mask / 1 HP survival). Real 0-HP death triggers HeroController.Die!
            return true;
        }

        /// <summary>
        /// Covers special damage paths (TakeQuickDamage, TakeFrostDamage, TakeSaltDamage, TakeChompDamage,
        /// TakeRushingWaterDamage, ApplyTagDamage) that bypass TakeDamage and call PlayerData.TakeHealth directly.
        /// </summary>
        [HarmonyPatch(typeof(HeroController), "DoSpecialDamage")]
        [HarmonyPrefix]
        public static bool HeroController_DoSpecialDamage_Prefix(
            ref int damageAmount,
            ref bool canDie)
        {
            if (IsChallengeTestPlayActive())
            {
                canDie = false;
                return true;
            }

            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInvulnerableNow)
            {
                damageAmount = 0;
                return false;
            }

            if (mgr == null || (!mgr.IsInGodhomeFight && !IsActiveChallengeFight())) return true;
            if (damageAmount <= 0) return true;

            mgr.TookDamageInFight = true;
            mgr.TookDamageInRun = true;

            BossDifficulty effDiff = GetEffectiveDifficulty(mgr);
            if (effDiff == BossDifficulty.Radiant)
            {
                damageAmount = 9999;
                canDie = true;
            }
            else if (effDiff == BossDifficulty.Ascended)
            {
                damageAmount = Mathf.Max(2, damageAmount * 2);
            }
            return true;
        }

        /// <summary>
        /// Bypass Fractured Mask (1-HP cheat-death), Plasmium/Lifeblood blue masks, and Overdose
        /// on Radiant difficulty so any real hit drops health straight to 0 and triggers HeroController.Die.
        /// </summary>
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.TakeHealth))]
        [HarmonyPrefix]
        public static bool PlayerData_TakeHealth_Prefix(PlayerData __instance, int amount)
        {
            if (amount <= 0 || __instance == null) return true;
            if (IsChallengeTestPlayActive()) return false;
            if (!IsRadiantFightActive()) return true;

            // Radiant: strictly 1-hit lethal — bypass Fractured Mask (1-HP survival),
            // Plasmium/Lifeblood blue masks, and Overdose so HeroController.Die triggers immediately!
            __instance.healthBlue = 0;
            __instance.health = 0;
            return false;
        }

        /// <summary>
        /// Disable Sea of Sorrow's Deep Pearl (1-damage shield) during Radiant fights so it can never
        /// negate a 1-damage special hit or waste its charge on a lethal hit.
        /// </summary>
        [HarmonyPatch(typeof(HeroController), "IsDeepPearlActive")]
        [HarmonyPrefix]
        public static bool HeroController_IsDeepPearlActive_Prefix(ref bool __result)
        {
            if (IsRadiantFightActive())
            {
                __result = false;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Ensure any boss/hazard check querying WillDamageCauseDeath on Radiant sees true
        /// (instead of false due to Fractured Mask or Deep Pearl).
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.WillDamageCauseDeath))]
        [HarmonyPostfix]
        public static void HeroController_WillDamageCauseDeath_Postfix(int damageAmount, ref bool __result)
        {
            if (damageAmount > 0 && IsRadiantFightActive())
            {
                __result = true;
            }
        }

        private static IEnumerator EmptyCoroutine()
        {
            yield break;
        }

        /// <summary>
        /// Real Silksong Dream Death hook: sets nonLethal = true on HeroController.Die(bool nonLethal, DeathTypes)
        /// so Hornet plays her 100% authentic Silksong dream death animation (white flash & collapse, ZERO cocoon,
        /// ZERO broken Silk Spool, ZERO item loss) and returns cleanly to the exact HK1 Statue / Pantheon Door / Bench!
        /// </summary>
        [HarmonyPatch(typeof(HeroController), "Die")]
        [HarmonyPrefix]
        public static bool HeroController_Die_Prefix(HeroController __instance, ref bool nonLethal, ref IEnumerator __result)
        {
            if (IsChallengeTestPlayActive())
            {
                try { __instance?.MaxHealthInstant(); } catch { }
                __result = EmptyCoroutine();
                return false;
            }

            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsInvulnerableNow)
            {
                try
                {
                    if (mgr.IsGodModeEnabled)
                    {
                        if (mgr.ShouldPreserveBlueHealthNow && PlayerData.instance != null && PlayerData.instance.healthBlue > 0)
                            __instance?.MaxHealthKeepBlue();
                        else
                            __instance?.MaxHealthInstant();
                    }
                }
                catch { }
                __result = EmptyCoroutine();
                return false;
            }

            if (mgr == null || (!mgr.IsInGodhomeFight && !IsActiveChallengeFight())) return true;

            // Always run Silksong's native non-lethal dream death animation (plays real death anim + white fade, no cocoon!)
            nonLethal = true;
            if (__instance == null || !__instance.cState.dead)
            {
                mgr.PrepareForRealGodhomeDeath();
            }
            return true;
        }

        /// <summary>
        /// Prevent leaving a boss scene while swimming from sticking Hornet in swimming mode upon waking in Godhome!
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.RecordLeaveSceneCState))]
        [HarmonyPostfix]
        public static void HeroController_RecordLeaveSceneCState_Postfix(HeroController __instance)
        {
            if (__instance != null && GodhomeManager.IsGodhomeModeActive)
            {
                try
                {
                    StatusVignette.SetTempStatusSpeedModifier(StatusVignette.TempStatusTypes.Inked, 1f);
                    if (__instance.exitedSwimming) __instance.exitedSwimming = false;
                }
                catch { }
            }
        }

        /// <summary>
        /// Track genuine boss HealthManager deaths (SendDeathEvent / SetDead / SetIsDead(true)).
        /// This lets bosses whose DefeatedFlag waits for a post-fight Silk Heart, Bind, or Memory cutscene
        /// (like Bell Beast, First Sinner, Karmelita, Clover Dancers, Widow, Phantom, Unravelled) finish cleanly,
        /// while burrowing/diving bosses whose HealthManager merely hides (hp > 0) NEVER falsely trigger victory!
        /// </summary>
        [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.SendDeathEvent))]
        [HarmonyPostfix]
        public static void HealthManager_SendDeathEvent_Postfix(HealthManager __instance)
        {
            Challenge.ChallengeRoomRunner.Instance?.NotifyChallengeEnemyDied(__instance);
            GodhomeManager.Instance?.NotifyBossEnemyDied(__instance);
        }

        // Native corpse routines can fling weapons and pieces separately from the
        // main body. Track those children while their original owner is known.
        [HarmonyPatch(typeof(FlingUtils), nameof(FlingUtils.FlingChildren))]
        [HarmonyPrefix]
        public static void TrackChallengeFragments(FlingUtils.ChildrenConfig __0, Transform __1)
        {
            if (ChallengeRoomRunner.Instance?.IsPlaying != true || __0.Parent == null || __1 == null) return;
            if (__1.GetComponentInParent<Corpse>() == null && __1.GetComponentInParent<ChallengeRemains>() == null)
                return;
            // CorpseRegular detaches the entire equipment container first.
            if (__0.Parent.transform.parent == null && __0.Parent != __1.gameObject)
                ChallengeRemains.TrackPiece(__0.Parent);
            else
                foreach (Transform piece in __0.Parent.transform)
                    ChallengeRemains.TrackPiece(piece.gameObject);
        }

        [HarmonyPatch(typeof(FlingUtils), nameof(FlingUtils.SpawnAndFling))]
        [HarmonyPrefix]
        public static void CaptureDeathPieces(Transform __1, ref List<GameObject> __3, out List<GameObject> __state)
        {
            __state = null;
            if (__3 != null || __1 == null || ChallengeRoomRunner.Instance?.IsPlaying != true) return;
            var driver = __1.GetComponentInParent<CustomWaveSpawnDriver>();
            if (driver == null) return;
            var hp = driver.GetComponent<HealthManager>();
            if (hp == null || (!hp.isDead && hp.hp > 0)) return;
            __3 = __state = new List<GameObject>();
        }

        [HarmonyPatch(typeof(FlingUtils), nameof(FlingUtils.SpawnAndFling))]
        [HarmonyPostfix]
        public static void RetireDeathPieces(List<GameObject> __state)
        {
            if (__state == null) return;
            foreach (var piece in __state)
            {
                if (piece == null || !piece.activeInHierarchy || piece.GetComponent<HealthManager>() != null ||
                    piece.GetComponent<Corpse>() != null) continue;
                var lease = piece.GetComponent<ChallengeRemains>() ?? piece.AddComponent<ChallengeRemains>();
                lease.Arm(true);
            }
        }

        [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.SetDead))]
        [HarmonyPostfix]
        public static void HealthManager_SetDead_Postfix(HealthManager __instance)
        {
            Challenge.ChallengeRoomRunner.Instance?.NotifyChallengeEnemyDied(__instance);
            GodhomeManager.Instance?.NotifyBossEnemyDied(__instance);
        }

        [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.SetIsDead))]
        [HarmonyPostfix]
        public static void HealthManager_SetIsDead_Postfix(HealthManager __instance, bool set)
        {
            if (set)
            {
                Challenge.ChallengeRoomRunner.Instance?.NotifyChallengeEnemyDied(__instance);
                GodhomeManager.Instance?.NotifyBossEnemyDied(__instance);
            }
        }

        /// <summary>
        /// Preserves Hunter's Crest focus stacks and all other Crest runtime states (Reaper, Wanderer,
        /// Seafarer, Beast/Warrior Rage) across Pantheon boss-to-boss transitions AND Pantheon Rest Benches,
        /// while ALWAYS resetting cleanly on fresh Pantheon / Hall of Gods starts or when switching Crests!
        /// </summary>
        private static bool ShouldPreserveCrestStateBetweenPantheonBosses()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !mgr.ShouldPreserveCrestStateNow) return false;

            var pd = PlayerData.instance;
            if (pd == null) return false;
            if (!string.IsNullOrEmpty(mgr.PantheonActiveCrestId) &&
                !string.Equals(pd.CurrentCrestID, mgr.PantheonActiveCrestId, System.StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HeroController), "ResetAllCrestStateMinimal", new[] { typeof(bool) })]
        [HarmonyPrefix]
        public static bool HeroController_ResetAllCrestStateMinimal_Prefix()
        {
            return !ShouldPreserveCrestStateBetweenPantheonBosses();
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.ResetAllCrestState), new[] { typeof(bool) })]
        [HarmonyPrefix]
        public static bool HeroController_ResetAllCrestState_Bool_Prefix()
        {
            return !ShouldPreserveCrestStateBetweenPantheonBosses();
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.ResetAllCrestState), new System.Type[0])]
        [HarmonyPrefix]
        public static bool HeroController_ResetAllCrestState_NoArg_Prefix()
        {
            return !ShouldPreserveCrestStateBetweenPantheonBosses();
        }

        /// <summary>
        /// Enforce Needle Binding damage cap when hitting enemies in a Pantheon with Needle Binding active.
        /// </summary>
        [HarmonyPatch(typeof(HealthManager), nameof(HealthManager.Hit))]
        [HarmonyPrefix]
        public static void HealthManager_Hit_Prefix(ref HitInstance hitInstance)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || (!mgr.IsInGodhomeFight && !IsActiveChallengeFight())) return;

            if (mgr.IsInGodhomeFight && mgr.ActiveBindings.HasFlag(PantheonBindings.Needle) && hitInstance.IsNailDamage)
            {
                hitInstance.DamageDealt = Mathf.Max(1, Mathf.RoundToInt(hitInstance.DamageDealt * 0.55f));
            }
            if (mgr.DeveloperModeEnabled && !Mathf.Approximately(mgr.DevDamageMultiplier, 1.0f))
            {
                hitInstance.DamageDealt = Mathf.Max(1, Mathf.RoundToInt(hitInstance.DamageDealt * mgr.DevDamageMultiplier));
            }
        }

        private static bool IsToolsBindingBlocking(ToolItem tool)
        {
            if (tool == null) return false;
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !mgr.IsToolsBindingActiveNow) return false;

            // Block Red, Blue, and Yellow Tools ONLY — NEVER touch Silk Skills (ToolItemType.Skill)!
            return tool.Type != ToolItemType.Skill;
        }

        /// <summary>
        /// Enforce Tools (Charm) Binding: disables Red/Blue/Yellow Tools (active & passive + HUD display)
        /// while leaving ALL Silk Skills (ToolItemType.Skill) 100% usable!
        /// </summary>
        [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.IsEquipped), MethodType.Getter)]
        [HarmonyPostfix]
        public static void ToolItem_IsEquipped_Postfix(ToolItem __instance, ref bool __result)
        {
            if (__result && IsToolsBindingBlocking(__instance))
                __result = false;
        }

        [HarmonyPatch(typeof(ToolItem), nameof(ToolItem.IsEquippedHud), MethodType.Getter)]
        [HarmonyPostfix]
        public static void ToolItem_IsEquippedHud_Postfix(ToolItem __instance, ref bool __result)
        {
            if (__result && IsToolsBindingBlocking(__instance))
                __result = false;
        }

        [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.IsToolEquipped), new[] { typeof(ToolItem), typeof(ToolEquippedReadSource) })]
        [HarmonyPostfix]
        public static void ToolItemManager_IsToolEquipped_Tool_Postfix(ToolItem tool, ref bool __result)
        {
            if (__result && IsToolsBindingBlocking(tool))
                __result = false;
        }

        [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.IsToolEquipped), new[] { typeof(string) })]
        [HarmonyPostfix]
        public static void ToolItemManager_IsToolEquipped_Name_Postfix(string name, ref bool __result)
        {
            if (!__result || string.IsNullOrEmpty(name)) return;
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !mgr.IsToolsBindingActiveNow) return;

            var tool = ToolItemManager.GetToolByName(name);
            if (IsToolsBindingBlocking(tool))
                __result = false;
        }

        [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.GetBoundAttackTool), new[] { typeof(AttackToolBinding), typeof(ToolEquippedReadSource) })]
        [HarmonyPostfix]
        public static void ToolItemManager_GetBoundAttackTool_2_Postfix(ref ToolItem __result)
        {
            if (__result != null && IsToolsBindingBlocking(__result))
                __result = null;
        }

        [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.GetBoundAttackTool), new[] { typeof(AttackToolBinding), typeof(ToolEquippedReadSource), typeof(AttackToolBinding) }, new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
        [HarmonyPostfix]
        public static void ToolItemManager_GetBoundAttackTool_3_Postfix(ref ToolItem __result)
        {
            if (__result != null && IsToolsBindingBlocking(__result))
                __result = null;
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.CanThrowTool), new[] { typeof(ToolItem), typeof(AttackToolBinding), typeof(bool) })]
        [HarmonyPrefix]
        public static bool HeroController_CanThrowTool_Prefix(ToolItem tool, ref bool __result)
        {
            if (IsToolsBindingBlocking(tool))
            {
                __result = false;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Keep infinite Rosaries in Godhome Mode whenever anything spends Geo.
        /// </summary>
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.TakeGeo))]
        [HarmonyPrefix]
        public static bool PlayerData_TakeGeo_Prefix(PlayerData __instance)
        {
            if (GodhomeManager.IsGodhomeModeActive && GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value)
            {
                if (__instance != null) __instance.geo = 999999;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Keep infinite Shell Shards in Godhome Mode whenever anything spends Shards.
        /// </summary>
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.TakeShards))]
        [HarmonyPrefix]
        public static bool PlayerData_TakeShards_Prefix(PlayerData __instance)
        {
            if (GodhomeManager.IsGodhomeModeActive && GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value)
            {
                if (__instance != null) __instance.ShellShards = 9999;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Hide Rosary & Shell Shard HUD popups in Godhome Mode (just like Hollow Knight Godhome).
        /// </summary>
        [HarmonyPatch(typeof(CurrencyCounter), nameof(CurrencyCounter.Show))]
        [HarmonyPrefix]
        public static bool CurrencyCounter_Show_Prefix()
        {
            if (GodhomeManager.IsGodhomeModeActive && GodhomePlugin.HideCurrencyHudInGodhome.Value)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Ensure sitting on any bench in Godhome Mode tops up all Tool amounts for free
        /// (sitting on a bench already clears blue Lifeblood masks just like a normal Silksong bench!).
        /// IMPORTANT: Never call TryReplenishTools recursively from here!
        /// </summary>
        [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.TryReplenishTools))]
        [HarmonyPrefix]
        public static bool TryReplenishTools_Prefix(ToolItemManager.ReplenishMethod method, ref bool __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsToolsBindingActiveNow)
            {
                __result = false;
                return false;
            }
            // Disallow Architect's Crest (Toolmaster) Quick Craft tool refills inside Pantheon Rest Rooms
            // (both HK1 GG_Spa and non-HK1 rest turns) so tools/Plasmium cannot be refilled without sitting on the bench!
            if (method == ToolItemManager.ReplenishMethod.QuickCraft &&
                mgr != null &&
                mgr.State == GodhomeRunState.PantheonBenchRest)
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.TryReplenishTools))]
        [HarmonyPostfix]
        public static void TryReplenishTools_Postfix(bool doReplenish, ToolItemManager.ReplenishMethod method)
        {
            if (!doReplenish || !GodhomeManager.IsGodhomeModeActive) return;
            if (!GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value) return;
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsToolsBindingActiveNow) return;
            if (method == ToolItemManager.ReplenishMethod.QuickCraft &&
                mgr != null &&
                mgr.State == GodhomeRunState.PantheonBenchRest) return;

            GodhomeManager.TopUpToolStorageWithoutRecursion();
        }

        private static readonly System.Reflection.FieldInfo PreloaderSceneNameField =
            AccessTools.Field(typeof(ScenePreloader), "sceneNameToLoad");

        /// <summary>
        /// CRITICAL: Block Silksong's ScenePreloader from preloading scenes that Godhome will redirect
        /// (such as Song_Enclave on death or adjacent rooms near boss edges)!
        /// An unactivated Unity ScenePreloader AsyncOperation DEADLOCKS the redirected scene transition
        /// and causes an infinite black loading screen requiring Alt+F4!
        /// </summary>
        [HarmonyPatch(typeof(ScenePreloader), "StartPreload")]
        [HarmonyPrefix]
        public static bool ScenePreloader_StartPreload_Prefix(ScenePreloader __instance)
        {
            if (!GodhomeManager.IsGodhomeModeActive) return true;
            var mgr = GodhomeManager.Instance;
            if (mgr == null) return true;

            string targetScene = PreloaderSceneNameField?.GetValue(__instance) as string ?? "";
            if (string.IsNullOrEmpty(targetScene)) return true;

            // Block preloading ANY non-HK1 scene while in a fight, returning to hub, or when HK1 Godhome is active
            if (mgr.IsInGodhomeFight ||
                mgr.State == GodhomeRunState.ReturningToHub ||
                mgr.State == GodhomeRunState.BossVictoryDelay ||
                (Hk1.Hk1Bridge.IsHk1GodhomeActive && !Hk1.Hk1Bridge.IsHk1Scene(targetScene)))
            {
                GodhomePlugin.Log.LogInfo($"[Godhome] Skipped ScenePreloader for '{targetScene}' (State={mgr.State}) to prevent transition deadlock.");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Expose native Silksong BossSequenceController.BoundShell & BoundMaxHealth during Mask Binding
        /// (both inside boss arenas AND Pantheon Rest Rooms) so HUD mask frames, Barbed Bracelet thorns,
        /// and Fractured Mask cleanly respect the 4-mask cap!
        /// </summary>
        [HarmonyPatch(typeof(BossSequenceController), nameof(BossSequenceController.BoundShell), MethodType.Getter)]
        [HarmonyPrefix]
        public static bool BossSequenceController_BoundShell_Prefix(ref bool __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsMaskBindingActiveNow)
            {
                __result = true;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Enforce Silk Binding 9-silk cap even when Spool Extender or Weavelight are equipped!
        /// </summary>
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.CurrentSilkMax), MethodType.Getter)]
        [HarmonyPostfix]
        public static void PlayerData_CurrentSilkMax_Postfix(ref int __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsSilkBindingActiveNow && __result > 9)
            {
                __result = 9;
            }
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.CurrentSilkMaxBasic), MethodType.Getter)]
        [HarmonyPostfix]
        public static void PlayerData_CurrentSilkMaxBasic_Postfix(ref int __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsSilkBindingActiveNow && __result > 9)
            {
                __result = 9;
            }
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.CurrentSilkRegenMax), MethodType.Getter)]
        [HarmonyPostfix]
        public static void PlayerData_CurrentSilkRegenMax_Postfix(ref int __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsSilkBindingActiveNow && __result > 9)
            {
                __result = 9;
            }
        }

        /// <summary>
        /// Hide Spool Extender visual extension on SilkSpool while Silk Binding is active.
        /// </summary>
        [HarmonyPatch(typeof(SilkSpool), nameof(SilkSpool.DrawSpool), new[] { typeof(int) })]
        [HarmonyPostfix]
        public static void SilkSpool_DrawSpool_Postfix(SilkSpool __instance)
        {
            if (__instance == null) return;
            var mgr = GodhomeManager.Instance;
            bool silkBound = mgr != null && mgr.IsSilkBindingActiveNow;
            try
            {
                foreach (var tf in __instance.GetComponentsInChildren<Transform>(true))
                {
                    if (tf == null || tf == __instance.transform) continue;
                    string n = tf.name ?? "";
                    if (n.IndexOf("Extend", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (silkBound && tf.gameObject.activeSelf)
                            tf.gameObject.SetActive(false);
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Re-enforce Mask Binding HUD mask/Barbed Bracelet slot hiding whenever Silksong's HUD processes
        /// HealthUpdate, CharmIndicatorCheck, or EquipsChanged events!
        /// </summary>
        [HarmonyPatch(typeof(EventRegister), nameof(EventRegister.SendEvent), new[] { typeof(int), typeof(GameObject) })]
        [HarmonyPostfix]
        public static void EventRegister_SendEvent_Postfix(int eventNameHash)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || !mgr.IsMaskBindingActiveNow) return;
            if (eventNameHash == EventRegisterEvents.HealthUpdate ||
                eventNameHash == EventRegisterEvents.CharmIndicatorCheck ||
                eventNameHash == EventRegisterEvents.EquipsChangedEvent ||
                eventNameHash == EventRegisterEvents.HeroHealedToMax)
            {
                mgr.EnforceMaskBindingHudSlots();
            }
        }

        /// <summary>
        /// Prevent Silksong's MapZone / Memory-exit / CharmUpdate calls to HeroController.UpdateBlueHealth()
        /// from zeroing PlayerData.healthBlue during an active Pantheon run (preserving Rest Room Lifeblood masks!).
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.UpdateBlueHealth))]
        [HarmonyPrefix]
        public static bool HeroController_UpdateBlueHealth_Prefix(HeroController __instance)
        {
            // During Lifeblood Overdose transformation, let vanilla Silksong zero PlayerData.healthBlue cleanly!
            if (__instance != null && __instance.IsInLifebloodState)
            {
                return true;
            }
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.ShouldPreserveBlueHealthNow)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.ResetLifebloodState))]
        [HarmonyPrefix]
        public static bool HeroController_ResetLifebloodState_Prefix()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.ShouldPreserveLifebloodStateNow)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// When sitting on a Pantheon Rest Bench (GG_Spa or Sanctuary), authentically clear existing blue Lifeblood
        /// masks when HeroController.MaxHealth() heals red HP (players can soak in GG_Spa's Hot Spring to heal
        /// without losing blue masks, or collect fresh blue masks from the Cocoon after sitting on the bench!).
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.MaxHealth))]
        [HarmonyPostfix]
        public static void HeroController_MaxHealth_Postfix()
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.State == GodhomeRunState.PantheonBenchRest && GodhomeManager.IsHeroCurrentlyAtBench())
            {
                mgr.OnSatOnPantheonRestBench();
            }
        }

        /// <summary>
        /// Prevent Godhome Rest Room Lifeblood stacking (e.g. entering with 5 blue masks and taking +5 more)
        /// from triggering Silksong's 9-mask Plasmium Overdose state, allowing blue masks to stack cleanly!
        /// </summary>
        [HarmonyPatch(typeof(HeroController), nameof(HeroController.HitMaxBlueHealth))]
        [HarmonyPrefix]
        public static bool HeroController_HitMaxBlueHealth_Prefix()
        {
            return !GodhomeManager.IsAddingGodhomeBlueHealth;
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.HitMaxBlueHealthBurst))]
        [HarmonyPostfix]
        public static void HeroController_HitMaxBlueHealthBurst_Postfix(HeroController __instance)
        {
            if (!GodhomeManager.IsGodhomeModeActive) return;
            if (__instance != null && __instance.IsInLifebloodState)
            {
                GodhomeManager.Instance?.OnEnteredLifebloodOverdose();
            }
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.QueueLifeBloodStateQuick))]
        [HarmonyPrefix]
        public static bool HeroController_QueueLifeBloodStateQuick_Prefix()
        {
            return !GodhomeManager.IsAddingGodhomeBlueHealth;
        }

        [HarmonyPatch(typeof(HeroController), nameof(HeroController.EnterLifebloodStateQuick))]
        [HarmonyPrefix]
        public static bool HeroController_EnterLifebloodStateQuick_Prefix()
        {
            return !GodhomeManager.IsAddingGodhomeBlueHealth;
        }

        [HarmonyPatch(typeof(BossSequenceController), nameof(BossSequenceController.BoundMaxHealth), MethodType.Getter)]
        [HarmonyPrefix]
        public static bool BossSequenceController_BoundMaxHealth_Prefix(ref int __result)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr != null && mgr.IsMaskBindingActiveNow)
            {
                __result = 5;
                return false;
            }
            return true;
        }
    }
}
