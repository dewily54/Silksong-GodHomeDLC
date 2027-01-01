// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;

namespace SilkSongGodHome.Data
{
    public class PantheonEntry
    {
        public string Id { get; set; }
        public string RomanNumeral { get; set; }
        public string DisplayName { get; set; }
        public string Subtitle { get; set; }
        public string DescriptionEn { get; set; }
        public string DescriptionTr { get; set; }
        public string DescriptionZh { get; set; }
        public string[] BossIds { get; set; }
        /// <summary>
        /// Zero-based boss indices AFTER which Hornet gets a Pantheon Rest Bench pause.
        /// </summary>
        public int[] BenchAfterIndices { get; set; }

        public string GetLocalizedDescription()
        {
            return GodhomeLocale.Current switch
            {
                GodhomeLanguage.Turkish => !string.IsNullOrEmpty(DescriptionTr) ? DescriptionTr : Subtitle,
                GodhomeLanguage.SimplifiedChinese => !string.IsNullOrEmpty(DescriptionZh) ? DescriptionZh : Subtitle,
                _ => !string.IsNullOrEmpty(DescriptionEn) ? DescriptionEn : Subtitle
            };
        }
    }

    /// <summary>
    /// 6 Silksong Pantheons (Pantheons I–IV match the 12-boss community progression with Sea of Sorrow integrated;
    /// Pantheon V includes ALL 56 bosses of Silksong + Sea of Sorrow; Pantheon VI is the dedicated Sea of Sorrow gauntlet).
    /// </summary>
    public static class PantheonCatalog
    {
        public static readonly List<PantheonEntry> AllPantheons = new List<PantheonEntry>
        {
            new PantheonEntry
            {
                Id = "pantheon_1",
                RomanNumeral = "I",
                DisplayName = "Pantheon of the Needle",
                Subtitle = "Where a young hunter relives her first foes",
                DescriptionEn = "Act I Trial — 12 iconic early-journey bosses from Moss Grotto to the Last Judge, with 1 mid-run Rest Bench.",
                DescriptionTr = "Bölüm I Sınavı — Moss Grotto'dan Last Judge'a kadar yolculuğun ilk 12 boss'u ve ortada 1 dinlenme oturağı.",
                DescriptionZh = "第一幕试炼 — 从苔藓洞窟到末代裁决者的 12 位前期 Boss，中途设 1 处长椅休息点。",
                BossIds = new[]
                {
                    "moss_mother",
                    "bell_beast",
                    "skull_tyrant",
                    "fourth_chorus",
                    "lace_1",
                    "savage_beastfly",
                    "great_conchflies",
                    "moorwing",
                    "sister_splinter",
                    "widow",
                    "phantom",
                    "last_judge"
                },
                BenchAfterIndices = new[] { 5 }
            },
            new PantheonEntry
            {
                Id = "pantheon_2",
                RomanNumeral = "II",
                DisplayName = "Pantheon of the Performer",
                Subtitle = "Players, zealots, and titans take the stage",
                DescriptionEn = "Act II Stage — 12 theatrical & fierce contenders including Cogwork Dancers, Trobbio, Groal, and Forebrothers Signis & Gron.",
                DescriptionTr = "Bölüm II Sahnesi — Cogwork Dancers, Trobbio, Groal ve Forebrothers Signis & Gron dahil 12 zorlu rakip ve 1 dinlenme oturağı.",
                DescriptionZh = "第二幕舞台 — 包含机枢舞者、特罗比奥、格罗尔与监工兄弟在内的 12 位强敌，设 1 处休息点。",
                BossIds = new[]
                {
                    "garmond_zaza",
                    "cogwork_dancers",
                    "trobbio",
                    "voltvyrm",
                    "disgraced_chef",
                    "broodmother",
                    "summoned_saviour",
                    "crawfather",
                    "raging_conchfly",
                    "abersham",
                    "groal_the_great",
                    "forebrothers"
                },
                BenchAfterIndices = new[] { 5 }
            },
            new PantheonEntry
            {
                Id = "pantheon_3",
                RomanNumeral = "III",
                DisplayName = "Pantheon of the Singer",
                Subtitle = "Within the Citadel's song wait its fiercest foes",
                DescriptionEn = "Citadel Summit — 12 elite warriors culminating in First Sinner, Lace of the Cradle, and Grand Mother Silk.",
                DescriptionTr = "Kale Zirvesi — First Sinner, Lace (The Cradle) ve Grand Mother Silk ile sonuçlanan 12 seçkin boss ve 1 dinlenme oturağı.",
                DescriptionZh = "圣堡之巅 — 12 位精英强敌，最终连续迎战原罪者、蕾丝（摇篮）与崇高圣母丝灵。",
                BossIds = new[]
                {
                    "second_sentinel",
                    "pinstress",
                    "gurr_the_outcast",
                    "plasmalax",
                    "unravelled",
                    "shakra",
                    "father_of_the_flame",
                    "watcher_at_the_edge",
                    "dreadclaw",
                    "first_sinner",
                    "lace_tower",
                    "grand_mother_silk"
                },
                BenchAfterIndices = new[] { 5 }
            },
            new PantheonEntry
            {
                Id = "pantheon_4",
                RomanNumeral = "IV",
                DisplayName = "Pantheon of the Watcher",
                Subtitle = "The strongest guardians waiting at the edge of memory and abyss",
                DescriptionEn = "Abyss & Memory Trial — Unlocks after conquering Pantheons I–III. 12 endgame legends ending with Karmelita, Plasmidia, and Lost Lace.",
                DescriptionTr = "Anı ve Uçurum Sınavı — Panteon I–III tamamlanınca açılır. Karmelita, Plasmidia ve Lost Lace ile biten 12 son oyun efsanesi.",
                DescriptionZh = "记忆与深渊试炼 — 通关万神殿 I–III 后解锁。包含卡梅莉塔、生质迪娅与失落蕾丝的 12 位终局 Boss。",
                BossIds = new[]
                {
                    "bell_eater",
                    "lost_garmond",
                    "tormented_trobbio",
                    "palestag",
                    "seth",
                    "captain_blueblood_final",
                    "clover_dancers",
                    "nyleth",
                    "crust_king_khann",
                    "karmelita",
                    "plasmidia",
                    "lost_lace"
                },
                BenchAfterIndices = new[] { 5 }
            },
            new PantheonEntry
            {
                Id = "pantheon_6_sea",
                RomanNumeral = "VI",
                DisplayName = "Pantheon of the Sea",
                Subtitle = "Brave the drowned depths of Sea of Sorrow in one gauntlet",
                DescriptionEn = "Sea of Sorrow Gauntlet — All 6 expansion bosses from Pharloom Bay to Hatchery Rock and the secret Plasmium depths.",
                DescriptionTr = "Sea of Sorrow Sınavı — Pharloom Bay'den Hatchery Rock'a ve gizli Plasmium derinliklerine kadar tüm 6 DLC boss'u.",
                DescriptionZh = "悲恸之海试炼 — 连续挑战悲恸之海扩展包的全部 6 位深海 Boss。",
                BossIds = new[]
                {
                    "plasmalax",
                    "captain_blueblood_bay",
                    "dreadclaw",
                    "abersham",
                    "captain_blueblood_final",
                    "plasmidia"
                },
                BenchAfterIndices = new[] { 2 }
            },
            new PantheonEntry
            {
                Id = "pantheon_5",
                RomanNumeral = "V",
                DisplayName = "Pantheon of Pharloom",
                Subtitle = "The ultimate ascent — ALL 56 bosses of Silksong & Sea of Sorrow (Ascended HP)",
                DescriptionEn = "Supreme Ascension — Unlocks after conquering Pantheons I–IV. Follows Pharloom's story progression from Act I to Act III with Sea of Sorrow bosses woven throughout (Ascended HP), ending after a final Bench with Captain Blueblood (Hatchery Rock), Plasmidia, and Lost Lace.",
                DescriptionTr = "Zirve Yükselişi — Panteon I–IV tamamlanınca açılır. Bölüm I'den Bölüm III'e hikâye sırasıyla ilerler, Sea of Sorrow boss'ları aralara dağıtılmıştır (Ascended Can) ve son bankın ardından Captain Blueblood (Hatchery Rock), Plasmidia ve Lost Lace ile biter.",
                DescriptionZh = "终极飞升 — 通关万神殿 I–IV 后解锁。按第一幕至第三幕剧情顺序推进（升华血量），穿插悲恸之海 Boss，最后长椅后迎战蓝血船长（终战）、生质迪娅与失落蕾丝。",
                BossIds = new[]
                {
                    // === Act I — Early Journey (Moss Grotto -> The Marrow -> Deep Docks -> Far Fields -> Hunter's March -> Greymoor -> Shellwood -> Bellhart) ===
                    "moss_mother",
                    "bell_beast",
                    "lace_1",
                    "fourth_chorus",
                    "savage_beastfly",
                    "moorwing",
                    "sister_splinter",
                    "widow",
                    // [Bench #1 after index 7]

                    // === Act I Late & Early Optional -> Gate to the Citadel + Sea of Sorrow #1 ===
                    "skull_tyrant",
                    "moss_mother_duo",
                    "craggler",
                    "great_conchflies",
                    "phantom",
                    "last_judge",
                    "captain_blueblood_bay",
                    // [Bench #2 after index 14]

                    // === Act II Early — Citadel Chambers, Rematches & Sinner's Road ===
                    "cogwork_dancers",
                    "garmond_zaza",
                    "savage_beastfly_2",
                    "skull_tyrant_invasion",
                    "trobbio",
                    "forebrothers",
                    "disgraced_chef",
                    // [Bench #3 after index 21]

                    // === Act II Mid — The Slab, Whiteward, Karak, Bilewater & Sea of Sorrow #2 ===
                    "broodmother",
                    "unravelled",
                    "raging_conchfly",
                    "voltvyrm",
                    "groal_the_great",
                    "father_of_the_flame",
                    "plasmalax",
                    // [Bench #4 after index 28]

                    // === Act II Late & Citadel Summit + Sea of Sorrow #3 ===
                    "second_sentinel",
                    "shakra",
                    "huge_flea",
                    "first_sinner",
                    "lace_tower",
                    "grand_mother_silk",
                    "dreadclaw",
                    // [Bench #5 after index 35]

                    // === Act III Early — Black Thread World & Void-Touched Pharloom ===
                    "bell_eater",
                    "cogwork_clapper",
                    "plasmified_zango",
                    "gurr_the_outcast",
                    "crawfather",
                    "pinstress",
                    "summoned_saviour",
                    // [Bench #6 after index 42]

                    // === Act III Late — Fallen Rivals & Lost Verdania ===
                    "lost_garmond",
                    "tormented_trobbio",
                    "watcher_at_the_edge",
                    "palestag",
                    "clover_dancers",
                    // [Bench #7 after index 47]

                    // === Act III Old Hearts + Sea of Sorrow #4 (right before Final Bench) ===
                    "seth",
                    "nyleth",
                    "crust_king_khann",
                    "karmelita",
                    "abersham",
                    // [FINAL Bench #8 after index 52 — right before the final 3 bosses!]

                    // === Final 3-Boss Climax (UNCHANGED) ===
                    "captain_blueblood_final",
                    "plasmidia",
                    "lost_lace"
                },
                BenchAfterIndices = new[] { 7, 14, 21, 28, 35, 42, 47, 52 }
            }
        };

        public static bool IsPantheonUnlocked(string pantheonId, GodhomeSlotProgress prog)
        {
            if (string.IsNullOrEmpty(pantheonId)) return true;

            // Developer Mode bypasses Pantheon IV & V progression locks immediately!
            if (Core.GodhomeManager.Instance != null && Core.GodhomeManager.Instance.DeveloperModeEnabled)
                return true;

            if (prog == null) return pantheonId != "pantheon_4" && pantheonId != "pantheon_5";

            if (pantheonId == "pantheon_4")
            {
                return prog.GetOrCreatePantheon("pantheon_1").Cleared &&
                       prog.GetOrCreatePantheon("pantheon_2").Cleared &&
                       prog.GetOrCreatePantheon("pantheon_3").Cleared;
            }
            if (pantheonId == "pantheon_5")
            {
                return prog.GetOrCreatePantheon("pantheon_1").Cleared &&
                       prog.GetOrCreatePantheon("pantheon_2").Cleared &&
                       prog.GetOrCreatePantheon("pantheon_3").Cleared &&
                       prog.GetOrCreatePantheon("pantheon_4").Cleared;
            }
            return true;
        }

        public static PantheonEntry GetById(string id)
        {
            if (string.Equals(id, "pantheon_6", System.StringComparison.OrdinalIgnoreCase))
                id = "pantheon_6_sea";
            foreach (var p in AllPantheons)
                if (p.Id == id) return p;
            return null;
        }
    }
}
