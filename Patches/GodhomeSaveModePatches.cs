// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hub;
using SilkSongGodHome.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SilkSongGodHome.Patches
{
    /// <summary>
    /// Integrates a dedicated "GODHOME" save mode directly into Silksong's native
    /// Play Mode selection menu, Save Slot screen, and PlayerData initialization.
    /// </summary>
    [HarmonyPatch]
    public static class GodhomeSaveModePatches
    {
        private static readonly Color GodhomeGold = new Color(0.98f, 0.84f, 0.42f, 1f);
        private static readonly Color GodhomeGoldSoft = new Color(0.95f, 0.78f, 0.35f, 0.92f);

        private static readonly FieldInfo PermaDeathField =
            AccessTools.Field(typeof(StartGameEventTrigger), "permaDeath");
        private static readonly FieldInfo BossRushField =
            AccessTools.Field(typeof(StartGameEventTrigger), "bossRush");
        private static readonly FieldInfo ExtraAreaBackgroundsField =
            AccessTools.Field(typeof(SaveSlotBackgrounds), "extraAreaBackgrounds");
        private static readonly FieldInfo BlackThreadOverlayField =
            AccessTools.Field(typeof(SaveSlotButton), "blackThreadOverlay");
        private static Sprite _goldTintOverlaySprite;

        /// <summary>
        /// Always unlock Silksong's native "RecBossRushMode" status record so clicking
        /// any empty save slot opens the Play Mode menu (Classic / Steel Soul / Godhome).
        /// </summary>
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.GetStatusRecordInt))]
        [HarmonyPostfix]
        public static void GetStatusRecordInt_Postfix(string key, ref int __result)
        {
            if (key == "RecBossRushMode")
            {
                __result = 1;
            }
        }

        /// <summary>
        /// Prevent Silksong's PlayerDataFixer.FixSilkSpools from lowering silkMax back down
        /// on a fresh Godhome save where world silk spools weren't manually picked up.
        /// </summary>
        [HarmonyPatch(typeof(PlayerDataFixer), nameof(PlayerDataFixer.FixSilkSpools))]
        [HarmonyPrefix]
        public static bool FixSilkSpools_Prefix(PlayerData playerData)
        {
            if (playerData != null && playerData.bossRushMode)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Rotate the Godhome Save Slot background art index each time the Save Profile menu opens!
        /// </summary>
        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToProfileMenu))]
        [HarmonyPrefix]
        public static void UIGoToProfileMenu_Prefix()
        {
        }

        /// <summary>
        /// When the Play Mode menu opens, ensure a styled "GODHOME" mode button exists
        /// with our custom Golden Godhome Emblem icon (replacing any Steel Soul icon!).
        /// </summary>
        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToPlayModeMenu))]
        [HarmonyPostfix]
        public static void UIGoToPlayModeMenu_Postfix(UIManager __instance)
        {
            if (__instance == null || __instance.playModeMenuScreen == null) return;
            EnsureGodhomePlayModeButton(__instance.playModeMenuScreen);
        }

        private static void EnsureGodhomePlayModeButton(MenuScreen playModeScreen)
        {
            try
            {
                Transform root = playModeScreen.transform;
                var triggers = root.GetComponentsInChildren<StartGameEventTrigger>(true);

                StartGameEventTrigger existingGodhome = null;
                StartGameEventTrigger classicTrigger = null;

                foreach (var trig in triggers)
                {
                    bool isBossRush = BossRushField != null && (bool)BossRushField.GetValue(trig);
                    bool isPerma = PermaDeathField != null && (bool)PermaDeathField.GetValue(trig);

                    if (isBossRush)
                    {
                        existingGodhome = trig;
                    }
                    else if (!isPerma && classicTrigger == null)
                    {
                        classicTrigger = trig;
                    }
                }

                if (existingGodhome != null)
                {
                    existingGodhome.gameObject.SetActive(true);
                    StyleGodhomeModeButton(existingGodhome.gameObject);
                    return;
                }

                Transform alreadyCreated = root.Find("GodhomeModeButton");
                if (alreadyCreated != null)
                {
                    alreadyCreated.gameObject.SetActive(true);
                    StyleGodhomeModeButton(alreadyCreated.gameObject);
                    return;
                }

                // Always prefer cloning the Classic mode button (never Steel Soul!)
                GameObject sourceObj = classicTrigger != null ? classicTrigger.gameObject : null;
                if (sourceObj == null)
                {
                    var menuButtons = root.GetComponentsInChildren<MenuButton>(true);
                    foreach (var mb in menuButtons)
                    {
                        if (mb.gameObject != playModeScreen.backButton?.gameObject)
                        {
                            sourceObj = mb.gameObject;
                            break;
                        }
                    }
                }

                if (sourceObj == null)
                {
                    GodhomePlugin.Log.LogWarning("Could not locate template button in playModeMenuScreen.");
                    return;
                }

                GameObject clone = UnityEngine.Object.Instantiate(sourceObj, sourceObj.transform.parent);
                clone.name = "GodhomeModeButton";
                clone.SetActive(true);

                if (playModeScreen.backButton != null &&
                    playModeScreen.backButton.transform.parent == clone.transform.parent)
                {
                    clone.transform.SetSiblingIndex(Mathf.Max(0, playModeScreen.backButton.transform.GetSiblingIndex()));
                }

                var trigger = clone.GetComponent<StartGameEventTrigger>();
                if (trigger == null)
                    trigger = clone.AddComponent<StartGameEventTrigger>();

                PermaDeathField?.SetValue(trigger, false);
                BossRushField?.SetValue(trigger, true);

                var menuBtn = clone.GetComponent<MenuButton>();
                if (menuBtn != null)
                {
                    menuBtn.OnSubmitPressed = new UnityEvent();
                    menuBtn.OnSubmitPressed.AddListener(() =>
                    {
                        GodhomePlugin.Log.LogInfo("Starting new GODHOME Mode save...");
                        UIManager.instance?.StartNewGame(false, true);
                    });

                    WirePlayModeNavigation(clone.transform.parent, menuBtn, playModeScreen.backButton);
                }

                StyleGodhomeModeButton(clone);
                GodhomePlugin.Log.LogInfo("Injected GODHOME mode button with custom emblem into PlayModeMenu.");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogError($"Failed to inject Godhome Play Mode button: {ex}");
            }
        }

        private static void StyleGodhomeModeButton(GameObject buttonObj)
        {
            // Disable localization scripts that would overwrite our custom text
            foreach (var comp in buttonObj.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (comp == null) continue;
                string typeName = comp.GetType().Name;
                if (typeName.Contains("AutoLocalize") || typeName.Contains("SetTextMeshProGameText"))
                {
                    comp.enabled = false;
                }
            }

            // Remove any legacy AI-generated mode emblem icon (keep clean native Silksong styling!)
            Transform oldEmblem = buttonObj.transform.Find("GodhomeEmblemIcon");
            if (oldEmblem != null) oldEmblem.gameObject.SetActive(false);

            var images = buttonObj.GetComponentsInChildren<Image>(true);
            foreach (var img in images)
            {
                if (img == null || img.gameObject == buttonObj) continue;
                string n = img.gameObject.name.ToLowerInvariant();
                if (n.Contains("fleur") || n.Contains("highlight"))
                {
                    img.color = GodhomeGold;
                }
            }

            // Update TMP texts (title + description if present)
            var tmpTexts = buttonObj.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < tmpTexts.Length; i++)
            {
                if (i == 0)
                {
                    tmpTexts[i].text = "GODHOME";
                    tmpTexts[i].color = GodhomeGold;
                }
                else
                {
                    tmpTexts[i].text = "All abilities, Crests, Memory Lockets & Tools unlocked. Challenge Hall of Gods & Pantheons.";
                    tmpTexts[i].color = GodhomeGoldSoft;
                }
            }

            // Update legacy UnityEngine.UI.Text if used
            var uiTexts = buttonObj.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < uiTexts.Length; i++)
            {
                if (i == 0)
                {
                    uiTexts[i].text = "GODHOME";
                    uiTexts[i].color = GodhomeGold;
                }
                else
                {
                    uiTexts[i].text = "All abilities, Crests, Memory Lockets & Tools unlocked. Challenge Hall of Gods & Pantheons.";
                    uiTexts[i].color = GodhomeGoldSoft;
                }
            }
        }

        private static void WirePlayModeNavigation(Transform container, Selectable godhomeBtn, Selectable backBtn)
        {
            var buttons = new List<Selectable>();
            for (int i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                if (!child.gameObject.activeSelf) continue;
                var sel = child.GetComponent<Selectable>();
                if (sel != null && sel.interactable)
                    buttons.Add(sel);
            }

            if (buttons.Count < 2) return;

            for (int i = 0; i < buttons.Count; i++)
            {
                var nav = buttons[i].navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = buttons[(i - 1 + buttons.Count) % buttons.Count];
                nav.selectOnDown = buttons[(i + 1) % buttons.Count];
                buttons[i].navigation = nav;
            }
        }

        /// <summary>
        /// Applies EVERY required Silksong PlayerData flag for a fully unlocked,
        /// HUD-complete Godhome Mode save (used both at creation and when re-loading existing Godhome saves).
        /// </summary>
        public static void ApplyAllGodhomePlayerDataFlags(PlayerData pd, bool resetStatsToMax)
        {
            if (pd == null) return;

            pd.bossRushMode = true;
            pd.permadeathMode = PermadeathModes.Off;

            // CRITICAL HUD & Tutorial Completion Flags (fixes 1-mask and hidden Silk Spool/Bar!)
            pd.showHealthUI = true;
            pd.bindCutscenePlayed = true;
            pd.completedTutorial = true;
            pd.enteredTutorialFirstTime = true;
            pd.entered_Tut01b = true;
            pd.isFirstGame = false;
            pd.openingCreditsPlayed = true;
            pd.SeenBindPrompt = true;
            pd.IsSilkSpoolBroken = false;
            pd.HasSeenSilkHearts = true;
            pd.disablePause = false;
            pd.disableInventory = false;
            pd.disableSilkAbilities = false;
            pd.disableSaveQuit = false;

            // Infinite Money & Shards (hidden on HUD if HideCurrencyHudInGodhome is enabled)
            if (GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value)
            {
                pd.geo = 999999;
                pd.ShellShards = 9999;
            }
            pd.showGeoUI = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
            pd.HasSeenGeo = true;
            pd.HasSeenShellShards = true;

            // Core Max Stats
            if (resetStatsToMax)
            {
                pd.maxHealth = 10;
                pd.maxHealthBase = 10;
                pd.health = 10;
                pd.prevHealth = 10;
                pd.nailUpgrades = 4;
                pd.ToolPouchUpgrades = 4;
                pd.ToolKitUpgrades = 4;
            }
            pd.silkMax = 18;
            pd.silk = Mathf.Max(pd.silk, 18);
            pd.silkRegenMax = 3;

            // All Movement & Ancestral Arts
            pd.hasDash = true;
            pd.hasBrolly = true;
            pd.hasWalljump = true;
            pd.hasDoubleJump = true;
            pd.hasChargeSlash = true;
            pd.hasSuperJump = true;
            pd.hasHarpoonDash = true;
            pd.hasNeedolin = true;
            pd.hasNeedolinMemoryPowerup = true;

            // All Silk Skills
            pd.hasSilkSpecial = true;
            pd.silkSpecialLevel = 1;
            pd.hasNeedleThrow = true;
            pd.hasThreadSphere = true;
            pd.hasParry = true;
            pd.hasSilkCharge = true;
            pd.hasSilkBomb = true;
            pd.hasSilkBossNeedle = true;

            // Eva's Vesticrest Universal Extra Slots + Sylphsong + Crest Upgrades + Memories
            pd.UnlockedExtraBlueSlot = true;
            pd.UnlockedExtraYellowSlot = true;
            pd.HasBoundCrestUpgrader = true;
            pd.MetCrestUpgrader = true;
            pd.upgradedSeafarerCrest = true;
            pd.completedMemory_reaper = true;
            pd.completedMemory_wanderer = true;
            pd.completedMemory_beast = true;
            pd.completedMemory_witch = true;
            pd.completedMemory_toolmaster = true;
            pd.completedMemory_shaman = true;
            pd.completedMemory_seafarer = true;
            pd.CompletedRedMemory = true;

            // Ensure a valid Crest is equipped (never empty, Cloakless, or Cursed!)
            if (string.IsNullOrEmpty(pd.CurrentCrestID) ||
                pd.CurrentCrestID == "Cloakless" ||
                pd.CurrentCrestID == "Cursed")
            {
                string preferred = "Hunter";
                try
                {
                    if (GlobalSettings.Gameplay.HunterCrest3 != null)
                        preferred = GlobalSettings.Gameplay.HunterCrest3.name;
                    else if (GlobalSettings.Gameplay.HunterCrest != null)
                        preferred = GlobalSettings.Gameplay.HunterCrest.name;
                }
                catch { }
                pd.CurrentCrestID = preferred;
            }

            // Prevent Act 3 opening weakness/exhaustion debuff & Main Menu Act 3 intro cutscene!
            pd.act3_wokeUp = true;
            pd.act3_enclaveWakeSceneCompleted = true;
            pd.act3MapUpdated = true;
            pd.visitedRuinedCradle = true;

            // Skip tutorial prompts & unlock journal/quill/maps
            pd.HasSeenDash = true;
            pd.HasSeenWalljump = true;
            pd.HasSeenSuperJump = true;
            pd.HasSeenNeedolin = true;
            pd.HasSeenNeedolinUp = true;
            pd.HasSeenNeedolinDown = true;
            pd.HasSeenHarpoon = true;
            pd.HasSeenEvaHeal = true;
            pd.SeenToolGetPrompt = true;
            pd.SeenToolWeaponGetPrompt = true;
            pd.SeenToolEquipPrompt = true;
            pd.SeenToolUsePrompt = true;
            pd.hasJournal = true;
            pd.hasQuill = true;

            // Unlock ALL world progression flags that gate bosses, arenas, and upgrades!
            // 1. All 5 Bellshrines + Enclave (required for Last Judge and Citadel progression)
            pd.bellShrineBoneForest = true;
            pd.bellShrineWilds = true;
            pd.bellShrineGreymoor = true;
            pd.bellShrineShellwood = true;
            pd.bellShrineBellhart = true;
            pd.bellShrineEnclave = true;
            pd.visitedEnclave = true;
            pd.metCaretaker = true;
            pd.caretakerConvoLv1 = true;
            pd.caretakerConvoLv2 = true;
            pd.caretakerConvoLv3 = true;
            if (pd.enclaveLevel < 3) pd.enclaveLevel = 3;

            // 2. All 3 Melodies & Lift (required for Lace Tower & Cradle)
            pd.HasMelodyArchitect = true;
            pd.HasMelodyLibrarian = true;
            pd.HasMelodyConductor = true;
            pd.UnlockedMelodyLift = true;
            pd.MelodyLiftCanReturn = true;

            // 3. All Boss Keys, Doors, Hatches, One-Way Gates, Shortcuts & Awakening Flags
            pd.HasSlabKeyA = true;
            pd.HasSlabKeyB = true;
            pd.HasSlabKeyC = true;
            pd.collectedWardKey = true;
            pd.collectedWardBossKey = true;
            pd.wardBossHatchOpened = true;
            pd.wardWoken = true;
            pd.OpenedCrowSummonsDoor = true;
            pd.laceTowerDoorOpened = true;
            pd.wokeSongChevalier = true;
            pd.songChevalierQuestReady = true;
            pd.skullKingAwake = true;
            pd.wokeGreyWarrior = true;
            pd.greatBoneGateOpened = true;
            pd.UnlockedDustCage = true;
            pd.UnlockedBaySubmersible = true;
            pd.bayHugeGullChasedFromTavern = true;
            pd.HasLocketLure = true;
            pd.hasLavaLure = true;
            pd.FisherTalkedLinecaster = true;
            pd.BayMansionAttendantGaveKey = true;
            pd.visitedMossCave = true;
            pd.visitedMosstown = true;
            pd.visitedBellhart = true;
            pd.visitedBellhartSaved = true;

            // All map shortcuts, breakable walls, lever doors, and one-way gates open!
            pd.openedCitadelSpaLeft = true;
            pd.openedCitadelSpaRight = true;
            pd.BonePlazaOpened = true;
            pd.explodeWallMosstown3 = true;
            pd.belltownBasementBreakWall = true;
            pd.basementAntWall = true;
            pd.skullKingShortcut = true;
            pd.bone01shortcutPlat = true;
            pd.mosstown01_shortcut = true;
            pd.Bone_East_04b_ExplodeWall = true;
            pd.bone03_openedTrapdoor = true;
            pd.bone03_openedTrapdoorForRockRoller = true;
            pd.boneEast07_openedMidRoof = true;
            pd.openedTallGeyser = true;
            pd.openedGeyserShaft = true;
            pd.openedSongGateDocks = true;
            pd.openedDocksBackEntrance = true;
            pd.docks_02_shortcut_right = true;
            pd.docks_02_shortcut_left = true;
            pd.PilgrimsRestDoorBroken = true;
            pd.antMerchantShortcut = true;
            pd.openedBeastmasterDen = true;
            pd.openedCauldronShortcut = true;
            pd.cauldronShortcutUpdraft = true;
            pd.explodeWallBoneEast18c = true;
            pd.crawl03_oneWayWall = true;
            pd.aspid_04_gate = true;
            pd.shellwoodTwigShortcut = true;
            pd.shellwood13_BellWall = true;
            pd.shellwoodBellshrineTwigWall = true;
            pd.sethShortcut = true;
            pd.openedDust05Gate = true;
            pd.openedGateCoral_14 = true;
            pd.slab_cloak_gate_reopened = true;
            pd.slab_05_gateOpen = true;
            pd.slab_07_gateOpen = true;
            pd.slab_17_openedGateRight = true;
            pd.slab_17_openedGateLeft = true;
            pd.slab_cell_quiet_oneWayWall = true;
            pd.openedShellwoodShortcut = true;
            pd.openedUnder_05 = true;
            pd.openedUnder_19 = true;
            pd.openedUnder_01b = true;
            pd.song18Shortcut = true;
            pd.libraryRoofShortcut = true;
            pd.song_27_opened = true;
            pd.bankOpened = true;
            pd.opened_cog_06_door = true;
            pd.cog7_gateOpened = true;
            pd.OpenedCoralCaravanSpider = true;
            pd.bay04_brokeReturnWall = true;
            pd.bay_05_lowerBreakWall_L = true;
            pd.bay_05_lowerBreakWall_R = true;

            // 4. All Fast Travel Bellways & Ventrica Tubes
            pd.UnlockedFastTravel = true;
            pd.UnlockedFastTravelTeleport = true;
            pd.UnlockedDocksStation = true;
            pd.UnlockedBoneforestEastStation = true;
            pd.UnlockedGreymoorStation = true;
            pd.UnlockedBelltownStation = true;
            pd.UnlockedCoralTowerStation = true;
            pd.UnlockedCityStation = true;
            pd.UnlockedPeakStation = true;
            pd.UnlockedShellwoodStation = true;
            pd.UnlockedShadowStation = true;
            pd.UnlockedAqueductStation = true;
            pd.UnlockedSongTube = true;
            pd.UnlockedUnderTube = true;
            pd.UnlockedCityBellwayTube = true;
            pd.UnlockedHangTube = true;
            pd.UnlockedEnclaveTube = true;
            pd.UnlockedArboriumTube = true;

            // 5. All Area Maps
            pd.HasMossGrottoMap = true;
            pd.HasWildsMap = true;
            pd.HasBoneforestMap = true;
            pd.HasDocksMap = true;
            pd.HasGreymoorMap = true;
            pd.HasBellhartMap = true;
            pd.HasShellwoodMap = true;
            pd.HasCrawlMap = true;
            pd.HasHuntersNestMap = true;
            pd.HasJudgeStepsMap = true;
            pd.HasDustpensMap = true;
            pd.HasSlabMap = true;
            pd.HasPeakMap = true;
            pd.HasCitadelUnderstoreMap = true;
            pd.HasCoralMap = true;
            pd.HasSwampMap = true;
            pd.HasCloverMap = true;
            pd.HasAbyssMap = true;
            pd.HasHangMap = true;
            pd.HasSongGateMap = true;
            pd.HasHallsMap = true;
            pd.HasWardMap = true;
            pd.HasCogMap = true;
            pd.HasLibraryMap = true;
            pd.HasCradleMap = true;
            pd.HasArboriumMap = true;
            pd.HasAqueductMap = true;
            pd.HasWeavehomeMap = true;
            pd.HasBayTownMap = true;
            pd.HasBaySeaMap = true;
            pd.HasBayFortMap = true;
            pd.HasBlueIslandMap = true;
            pd.HasBayGalleonMap = true;
            pd.HasBayKelpForestMap = true;
        }

        /// <summary>
        /// Silksong calls PlayerData.AddGGPlayerDataOverrides() natively inside
        /// GameManager.StartNewGame(permadeath, bossRush: true) before RunContinueGame().
        /// </summary>
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.AddGGPlayerDataOverrides))]
        [HarmonyPostfix]
        public static void AddGGPlayerDataOverrides_Postfix(PlayerData __instance)
        {
            if (__instance == null) return;

            GodhomePlugin.Log.LogInfo("Applying Silksong Godhome v1.1 PlayerData overrides...");
            ApplyAllGodhomePlayerDataFlags(__instance, resetStatsToMax: true);

            // Spawn straight into our Golden Godhome Hub (Song_Enclave) cleanly standing (no stuck sleep/cutscene!)
            __instance.respawnScene = GodhomeHubBuilder.HubSceneName;
            __instance.respawnMarkerName = GodhomeHubBuilder.HubDefaultRespawnMarker;
            __instance.respawnType = 0;
            __instance.atBench = false;
            __instance.tempRespawnScene = "";
            __instance.tempRespawnMarker = "";
            __instance.tempRespawnType = 0;
            __instance.nonLethalRespawnScene = "";
            __instance.nonLethalRespawnMarker = "";
            __instance.mapZone = MapZone.SHELLWOOD_THICKET;
            __instance.extraRestZone = ExtraRestZones.None;

            // Always wipe any leftover in-memory Pantheon / Boss / Rest state from a previous save in this session!
            GodhomeManager.Instance?.ResetSessionState();

            // Reset sidecar progress for this freshly created profile slot
            int profileId = GameManager.instance != null && GameManager.instance.profileID > 0
                ? GameManager.instance.profileID
                : 1;
            GodhomeStorage.Delete(profileId);
            var progress = GodhomeStorage.Load(profileId, forceReload: true);
            GodhomeStorage.Save(progress);

            GodhomeManager.QueueFullLoadoutUnlock();
        }

        /// <summary>
        /// Never queue the Act 3 intro cutscene / weakness sequence on a Godhome save!
        /// </summary>
        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.IsAct3IntroQueued), MethodType.Getter)]
        [HarmonyPostfix]
        public static void IsAct3IntroQueued_Postfix(PlayerData __instance, ref bool __result)
        {
            if (__instance != null && __instance.bossRushMode)
            {
                __result = false;
            }
        }

        /// <summary>
        /// Before Silksong writes a save file to disk in Godhome Mode:
        /// - Keep ONLY Hornet's inventory/loadout (Crests, Tools, Silk/Mask tuning) & our sidecar Pantheon progress
        /// - Clear all world/map persistent scene state (SceneData) and corpse/spool break flags so
        ///   NOTHING related to the world map, boss rooms, or silk cocoons is ever persisted!
        /// - Always force respawn back to Godhome Sanctuary (Song_Enclave).
        /// </summary>
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.CreateSaveGameData))]
        [HarmonyPrefix]
        public static void CreateSaveGameData_Prefix()
        {
            var pd = PlayerData.instance;
            if (pd == null || !pd.bossRushMode) return;

            // CRITICAL: NEVER clear pd.atBench when saving during live gameplay (sitting on a bench triggers SaveGame)!
            ForceGodhomeRespawnAndSaveArt(pd, clearAtBench: false);

            // Prevent any world/map scene changes or boss-room persistent bools/ints from being saved to disk!
            SanitizeWorldSceneDataForGodhomeSave();
        }

        private static void SanitizeWorldSceneDataForGodhomeSave()
        {
            try
            {
                var sd = SceneData.instance;
                if (sd == null) return;
                ClearPersistentDictionary(sd.PersistentBools);
                ClearPersistentDictionary(sd.PersistentInts);
            }
            catch { }
        }

        private static void ClearPersistentDictionary(object collection)
        {
            if (collection == null) return;
            var scenesField = AccessTools.Field(collection.GetType(), "scenes");
            if (scenesField?.GetValue(collection) is System.Collections.IDictionary dict)
            {
                dict.Clear();
            }
        }

        /// <summary>
        /// Whenever a Godhome save is loaded from the Main Menu (even if the game was closed mid-boss!),
        /// force respawn back to the Godhome Sanctuary (Song_Enclave) and clear any boss forced checkpoint!
        /// </summary>
        [HarmonyPatch(typeof(GameManager), "SetLoadedGameData", new Type[] { typeof(SaveGameData), typeof(int) })]
        [HarmonyPostfix]
        public static void SetLoadedGameData_Postfix()
        {
            GodhomeManager.Instance?.ResetSessionState();
            var pd = PlayerData.instance;
            if (pd == null || !pd.bossRushMode) return;

            ForceGodhomeRespawnAndSaveArt(pd, clearAtBench: true);
        }

        [HarmonyPatch(typeof(GameManager), nameof(GameManager.ContinueGame))]
        [HarmonyPrefix]
        public static void ContinueGame_Prefix()
        {
            GodhomeManager.Instance?.ResetSessionState();
            var pd = PlayerData.instance;
            if (pd == null || !pd.bossRushMode) return;

            ForceGodhomeRespawnAndSaveArt(pd, clearAtBench: true);
        }

        private static void ForceGodhomeRespawnAndSaveArt(PlayerData pd, bool clearAtBench)
        {
            pd.act3_wokeUp = true;
            pd.act3_enclaveWakeSceneCompleted = true;
            pd.act3MapUpdated = true;
            pd.visitedRuinedCradle = true;
            pd.respawnScene = GodhomeHubBuilder.HubSceneName;
            pd.respawnMarkerName = GodhomeHubBuilder.HubDefaultRespawnMarker;
            pd.respawnType = 1;
            pd.tempRespawnScene = "";
            pd.tempRespawnMarker = "";
            pd.tempRespawnType = 0;
            pd.nonLethalRespawnScene = "";
            pd.nonLethalRespawnMarker = "";
            pd.nonLethalRespawnType = 0;
            pd.IsSilkSpoolBroken = false;
            pd.HeroCorpseScene = "";
            pd.HeroCorpseMoneyPool = 0;
            if (clearAtBench)
            {
                pd.atBench = false;
            }
            pd.mapZone = MapZone.SHELLWOOD_THICKET;
            pd.extraRestZone = ExtraRestZones.None;

            if (GodhomeManager.Instance == null || !GodhomeManager.Instance.IsInGodhomeFight)
            {
                pd.blackThreadWorld = false;
            }
        }

        /// <summary>
        /// Cleanly delete sidecar Godhome progress AND clear in-memory session state when a player clears a save slot.
        /// </summary>
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.ClearSaveFile))]
        [HarmonyPrefix]
        public static void ClearSaveFile_Prefix(int saveSlot)
        {
            GodhomeStorage.Delete(saveSlot);
            GodhomeManager.Instance?.ResetSessionState();
            GodhomePlugin.Log.LogInfo($"[Godhome] Cleared Godhome save slot {saveSlot} and reset session state.");
        }

        [HarmonyPatch(typeof(SaveSlotButton), nameof(SaveSlotButton.ClearSaveFile))]
        [HarmonyPrefix]
        public static void SaveSlotButton_ClearSaveFile_Prefix(SaveSlotButton __instance)
        {
            if (__instance != null)
            {
                GodhomeStorage.Delete(__instance.SaveSlotIndex);
                GodhomeManager.Instance?.ResetSessionState();
            }
        }

        /// <summary>
        /// Style Godhome save slots on the Save Profile screen:
        /// - Hide Rosary & Shell Shard counters and Steel Soul orb
        /// - Always display the floral Act 3 Start (Cradle) background art with warm golden tint
        /// - No custom overlay profile emblem on the save slot (clean native look!)
        /// - Show golden "GODHOME" location title & persistent Godhome completion percentage
        /// </summary>
        [HarmonyPatch(typeof(SaveSlotButton), "PresentSaveSlot")]
        [HarmonyPostfix]
        public static void PresentSaveSlot_Postfix(SaveSlotButton __instance, SaveStats currentSaveStats)
        {
            if (__instance == null || currentSaveStats == null) return;

            // Hide any legacy custom emblem badge & hide golden overlay / DLC sun badge on non-Godhome slots
            Transform existingBadge = __instance.transform.Find("GodhomeSlotEmblem");
            if (existingBadge != null) existingBadge.gameObject.SetActive(false);

            Transform oldParentSun = __instance.completionText != null && __instance.completionText.transform.parent != null
                ? __instance.completionText.transform.parent.Find("GodhomeDlcSunSlotBadge")
                : null;
            if (oldParentSun != null) oldParentSun.gameObject.SetActive(false);

            Transform existingSunBadge = __instance.completionText != null
                ? __instance.completionText.transform.Find("GodhomeDlcSunSlotBadge")
                : null;

            Transform existingGoldOverlay = __instance.background != null
                ? __instance.background.transform.Find("GodhomeGoldOverlay")
                : null;

            if (!currentSaveStats.BossRushMode)
            {
                if (existingGoldOverlay != null) existingGoldOverlay.gameObject.SetActive(false);
                if (existingSunBadge != null) existingSunBadge.gameObject.SetActive(false);
                return;
            }

            try
            {
                // Always hide Rosaries, Shards, Steel Soul orb, and any Act 3 black thread overlay on Godhome slots
                if (__instance.rosaryGroup != null) __instance.rosaryGroup.SetActive(false);
                if (__instance.shardGroup != null) __instance.shardGroup.SetActive(false);
                if (__instance.brokenSteelOrb != null) __instance.brokenSteelOrb.gameObject.SetActive(false);
                if (BlackThreadOverlayField?.GetValue(__instance) is GameObject btOverlay && btOverlay != null)
                    btOverlay.SetActive(false);

                if (__instance.locationText != null)
                {
                    __instance.locationText.gameObject.SetActive(true);
                    __instance.locationText.text = "GODHOME";
                    __instance.locationText.color = GodhomeGold;
                }

                if (__instance.completionText != null)
                {
                    int slotIdx = __instance.SaveSlotIndex;
                    var progress = GodhomeStorage.Load(slotIdx, forceReload: true);
                    float pct = progress.CalculateCompletionPercent(
                        BossCatalog.AllBosses.Count,
                        PantheonCatalog.AllPantheons.Count);
                    __instance.completionText.gameObject.SetActive(true);
                    __instance.completionText.text = $"{pct:0.#}%";
                    __instance.completionText.color = GodhomeGold;

                    // Always show our Golden Sun DLC emblem right ABOVE the completion % (like the 100% Hornet head icon!)
                    EnsureGodhomeDlcSunAboveCompletion(__instance.completionText);
                }

                // Always display the forced post-Lace-2 Cradle checkpoint art (ExtraRestZones.AboveCradle,
                // right after taking the elevator up after Lace 2!) with warm golden tone overlay!
                if (__instance.background != null)
                {
                    Sprite cradleArt = GetPostLace2CradleSaveArt(__instance.saveSlots);
                    if (cradleArt != null)
                    {
                        __instance.background.sprite = cradleArt;
                    }

                    // Warm golden tint on the background art itself
                    __instance.background.color = new Color(1.0f, 0.91f, 0.64f, 1.0f);

                    // Add a subtle golden-amber sheen gradient overlay right on top of the save art
                    EnsureGoldTintOverlay(__instance.background);
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"SaveSlotButton Godhome styling error: {ex.Message}");
            }
        }

        private static void EnsureGodhomeDlcSunAboveCompletion(Text completionText)
        {
            if (completionText == null) return;
            Sprite sunSprite = GodhomeArt.GodhomeDlcSunSprite;
            if (sunSprite == null) return;

            // Parent DIRECTLY to completionText anchored at the FAR RIGHT (above the right-aligned "%" text)!
            Transform existing = completionText.transform.Find("GodhomeDlcSunSlotBadge");
            GameObject badgeObj;
            if (existing == null)
            {
                badgeObj = new GameObject("GodhomeDlcSunSlotBadge", typeof(RectTransform), typeof(Image));
                badgeObj.transform.SetParent(completionText.transform, false);
                badgeObj.layer = completionText.gameObject.layer;

                var img = badgeObj.GetComponent<Image>();
                img.sprite = sunSprite;
                img.preserveAspect = true;
                img.color = Color.white;
                img.raycastTarget = false;
            }
            else
            {
                badgeObj = existing.gameObject;
                var img = badgeObj.GetComponent<Image>();
                if (img != null) img.sprite = sunSprite;
            }

            var rt = badgeObj.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = new Vector2(1f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(1f, 0f);
                rt.sizeDelta = new Vector2(42f, 42f);
                rt.anchoredPosition = new Vector2(0f, 4f);
            }

            badgeObj.SetActive(true);
            badgeObj.transform.SetAsLastSibling();
        }

        private static Sprite GetPostLace2CradleSaveArt(SaveSlotBackgrounds saveSlots)
        {
            if (saveSlots == null) return null;
            try
            {
                // 1. Primary: MapZone.CRADLE (exact Cradle elevator checkpoint art right after defeating Lace 2 —
                //    NOT ExtraRestZones.AboveCradle which is the bench at the start of the upward parkour climb!)
                var cradleBg = saveSlots.GetBackground(MapZone.CRADLE);
                if (cradleBg?.BackgroundImage != null)
                    return cradleBg.BackgroundImage;

                // 2. Fallback: ExtraRestZones.CitadelShrine
                if (ExtraAreaBackgroundsField?.GetValue(saveSlots) is SaveSlotBackgrounds.AreaBackground[] extras)
                {
                    int idx = (int)ExtraRestZones.CitadelShrine;
                    if (idx >= 0 && idx < extras.Length && extras[idx]?.BackgroundImage != null)
                        return extras[idx].BackgroundImage;
                }

                return null;
            }
            catch { return null; }
        }

        private static void EnsureGoldTintOverlay(Image backgroundImg)
        {
            if (backgroundImg == null) return;

            if (_goldTintOverlaySprite == null)
            {
                int w = 64, h = 16;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                for (int y = 0; y < h; y++)
                {
                    float vy = y / (float)(h - 1);
                    float edgeGlow = 1f - Mathf.Abs(vy - 0.5f) * 0.45f;
                    for (int x = 0; x < w; x++)
                    {
                        float vx = x / (float)(w - 1);
                        // Soft warm golden glow stronger across the center-right floral area
                        float sweep = 0.55f + 0.45f * Mathf.Sin(vx * Mathf.PI);
                        float alpha = 0.24f * sweep * edgeGlow;
                        tex.SetPixel(x, y, new Color(1.0f, 0.82f, 0.28f, alpha));
                    }
                }
                tex.Apply();
                UnityEngine.Object.DontDestroyOnLoad(tex);
                _goldTintOverlaySprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
                UnityEngine.Object.DontDestroyOnLoad(_goldTintOverlaySprite);
            }

            Transform existing = backgroundImg.transform.Find("GodhomeGoldOverlay");
            GameObject overlayObj;
            if (existing == null)
            {
                overlayObj = new GameObject("GodhomeGoldOverlay", typeof(RectTransform), typeof(Image));
                overlayObj.transform.SetParent(backgroundImg.transform, false);
                var rt = overlayObj.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;

                var img = overlayObj.GetComponent<Image>();
                img.raycastTarget = false;
                img.sprite = _goldTintOverlaySprite;
                img.color = Color.white;
            }
            else
            {
                overlayObj = existing.gameObject;
                var img = overlayObj.GetComponent<Image>();
                if (img != null) img.sprite = _goldTintOverlaySprite;
            }

            overlayObj.SetActive(true);
        }
    }
}
