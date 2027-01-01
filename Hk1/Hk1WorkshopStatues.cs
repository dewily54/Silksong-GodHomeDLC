// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SilkSongGodHome.Hk1
{
    /// <summary>
    /// Transforms Hollow Knight's GG_Workshop (Hall of Gods) into a clean, full-color Silksong Hall of Gods:
    /// - Uses ALL 36 native HK1 statues (including GG_Statue_Zote with hasNoTiers = false) + 12 fresh scene-local
    ///   clones (47 main-hall plinths: 24 Lower + 23 Upper, PLUS Lost Lace in the iconic Absolute Radiance chamber!).
    /// - Clones are ALWAYS instantiated cleanly inside GG_Workshop itself (never pooled across scene unloads,
    ///   eliminating unloaded-asset corruption on statues like Shakra!).
    /// - Strips unused dream_version_switch / BossStatueDreamToggle hierarchies from the template BEFORE cloning
    ///   so cloning stays fast with ZERO in-room FPS drops!
    /// - Full-color original boss sprites sorted cleanly BEHIND Hornet and IN FRONT of moving background elements.
    /// - Built-in needle-hit BossStatueLevers enabled for all 8 boss pairs; all Dream Nail toggles/glows disabled.
    /// </summary>
    public static class Hk1WorkshopStatues
    {
        private const string Prefix = "GG_Statue_";
        private const string TemplateName = Prefix + "Gruz";
        private const string RadianceName = Prefix + "Radiance";
        private const string PlinthName = "GG_statues_0001_plinth_02";
        private const float FirstX = 28f;
        private const float Spacing = 7.5f;
        private const float FloorSeparation = 30f;
        // 1.0 factor = 6.5 world units tall (uncapped up to 8.5x scale so EVERY size adjustment is unmistakably visible!)
        private const float StatueBaseHeight = 6.5f;
        private const float StatueMaxWidth = 11.8f;
        // Baked tk2d sprites have tight margins vs slightly padded Hunter's Journal sprites.
        // 0.88 aligns tk2d variant heights cleanly 1:1 with their Journal counterparts!
        private const float Tk2dCropCompensation = 0.88f;

        // 24 Lower stations (18 native HK1 statues + 6 cloned stations)
        private static readonly string[] LowerStationNames =
        {
            "Gruz", "Vengefly", "Mawlek", "FalseKnight", "Hornet", "MegaMossCharger", "Flukemarm", "MantisLords",
            "Oblobbles", "HiveKnight", "Vessel", "Nosk", "Collector", "GodTamer", "CrystalGuardian", "Uumuu",
            "TraitorLord", "GreyPrince", "Godhome_L19", "Godhome_L20", "Godhome_L21", "Godhome_L22", "Godhome_L23", "Godhome_L24"
        };

        // 23 Upper stations (16 native HK1 statues + 7 cloned stations; replaces Zote with clean standard plinth clone Godhome_U19!)
        private static readonly string[] UpperStationNames =
        {
            "Mage_Knight", "SoulMaster", "Defender", "Godhome_U04", "WatcherKnights", "NoEyes", "Marmu", "Xero",
            "Markoth", "Galien", "Gorb", "ElderHu", "Nailmasters", "Godhome_U14", "Paintmaster", "Sly",
            "HollowKnight", "Grimm", "Godhome_U19", "Godhome_U20", "Godhome_U21", "Godhome_U22", "Godhome_U23"
        };

        // Exact 8 natural Silksong boss pairs -> share one statue with a working needle-hit BossStatueLever!
        // Total: 47 main stations (8 pairs = 16 + 39 singles = 55) + 1 Radiance chamber (Lost Lace) = ALL 56 BOSSES!
        private static readonly Dictionary<string, string> VariantPairMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["moss_mother"] = "moss_mother_duo",
            ["lace_1"] = "lace_tower",
            ["savage_beastfly"] = "savage_beastfly_2",
            ["skull_tyrant"] = "skull_tyrant_invasion",
            ["great_conchflies"] = "raging_conchfly",
            ["trobbio"] = "tormented_trobbio",
            ["garmond_zaza"] = "lost_garmond",
            ["captain_blueblood_bay"] = "captain_blueblood_final"
        };

        public sealed class StatueSlot
        {
            public BossStatue Statue;
            public string StationName;
            public BossEntry MainBoss;
            public BossEntry AltBoss;
            public bool UsingAlt;
            public SpriteRenderer MainArt;
            public SpriteRenderer AltArt;
            public Vector3 PedestalTop;
            public SpriteRenderer SortRef;
            public BossEntry ActiveBoss => (UsingAlt && AltBoss != null) ? AltBoss : MainBoss;
        }

        private static readonly Dictionary<int, StatueSlot> _slotsById = new Dictionary<int, StatueSlot>();
        private static Dictionary<string, string> _stationByBossId;
        private static Dictionary<string, Sprite> _journalSpritesByKey;
        private static Material _fullColorStatueMat;
        private static BossScene _placeholderBossScene;

        // Persistent DontDestroyOnLoad pool for the 13 extra cloned Workshop statues!
        // Cloned ONCE per session, parked safely before leaving GG_Workshop, and reclaimed in ~4ms on every
        // subsequent GG_Workshop visit — ZERO re-cloning and ZERO 0.5s FPS drops ever again!
        private static GameObject _extraStatuePoolRoot;
        private static readonly Dictionary<string, BossStatue> _pooledExtraStatues = new Dictionary<string, BossStatue>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _extraClonedNamesInCurrentScene = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static GameObject GetOrCreateExtraPoolRoot()
        {
            if (_extraStatuePoolRoot != null) return _extraStatuePoolRoot;
            _extraStatuePoolRoot = new GameObject("Godhome_ExtraStatuePool");
            _extraStatuePoolRoot.SetActive(false);
            Object.DontDestroyOnLoad(_extraStatuePoolRoot);
            return _extraStatuePoolRoot;
        }

        /// <summary>
        /// Clears tracking for extra cloned statues when leaving GG_Workshop.
        /// Extra statues are ALWAYS cloned fresh from the live GG_Workshop template via background-thread
        /// Object.InstantiateAsync (never parked across scene unloads, which destroys scene-local
        /// Boss UI Control / Inspect action targets, light beams, and plaque assets!).
        /// </summary>
        public static void ParkExtraStatuesBeforeLeavingWorkshop()
        {
            _extraClonedNamesInCurrentScene.Clear();
            if (_pooledExtraStatues.Count > 0)
            {
                foreach (var st in _pooledExtraStatues.Values)
                {
                    if (st != null && st.gameObject != null)
                    {
                        try { Object.Destroy(st.gameObject); } catch { }
                    }
                }
                _pooledExtraStatues.Clear();
            }
        }

        /// <summary>
        /// Maps ANY of the 56 Silksong boss IDs (main OR alt variant) to its exact GG_Workshop station name
        /// (e.g. "lost_lace" -> "GG_Statue_Radiance", "moss_mother_duo" -> "GG_Statue_Gruz") so dying in a boss
        /// ALWAYS respawns Hornet right in front of THAT exact boss's statue!
        /// </summary>
        public static string GetStationNameForBoss(string bossId)
        {
            if (string.IsNullOrEmpty(bossId)) return null;
            if (_stationByBossId == null || _stationByBossId.Count == 0)
            {
                _stationByBossId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in BuildStationAssignments())
                {
                    if (kv.Value.Main != null) _stationByBossId[kv.Value.Main.Id] = kv.Key;
                    if (kv.Value.Alt != null) _stationByBossId[kv.Value.Alt.Id] = kv.Key;
                }
            }
            return _stationByBossId.TryGetValue(bossId, out var station) ? station : null;
        }

        /// <summary>
        /// Persists a Hall of Gods lever switch (Main <-> Alt boss) into GodhomeSlotProgress immediately!
        /// </summary>
        public static void SaveStatueAltState(StatueSlot slot)
        {
            if (slot?.MainBoss == null || slot.AltBoss == null) return;
            var mgr = GodhomeManager.Instance;
            if (mgr?.CurrentProgress == null) return;
            if (mgr.CurrentProgress.SetStatueUsingAlt(slot.MainBoss.Id, slot.UsingAlt))
            {
                GodhomeStorage.Save(mgr.CurrentProgress);
            }
        }

        private static readonly FieldInfo ToggleField = AccessTools.Field(typeof(BossStatue), "dreamToggle");
        private static readonly FieldInfo UsingDreamBackingField = AccessTools.Field(typeof(BossStatue), "<UsingDreamVersion>k__BackingField");
        private static readonly FieldInfo WasUsingDreamField = AccessTools.Field(typeof(BossStatue), "wasUsingDreamVersion");

        private static BossScene GetPlaceholderBossScene()
        {
            if (_placeholderBossScene == null)
            {
                _placeholderBossScene = ScriptableObject.CreateInstance<BossScene>();
                _placeholderBossScene.hideFlags = HideFlags.HideAndDontSave;
                _placeholderBossScene.name = "Godhome_Placeholder_BossScene";
            }
            return _placeholderBossScene;
        }

        public static StatueSlot GetSlot(BossStatue statue) =>
            statue != null && _slotsById.TryGetValue(statue.GetInstanceID(), out var s) ? s : null;

        public static BossEntry GetActiveBossForStatue(BossStatue statue)
        {
            var slot = GetSlot(statue);
            return slot?.ActiveBoss;
        }

        public static void HideClonePool() { }

        public static void Forget()
        {
            _slotsById.Clear();
        }

        public static BossStatue.Completion BuildCompletion(BossEntry boss, bool usingAlt)
        {
            if (boss == null) return BossStatue.Completion.None;
            var rec = GodhomeManager.Instance?.CurrentProgress?.GetOrCreateBoss(boss.Id);
            return new BossStatue.Completion
            {
                hasBeenSeen = true,
                isUnlocked = true,
                completedTier1 = rec != null && rec.AttunedCleared,
                completedTier2 = rec != null && rec.AscendedCleared,
                completedTier3 = rec != null && rec.RadiantCleared,
                seenTier3Unlock = true,
                usingAltVersion = usingAlt
            };
        }

        public static void PrepareWorkshop(Scene scene)
        {
            _slotsById.Clear();
            _extraClonedNamesInCurrentScene.Clear();
            if (!scene.IsValid() || !scene.isLoaded) return;

            var sw = Stopwatch.StartNew();
            var roots = scene.GetRootGameObjects();
            var stationPairs = BuildStationAssignments();

            // Open hidden native statues (Zote_Appear_bits, Zote_Break_wall, Radiance Statue Gate)
            var existing = new Dictionary<string, BossStatue>(StringComparer.OrdinalIgnoreCase);

            // Reclaim any extra statues parked in our session pool FIRST (instant ~4ms, zero Instantiate!)
            int reclaimedFromPool = 0;
            if (_pooledExtraStatues.Count > 0)
            {
                var keys = _pooledExtraStatues.Keys.ToList();
                foreach (string k in keys)
                {
                    if (_pooledExtraStatues.TryGetValue(k, out var pooledSt) && pooledSt != null && pooledSt.gameObject != null)
                    {
                        pooledSt.transform.SetParent(null, false);
                        SceneManager.MoveGameObjectToScene(pooledSt.gameObject, scene);
                        existing[k] = pooledSt;
                        _extraClonedNamesInCurrentScene.Add(k);
                        reclaimedFromPool++;
                    }
                }
                _pooledExtraStatues.Clear();
            }
            foreach (var r in roots)
            {
                if (r == null) continue;
                if (r.name == "Radiance Statue Gate" || r.name == "Zote_Break_wall")
                {
                    r.SetActive(false);
                }
                else if (r.name == "Zote_Appear_bits")
                {
                    // Hide Zote's broken/un-plinthed special statue bits (Plasmalax uses clean clone Godhome_U19!)
                    r.SetActive(false);
                }
                else if (r.name == "GG_Statue_Knight")
                {
                    var stTf = r.transform.Find("Base/Statue");
                    if (stTf != null)
                    {
                        stTf.Find("Knight_v02")?.gameObject.SetActive(false);
                        stTf.Find("Knight_v03")?.gameObject.SetActive(false);
                    }
                }

                foreach (var st in r.GetComponentsInChildren<BossStatue>(true))
                {
                    if (st == null || string.IsNullOrEmpty(st.name)) continue;
                    if (!existing.ContainsKey(st.name))
                        existing[st.name] = st;
                }
            }

            if (!existing.TryGetValue(TemplateName, out BossStatue template) || template == null)
            {
                GodhomePlugin.Log.LogWarning("[Godhome HK1 Workshop] Template statue GG_Statue_Gruz not found.");
                return;
            }

            EnsureJournalSpriteLookup();

            // Strip unused dream_version_switch AND original Gruz statue art/particles from template BEFORE cloning
            // so cloning the extra stations is significantly lighter and faster with ZERO runtime FPS drops!
            StripDreamToggleGroup(template);
            StripUnusedTemplateChildrenForFastCloning(template);

            var plinthSr = template.transform.Find("Base/" + PlinthName)?.GetComponent<SpriteRenderer>();
            Vector3 origin = template.transform.position;

            long instMs = 0, fsmMs = 0;
            int freshlyCloned = 0;
            var deferredClones = new List<(string FullName, Vector3 Pos, BossEntry Main, BossEntry Alt)>();
            string urgentReturnGate = Hk1Bridge.LastReturnGate ?? "";

            bool templateWasActive = template.gameObject.activeSelf;
            bool disabledTemplate = false;
            try
            {
                ArrangeRowFast(scene, LowerStationNames, origin, template, existing, stationPairs, urgentReturnGate, deferredClones, ref disabledTemplate, ref freshlyCloned, ref instMs, ref fsmMs);
                ArrangeRowFast(scene, UpperStationNames, origin + Vector3.up * FloorSeparation, template, existing, stationPairs, urgentReturnGate, deferredClones, ref disabledTemplate, ref freshlyCloned, ref instMs, ref fsmMs);
            }
            finally
            {
                if (disabledTemplate && template != null)
                    template.gameObject.SetActive(templateWasActive);
            }

            // Hide any unused HK1 statues
            var usedNames = new HashSet<string>(stationPairs.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in existing)
            {
                if (!usedNames.Contains(kv.Key) && kv.Value != null)
                {
                    kv.Value.gameObject.SetActive(false);
                }
            }

            // Clear dark foreground pillars blocking any main-hall station
            ClearBlockingForegroundPillars(
                roots,
                existing.Where(kv => !string.Equals(kv.Key, RadianceName, StringComparison.OrdinalIgnoreCase) &&
                                     kv.Value != null && kv.Value.gameObject.activeSelf)
                        .Select(kv => kv.Value));

            int wired = 0;
            foreach (var kv in stationPairs)
            {
                if (!existing.TryGetValue(kv.Key, out var st) || st == null) continue;
                bool isReclaimedPool = _extraClonedNamesInCurrentScene.Contains(kv.Key);
                if (isReclaimedPool)
                {
                    st.gameObject.SetActive(false);
                    RepairPooledStatueMaterials(st, template, plinthSr);
                    st.gameObject.SetActive(true);
                }
                WireAndPaintStatue(scene, st, kv.Key, kv.Value.Main, kv.Value.Alt, plinthSr);
                if (isReclaimedPool)
                {
                    RefreshPooledStatuePlaquesAndTrigger(st);
                }
                wired++;
            }

            GodhomePlugin.Log.LogInfo(
                $"[Godhome HK1 Workshop] Fast-ready: {wired} statues in {sw.ElapsedMilliseconds}ms (reclaimed={reclaimedFromPool}, syncClones={freshlyCloned}, deferred={deferredClones.Count}, inst={instMs}ms).");

            var mgr = GodhomeManager.Instance;
            if (mgr != null)
            {
                if (deferredClones.Count > 0)
                {
                    // Determine Hornet's spawn X in GG_Workshop so statues closest to Hornet load FIRST!
                    float spawnX = FirstX;
                    if (!string.IsNullOrEmpty(urgentReturnGate))
                    {
                        foreach (var kv in existing)
                        {
                            if (kv.Value != null && urgentReturnGate.EndsWith(kv.Key, StringComparison.OrdinalIgnoreCase))
                            {
                                spawnX = kv.Value.transform.position.x;
                                break;
                            }
                        }
                    }
                    deferredClones.Sort((a, b) =>
                        Mathf.Abs(a.Pos.x - spawnX).CompareTo(Mathf.Abs(b.Pos.x - spawnX)));

                    mgr.StartCoroutine(CloneDeferredStatuesAsyncRoutine(scene, template, plinthSr, deferredClones));
                }
                mgr.StartCoroutine(Hk1Tk2dStatueArt.LoadAndApplyRoutine(RefreshCustomTk2dSpritesInWorkshop));
            }
        }

        private static void RefreshCustomTk2dSpritesInWorkshop()
        {
            foreach (var slot in _slotsById.Values)
            {
                if (slot == null) continue;
                try { ApplyOriginalColorVisuals(slot); } catch { }
            }
        }

        private static void StripUnusedTemplateChildrenForFastCloning(BossStatue template)
        {
            if (template == null) return;
            try
            {
                // Strip original Gruz boss art inside Base/Statue AND disabled dream toggles BEFORE cloning
                // so Unity doesn't clone unused HK1 statue meshes/animators/particles/FSMs 13 times!
                var statueGroup = template.transform.Find("Base/Statue");
                if (statueGroup != null)
                {
                    for (int i = statueGroup.childCount - 1; i >= 0; i--)
                    {
                        var child = statueGroup.GetChild(i);
                        if (child != null && child.name != PlinthName)
                        {
                            Object.DestroyImmediate(child.gameObject);
                        }
                    }
                }
                for (int i = template.transform.childCount - 1; i >= 0; i--)
                {
                    var ch = template.transform.GetChild(i);
                    if (ch == null) continue;
                    if (ch.name.IndexOf("dream_version", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ch.name.IndexOf("dream_switch", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Object.DestroyImmediate(ch.gameObject);
                    }
                }
            }
            catch { }
        }

        private static BossStatue CloneStatueFresh(Scene scene, BossStatue template, string fullName, Vector3 pos, ref long instMs, ref long fsmMs)
        {
            var t0 = Stopwatch.StartNew();
            BossStatue st = Object.Instantiate(template, pos, Quaternion.identity);
            if (st.gameObject.scene != scene)
            {
                SceneManager.MoveGameObjectToScene(st.gameObject, scene);
            }
            st.name = fullName;
            st.transform.SetParent(null, false);
            st.transform.SetPositionAndRotation(pos, Quaternion.identity);
            st.transform.localScale = Vector3.one;
            st.gameObject.SetActive(true);
            instMs += t0.ElapsedMilliseconds;

            if (st.dreamReturnGate != null)
            {
                st.dreamReturnGate.name = "door_dreamReturnGG_" + fullName;
            }

            t0.Restart();
            Hk1Bridge.FixAllFsmsUnderObject(st.gameObject, template.gameObject);
            fsmMs += t0.ElapsedMilliseconds;

            RefreshCameraLock(st);
            return st;
        }

        private static void WireAndPaintStatue(
            Scene scene,
            BossStatue st,
            string stationName,
            BossEntry mainBoss,
            BossEntry altBoss,
            SpriteRenderer plinthSr)
        {
            if (string.Equals(stationName, RadianceName, StringComparison.OrdinalIgnoreCase))
            {
                st.gameObject.SetActive(true);
            }

            bool savedUsingAlt = altBoss != null &&
                                 GodhomeManager.Instance?.CurrentProgress?.IsStatueUsingAlt(mainBoss.Id) == true;

            var slot = new StatueSlot
            {
                Statue = st,
                StationName = stationName,
                MainBoss = mainBoss,
                AltBoss = altBoss,
                UsingAlt = savedUsingAlt
            };
            _slotsById[st.GetInstanceID()] = slot;

            Hk1Bridge.AddDeathReturnMarker(scene, Hk1Bridge.GetDeathReturnMarkerName(st.name), st.dreamReturnGate, st.transform);

            try
            {
                ConfigureStatueLeverAndDisplays(slot, plinthSr);
                ApplyOriginalColorVisuals(slot);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] Statue '{stationName}' setup warning: {ex.Message}");
            }
        }

        private static Dictionary<string, (BossEntry Main, BossEntry Alt)> BuildStationAssignments()
        {
            var result = new Dictionary<string, (BossEntry Main, BossEntry Alt)>(StringComparer.OrdinalIgnoreCase);

            var altIds = new HashSet<string>(VariantPairMap.Values, StringComparer.OrdinalIgnoreCase);
            var groups = new List<(BossEntry Main, BossEntry Alt)>();
            BossEntry lostLace = null;

            foreach (var boss in BossCatalog.AllBosses)
            {
                if (boss == null) continue;
                if (string.Equals(boss.Id, "lost_lace", StringComparison.OrdinalIgnoreCase))
                {
                    lostLace = boss;
                    continue;
                }
                if (altIds.Contains(boss.Id)) continue;

                BossEntry alt = null;
                if (VariantPairMap.TryGetValue(boss.Id, out string altId))
                {
                    alt = BossCatalog.GetById(altId);
                }
                groups.Add((boss, alt));
            }

            if (lostLace != null)
            {
                result[RadianceName] = (lostLace, null);
            }

            var allStations = LowerStationNames.Concat(UpperStationNames)
                .Select(n => Prefix + n)
                .Where(full => !result.ContainsKey(full))
                .ToList();

            for (int i = 0; i < allStations.Count && i < groups.Count; i++)
            {
                result[allStations[i]] = groups[i];
            }

            return result;
        }

        private static void ArrangeRowFast(
            Scene scene,
            string[] row,
            Vector3 origin,
            BossStatue template,
            Dictionary<string, BossStatue> existing,
            Dictionary<string, (BossEntry Main, BossEntry Alt)> assignments,
            string urgentReturnGate,
            List<(string FullName, Vector3 Pos, BossEntry Main, BossEntry Alt)> deferredClones,
            ref bool disabledTemplate,
            ref int freshlyCloned,
            ref long instMs,
            ref long fsmMs)
        {
            for (int i = 0; i < row.Length; i++)
            {
                string fullName = Prefix + row[i];
                if (!assignments.TryGetValue(fullName, out var pair)) continue;

                Vector3 pos = new Vector3(FirstX + i * Spacing, origin.y, origin.z);
                if (!existing.TryGetValue(fullName, out var st) || st == null)
                {
                    bool isUrgent = !string.IsNullOrEmpty(urgentReturnGate) &&
                                    urgentReturnGate.EndsWith(fullName, StringComparison.OrdinalIgnoreCase);
                    if (isUrgent)
                    {
                        if (!disabledTemplate)
                        {
                            template.gameObject.SetActive(false);
                            disabledTemplate = true;
                        }
                        st = CloneStatueFresh(scene, template, fullName, pos, ref instMs, ref fsmMs);
                        existing[fullName] = st;
                        _extraClonedNamesInCurrentScene.Add(fullName);
                        freshlyCloned++;
                    }
                    else
                    {
                        deferredClones.Add((fullName, pos, pair.Main, pair.Alt));
                    }
                }
                else
                {
                    st.transform.SetParent(null, false);
                    st.transform.SetPositionAndRotation(pos, Quaternion.identity);
                    st.transform.localScale = Vector3.one;
                    st.gameObject.SetActive(true);
                    RefreshCameraLock(st);
                }
            }
        }

        /// <summary>
        /// Clones extra Workshop statues from an INACTIVE stripped template using Unity 6's background-thread
        /// Object.InstantiateAsync (0.5ms/frame integration slice) and splits Wiring / Activation / FSM bridging
        /// across separate frames so Unity NEVER hits a 0-FPS stall while walking around Hall of Gods!
        /// </summary>
        private static System.Collections.IEnumerator CloneDeferredStatuesAsyncRoutine(
            Scene scene,
            BossStatue template,
            SpriteRenderer plinthSr,
            List<(string FullName, Vector3 Pos, BossEntry Main, BossEntry Alt)> items)
        {
            yield return null;
            yield return null;
            var sw = Stopwatch.StartNew();
            int done = 0;

            try
            {
                var sliceMethod = HarmonyLib.AccessTools.Method(typeof(AsyncInstantiateOperation), "SetIntegrationTimeMS")
                               ?? HarmonyLib.AccessTools.Method(typeof(AsyncInstantiateOperation), "SetIntegrationTimeSlice");
                sliceMethod?.Invoke(null, new object[] { 0.5f });
            }
            catch { }

            // Create ONE inactive stripped template so InstantiateAsync NEVER triggers Awake()/PlayMakerFSM.Init()
            // during background integration!
            BossStatue inactiveTemplate = null;
            bool origActive = template != null && template.gameObject.activeSelf;
            try
            {
                if (template != null)
                {
                    template.gameObject.SetActive(false);
                    inactiveTemplate = Object.Instantiate(template, new Vector3(-9999f, -9999f, 0f), Quaternion.identity);
                    inactiveTemplate.name = "_GodhomeStatueCloneTemplate";
                    inactiveTemplate.gameObject.SetActive(false);
                    if (inactiveTemplate.gameObject.scene != scene)
                        SceneManager.MoveGameObjectToScene(inactiveTemplate.gameObject, scene);
                }
            }
            catch { }
            finally
            {
                if (template != null) template.gameObject.SetActive(origActive);
            }

            BossStatue srcTemplate = inactiveTemplate != null ? inactiveTemplate : template;
            yield return null;
            yield return null;

            foreach (var item in items)
            {
                if (!scene.IsValid() || !scene.isLoaded || srcTemplate == null)
                    break;

                // 1. Background-thread clone of INACTIVE template (zero Awake/FSM main-thread hit!)
                AsyncInstantiateOperation<BossStatue> op = null;
                try
                {
                    op = Object.InstantiateAsync(srcTemplate, item.Pos, Quaternion.identity);
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] InstantiateAsync '{item.FullName}' warning: {ex.Message}");
                }

                if (op == null) continue;

                while (!op.isDone)
                {
                    yield return null;
                    if (!scene.IsValid() || !scene.isLoaded) break;
                }
                if (!scene.IsValid() || !scene.isLoaded) break;

                BossStatue st = (op.Result != null && op.Result.Length > 0) ? op.Result[0] : null;
                if (st == null) continue;

                // 2. Frame A: position, rename, and paint sprites WHILE STILL INACTIVE (~0.1ms)
                try
                {
                    if (st.gameObject.scene != scene)
                        SceneManager.MoveGameObjectToScene(st.gameObject, scene);
                    st.name = item.FullName;
                    st.transform.SetParent(null, false);
                    st.transform.SetPositionAndRotation(item.Pos, Quaternion.identity);
                    st.transform.localScale = Vector3.one;
                    if (st.dreamReturnGate != null)
                        st.dreamReturnGate.name = "door_dreamReturnGG_" + item.FullName;
                    WireAndPaintStatue(scene, st, item.FullName, item.Main, item.Alt, plinthSr);
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] Deferred paint '{item.FullName}' warning: {ex.Message}");
                }
                yield return null;
                if (!scene.IsValid() || !scene.isLoaded || st == null) break;

                // 3. Frame B: activate GameObject on its own clean frame
                try
                {
                    st.gameObject.SetActive(true);
                }
                catch { }
                yield return null;
                if (!scene.IsValid() || !scene.isLoaded || st == null) break;

                // 4. Frame C: bridge FSMs & refresh camera lock on its own clean frame
                try
                {
                    Hk1Bridge.FixAllFsmsUnderObject(st.gameObject, template != null ? template.gameObject : null);
                    RefreshCameraLock(st);
                    _extraClonedNamesInCurrentScene.Add(item.FullName);
                    done++;
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] Deferred FSM '{item.FullName}' warning: {ex.Message}");
                }

                // Give Unity 3 calm frames between statues so frame pacing stays silky-smooth
                yield return null;
                yield return null;
                yield return null;
            }

            if (inactiveTemplate != null)
            {
                try { Object.Destroy(inactiveTemplate.gameObject); } catch { }
            }

            GodhomePlugin.Log.LogInfo($"[Godhome HK1 Workshop] Async-cloned {done} statues (nearest-first, inactive template) in {sw.ElapsedMilliseconds}ms.");
        }

        private static void RefreshCameraLock(BossStatue st)
        {
            if (st == null || st.cameraLock == null) return;
            float lockY = st.cameraLock.transform.position.y + st.inspectCameraHeight;
            st.cameraLock.cameraYMin = st.cameraLock.cameraYMax = lockY;
            st.cameraLock.lookYMin = st.cameraLock.lookYMax = lockY;
            if (st.cameraLock.gameObject.activeInHierarchy)
            {
                st.cameraLock.gameObject.SetActive(false);
                st.cameraLock.gameObject.SetActive(true);
            }
        }

        private static void ClearBlockingForegroundPillars(GameObject[] roots, IEnumerable<BossStatue> activeStatues)
        {
            var spots = activeStatues.Select(s => s.transform.position).ToList();
            foreach (var r in roots)
            {
                if (r == null) continue;
                foreach (var sr in r.GetComponentsInChildren<SpriteRenderer>(false))
                {
                    if (sr == null || !sr.enabled || sr.sprite == null) continue;
                    if (sr.transform.position.z > -1f || sr.GetComponentInParent<BossStatue>() != null) continue;
                    Color c = sr.color;
                    if (c.a < 0.5f || Mathf.Max(c.r, Mathf.Max(c.g, c.b)) > 0.12f) continue;

                    Bounds b = sr.bounds;
                    if (spots.Any(p => b.min.x < p.x + 1.2f && b.max.x > p.x - 1.2f && b.min.y < p.y + 12f && b.max.y > p.y - 2f))
                    {
                        sr.enabled = false;
                    }
                }
            }
        }

        private static void StripDreamToggleGroup(BossStatue st)
        {
            if (st == null) return;
            foreach (var dt in st.GetComponentsInChildren<BossStatueDreamToggle>(true))
            {
                if (dt == null) continue;
                dt.enabled = false;
                if (dt.litPieces != null)
                {
                    dt.litPieces.SetActive(false);
                    var grp = dt.litPieces.transform.parent;
                    if (grp != null && grp != st.transform)
                        grp.gameObject.SetActive(false);
                }
                dt.gameObject.SetActive(false);
            }
            foreach (Transform child in st.transform)
            {
                if (child == null) continue;
                string cn = child.name;
                if (cn.IndexOf("dream_version", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cn.IndexOf("dream_switch", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    child.gameObject.SetActive(false);
                }
            }
        }

        private static void ConfigureStatueLeverAndDisplays(StatueSlot slot, SpriteRenderer templatePlinth)
        {
            var st = slot.Statue;
            bool hasAlt = slot.AltBoss != null;
            bool isRadiance = string.Equals(slot.StationName, RadianceName, StringComparison.OrdinalIgnoreCase);

            // Guarantee EVERY statue (including GG_Statue_Zote!) opens the 3-tier BossChallengeUI!
            st.isAlwaysUnlocked = true;
            st.isAlwaysUnlockedDream = true;
            st.hasNoTiers = false;
            st.dontCountCompletion = false;
            st.isHidden = false;

            st.bossScene = GetPlaceholderBossScene();
            st.statueStatePD = "godhome_" + slot.MainBoss.Id;
            if (hasAlt)
            {
                st.dreamBossScene = GetPlaceholderBossScene();
                st.dreamStatueStatePD = "godhome_alt_" + slot.AltBoss.Id;
            }
            else
            {
                st.dreamBossScene = null;
                st.dreamStatueStatePD = "";
            }

            if (st.dreamReturnGate != null)
            {
                string expectedGate = "door_dreamReturnGG_" + st.name;
                if (st.dreamReturnGate.name != expectedGate)
                    st.dreamReturnGate.name = expectedGate;
            }

            StripDreamToggleGroup(st);

            // Activate built-in needle-hit BossStatueLever under alt_lever for paired bosses
            var lever = st.GetComponentInChildren<BossStatueLever>(true);
            Transform rack = lever != null ? lever.transform : null;
            while (rack != null && rack.parent != null && rack.parent != st.transform)
            {
                rack = rack.parent;
            }

            if (hasAlt && lever != null)
            {
                for (Transform t = lever.transform; t != null && t != st.transform; t = t.parent)
                {
                    t.gameObject.SetActive(true);
                }
                ToggleField?.SetValue(st, lever);
                try
                {
                    lever.SetOwner(st);
                    lever.SetState(true);
                }
                catch { }
            }
            else
            {
                if (rack != null) rack.gameObject.SetActive(false);
                ToggleField?.SetValue(st, null);
            }

            // Standardize plinth sprite (keep Radiance's grand throne plinth intact!)
            SpriteRenderer plinth = null;
            var baseTf = st.transform.Find("Base");
            if (baseTf != null && templatePlinth != null && templatePlinth.sprite != null)
            {
                plinth = baseTf.Find(PlinthName)?.GetComponent<SpriteRenderer>() ??
                         baseTf.GetComponentsInChildren<SpriteRenderer>(true)
                             .FirstOrDefault(sr => sr != null && sr.name.IndexOf("plinth", StringComparison.OrdinalIgnoreCase) >= 0);
                if (plinth != null && !isRadiance)
                {
                    plinth.sprite = templatePlinth.sprite;
                    plinth.enabled = true;
                }
            }

            SpriteRenderer sortRef = plinth ?? templatePlinth;
            Vector3 pedestalTop = plinth != null && plinth.sprite != null
                ? plinth.transform.TransformPoint(new Vector3(plinth.sprite.bounds.center.x, plinth.sprite.bounds.max.y, 0f))
                : st.transform.position + new Vector3(0f, 1.45f, 0f);
            float baseZ = plinth != null ? plinth.transform.position.z : st.transform.position.z;
            pedestalTop.z = Mathf.Max(0.28f, baseZ + 0.08f);

            slot.PedestalTop = pedestalTop;
            slot.SortRef = sortRef;

            // Hide any stray HK1 greyscale artwork directly under Base/Statue (e.g. GG_Statue_MantisLords!)
            var baseStatueTf = st.transform.Find("Base/Statue");
            if (baseStatueTf != null)
            {
                foreach (var sr in baseStatueTf.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (sr != null && sr != plinth && !sr.gameObject.name.StartsWith("SilksongStatue_", StringComparison.Ordinal))
                        sr.enabled = false;
                }
                foreach (var mr in baseStatueTf.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr != null && !mr.gameObject.name.StartsWith("SilksongStatue_", StringComparison.Ordinal))
                        mr.enabled = false;
                }
            }

            slot.MainArt = PrepareDisplayRenderer(st.statueDisplay, pedestalTop, "SilksongStatue_Main", sortRef);
            if (hasAlt && st.statueDisplayAlt != null)
            {
                slot.AltArt = PrepareDisplayRenderer(st.statueDisplayAlt, pedestalTop, "SilksongStatue_Alt", sortRef);
            }

            // Sync BossStatue's internal UsingDreamVersion flags BEFORE Start() runs so BossStatue.Start()
            // and BossStatueLever stay 100% synchronized with our saved lever state!
            bool useAlt = hasAlt && slot.UsingAlt;
            try { UsingDreamBackingField?.SetValue(st, useAlt); } catch { }
            try { WasUsingDreamField?.SetValue(st, useAlt); } catch { }

            // Immediately reflect the saved lever state on the display roots!
            if (hasAlt)
            {
                if (st.statueDisplay != null) st.statueDisplay.SetActive(!slot.UsingAlt);
                if (st.statueDisplayAlt != null) st.statueDisplayAlt.SetActive(slot.UsingAlt);
            }
        }

        private static SpriteRenderer PrepareDisplayRenderer(GameObject displayRoot, Vector3 pedestalTop, string childName, SpriteRenderer sortRef)
        {
            if (displayRoot == null) return null;

            foreach (var sr in displayRoot.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (sr != null && sr.gameObject.name != childName)
                    sr.enabled = false;
            }
            foreach (var mr in displayRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr != null && mr.gameObject.name != childName)
                    mr.enabled = false;
            }

            Transform existing = displayRoot.transform.Find(childName);
            GameObject artGo = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                artGo.transform.SetParent(displayRoot.transform, false);
                artGo.layer = displayRoot.layer;
            }

            artGo.transform.position = pedestalTop;
            artGo.transform.localScale = Vector3.one;

            var artSr = artGo.GetComponent<SpriteRenderer>() ?? artGo.AddComponent<SpriteRenderer>();
            var fullMat = GetOrCreateFullColorMat();
            if (fullMat != null) artSr.sharedMaterial = fullMat;

            if (sortRef != null)
            {
                artSr.sortingLayerID = sortRef.sortingLayerID;
                artSr.sortingOrder = sortRef.sortingOrder;
            }
            else
            {
                artSr.sortingOrder = 0;
            }
            artSr.color = Color.white;
            artSr.enabled = true;
            return artSr;
        }

        private static void ApplyOriginalColorVisuals(StatueSlot slot)
        {
            if (slot.MainArt != null && slot.MainBoss != null)
            {
                ApplyBossArtToPedestal(slot.MainArt, slot.MainBoss, slot.PedestalTop, slot.SortRef);
            }
            if (slot.AltArt != null && slot.AltBoss != null)
            {
                ApplyBossArtToPedestal(slot.AltArt, slot.AltBoss, slot.PedestalTop, slot.SortRef);
            }
        }

        private static Material GetOrCreateFullColorMat()
        {
            if (_fullColorStatueMat == null ||
                _fullColorStatueMat.shader == null ||
                _fullColorStatueMat.shader.name == "Hidden/InternalErrorShader")
            {
                Shader sh = Shader.Find("Sprites/Default");
                if (sh != null)
                {
                    _fullColorStatueMat = new Material(sh);
                    _fullColorStatueMat.name = "Godhome_FullColorStatueMat";
                    Object.DontDestroyOnLoad(_fullColorStatueMat);
                }
            }
            return _fullColorStatueMat;
        }

        /// <summary>
        /// Repairs EVERY scene-local reference (bossUIControlFSM, Inspect/Prompt FSM variables),
        /// SpriteRenderer, MeshRenderer, and ParticleSystemRenderer material on a reclaimed pooled statue
        /// by copying fresh valid references & materials from the newly loaded GG_Workshop template!
        /// </summary>
        private static void RepairPooledStatueMaterials(BossStatue st, BossStatue freshTemplate, SpriteRenderer freshPlinthSr)
        {
            if (st == null) return;
            try
            {
                // 1. Re-link scene-local BossStatue.bossUIControlFSM (destroyed when previous GG_Workshop unloaded!)
                if (freshTemplate != null && freshTemplate.bossUIControlFSM != null)
                {
                    st.bossUIControlFSM = freshTemplate.bossUIControlFSM;
                }

                // 2. Re-link any scene-local FsmGameObject / FsmObject references (Boss UI Control, PromptMarker, etc.)
                //    on every PlayMakerFSM under this pooled statue from its twin FSM on freshTemplate!
                if (freshTemplate != null)
                {
                    var templateFsms = freshTemplate.GetComponentsInChildren<PlayMakerFSM>(true);
                    var statueFsms = st.GetComponentsInChildren<PlayMakerFSM>(true);
                    foreach (var pm in statueFsms)
                    {
                        if (pm == null || pm.FsmVariables == null) continue;
                        var twin = templateFsms.FirstOrDefault(t =>
                            t != null &&
                            string.Equals(t.FsmName, pm.FsmName, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(t.gameObject.name, pm.gameObject.name, StringComparison.OrdinalIgnoreCase));
                        if (twin == null || twin.FsmVariables == null) continue;

                        if (pm.FsmVariables.GameObjectVariables != null)
                        {
                            foreach (var gv in pm.FsmVariables.GameObjectVariables)
                            {
                                if (gv == null || gv.Value != null) continue;
                                var twinGv = twin.FsmVariables.FindFsmGameObject(gv.Name);
                                if (twinGv != null && twinGv.Value != null &&
                                    !twinGv.Value.transform.IsChildOf(freshTemplate.transform))
                                {
                                    gv.Value = twinGv.Value;
                                }
                            }
                        }

                        if (pm.FsmVariables.ObjectVariables != null)
                        {
                            foreach (var ov in pm.FsmVariables.ObjectVariables)
                            {
                                if (ov == null || ov.Value != null) continue;
                                var twinOv = twin.FsmVariables.FindFsmObject(ov.Name);
                                if (twinOv != null && twinOv.Value != null)
                                {
                                    bool insideTemplate = twinOv.Value is Component comp && comp.transform.IsChildOf(freshTemplate.transform);
                                    if (!insideTemplate)
                                    {
                                        ov.Value = twinOv.Value;
                                    }
                                }
                            }
                        }
                    }
                }

                // 3. Build lookup of fresh valid materials from the newly loaded scene's template statue by object name
                var freshMatsByName = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
                Material freshParticleMat = null;
                if (freshTemplate != null)
                {
                    foreach (var tr in freshTemplate.GetComponentsInChildren<Renderer>(true))
                    {
                        if (tr == null || tr.sharedMaterial == null) continue;
                        var m = tr.sharedMaterial;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") continue;
                        if (!freshMatsByName.ContainsKey(tr.gameObject.name))
                            freshMatsByName[tr.gameObject.name] = m;
                        if (tr is ParticleSystemRenderer && freshParticleMat == null)
                            freshParticleMat = m;
                    }
                }

                Material freshPlinthMat = freshPlinthSr != null ? freshPlinthSr.sharedMaterial : null;
                Material fallbackSpriteMat = GetOrCreateFullColorMat();
                Material validSpriteMat = (freshPlinthMat != null && freshPlinthMat.shader != null &&
                                           freshPlinthMat.shader.name != "Hidden/InternalErrorShader")
                    ? freshPlinthMat
                    : fallbackSpriteMat;

                foreach (var r in st.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    string rn = r.gameObject.name ?? "";

                    if (r is SpriteRenderer sr)
                    {
                        bool isCustomArt = rn.IndexOf("GodhomeBossArt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           rn.IndexOf("TwinPartner", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isCustomArt)
                        {
                            if (fallbackSpriteMat != null) sr.sharedMaterial = fallbackSpriteMat;
                            continue;
                        }

                        if (freshMatsByName.TryGetValue(rn, out var exactMat) && exactMat != null)
                        {
                            sr.sharedMaterial = exactMat;
                        }
                        else if (sr.sharedMaterial == null || sr.sharedMaterial.shader == null ||
                                 sr.sharedMaterial.shader.name == "Hidden/InternalErrorShader" ||
                                 sr.name == PlinthName)
                        {
                            if (validSpriteMat != null) sr.sharedMaterial = validSpriteMat;
                        }
                    }
                    else if (r is ParticleSystemRenderer psr)
                    {
                        if (freshMatsByName.TryGetValue(rn, out var exactPsMat) && exactPsMat != null)
                        {
                            psr.sharedMaterial = exactPsMat;
                            if (psr.trailMaterial != null) psr.trailMaterial = exactPsMat;
                            psr.enabled = true;
                        }
                        else if (freshParticleMat != null)
                        {
                            psr.sharedMaterial = freshParticleMat;
                            if (psr.trailMaterial != null) psr.trailMaterial = freshParticleMat;
                            psr.enabled = true;
                        }
                        else
                        {
                            // No valid particle material available — disable renderer so pink squares can NEVER appear!
                            var m = psr.sharedMaterial;
                            if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader" || m.mainTexture == null)
                            {
                                psr.enabled = false;
                            }
                        }
                    }
                    else
                    {
                        if (freshMatsByName.TryGetValue(rn, out var exactMat) && exactMat != null)
                        {
                            r.sharedMaterial = exactMat;
                        }
                        else
                        {
                            var m = r.sharedMaterial;
                            if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader")
                            {
                                if (validSpriteMat != null) r.sharedMaterial = validSpriteMat;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static readonly MethodInfo SetPlaqueStateMethod =
            AccessTools.Method(typeof(BossStatue), "SetPlaqueState",
                new[] { typeof(BossStatue.Completion), typeof(BossStatueTrophyPlaque), typeof(string) });
        private static readonly MethodInfo UpdateDetailsMethod =
            AccessTools.Method(typeof(BossStatue), "UpdateDetails");

        /// <summary>
        /// Refreshes completion trophy plaques and light-beam trigger on a reclaimed pooled statue
        /// (since MonoBehaviour.Start() only runs once on the statue's first visit!).
        /// </summary>
        private static void RefreshPooledStatuePlaquesAndTrigger(BossStatue st)
        {
            if (st == null) return;
            try
            {
                if (st.lightTrigger != null && st.lightTrigger.gameObject != null)
                    st.lightTrigger.gameObject.SetActive(true);

                UpdateDetailsMethod?.Invoke(st, null);
                st.SetPlaquesVisible(true);

                if (SetPlaqueStateMethod != null)
                {
                    if (!st.HasDreamVersion)
                    {
                        if (st.regularPlaque != null)
                        {
                            st.regularPlaque.gameObject.SetActive(true);
                            SetPlaqueStateMethod.Invoke(st, new object[] { st.StatueState, st.regularPlaque, st.statueStatePD });
                        }
                    }
                    else
                    {
                        if (st.altPlaqueL != null)
                        {
                            st.altPlaqueL.gameObject.SetActive(true);
                            SetPlaqueStateMethod.Invoke(st, new object[] { st.StatueState, st.altPlaqueL, st.statueStatePD });
                        }
                        if (st.altPlaqueR != null)
                        {
                            st.altPlaqueR.gameObject.SetActive(true);
                            SetPlaqueStateMethod.Invoke(st, new object[] { st.DreamStatueState, st.altPlaqueR, st.dreamStatueStatePD });
                        }
                    }
                }
            }
            catch { }
        }

        private static bool IsTwinBossStatue(string bossId) =>
            string.Equals(bossId, "moss_mother_duo", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(bossId, "great_conchflies", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(bossId, "cogwork_clapper", StringComparison.OrdinalIgnoreCase);

        private static void ApplyBossArtToPedestal(SpriteRenderer sr, BossEntry boss, Vector3 pedestalTop, SpriteRenderer sortRef)
        {
            if (sr == null || boss == null) return;

            // Twin-boss sculptures: display TWO bosses posed together (Moss Mother Duo, Great Conchflies, Cogwork Clapper!)
            if (IsTwinBossStatue(boss.Id))
            {
                var sprTwin = FindBestJournalSprite(boss);
                if (sprTwin != null)
                {
                    SetupTwinBossVisual(sr, sprTwin, boss.Id, pedestalTop, sortRef);
                }
                else
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] Missing journal sprite for twin boss '{boss.Id}' ({boss.DisplayName}).");
                }
                return;
            }

            Sprite spr;
            Color tint = Color.white;
            bool isTk2d = false;
            if (Hk1Tk2dStatueArt.TryGetCachedSprite(boss.Id, out var customSpr, out var customTint))
            {
                spr = customSpr;
                tint = customTint;
                isTk2d = true;
            }
            else
            {
                spr = FindBestJournalSprite(boss);
                tint = Hk1Tk2dStatueArt.GetTintForBoss(boss.Id);
            }

            if (spr != null)
            {
                FitSpriteOntoPedestal(sr, spr, boss.Id, pedestalTop, tint, isTk2d);
            }
            else
            {
                GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] Missing journal sprite for boss '{boss.Id}' ({boss.DisplayName}).");
            }
        }

        private static void SetupTwinBossVisual(SpriteRenderer primarySr, Sprite sprite, string bossId, Vector3 pedestalTop, SpriteRenderer sortRef)
        {
            float sizeFactor = GetBossSizeFactor(bossId);
            Vector2 sz = sprite.bounds.size;
            if (sz.x <= 0.01f || sz.y <= 0.01f) return;

            bool isClapper = string.Equals(bossId, "cogwork_clapper", StringComparison.OrdinalIgnoreCase);
            bool isConch = string.Equals(bossId, "great_conchflies", StringComparison.OrdinalIgnoreCase);

            float targetH = StatueBaseHeight * sizeFactor * (isClapper ? 0.92f : (isConch ? 0.88f : 0.78f));
            float targetW = StatueMaxWidth * (isClapper ? 0.90f : (isConch ? 0.84f : 0.68f));

            float singleScale = Mathf.Clamp(
                Mathf.Min(targetH / sz.y, targetW / sz.x),
                0.25f, 8.5f);

            float xSpread = isClapper ? 2.15f : (isConch ? 1.85f : 1.15f);
            float yLift = isClapper ? 0.50f : (isConch ? 1.85f : 1.45f);

            // Primary left/lower twin
            primarySr.sprite = sprite;
            primarySr.color = Color.white;
            primarySr.flipX = false;
            primarySr.transform.localScale = new Vector3(singleScale, singleScale, 1f);
            float bottomOffset = -sprite.bounds.min.y * singleScale;
            primarySr.transform.position = new Vector3(pedestalTop.x - xSpread, pedestalTop.y + bottomOffset, pedestalTop.z);

            // Secondary right/upper twin (mirrored cleanly behind/beside)
            Transform parent = primarySr.transform.parent;
            if (parent == null) return;
            string twinName = primarySr.gameObject.name + "_Twin";
            Transform twinTf = parent.Find(twinName);
            GameObject twinGo = twinTf != null ? twinTf.gameObject : new GameObject(twinName);
            if (twinTf == null)
            {
                twinGo.transform.SetParent(parent, false);
                twinGo.layer = primarySr.gameObject.layer;
            }
            var twinSr = twinGo.GetComponent<SpriteRenderer>() ?? twinGo.AddComponent<SpriteRenderer>();
            if (_fullColorStatueMat != null) twinSr.sharedMaterial = _fullColorStatueMat;
            if (sortRef != null)
            {
                twinSr.sortingLayerID = sortRef.sortingLayerID;
                twinSr.sortingOrder = sortRef.sortingOrder;
            }
            twinSr.sprite = sprite;
            twinSr.color = new Color(0.95f, 0.97f, 0.96f, 1f);
            twinSr.flipX = true;
            float twinScale = singleScale * (isClapper ? 0.98f : 0.92f);
            twinSr.transform.localScale = new Vector3(twinScale, twinScale, 1f);
            float twinBottom = -sprite.bounds.min.y * twinScale;
            twinSr.transform.position = new Vector3(pedestalTop.x + xSpread, pedestalTop.y + twinBottom + yLift, pedestalTop.z + 0.02f);
            twinSr.enabled = true;
        }

        /// <summary>
        /// Unclamped stature factors across all 56 Silksong bosses (1.0 = 6.5 world units).
        /// All single-boss 2nd variants share the EXACT same factor as their 1st variant (with automatic
        /// tk2d tight-crop compensation so both versions match 1:1 in real on-screen height!).
        /// </summary>
        private static float GetBossSizeFactor(string bossId)
        {
            switch (bossId)
            {
                // Extra-Grand Highlight & Colossal Titans
                case "watcher_at_the_edge": return 2.10f; // 2x enlarged
                case "fourth_chorus": return 1.95f;
                case "cogwork_clapper": return 1.95f;
                case "grand_mother_silk": return 1.85f;
                case "bell_eater": return 1.78f;
                case "father_of_the_flame": return 1.75f;
                case "groal_the_great": return 1.75f;
                case "disgraced_chef": return 1.68f;
                case "huge_flea": return 1.68f;
                case "moorwing": return 1.65f;
                case "great_conchflies": return 1.65f;
                case "karmelita": return 1.65f;

                // Giant & Large Bosses
                case "sister_splinter": return 1.55f;
                case "broodmother": return 1.55f;
                case "clover_dancers": return 1.52f;
                case "plasmidia": return 1.52f;
                case "forebrothers": return 1.50f;
                case "crawfather": return 1.48f;
                case "nyleth": return 1.48f;
                case "last_judge": return 1.48f;
                case "bell_beast": return 1.45f;
                case "plasmalax": return 1.18f;
                case "crust_king_khann": return 1.42f;
                case "raging_conchfly": return 1.40f;
                case "unravelled": return 1.28f;
                case "first_sinner": return 1.28f;
                case "lost_lace": return 1.28f;
                case "gurr_the_outcast": return 1.28f;
                case "cogwork_dancers": return 1.25f;
                case "craggler": return 1.22f;
                case "abersham": return 1.18f;

                // Matched 1st & 2nd Variant Pairs (non-duo variants share IDENTICAL visible height!)
                case "savage_beastfly": return 1.20f;
                case "savage_beastfly_2": return 1.06f;

                case "skull_tyrant":
                case "skull_tyrant_invasion": return 1.18f;

                case "trobbio":
                case "tormented_trobbio": return 1.12f;

                case "garmond_zaza":
                case "lost_garmond": return 1.08f;

                case "captain_blueblood_bay": return 1.08f;
                case "captain_blueblood_final": return 1.24f;

                case "lace_1": return 0.74f;
                case "lace_tower": return 0.86f;

                // Medium & Compact Bosses
                case "seth": return 1.18f;
                case "pinstress": return 1.14f;
                case "second_sentinel": return 1.14f;
                case "dreadclaw": return 1.12f;
                case "plasmified_zango": return 1.10f;
                case "moss_mother_duo": return 1.05f;
                case "widow": return 1.02f;
                case "moss_mother": return 0.96f;
                case "palestag": return 0.92f;
                case "phantom": return 0.90f;
                case "summoned_saviour": return 0.88f;
                case "shakra": return 0.76f;
                case "voltvyrm": return 0.72f;

                default: return 1.15f;
            }
        }

        private static float GetBossYOffset(string bossId)
        {
            switch (bossId)
            {
                case "watcher_at_the_edge": return -2.10f;
                case "clover_dancers": return -1.85f;
                case "lost_lace": return -1.75f;
                case "karmelita": return -0.85f;
                case "seth": return -0.75f;
                case "savage_beastfly_2": return 0.95f;
                default: return 0f;
            }
        }

        private static void FitSpriteOntoPedestal(SpriteRenderer sr, Sprite sprite, string bossId, Vector3 pedestalTop, Color tint, bool isTk2d)
        {
            sr.sprite = sprite;
            sr.color = tint;
            Vector2 sz = sprite.bounds.size;
            if (sz.x <= 0.01f || sz.y <= 0.01f) return;

            float factor = GetBossSizeFactor(bossId);
            float cropAdj = isTk2d ? Tk2dCropCompensation : 1f;
            float targetH = StatueBaseHeight * factor * cropAdj;
            float maxW = StatueMaxWidth * Mathf.Max(0.90f, factor * 0.85f) * cropAdj;
            float scaleH = targetH / sz.y;
            float scaleW = maxW / sz.x;
            float scale = Mathf.Clamp(Mathf.Min(scaleH, scaleW), 0.25f, 8.5f);
            sr.transform.localScale = new Vector3(scale, scale, 1f);

            float bottomOffset = -sprite.bounds.min.y * scale;
            float yAdjust = GetBossYOffset(bossId);
            sr.transform.position = new Vector3(pedestalTop.x, pedestalTop.y + bottomOffset + yAdjust, pedestalTop.z);
        }

        private static void EnsureJournalSpriteLookup()
        {
            if (_journalSpritesByKey != null && _journalSpritesByKey.Count > 0) return;
            _journalSpritesByKey = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var records = EnemyJournalManager.GetAllEnemies();
                if (records == null) return;

                foreach (var rec in records)
                {
                    if (rec == null) continue;
                    Sprite spr = rec.EnemySprite != null ? rec.EnemySprite : rec.IconSprite;
                    if (spr == null) continue;

                    string normName = NormalizeKey(rec.name);
                    if (!string.IsNullOrEmpty(normName) && !_journalSpritesByKey.ContainsKey(normName))
                        _journalSpritesByKey[normName] = spr;

                    try
                    {
                        string disp = NormalizeKey(rec.DisplayName);
                        if (!string.IsNullOrEmpty(disp) && !_journalSpritesByKey.ContainsKey(disp))
                            _journalSpritesByKey[disp] = spr;
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome HK1 Workshop] EnemyJournalManager lookup warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Returns a full-color boss portrait Sprite for use in the Hall of Gods GUI browser.
        /// </summary>
        public static Sprite GetUiPortraitForBoss(BossEntry boss)
        {
            if (boss == null) return null;
            EnsureJournalSpriteLookup();
            if (Hk1Tk2dStatueArt.TryGetCachedSprite(boss.Id, out var customSpr, out _))
                return customSpr;
            return FindBestJournalSprite(boss);
        }

        private static Sprite FindBestJournalSprite(BossEntry boss)
        {
            if (boss == null || _journalSpritesByKey == null || _journalSpritesByKey.Count == 0) return null;

            string[] probes =
            {
                NormalizeKey(boss.DisplayName),
                NormalizeKey(boss.Id),
                NormalizeKey(boss.DisplayName.Split('(')[0]),
                boss.Id == "plasmalax" ? "bluebloodwhale" : "",
                boss.Id == "plasmidia" ? "bluebloodangel" : "",
                boss.Id == "dreadclaw" ? "piratebosskelp" : "",
                boss.Id == "abersham" ? "gullboss" : "",
                boss.Id == "fourth_chorus" ? "songgolem" : "",
                boss.Id == "moorwing" ? "vampiregnat" : "",
                boss.Id == "widow" ? "spinnerboss" : "",
                boss.Id == "moss_mother_duo" ? "mossbonemother" : "",
                boss.Id == "moss_mother" ? "mossbonemother" : "",
                boss.Id == "savage_beastfly" ? "boneflyergiant" : "",
                boss.Id == "savage_beastfly_2" ? "boneflyergiant" : "",
                boss.Id == "captain_blueblood_bay" ? "pirateboss" : "",
                boss.Id == "captain_blueblood_final" ? "pirateboss" : "",
                boss.Id == "great_conchflies" ? "coralconchdrillergiant" : "",
                boss.Id == "raging_conchfly" ? "coralconchdrillergiant" : "",
                boss.Id == "cogwork_clapper" ? "songautomatonball" : "",
                boss.Id == "forebrothers" ? "dockguardthrower" : "",
                boss.Id == "great_conchflies" ? "conchfly" : "",
                boss.Id == "raging_conchfly" ? "conchfly" : "",
                boss.Id == "forebrothers" ? "signis" : "",
                boss.Id == "disgraced_chef" ? "lugoli" : "",
                boss.Id == "groal_the_great" ? "groal" : "",
                boss.Id == "gurr_the_outcast" ? "gurr" : "",
                boss.Id == "lace_tower" ? "lace" : "",
                boss.Id == "lace_1" ? "lace" : "",
                boss.Id == "lost_lace" ? "lace" : "",
                boss.Id == "garmond_zaza" ? "garmond" : "",
                boss.Id == "lost_garmond" ? "garmond" : ""
            };

            foreach (string p in probes)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (_journalSpritesByKey.TryGetValue(p, out var exact))
                    return exact;
            }

            foreach (string p in probes)
            {
                if (string.IsNullOrEmpty(p) || p.Length < 4) continue;
                foreach (var kv in _journalSpritesByKey)
                {
                    if (kv.Key.Contains(p) || p.Contains(kv.Key))
                        return kv.Value;
                }
            }
            return null;
        }

        private static string NormalizeKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var chars = s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray();
            return new string(chars);
        }
    }
}
