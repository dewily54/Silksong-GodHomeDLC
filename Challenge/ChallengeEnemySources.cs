// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;

namespace SilkSongGodHome.Challenge
{
    // Journal IDs on objects with positive HP in local scene bundles.
    // Prefer arena variants, then smaller scenes. A room may also supply
    // its own source for a spawner or an enemy added in a later build.
    internal static class ChallengeEnemySources
    {
        private static readonly Dictionary<string, string[]> Scenes =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Abyss Crawler"] = new[] { "Abyss_03", "Abyss_01", "Abyss_13" },
            ["Abyss Crawler Large"] = new[] { "Abyss_06", "Abyss_04", "Abyss_05" },
            ["Abyss Mass"] = new[] { "Bone_Steel_Servant" },
            ["Arborium Keeper"] = new[] { "Arborium_03", "Arborium_07", "Arborium_01" },
            ["Aspid Collector"] = new[] { "Bone_05b", "Crawl_06", "Bone_01b" },
            ["Bell Fly"] = new[] { "Belltown_04", "Belltown_basement_03" },
            ["Bell Goomba"] = new[] { "Wisp_03", "Belltown_04", "Belltown_basement_03" },
            ["Blade Spider"] = new[] { "Coral_25", "Wisp_09", "Clover_20" },
            ["Blade Spider Hang"] = new[] { "Wisp_09", "Clover_20", "Cradle_Destroyed_Challenge_02" },
            ["Bloat Roach"] = new[] { "Shadow_01", "Shadow_02" },
            ["Bloom Puncher"] = new[] { "Arborium_05", "Shellwood_11", "Shellwood_10" },
            ["Bloom Shooter"] = new[] { "Arborium_05", "Arborium_03", "Shellwood_03" },
            ["Blueblood Whale"] = new[] { "Bay_Island_Basement_boss" },
            ["Bone Beast"] = new[] { "Bone_05_boss" },
            ["Bone Circler"] = new[] { "Arborium_02", "Dock_16", "Bone_02" },
            ["Bone Circler Vicious"] = new[] { "Arborium_02", "Bone_East_09", "Bellway_03" },
            ["Bone Crawler"] = new[] { "Arborium_02", "Bone_16", "Bone_07" },
            ["Bone Flyer"] = new[] { "Arborium_02", "Dock_08", "Bone_06" },
            ["Bone Flyer Giant"] = new[] { "Bone_East_08_boss_beastfly", "Ant_19" },
            ["Bone Goomba"] = new[] { "Arborium_02", "Bone_02", "Bone_14" },
            ["Bone Goomba Bounce Fly"] = new[] { "Weave_05b", "Abyss_09" },
            ["Bone Goomba Large"] = new[] { "Arborium_02", "Dock_16", "Bone_02" },
            ["Bone Hopper"] = new[] { "Bone_East_18", "Bone_East_03", "Bone_East_24" },
            ["Bone Hopper Giant"] = new[] { "Bone_East_18", "Bone_East_24" },
            ["Bone Hunter"] = new[] { "Ant_04_mid", "Bone_East_16", "Bone_East_02" },
            ["Bone Hunter Buzzer"] = new[] { "Ant_04_mid", "Ant_14", "Ant_03" },
            ["Bone Hunter Chief"] = new[] { "Memory_Ant_Queen" },
            ["Bone Hunter Child"] = new[] { "Ant_04_mid", "Bone_East_04c", "Bone_East_22" },
            ["Bone Hunter Fly"] = new[] { "Ant_04_mid", "Bone_East_04c", "Bone_East_22" },
            ["Bone Hunter Throw"] = new[] { "Ant_02", "Bone_East_25", "Ant_21" },
            ["Bone Hunter Tiny"] = new[] { "Ant_14", "Ant_03", "Bone_East_04" },
            ["Bone Hunter Trapper"] = new[] { "Bone_East_18b" },
            ["Bone Roller"] = new[] { "Arborium_03", "Tut_01b", "Weave_03" },
            ["Bone Spitter"] = new[] { "Bone_East_08_boss_beastfly", "Bone_East_LavaChallenge", "Bone_East_14b" },
            ["Bone Thumper"] = new[] { "Weave_11", "Arborium_04", "Tut_01b" },
            ["Bone Worm"] = new[] { "Crawl_06", "Crawl_03b", "Crawl_07" },
            ["Bone Worm BlueBlood"] = new[] { "Crawl_07", "Crawl_05", "Crawl_09" },
            ["Bone Worm BlueTurret"] = new[] { "Crawl_03b", "Crawl_05", "Crawl_03" },
            ["Catcher"] = new[] { "Bay_Raft", "Bay_Island_Test" },
            ["Catcher Fly"] = new[] { "Bay_Raft", "Bay_Island_Test" },
            ["Catcher Long"] = new[] { "Bay_Raft", "Bay_Island_Test" },
            ["Citadel Bat"] = new[] { "Hang_15", "Under_16", "Hang_10" },
            ["Citadel Bat Large"] = new[] { "Arborium_11", "Library_09" },
            ["Clover Dancer"] = new[] { "Clover_10" },
            // The Cogwork pair has no standalone journal record on its health managers.
            [ChallengeDancerSpec.Cogwork] = new[] { "Cog_Dancers_boss" },
            ["Cloverstag"] = new[] { "Clover_06", "Clover_16" },
            ["Cloverstag White"] = new[] { "Clover_19" },
            ["Coral Big Jellyfish"] = new[] { "Memory_Coral_Tower" },
            ["Coral Brawler"] = new[] { "Memory_Coral_Tower" },
            ["Coral Bubble Brute"] = new[] { "Memory_Coral_Tower" },
            ["Coral Conch Driller"] = new[] { "Coral_38", "Coral_27", "Memory_Coral_Tower" },
            ["Coral Conch Driller Giant"] = new[] { "Coral_11", "Coral_27" },
            ["Coral Conch Shooter"] = new[] { "Arborium_06", "Coral_11", "Coral_12" },
            ["Coral Conch Shooter Heavy"] = new[] { "Arborium_06", "Coral_11", "Coral_27" },
            ["Coral Conch Stabber"] = new[] { "Coral_35b", "Coral_26", "Coral_44" },
            ["Coral Flyer"] = new[] { "Memory_Coral_Tower" },
            ["Coral Flyer Throw"] = new[] { "Memory_Coral_Tower" },
            ["Coral Goomba Large"] = new[] { "Arborium_06" },
            ["Coral Goombas"] = new[] { "Memory_Coral_Tower" },
            ["Coral Hunter"] = new[] { "Memory_Coral_Tower" },
            ["Coral Judge"] = new[] { "Coral_12", "Coral_32", "Coral_02" },
            ["Coral Judge Child"] = new[] { "Coral_36" },
            ["Coral King"] = new[] { "Memory_Coral_Tower" },
            ["Coral Spike Goomba"] = new[] { "Coral_38", "Coral_41", "Coral_24" },
            ["Coral Swimmer Fat"] = new[] { "Memory_Coral_Tower" },
            ["Coral Swimmer Small"] = new[] { "Memory_Coral_Tower" },
            ["Coral Warrior"] = new[] { "Memory_Coral_Tower" },
            ["Coral Warrior Grey"] = new[] { "Coral_39" },
            ["Crawfather"] = new[] { "Room_CrowCourt_02" },
            ["Crow"] = new[] { "Greymoor_17", "Greymoor_22", "Greymoor_15" },
            ["Crowman"] = new[] { "Greymoor_02", "Room_CrowCourt", "Greymoor_15b" },
            ["Crowman Dagger"] = new[] { "Greymoor_02", "Room_CrowCourt", "Greymoor_15b" },
            ["Crowman Dagger Juror"] = new[] { "Room_CrowCourt_02" },
            ["Crowman Juror"] = new[] { "Room_CrowCourt_02" },
            ["Crowman Juror Tiny"] = new[] { "Room_CrowCourt_02", "Greymoor_15", "Greymoor_15b" },
            ["Crypt Worm"] = new[] { "Crawl_07", "Crawl_05", "Crawl_09" },
            ["Crystal Drifter"] = new[] { "Peak_04", "Peak_05e", "Peak_06" },
            ["Crystal Drifter Giant"] = new[] { "Peak_06" },
            ["Dock Bomber"] = new[] { "Dock_03d", "Dock_03c", "Dock_02" },
            ["Dock Charger"] = new[] { "Dock_03c", "Dock_02b", "Dock_03" },
            ["Dock Flyer"] = new[] { "Dock_06_Church", "Dock_03d", "Bone_East_01" },
            ["Dock Worker"] = new[] { "Dock_05", "Dock_06_Church", "Bone_East_01" },
            ["Dragonfly Large"] = new[] { "Clover_18" },
            ["Dustroach"] = new[] { "Dust_12", "Dust_01", "Dust_11" },
            ["Dustroach Pollywog"] = new[] { "Shadow_13" },
            ["Farmer Catcher"] = new[] { "Wisp_03", "Greymoor_20c", "Greymoor_05" },
            ["Farmer Centipede"] = new[] { "Greymoor_10", "Greymoor_20c", "Greymoor_05" },
            ["Farmer Scissors"] = new[] { "Greymoor_20c", "Greymoor_06", "Greymoor_05" },
            ["Farmer Wisp"] = new[] { "Wisp_07", "Wisp_02" },
            ["Fields Flock Flyers"] = new[] { "Bone_East_02", "Bone_East_07", "Bone_East_17" },
            ["Fields Flyer"] = new[] { "Bone_East_25", "Dock_03d", "Bone_East_02" },
            ["Fields Goomba"] = new[] { "Bone_East_18c", "Bone_East_16", "Bone_East_20" },
            ["Flower Drifter"] = new[] { "Shellwood_Witch", "Shellwood_08", "Arborium_03" },
            ["Flower Queen"] = new[] { "Shellwood_11b_Memory" },
            ["Garmond"] = new[] { "Coral_33" },
            ["Gloom Beast"] = new[] { "Abyss_02b" },
            ["Gnat Giant"] = new[] { "Greymoor_16" },
            ["Grass Goomba"] = new[] { "Clover_01b", "Clover_05c", "Clover_03" },
            ["Grasshopper Child"] = new[] { "Clover_10_web", "Clover_11", "Clover_04b" },
            ["Grasshopper Fly"] = new[] { "Clover_21", "Clover_04b", "Clover_02c" },
            ["Grasshopper Slasher"] = new[] { "Clover_21", "Clover_04b", "Clover_02c" },
            ["Gull Boss"] = new[] { "Bay_Island_Tavern", "Bay_Island_Pillars" },
            ["Gull Mid"] = new[] { "Bay_Mansion", "Bay_Island_Pillars", "Bay_Fort_06" },
            ["Gull Small"] = new[] { "Bay_Fort_13", "Bay_Mansion", "Bay_Island_Pillars" },
            ["Hornet Dragonfly"] = new[] { "Clover_01b", "Clover_05c", "Clover_03" },
            ["Hunter Queen"] = new[] { "Memory_Ant_Queen" },
            ["Jelly Giant"] = new[] { "Bay_Cave_12", "Bay_Cave_02", "Bay_Cave_06" },
            ["Jelly Tiny"] = new[] { "Bay_Cave_09", "Bay_Cave_03", "Bay_Cave_04" },
            ["Lace"] = new[] { "Bone_East_12", "Song_Tower_01" },
            ["Lightbearer"] = new[] { "Library_04" },
            ["Lilypad Fly"] = new[] { "Clover_06", "Clover_16", "Clover_18" },
            ["Lilypad Trap"] = new[] { "Clover_01b", "Clover_10_web", "Clover_19" },
            ["Mite"] = new[] { "Greymoor_16", "Greymoor_17", "Greymoor_11" },
            ["Mite Heavy"] = new[] { "Under_03c", "Slab_13", "Slab_15" },
            ["Mitefly"] = new[] { "Greymoor_16", "Greymoor_17", "Greymoor_11" },
            ["MossBone Crawler"] = new[] { "Arborium_04", "Arborium_01", "Tut_03" },
            ["MossBone Crawler Fat"] = new[] { "Arborium_09" },
            ["MossBone Fly"] = new[] { "Arborium_04", "Arborium_01", "Tut_01b" },
            ["Mossbone Mother"] = new[] { "Tut_03", "Tut_02" },
            ["Peaks Drifter"] = new[] { "Peak_04c", "Peak_07", "Peak_01" },
            ["Pilgrim 01"] = new[] { "Bone_18", "Mosstown_01", "Shellgrave" },
            ["Pilgrim 01 Song"] = new[] { "Song_12", "Song_03", "Song_09" },
            ["Pilgrim 02"] = new[] { "Shellgrave", "Bone_East_10", "Dock_08" },
            ["Pilgrim 02 Song"] = new[] { "Song_09", "Song_11", "Song_02" },
            ["Pilgrim 03"] = new[] { "Bone_18", "Mosstown_01", "Shellgrave" },
            ["Pilgrim 03 Song"] = new[] { "Hang_04_boss", "Song_14", "Song_12" },
            ["Pilgrim 03 Understore"] = new[] { "Under_11", "Under_03b", "Under_10" },
            ["Pilgrim 04"] = new[] { "Crawl_06", "Greymoor_08", "Shellwood_04b" },
            ["Pilgrim 04 Song"] = new[] { "Song_14", "Song_12", "Song_09" },
            ["Pilgrim 05"] = new[] { "Coral_33", "Bone_18", "Greymoor_08" },
            ["Pilgrim Bell Thrower"] = new[] { "Shellgrave", "Greymoor_13", "Coral_02" },
            ["Pilgrim Bellthrower Fly"] = new[] { "Shellwood_04c", "Greymoor_13", "Crawl_02" },
            ["Pilgrim Fisher"] = new[] { "Shellwood_04b", "Shellwood_02", "Shellwood_01" },
            ["Pilgrim Fly"] = new[] { "Shellwood_04c", "Coral_33", "Bone_18" },
            ["Pilgrim Hiker"] = new[] { "Coral_33", "Coral_12", "Coral_03" },
            ["Pilgrim Moss Spitter"] = new[] { "Crawl_06", "Mosstown_01", "Mosstown_02" },
            ["Pilgrim Staff Understore"] = new[] { "Under_07", "Under_10", "Under_04" },
            ["Pilgrim StaffWielder"] = new[] { "Bone_12", "Shellgrave", "Greymoor_13" },
            ["Pilgrim Stomper Song"] = new[] { "Song_12", "Song_11", "Song_02" },
            ["Pinstress Boss"] = new[] { "Peak_07" },
            ["Pirate Boss Kelp"] = new[] { "Bay_Cave_11" },
            ["Pirate Cannonball"] = new[] { "Bay_Fort_03", "Bay_Fort_05", "Bay_Fort_12" },
            ["Pirate Crab"] = new[] { "Bay_Fort_09", "Bay_Fort_11", "Bay_Fort_05" },
            ["Pirate Fly"] = new[] { "Bay_Fort_04", "Bay_Fort_11", "Bay_Fort_08" },
            ["Pirate Hookfly"] = new[] { "Bay_Fort_04", "Bay_Cave_08", "Bay_Fort_03" },
            ["Pirate Hookshot"] = new[] { "Bay_Fort_04", "Bay_Fort_09", "Bay_Fort_08" },
            ["Pirate Huge"] = new[] { "Bay_Fort_08", "Bay_Armada" },
            ["Poke Swimmer"] = new[] { "Memory_Coral_Tower" },
            ["Pond Skater"] = new[] { "Arborium_05", "Shellwood_04b", "Shellwood_02" },
            ["Prawn"] = new[] { "Bay_03", "Bay_04", "Bay_Fort_03" },
            ["Prawn Kelp"] = new[] { "Bay_Cave_09", "Bay_Cave_01", "Bay_Cave_03" },
            ["Rhino"] = new[] { "Arborium_02", "Bone_East_10_Church", "Bone_East_10_Room" },
            ["Roachfeeder Short"] = new[] { "Greymoor_11", "Dust_02", "Greymoor_12" },
            ["Roachfeeder Tall"] = new[] { "Dust_01", "Dust_02", "Dust_06" },
            ["Roachkeeper"] = new[] { "Dust_06", "Dust_05" },
            ["Roachkeeper Chef"] = new[] { "Dust_Chef" },
            ["Roachkeeper Chef Tiny"] = new[] { "Dust_Chef" },
            ["Rock Roller"] = new[] { "Bone_06", "Bone_07", "Bone_04" },
            ["Roof Crab"] = new[] { "Crawl_04" },
            ["Rosary Pilgrim"] = new[] { "Shadow_23", "Shellgrave", "Bonegrave" },
            ["Rosary Thief"] = new[] { "Coral_42", "Shadow_28", "Bone_East_10_Room" },
            ["Scholar"] = new[] { "Library_14", "Library_06", "Library_02" },
            ["Scrollkeeper"] = new[] { "Library_06", "Library_01", "Library_04" },
            ["Seth"] = new[] { "Shellwood_22" },
            ["Shell Fossil Mimic"] = new[] { "Greymoor_17", "Bone_14", "Bone_06" },
            ["Shellwood Wasp"] = new[] { "Shellwood_02", "Shellwood_26", "Shellwood_01" },
            ["Shield Dock Worker"] = new[] { "Dock_09", "Dock_08", "Room_Forge" },
            ["Skull King"] = new[] { "Bonetown_boss", "Bone_15" },
            ["Slab Fly Broodmother"] = new[] { "Slab_16b" },
            ["Slab Fly Large"] = new[] { "Slab_16b", "Bone_East_04c", "Shadow_21" },
            ["Slab Fly Mid"] = new[] { "Slab_16b", "Slab_13", "Slab_15" },
            ["Slab Fly Small"] = new[] { "Slab_05", "Slab_23", "Slab_16" },
            ["Slab Fly Small Fresh"] = new[] { "Slab_16b" },
            ["Slab Prisoner Fly New"] = new[] { "Slab_14", "Slab_15" },
            ["Slab Prisoner Leaper New"] = new[] { "Slab_14", "Slab_15", "Slab_05" },
            ["Small Crab"] = new[] { "Crawl_04" },
            ["Song Administrator"] = new[] { "Hang_04_boss", "Hang_04", "Hang_03_top" },
            ["Song Automaton 01"] = new[] { "Cog_09", "Cog_05", "Cog_08" },
            ["Song Automaton 02"] = new[] { "Cog_05", "Cog_08", "Cog_04" },
            ["Song Automaton Ball"] = new[] { "Cog_07" },
            ["Song Automaton Fly"] = new[] { "Song_29", "Cog_06", "Cog_07" },
            ["Song Automaton Fly Spike"] = new[] { "Cog_05", "Cog_08" },
            ["Song Automaton Goomba"] = new[] { "Cog_08", "Cog_04" },
            ["Song Automaton Shield"] = new[] { "Cog_06", "Cog_05", "Cog_08" },
            ["Song Creeper"] = new[] { "Ward_09", "Ward_03" },
            ["Song Golem"] = new[] { "Bone_East_08_boss_golem" },
            ["Song Handmaiden"] = new[] { "Hang_04_boss", "Hang_14", "Song_17" },
            ["Song Heavy Sentry"] = new[] { "Hang_04_boss", "Hang_04" },
            ["Song Knight"] = new[] { "Hang_17b", "Hang_07", "Song_25" },
            ["Song Pilgrim 01"] = new[] { "Hang_04_boss", "Song_07", "Song_03" },
            ["Song Pilgrim 02"] = new[] { "Ward_06", "Ward_09", "Ward_03" },
            ["Song Pilgrim 03"] = new[] { "Hang_04_boss", "Slab_01", "Song_07" },
            ["Song Pilgrim Maestro"] = new[] { "Hang_04_boss", "Hang_02", "Hang_13" },
            ["Song Reed"] = new[] { "Hang_04_boss", "Song_08", "Slab_01" },
            ["Song Reed Grand"] = new[] { "Hang_07", "Song_25" },
            ["Song Scholar Acolyte"] = new[] { "Library_15", "Library_06", "Library_01" },
            ["Song Threaded Husk"] = new[] { "Ward_02_boss", "Ward_07", "Ward_02b" },
            ["Song Threaded Husk Spin"] = new[] { "Ward_02_boss", "Ward_02" },
            ["Spike Lazy Flyer"] = new[] { "Cradle_Destroyed_Challenge_01" },
            ["Spike Swimmer"] = new[] { "Memory_Coral_Tower" },
            ["Spine Floater"] = new[] { "Bone_East_14", "Bone_East_14b" },
            ["Splinter Queen"] = new[] { "Shellwood_18" },
            ["Squid"] = new[] { "Bay_03", "Bay_Raft", "Bay_04" },
            ["Squid Blueblood"] = new[] { "Bay_Island" },
            ["Stick Insect"] = new[] { "Shellwood_15", "Shellwood_02", "Shellwood_01b" },
            ["Stick Insect Charger"] = new[] { "Shellwood_20", "Shellwood_02", "Shellwood_01b" },
            ["Stick Insect Flyer"] = new[] { "Shellwood_26", "Shellwood_18" },
            ["Surface Scuttler"] = new[] { "Abandoned_town" },
            ["Swamp Barnacle"] = new[] { "Aqueduct_08", "Aqueduct_07", "Aqueduct_02" },
            ["Swamp Drifter"] = new[] { "Shadow_25", "Shadow_14", "Shadow_26" },
            ["Swamp Ductsucker"] = new[] { "Aqueduct_04", "Aqueduct_03", "Aqueduct_01" },
            ["Swamp Goomba"] = new[] { "Shadow_26", "Shadow_11", "Shadow_21" },
            ["Swamp Mosquito"] = new[] { "Shadow_18", "Shadow_11", "Shadow_04" },
            ["Swamp Mosquito Skinny"] = new[] { "Aqueduct_02", "Aqueduct_03", "Aqueduct_01" },
            ["Swamp Muckman Tall"] = new[] { "Shadow_18", "Shadow_16", "Shadow_19" },
            ["Tar Slug"] = new[] { "Dock_04", "Dock_03c", "Dock_02b" },
            ["Tar Slug Huge"] = new[] { "Dock_11" },
            ["Understore Automaton"] = new[] { "Under_19c", "Under_19b", "Under_19" },
            ["Understore Automaton EX"] = new[] { "Under_21", "Under_19b", "Under_19" },
            ["Understore Heavy"] = new[] { "Under_03", "Under_07", "Under_10" },
            ["Understore Mite Giant"] = new[] { "Hang_09", "Hang_10", "Ward_06" },
            ["Understore Poker"] = new[] { "Under_07", "Under_10", "Under_04" },
            ["Understore Small"] = new[] { "Under_12", "Under_11", "Under_06" },
            ["Understore Thrower"] = new[] { "Under_12", "Under_07", "Under_10" },
            ["Vampire Gnat"] = new[] { "Greymoor_05_boss", "Greymoor_08_boss" },
            ["Weaver Servitor"] = new[] { "Weave_13", "Weave_04", "Weave_02" },
            ["Weaver Servitor Large"] = new[] { "Peak_04d", "Peak_02" },
            ["White Palace Fly"] = new[] { "Memory_Red" },
            ["Woodtock Large"] = new[] { "Bay_Island", "Bay_Island_Basement" },
            ["Woodtock Small"] = new[] { "Bay_Island", "Bay_Island_Basement" },
            ["Wraith"] = new[] { "Dust_Maze_01" },
        };

        // A journal hit can identify a single body part or an actor waiting
        // for an external arena controller. Preserve donor metadata for inspection.
        private static readonly HashSet<string> UnsupportedBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Bone Beast", "Blueblood Whale", "Bone Hunter Trapper", "Splinter Queen", "Song Golem",
            // These controllers need separate scene objects for the phase change,
            // arena spikes, camera locks, or the platforms used by attacks.
            "Hunter Queen", "Clover Dancer", "Cloverstag White",
            "Coral King", "Flower Queen", "Abyss Mass", "Pinstress Boss", "Gull Boss", "Bone Flyer Giant",
            // Forge excludes bosses even when a scene provides a standalone body.
            "Lace", "Lost Lace", "Mossbone Mother", "Song Knight", "Slab Fly Broodmother",
            "Roachkeeper Chef", "Crawfather", "Seth", "Skull King", "Garmond", "Coral Warrior Grey",
            "Coral Conch Driller Giant", "Vampire Gnat", "Roof Crab", "Song Automaton Ball",
            "Pirate Boss Kelp", "Cogwork Dancers", "Clockwork Dancer", "Spinner Boss",
            "Tormented Trobbio", "Swamp Shaman", "Zap Core Enemy", "Giant Flea", "Silk Boss",
            "Giant Centipede", "Conductor Boss", "Blue Assistant", "Blueblood Angel", "Shakra",
            "First Weaver", "Dock Guard Thrower", "Last Judge", "Wisp Pyre Effigy", "Phantom",
            "Pirate Boss", "Garmond_Zaza", "Trobbio"
        };
        public static bool Unsupported(string id) => id != null && UnsupportedBosses.Contains(id);

        internal static void RegisterBoss(string id) => UnsupportedBosses.Add(id);

        public const string Bellbearer = "Pilgrim 03 Song";
        public static string DisplayName(string id, string saved) =>
            string.Equals(id, Bellbearer, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(saved) || string.Equals(saved.Replace(" ", ""), "Pilgrim03Song", StringComparison.OrdinalIgnoreCase))
                ? "Choir Bellbearer" : saved;

        // The same AlertRange class is also used for attacks and dodges.
        public static bool IsAwarenessRange(string name) =>
            name == "Alert Range" || name == "Unalert Range" || name == "ReAlert Range" ||
            name == "Aggro Range" || name == "Awake Range" || name == "Wake Range" ||
            name == "Rewake Range" || name == "Wake Range OffWall" || name == "Soft Wake Range" ||
            name == "WakeByNoise Range" || name == "Look Range";

        // Journal IDs, independent of language. These are warnings, not an
        // import blacklist. A suitable surface, pool or route can still work.
        private static readonly HashSet<string> Surface = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Abyss Crawler", "Abyss Crawler Large", "Bone Crawler", "MossBone Crawler", "MossBone Crawler Fat",
            "Bone Goomba", "Bone Goomba Large", "Bell Goomba", "Fields Goomba", "Swamp Goomba",
            "Coral Goombas", "Coral Spike Goomba", "Coral Goomba Large", "Coral Conch Shooter",
            "Coral Conch Shooter Heavy", "Coral Conch Driller", "Coral Conch Stabber", "Swamp Barnacle",
            "Small Crab", "Pirate Crab", "Roof Crab", "Blade Spider", "Blade Spider Hang", "Bone Roller",
            "Rock Roller", "Bone Worm", "Bone Worm BlueBlood", "Bone Worm BlueTurret", "Crypt Worm",
            "Tar Slug", "Tar Slug Huge", "Scholar", "Swamp Ductsucker", "Shield Dock Worker",
            "Coral Conch Driller Giant", "Song Automaton Ball", "Shell Fossil Mimic",
            "Pirate Hookshot", "Swamp Mosquito", "Swamp Mosquito Skinny", "Pilgrim Bellthrower Fly",
            "Woodtock Small", "Woodtock Large", "Song Creeper", "Surface Scuttler", "Weaver Servitor"
        };
        private static readonly HashSet<string> Water = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Pond Skater", "Prawn", "Prawn Kelp", "Poke Swimmer", "Spike Swimmer", "Coral Swimmer Fat",
            "Coral Swimmer Small", "Swamp Muckman Tall", "Jelly Tiny", "Jelly Giant", "Coral Big Jellyfish",
            "Lilypad Fly", "Lilypad Trap", "Crow", "Crowman Juror Tiny", "Squid", "Squid Blueblood",
            "Swamp Drifter", "Bone Hunter Tiny", "Spine Floater"
        };
        private static readonly HashSet<string> Route = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Bell Fly", "Mitefly", "Aspid Collector", "Fields Flyer", "Fields Flock Flyers", "Spike Lazy Flyer",
            "Roachfeeder Short", "Roachfeeder Tall", "Song Automaton Fly Spike", "White Palace Fly",
            "Bone Goomba Bounce Fly", "Lightbearer", "Farmer Wisp", "Crystal Drifter", "Crystal Drifter Giant",
            "Peaks Drifter", "Pilgrim Fly", "Stick Insect Flyer", "Bone Circler", "Bone Circler Vicious"
        };
        public static bool NativeBurrow(string id) => id == "Stick Insect" ||
            id == "Stick Insect Charger" || id == "Grass Goomba";

        public static string Risk(string id) => id == "Bone Spitter" ? "lava" :
            NativeBurrow(id) || id == "Song Pilgrim 02" || id == "Coral Warrior Grey" ? "ground" :
            Surface.Contains(id) ? "wall" : Water.Contains(id) ? "water" :
            Route.Contains(id) ? "path" : null;
        public static string PlacementIssue(CustomChallengeRoomData room) => PlacementIssue(room, 0);
        public static string PlacementIssue(CustomChallengeRoomData room, int start)
            => PlacementIssue(room, start, "This boss is currently unsupported");

        internal static string PlacementIssue(CustomChallengeRoomData room, int start, string reason)
        {
            if (room?.Waves == null) return null;
            for (int i = start; i < room.Waves.Count; i++)
            {
                var wave = room.Waves[i];
                if (wave?.Spawns == null) continue;
                foreach (var spawn in wave.Spawns)
                    if (Unsupported(spawn?.JournalId))
                        return $"W{i + 1} • {(string.IsNullOrWhiteSpace(spawn.DisplayName) ? spawn.JournalId : spawn.DisplayName)} — {reason}";
            }
            return null;
        }
        public static bool Contains(string id) => id != null && !Unsupported(id) && Scenes.ContainsKey(id);

        public static IEnumerable<string> Candidates(string id, string preferred)
        {
            if (!string.IsNullOrWhiteSpace(preferred)) yield return preferred;
            if (id == null || !Scenes.TryGetValue(id, out var names)) yield break;
            foreach (string name in names)
                if (!string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase)) yield return name;
        }
    }
}
