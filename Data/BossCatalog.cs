// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;

namespace SilkSongGodHome.Data
{
    public enum BossCategory
    {
        Act1 = 0,
        Act2 = 1,
        HiddenAndOptional = 2,
        Act3AndMemory = 3,
        SeaOfSorrow = 4
    }

    public class BossEntry
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Subtitle { get; set; }
        public string SceneName { get; set; }
        public string PreferredGate { get; set; }
        public string DefeatedFlag { get; set; }
        public BossCategory Category { get; set; }
        public bool RequiresAct3World { get; set; }
        public bool UseDefeatedFlagOnly { get; set; }
        public string[] ExtraFlagsToSetTrue { get; set; }
        public string[] ExtraFlagsToResetFalse { get; set; }
        /// <summary>
        /// Optional custom dream-entry spawn coordinates (creates runtime 'door_dreamEnter' TransitionPoint).
        /// Used for bosses in large/multi-purpose rooms (e.g. Bonetown Invasion, Shakra, Craggler, Huge Flea).
        /// </summary>
        public bool HasCustomDreamEntry { get; set; }
        public float DreamDoorX { get; set; }
        public float DreamDoorY { get; set; }
        public bool DreamFaceRight { get; set; } = true;
        /// <summary>
        /// Pre-boss trash BattleWave object paths to skip in Godhome Mode (e.g. Groal, Crawfather, Broodmother, Lugoli).
        /// </summary>
        public string[] SkipWavePaths { get; set; }
        /// <summary>
        /// Optional additive sub-scene names to block from loading during this boss fight (e.g. Greymoor_08_boss during Shakra).
        /// </summary>
        public string[] BlockedAdditiveScenes { get; set; }
        /// <summary>
        /// Optional additive boss sub-scene name that MUST be force-loaded for this boss regardless of world/quest flags
        /// (e.g. Greymoor_08_mapper for Shakra, Bone_05_boss for Bell Beast, Ward_02_boss for The Unravelled).
        /// </summary>
        public string ForceAdditiveScene { get; set; }
    }

    /// <summary>
    /// Complete official Hollow Knight: Silksong + Sea of Sorrow boss catalog (56 bosses),
    /// verified directly against scene bundles (DisplayBossTitle + gates + PlayerData flags).
    /// </summary>
    public static class BossCatalog
    {
        public static readonly List<BossEntry> AllBosses = new List<BossEntry>
        {
            // ================= ACT 1: MOSS, MARROW & BELLHART =================
            new BossEntry
            {
                Id = "moss_mother",
                DisplayName = "Moss Mother",
                Subtitle = "Brood-Keeper of the Grotto",
                SceneName = "Tut_03",
                PreferredGate = "right1",
                DefeatedFlag = "defeatedMossMother",
                Category = BossCategory.Act1,
                ExtraFlagsToSetTrue = new[] { "completedTutorial", "bindCutscenePlayed", "SeenBindPrompt", "encounteredMossMother" }
            },
            new BossEntry
            {
                Id = "bell_beast",
                DisplayName = "Bell Beast",
                Subtitle = "Resonant Burrower of the Marrow",
                SceneName = "Bone_05",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedBellBeast",
                Category = BossCategory.Act1,
                ExtraFlagsToSetTrue = new[] { "encounteredBellBeast" }
            },
            new BossEntry
            {
                Id = "lace_1",
                DisplayName = "Lace (Deep Docks)",
                Subtitle = "Gilded Fencer of the Forge",
                SceneName = "Bone_East_12",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedLace1",
                // Lava Damage subtracts HP directly before Lace hops back into the arena.
                // Only her death effects set this flag, even if HP temporarily reaches zero.
                UseDefeatedFlagOnly = true,
                Category = BossCategory.Act1,
                ExtraFlagsToSetTrue = new[] { "encounteredLace1" },
                ExtraFlagsToResetFalse = new[] { "visitedCitadel", "laceLeftDocks" }
            },
            new BossEntry
            {
                Id = "fourth_chorus",
                DisplayName = "Fourth Chorus",
                Subtitle = "Colossus of the Far Fields",
                SceneName = "Bone_East_08",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedSongGolem",
                Category = BossCategory.Act1,
                ExtraFlagsToSetTrue = new[] { "hasBrolly" },
                ExtraFlagsToResetFalse = new[] { "encounteredSongGolem", "destroyedSongGolemRock" }
            },
            new BossEntry
            {
                Id = "savage_beastfly",
                DisplayName = "Savage Beastfly",
                Subtitle = "Apex Predator of Hunter's March",
                SceneName = "Ant_19",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedBoneFlyerGiant",
                Category = BossCategory.Act1
            },
            new BossEntry
            {
                Id = "moorwing",
                DisplayName = "Moorwing",
                Subtitle = "Winged Stalker of Greymoor",
                SceneName = "Greymoor_08",
                PreferredGate = "right1",
                DefeatedFlag = "defeatedVampireGnatBoss",
                Category = BossCategory.Act1,
                ExtraFlagsToResetFalse = new[]
                {
                    "visitedBellhart",
                    "visitedBellhartSaved",
                    "visitedCitadel",
                    "defeatedLastJudge",
                    "allowVampireGnatInAltLoc",
                    "VampireGnatDefeatedBeforeCaravanArrived",
                    "VampireGnatCorpseOnCaravan",
                    "VampireGnatCorpseInWater"
                }
            },
            new BossEntry
            {
                Id = "sister_splinter",
                DisplayName = "Sister Splinter",
                Subtitle = "Matron of Shellwood",
                SceneName = "Shellwood_18",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedSplinterQueen",
                Category = BossCategory.Act1,
                ExtraFlagsToSetTrue = new[] { "encounteredSplinterQueen" }
            },
            new BossEntry
            {
                Id = "widow",
                DisplayName = "Widow",
                Subtitle = "Weaver of Bellhart's Curse",
                SceneName = "Belltown_Shrine",
                PreferredGate = "top1",
                DefeatedFlag = "spinnerDefeated",
                Category = BossCategory.Act1,
                ExtraFlagsToSetTrue = new[] { "encounteredSpinner" },
                ExtraFlagsToResetFalse = new[] { "bellShrineBellhart" }
            },

            // ================= ACT 2: THE CITADEL =================
            new BossEntry
            {
                Id = "last_judge",
                DisplayName = "Last Judge",
                Subtitle = "Gatekeeper of the Blasted Steps",
                SceneName = "Coral_Judge_Arena",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedLastJudge",
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[]
                {
                    "bellShrineBoneForest",
                    "bellShrineWilds",
                    "bellShrineGreymoor",
                    "bellShrineShellwood",
                    "bellShrineBellhart",
                    "encounteredLastJudge"
                },
                ExtraFlagsToResetFalse = new[] { "visitedGrandGate", "visitedCitadel", "SeenLastJudgeGateOpen", "citadelWoken" }
            },
            new BossEntry
            {
                Id = "phantom",
                DisplayName = "Phantom",
                Subtitle = "Mist-Shrouded Organist",
                SceneName = "Organ_01",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedPhantom",
                Category = BossCategory.Act2
            },
            new BossEntry
            {
                Id = "cogwork_dancers",
                DisplayName = "Cogwork Dancers",
                Subtitle = "Twin Automatons of the Choral Chambers",
                SceneName = "Cog_Dancers",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedCogworkDancers",
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "encounteredCogworkDancers" },
                ExtraFlagsToResetFalse = new[]
                {
                    "defeatedCogworkDancers",
                    "UnlockedMelodyLift",
                    "MelodyLiftCanReturn",
                    "HasMelodyArchitect",
                    "HasMelodyLibrarian",
                    "HasMelodyConductor",
                    "wokeLiftWeaver",
                    "citadelHalfwayComplete",
                    "defeatedLaceTower",
                    "visitedCradle",
                    "laceTowerDoorOpened",
                    "ArchitectMelodyReturnSeen",
                    "SeenMelodyLibrarianReturn",
                    "ConductorWeaverDlgHeard"
                }
            },
            new BossEntry
            {
                Id = "trobbio",
                DisplayName = "Trobbio",
                Subtitle = "Flamboyant Maestro of the Stage",
                SceneName = "Library_13",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedTrobbio",
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "encounteredTrobbio" },
                ExtraFlagsToResetFalse = new[] { "trobbioCleanedUp", "defeatedTormentedTrobbio", "tormentedTrobbioLurking" }
            },
            new BossEntry
            {
                Id = "forebrothers",
                DisplayName = "Forebrothers Signis & Gron",
                Subtitle = "Overseers of Deep Docks",
                SceneName = "Dock_09",
                PreferredGate = "right1",
                DefeatedFlag = "defeatedDockForemen",
                UseDefeatedFlagOnly = true,
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "encounteredDockForemen" }
            },
            new BossEntry
            {
                Id = "great_conchflies",
                DisplayName = "Great Conchflies",
                Subtitle = "Drilling Pair of the Coral Gorge",
                SceneName = "Coral_11",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedCoralDrillers",
                UseDefeatedFlagOnly = true,
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "encounteredCoralDrillers" },
                ExtraFlagsToResetFalse = new[] { "coralDrillerSoloReady", "defeatedCoralDrillerSolo" }
            },
            new BossEntry
            {
                Id = "unravelled",
                DisplayName = "The Unravelled",
                Subtitle = "Tormented Soul of Whiteward",
                SceneName = "Ward_02",
                PreferredGate = "right1",
                DefeatedFlag = "wardBossDefeated",
                UseDefeatedFlagOnly = true,
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "wardWoken", "collectedWardKey", "collectedWardBossKey" },
                ExtraFlagsToResetFalse = new[] { "wardBossHatchOpened" }
            },
            new BossEntry
            {
                Id = "lace_tower",
                DisplayName = "Lace (The Cradle)",
                Subtitle = "Daughter of Pale Silk",
                SceneName = "Song_Tower_01",
                PreferredGate = "door_cutsceneEndLaceTower",
                DefeatedFlag = "defeatedLaceTower",
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "UnlockedMelodyLift", "MelodyLiftCanReturn", "encounteredLaceTower" },
                ExtraFlagsToResetFalse = new[]
                {
                    "laceTowerDoorOpened",
                    "visitedCradle",
                    "visitedRuinedCradle",
                    "UnlockSilkFinalCutscene",
                    "laceCorpseAddedEffects",
                    "act3_wokeUp",
                    "act3_enclaveWakeSceneCompleted",
                    "act3MapUpdated",
                    "CompletedRedMemory"
                }
            },
            new BossEntry
            {
                Id = "grand_mother_silk",
                DisplayName = "Grand Mother Silk",
                Subtitle = "Sovereign Monarch of Pharloom",
                SceneName = "Cradle_03",
                PreferredGate = "bot1",
                DefeatedFlag = "UnlockSilkFinalCutscene",
                UseDefeatedFlagOnly = true,
                Category = BossCategory.Act2,
                ExtraFlagsToSetTrue = new[] { "defeatedLaceTower", "visitedCradle" },
                ExtraFlagsToResetFalse = new[] { "encounteredSilk", "soulSnareReady" }
            },

            // ================= HIDDEN & OPTIONAL BOSSES =================
            new BossEntry
            {
                Id = "moss_mother_duo",
                DisplayName = "Moss Mother Duo",
                Subtitle = "Twin Matriarchs of Weavenest Atla",
                SceneName = "Weave_03",
                PreferredGate = "left1",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "defeatedMossMother" }
            },
            new BossEntry
            {
                Id = "skull_tyrant",
                DisplayName = "Skull Tyrant",
                Subtitle = "Crowned Beast of the Marrow",
                SceneName = "Bone_15",
                PreferredGate = "left1",
                DefeatedFlag = "skullKingDefeated",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "skullKingAwake" },
                ExtraFlagsToResetFalse = new[] { "skullKingDefeatedBlackThreaded", "skullKingWillInvade", "skullKingInvaded" }
            },
            new BossEntry
            {
                Id = "savage_beastfly_2",
                DisplayName = "Savage Beastfly (Volcanic)",
                Subtitle = "Inferno Rematch of the Far Fields",
                SceneName = "Bone_East_08",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedBoneFlyerGiantGolemScene",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "defeatedSongGolem", "defeatedBoneFlyerGiant", "hasBrolly" }
            },
            new BossEntry
            {
                Id = "disgraced_chef",
                DisplayName = "Disgraced Chef Lugoli",
                Subtitle = "Exiled Butcher of Sinner's Road",
                SceneName = "Dust_Chef",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedRoachkeeperChef",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToResetFalse = new[] { "gotPickledRoachEgg", "roachkeeperChefCorpsePrepared" },
                SkipWavePaths = new[] { "Battle Parent/Battle Scene/Wave 1" }
            },
            new BossEntry
            {
                Id = "broodmother",
                DisplayName = "Broodmother",
                Subtitle = "Matriarch of The Slab",
                SceneName = "Slab_16b",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedBroodMother",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToResetFalse = new[] { "broodMotherEyeCollected", "tinyBroodMotherAppeared" },
                SkipWavePaths = new[]
                {
                    "Broodmother Scene Control/Broodmother Scene/Battle Scene Broodmother/Wave 1",
                    "Broodmother Scene Control/Broodmother Scene/Battle Scene Broodmother/Wave 2",
                    "Broodmother Scene Control/Broodmother Scene/Battle Scene Broodmother/Wave 3"
                }
            },
            new BossEntry
            {
                Id = "first_sinner",
                DisplayName = "First Sinner",
                Subtitle = "Ancient Weaver of the Deep Prison",
                SceneName = "Slab_10b",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedFirstWeaver",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "HasSlabKeyA", "HasSlabKeyB", "HasSlabKeyC" },
                ExtraFlagsToResetFalse = new[] { "hasSilkBomb", "encounteredFirstWeaver" }
            },
            new BossEntry
            {
                Id = "groal_the_great",
                DisplayName = "Groal the Great",
                Subtitle = "Shaman Sovereign of Bilewater",
                SceneName = "Shadow_18",
                PreferredGate = "left1",
                DefeatedFlag = "DefeatedSwampShaman",
                Category = BossCategory.HiddenAndOptional,
                SkipWavePaths = new[]
                {
                    "Battle Scene/Wave 1 - also activate bell camlock",
                    "Battle Scene/Wave 2",
                    "Battle Scene/Wave 3 - Trap Swings",
                    "Battle Scene/Wave 4",
                    "Battle Scene/Wave 5 - Trap Swingsx2"
                }
            },
            new BossEntry
            {
                Id = "father_of_the_flame",
                DisplayName = "Father of the Flame",
                Subtitle = "Effigy of the Wisp Thicket",
                SceneName = "Belltown_08",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedWispPyreEffigy",
                Category = BossCategory.HiddenAndOptional
            },
            new BossEntry
            {
                Id = "raging_conchfly",
                DisplayName = "Raging Conchfly",
                Subtitle = "Lone Fury of the Sands of Karak",
                SceneName = "Coral_27",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedCoralDrillerSolo",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "defeatedCoralDrillers", "encounteredCoralDrillerSolo" }
            },
            new BossEntry
            {
                Id = "voltvyrm",
                DisplayName = "Voltvyrm",
                Subtitle = "Storm-Wrought Core of Karak",
                SceneName = "Coral_29",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedZapCoreEnemy",
                Category = BossCategory.HiddenAndOptional
            },
            new BossEntry
            {
                Id = "second_sentinel",
                DisplayName = "Second Sentinel",
                Subtitle = "Oathbound Blade of High Halls",
                SceneName = "Hang_17b",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedSongChevalierBoss",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "wokeSongChevalier", "songChevalierQuestReady", "encounteredSongChevalierBoss" }
            },
            new BossEntry
            {
                Id = "summoned_saviour",
                DisplayName = "Summoned Saviour",
                Subtitle = "Void-Born Vassal (Steel Soul Secret Boss)",
                SceneName = "Bone_Steel_Servant",
                PreferredGate = "left1",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToResetFalse = new[] { "EncounteredSummonedSaviour" }
            },
            new BossEntry
            {
                Id = "craggler",
                DisplayName = "Craggler",
                Subtitle = "Acid-Spitting Lurker of the Wormways",
                SceneName = "Crawl_04",
                PreferredGate = "door_dreamEnter",
                DefeatedFlag = "roofCrabDefeated",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "roofCrabEncountered" },
                HasCustomDreamEntry = true,
                DreamDoorX = 79.5f,
                DreamDoorY = 5.0f,
                DreamFaceRight = false
            },
            new BossEntry
            {
                Id = "garmond_zaza",
                DisplayName = "Garmond & Zaza",
                Subtitle = "Errant Knight of the Whispering Vaults",
                SceneName = "Library_09",
                PreferredGate = "door_dreamEnter",
                DefeatedFlag = "garmondWillAidInForumBattle",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "garmondInLibrary" },
                ExtraFlagsToResetFalse = new[] { "garmondWillAidInForumBattle", "garmondInEnclave", "garmondLibrarySeen" },
                HasCustomDreamEntry = true,
                DreamDoorX = 73.8f,
                DreamDoorY = 16.7f,
                DreamFaceRight = false
            },
            new BossEntry
            {
                Id = "shakra",
                DisplayName = "Shakra",
                Subtitle = "Cartographer Warrior of Greymoor",
                SceneName = "Greymoor_08",
                PreferredGate = "door_dreamEnter",
                DefeatedFlag = "", // Detected via Defeat Start FSM / HealthManager
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "visitedBellhart", "visitedBellhartSaved" },
                HasCustomDreamEntry = true,
                DreamDoorX = 37.4f,
                DreamDoorY = 7.0f,
                DreamFaceRight = false,
                BlockedAdditiveScenes = new[] { "Greymoor_08_boss" }
            },
            new BossEntry
            {
                Id = "skull_tyrant_invasion",
                DisplayName = "Skull Tyrant (Invasion)",
                Subtitle = "Rampaging Monarch of Bone Bottom",
                SceneName = "Bonetown",
                PreferredGate = "door_dreamEnter",
                DefeatedFlag = "skullKingKilled",
                Category = BossCategory.HiddenAndOptional,
                ExtraFlagsToSetTrue = new[] { "skullKingWillInvade", "EncounteredBonetownBoss" },
                ExtraFlagsToResetFalse = new[] { "skullKingKilled", "skullKingInvaded" },
                HasCustomDreamEntry = true,
                DreamDoorX = 235.6f,
                DreamDoorY = 9.0f,
                DreamFaceRight = true
            },
            new BossEntry
            {
                Id = "cogwork_clapper",
                DisplayName = "Cogwork Clapper",
                Subtitle = "Resonant Automaton of the Core",
                SceneName = "Cog_07",
                PreferredGate = "door_dreamEnter",
                DefeatedFlag = "",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                HasCustomDreamEntry = true,
                DreamDoorX = 21.5f,
                DreamDoorY = 72.0f,
                DreamFaceRight = true
            },
            new BossEntry
            {
                Id = "huge_flea",
                DisplayName = "Huge Flea",
                Subtitle = "Colossal Matriarch of the Memorium",
                SceneName = "Arborium_08",
                PreferredGate = "door_dreamEnter",
                DefeatedFlag = "tamedGiantFlea",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToResetFalse = new[] { "uncagedGiantFlea", "tamedGiantFlea" },
                HasCustomDreamEntry = true,
                DreamDoorX = 33.7f,
                DreamDoorY = 34.5f,
                DreamFaceRight = true
            },

            // ================= ACT 3: OLD HEARTS & MEMORY =================
            new BossEntry
            {
                Id = "bell_eater",
                DisplayName = "Bell Eater",
                Subtitle = "Colossal Centipede of the Bellways",
                SceneName = "Bellway_Centipede_Arena",
                PreferredGate = "top1",
                DefeatedFlag = "UnlockedFastTravelTeleport",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "UnlockedFastTravel", "bellCentipedeAppeared" }
            },
            new BossEntry
            {
                Id = "gurr_the_outcast",
                DisplayName = "Gurr the Outcast",
                Subtitle = "Hidden Hunter of the Far Fields",
                SceneName = "Bone_East_18b",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedAntTrapper",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "encounteredAntTrapper" }
            },
            new BossEntry
            {
                Id = "plasmified_zango",
                DisplayName = "Plasmified Zango",
                Subtitle = "Plasmium-Infused Alchemist of Wormways",
                SceneName = "Crawl_10",
                PreferredGate = "left1",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "BlueAssistantEnemyEncountered" }
            },
            new BossEntry
            {
                Id = "pinstress",
                DisplayName = "Pinstress",
                Subtitle = "Needle-Master of Mount Fay",
                SceneName = "Peak_07",
                PreferredGate = "bot1",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "visitedIceCore", "pinstressQuestReady", "PinstressPeakQuestOffered" },
                ExtraFlagsToResetFalse = new[] { "PinstressPeakBattleOffered", "PinstressPeakBattleAccepted" }
            },
            new BossEntry
            {
                Id = "lost_garmond",
                DisplayName = "Lost Garmond",
                Subtitle = "Black-Threaded Knight of Blasted Steps",
                SceneName = "Coral_33",
                PreferredGate = "right1",
                DefeatedFlag = "garmondBlackThreadDefeated",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "garmondFinalQuestReady", "metGarmondAct3" }
            },
            new BossEntry
            {
                Id = "tormented_trobbio",
                DisplayName = "Tormented Trobbio",
                Subtitle = "Void-Touched Encore",
                SceneName = "Library_13",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedTormentedTrobbio",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "defeatedTrobbio", "trobbioCleanedUp", "tormentedTrobbioLurking", "encounteredTormentedTrobbio" }
            },
            new BossEntry
            {
                Id = "crawfather",
                DisplayName = "Crawfather",
                Subtitle = "Magistrate of the Craw Court",
                SceneName = "Room_CrowCourt_02",
                PreferredGate = "top1",
                DefeatedFlag = "defeatedCrowCourt",
                Category = BossCategory.Act3AndMemory,
                ExtraFlagsToSetTrue = new[] { "encounteredCrowCourt" },
                ExtraFlagsToResetFalse = new[] { "defeatedCrowCourt", "hitCrowCourtSwitch", "CrowCourtInSession", "OpenedCrowSummonsDoor" },
                SkipWavePaths = new[]
                {
                    "Battle Scene/Wave 1",
                    "Battle Scene/Wave 2",
                    "Battle Scene/Wave 3",
                    "Battle Scene/Wave 4",
                    "Battle Scene/Wave 5"
                }
            },
            new BossEntry
            {
                Id = "seth",
                DisplayName = "Shrine Guardian Seth",
                Subtitle = "Eternal Shield of the Wood",
                SceneName = "Shellwood_22",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedSeth",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "encounteredSeth" }
            },
            new BossEntry
            {
                Id = "nyleth",
                DisplayName = "Nyleth",
                Subtitle = "Bloom-Heart of Shellwood Memory",
                SceneName = "Shellwood_11b_Memory",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedFlowerQueen",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "encounteredFlowerQueen" }
            },
            new BossEntry
            {
                Id = "karmelita",
                DisplayName = "Skarrsinger Karmelita",
                Subtitle = "Queen of the Ant Chorus",
                SceneName = "Memory_Ant_Queen",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedAntQueen",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true
            },
            new BossEntry
            {
                Id = "crust_king_khann",
                DisplayName = "Crust King Khann",
                Subtitle = "Monarch of the Coral Tower",
                SceneName = "Memory_Coral_Tower",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedCoralKing",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "encounteredCoralKing" }
            },
            new BossEntry
            {
                Id = "palestag",
                DisplayName = "Palestag",
                Subtitle = "Phantom Antler of Verdania",
                SceneName = "Clover_19",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedWhiteCloverstag",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "encounteredWhiteCloverstag" }
            },
            new BossEntry
            {
                Id = "clover_dancers",
                DisplayName = "Clover Dancers",
                Subtitle = "Twin Princes of Lost Verdania",
                SceneName = "Clover_10",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedCloverDancers",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "hasNeedolin", "hasNeedolinMemoryPowerup" }
            },
            new BossEntry
            {
                Id = "watcher_at_the_edge",
                DisplayName = "Watcher at the Edge",
                Subtitle = "Grey Warrior of the Sands",
                SceneName = "Coral_39",
                PreferredGate = "right1",
                DefeatedFlag = "defeatedGreyWarrior",
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "wokeGreyWarrior" }
            },
            new BossEntry
            {
                Id = "lost_lace",
                DisplayName = "Lost Lace",
                Subtitle = "Void-Bound Blade of the Abyss",
                SceneName = "Abyss_Cocoon",
                PreferredGate = "top1",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.Act3AndMemory,
                RequiresAct3World = true,
                ExtraFlagsToSetTrue = new[] { "EncounteredLostLace" }
            },

            // ================= SEA OF SORROW DLC =================
            new BossEntry
            {
                Id = "plasmalax",
                DisplayName = "Plasmalax",
                Subtitle = "Plasmium-Swollen Alchemist of Gamorga",
                SceneName = "Bay_Island_Basement",
                PreferredGate = "top1",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.SeaOfSorrow,
                ExtraFlagsToSetTrue = new[] { "bayIntroSequenceCompleted" },
                ExtraFlagsToResetFalse = new[] { "blueWhale_encountered", "BaySubmersibleDidFirstTravel" }
            },
            new BossEntry
            {
                Id = "captain_blueblood_bay",
                DisplayName = "Captain Blueblood (Pharloom Bay)",
                Subtitle = "Corsair Captain of the Assault",
                SceneName = "Bay_01",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedBayTownAssault",
                Category = BossCategory.SeaOfSorrow,
                ExtraFlagsToSetTrue = new[] { "bayIntroSequenceCompleted", "UnlockedBaySubmersible", "completedMemory_seafarer", "BayTownAssaultIsActive" }
            },
            new BossEntry
            {
                Id = "dreadclaw",
                DisplayName = "Dreadclaw",
                Subtitle = "Kelp Pirate Champion of Drowned Depths",
                SceneName = "Bay_Cave_11",
                PreferredGate = "left1",
                DefeatedFlag = "defeatedKelpPirateCrew",
                Category = BossCategory.SeaOfSorrow,
                ExtraFlagsToSetTrue = new[] { "encounteredKelpPirateCrew" }
            },
            new BossEntry
            {
                Id = "abersham",
                DisplayName = "Abersham the Insatiable",
                Subtitle = "Sovereign Gull of the Pillars",
                SceneName = "Bay_Island_Pillars",
                PreferredGate = "top1",
                DefeatedFlag = "defeatedBayGull",
                Category = BossCategory.SeaOfSorrow,
                ExtraFlagsToSetTrue = new[] { "bayHugeGullChasedFromTavern", "UnlockedBaySubmersible" },
                ExtraFlagsToResetFalse = new[] { "smeebugGullLeft" }
            },
            new BossEntry
            {
                Id = "captain_blueblood_final",
                DisplayName = "Captain Blueblood (Hatchery Rock)",
                Subtitle = "Dread Sovereign of the Sea of Sorrow",
                SceneName = "Bay_Treasure_Island",
                PreferredGate = "door_arrive",
                DefeatedFlag = "", // Detected via HealthManager kill
                Category = BossCategory.SeaOfSorrow,
                ExtraFlagsToSetTrue = new[] { "defeatedBayTownAssault", "UnlockedBaySubmersible", "bayPirateBossFinalEncountered" },
                ExtraFlagsToResetFalse = new[] { "upgradedSeafarerCrest" }
            },
            new BossEntry
            {
                Id = "plasmidia",
                DisplayName = "Plasmidia",
                Subtitle = "Daughter of the Depths (Walk-in Fight, No Rod Needed)",
                SceneName = "Bay_Cave_10",
                PreferredGate = "right1",
                DefeatedFlag = "defeatedBlueAngel",
                UseDefeatedFlagOnly = true,
                Category = BossCategory.SeaOfSorrow,
                ExtraFlagsToSetTrue = new[] { "HasLocketLure", "hasLavaLure", "encounteredBlueAngel" }
            }
        };

        private static Dictionary<string, BossEntry> _byId;

        /// <summary>
        /// Verified direct-in-arena spawn coordinates (door_dreamEnter) for all 56 bosses
        /// so Hornet spawns directly inside every boss arena (no long hallway walks!).
        /// </summary>
        private static readonly Dictionary<string, (float X, float Y, bool FaceRight)> ArenaDreamDoors =
            new Dictionary<string, (float X, float Y, bool FaceRight)>
            {
                ["moss_mother"] = (54.1f, 18.6f, true),
                ["bell_beast"] = (85.5f, 4.6f, false),
                ["lace_1"] = (88.8f, 8.6f, true),
                ["fourth_chorus"] = (78.0f, 8.1f, true),
                ["savage_beastfly"] = (49.6f, 35.6f, false),
                ["sister_splinter"] = (51.4f, 9.6f, false),
                ["skull_tyrant"] = (99.6f, 15.6f, true),
                ["widow"] = (54.4f, 9.6f, true),
                ["great_conchflies"] = (61.8f, 15.6f, false),
                ["moorwing"] = (37.4f, 7.0f, false),
                ["phantom"] = (84.4f, 105.6f, false),
                ["last_judge"] = (53.3f, 30.7f, true),
                ["forebrothers"] = (26.5f, 8.6f, true),
                ["gurr_the_outcast"] = (170.2f, 7.4f, true),
                ["craggler"] = (79.5f, 5.0f, true),
                ["disgraced_chef"] = (41.9f, 36.6f, false),
                ["groal_the_great"] = (56.5f, 12.5f, true),
                ["crawfather"] = (35.2f, 22.6f, false),
                ["father_of_the_flame"] = (59.0f, 10.0f, false),
                ["voltvyrm"] = (170.0f, 25.6f, true),
                ["raging_conchfly"] = (22.3f, 34.6f, false),
                ["broodmother"] = (67.5f, 7.5f, false),
                ["first_sinner"] = (38.3f, 9.5f, true),
                ["cogwork_dancers"] = (39.9f, 5.5f, true),
                ["trobbio"] = (69.5f, 15.6f, true),
                ["unravelled"] = (44.0f, 8.9f, true),
                ["second_sentinel"] = (37.0f, 7.5f, true),
                ["lace_tower"] = (50.2f, 102.8f, true),
                ["grand_mother_silk"] = (42.2f, 134.6f, true),
                ["garmond_zaza"] = (73.8f, 16.7f, true),
                ["cogwork_clapper"] = (21.5f, 72.0f, true),
                ["shakra"] = (37.4f, 7.0f, false),
                ["clover_dancers"] = (85.0f, 39.5f, true),
                ["palestag"] = (37.5f, 18.1f, false),
                ["nyleth"] = (18.0f, 109.5f, false),
                ["crust_king_khann"] = (50.6f, 558.1f, true),
                ["karmelita"] = (149.0f, 21.1f, true),
                ["seth"] = (111.0f, 10.5f, false),
                ["lost_garmond"] = (29.5f, 62.0f, false),
                ["plasmified_zango"] = (26.7f, 8.0f, false),
                ["pinstress"] = (32.0f, 87.4f, true),
                ["watcher_at_the_edge"] = (137.0f, 9.5f, true),
                ["bell_eater"] = (138.75f, 8.0f, true),
                ["summoned_saviour"] = (26.5f, 6.5f, false),
                ["tormented_trobbio"] = (69.5f, 15.6f, true),
                ["skull_tyrant_invasion"] = (235.6f, 9.0f, true),
                ["moss_mother_duo"] = (4.3f, 21.6f, true),
                ["savage_beastfly_2"] = (81.0f, 15.8f, true),
                ["huge_flea"] = (33.7f, 34.5f, true),
                ["lost_lace"] = (41.6f, 8.0f, true),
                ["captain_blueblood_bay"] = (116.5f, 10.6f, true),
                ["captain_blueblood_final"] = (285.0f, 57.5f, true),
                ["dreadclaw"] = (172.5f, 53.0f, true),
                ["abersham"] = (103.0f, 175.5f, true),
                ["plasmalax"] = (288.0f, 8.0f, true),
                ["plasmidia"] = (43.5f, 12.0f, false)
            };

        private static readonly Dictionary<string, string> AdditiveBossScenes =
            new Dictionary<string, string>
            {
                ["bell_beast"] = "Bone_05_boss",
                ["fourth_chorus"] = "Bone_East_08_boss_golem",
                ["moorwing"] = "Greymoor_08_boss",
                ["cogwork_dancers"] = "Cog_Dancers_boss",
                ["unravelled"] = "Ward_02_boss",
                ["shakra"] = "Greymoor_08_mapper",
                ["skull_tyrant_invasion"] = "Bonetown_boss",
                ["savage_beastfly_2"] = "Bone_East_08_boss_beastfly",
                ["captain_blueblood_bay"] = "Bay_01_boss",
                ["plasmalax"] = "Bay_Island_Basement_boss"
            };

        static BossCatalog()
        {
            foreach (var b in AllBosses)
            {
                if (b == null) continue;
                if (ArenaDreamDoors.TryGetValue(b.Id, out var d))
                {
                    b.HasCustomDreamEntry = true;
                    b.PreferredGate = "door_dreamEnter";
                    b.DreamDoorX = d.X;
                    b.DreamDoorY = d.Y;
                    b.DreamFaceRight = d.FaceRight;
                }
                if (AdditiveBossScenes.TryGetValue(b.Id, out var addScene))
                {
                    b.ForceAdditiveScene = addScene;
                }
            }
        }

        public static BossEntry GetById(string id)
        {
            if (_byId == null)
            {
                _byId = new Dictionary<string, BossEntry>();
                foreach (var b in AllBosses)
                    _byId[b.Id] = b;
            }
            return _byId.TryGetValue(id, out var entry) ? entry : null;
        }
    }
}
