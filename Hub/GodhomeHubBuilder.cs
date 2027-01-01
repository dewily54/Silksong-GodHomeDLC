// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Hub
{
    public class GodhomeShrineMarker : MonoBehaviour
    {
        public string ShrineTitle;
        public string ShortLabel;
        public string PromptHint;
        public GodhomeTab TargetTab;
        public string TargetPantheonId;
        public bool OpensChallengeForge;
        public float LabelHeightOffset = 3.8f;
        public float InteractRadius = 1.60f;

        private bool _heroNearby;
        private Transform _glowTransform;
        private Vector3 _baseGlowPos;

        public void Initialize(
            string title,
            string shortLabel,
            string hint,
            GodhomeTab tab,
            string pantheonId,
            float labelHeight,
            Transform glow)
        {
            ShrineTitle = title;
            ShortLabel = shortLabel;
            PromptHint = hint;
            TargetTab = tab;
            TargetPantheonId = pantheonId;
            LabelHeightOffset = labelHeight;
            _glowTransform = glow;
            if (_glowTransform != null)
                _baseGlowPos = _glowTransform.localPosition;
        }

        private void OnEnable()
        {
            GodhomeHubBuilder.RegisterShrine(this);
        }

        private void OnDisable()
        {
            GodhomeHubBuilder.UnregisterShrine(this);
            if (_heroNearby)
            {
                _heroNearby = false;
                GodhomeHubBuilder.ClearNearbyShrine(this);
            }
        }

        private void Update()
        {
            if (_glowTransform != null)
            {
                float bob = Mathf.Sin(Time.time * 2.0f + transform.position.x * 0.7f) * 0.12f;
                _glowTransform.localPosition = _baseGlowPos + new Vector3(0f, bob, 0f);
            }

            var hero = HeroController.instance;
            if (hero == null || GodhomeUI.Instance == null || GodhomeUI.Instance.IsMenuOpen)
            {
                if (_heroNearby)
                {
                    _heroNearby = false;
                    GodhomeHubBuilder.ClearNearbyShrine(this);
                }
                return;
            }

            float dx = Mathf.Abs(hero.transform.position.x - transform.position.x);
            float dy = Mathf.Abs(hero.transform.position.y - (transform.position.y + 1.2f));
            bool inRange = dx <= InteractRadius && dy <= 3.2f;

            if (inRange)
            {
                // If multiple monuments are close, prefer the closest one horizontally
                var current = GodhomeHubBuilder.CurrentNearbyShrine;
                if (current == null || current == this ||
                    dx < Mathf.Abs(hero.transform.position.x - current.transform.position.x))
                {
                    _heroNearby = true;
                    GodhomeHubBuilder.SetNearbyShrine(this);
                }

                if (GodhomeHubBuilder.CurrentNearbyShrine == this)
                {
                    var ia = InputHandler.Instance?.inputActions;
                    if (ia != null && ia.Up.WasPressed)
                    {
                        if (OpensChallengeForge)
                        {
                            UI.GodhomePauseMenu.OpenChallengesFromWorld();
                        }
                        else if (!string.IsNullOrEmpty(TargetPantheonId))
                        {
                            GodhomeUI.Instance.OpenFocusedPantheon(TargetPantheonId);
                        }
                        else
                        {
                            GodhomeUI.Instance.OpenMenuToTab(TargetTab);
                        }
                    }
                }
            }
            else if (_heroNearby)
            {
                _heroNearby = false;
                GodhomeHubBuilder.ClearNearbyShrine(this);
            }
        }
    }

    /// <summary>
    /// Transforms Songclave's grand golden sanctuary (Song_Enclave) into a spacious
    /// Hollow Knight-style Godhome Atrium with golden ambience, working Rest Bench,
    /// a winged Hall of Gods monument, Tuning Altar, and 6 individual carved stone
    /// Pantheon Tablets (Yazıtlar) standing flush along the sanctuary floor so players
    /// can walk right up and challenge any Pantheon with [E / W / UP] — no F6 required!
    /// </summary>
    public class GodhomeHubBuilder : MonoBehaviour
    {
        public const string HubSceneName = "Song_Enclave";
        public const string HubDefaultRespawnMarker = "RestBench";

        public static GodhomeHubBuilder Instance { get; private set; }
        public static GodhomeShrineMarker CurrentNearbyShrine { get; private set; }
        public static readonly List<GodhomeShrineMarker> ActiveShrines = new List<GodhomeShrineMarker>();

        private GameObject _hubRoot;
        private static Sprite _auraSprite;

        public static void RegisterShrine(GodhomeShrineMarker marker)
        {
            if (marker != null && !ActiveShrines.Contains(marker))
                ActiveShrines.Add(marker);
        }

        public static void UnregisterShrine(GodhomeShrineMarker marker)
        {
            ActiveShrines.Remove(marker);
        }

        public static void SetNearbyShrine(GodhomeShrineMarker marker)
        {
            CurrentNearbyShrine = marker;
        }

        public static void ClearNearbyShrine(GodhomeShrineMarker marker)
        {
            if (CurrentNearbyShrine == marker)
                CurrentNearbyShrine = null;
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
            if (string.Equals(scene.name, HubSceneName, StringComparison.OrdinalIgnoreCase))
            {
                NotifyEnteredScene(scene.name);
            }
        }

        public void NotifyEnteredScene(string sceneName)
        {
            CurrentNearbyShrine = null;
            if (!GodhomeManager.IsGodhomeModeActive) return;

            if (string.Equals(sceneName, HubSceneName, StringComparison.OrdinalIgnoreCase))
            {
                if (GodhomePlugin.HideAllLegacyHintsAndHub)
                {
                    ClearStandaloneSanctuary();
                    return;
                }
                if (_hubRoot != null && _hubRoot.transform.childCount > 0 &&
                    _hubRoot.transform.GetChild(0).position.y > -1000f)
                {
                    return;
                }
                StopAllCoroutines();
                StartCoroutine(BuildGodhomeAtriumRoutine());
            }
            else
            {
                ActiveShrines.Clear();
            }
        }

        public void ApplyLegacyHintsVisibility()
        {
            if (GodhomePlugin.HideAllLegacyHintsAndHub)
            {
                ClearStandaloneSanctuary();
                return;
            }
            string cur = GameManager.instance != null ? GameManager.instance.GetSceneNameString() : "";
            if (string.Equals(cur, HubSceneName, StringComparison.OrdinalIgnoreCase) && !Hk1.Hk1Bridge.IsHk1GodhomeActive)
            {
                NotifyEnteredScene(cur);
            }
        }

        private void ClearStandaloneSanctuary()
        {
            StopAllCoroutines();
            CurrentNearbyShrine = null;
            ActiveShrines.Clear();
            if (_hubRoot != null)
            {
                Destroy(_hubRoot);
                _hubRoot = null;
            }
        }

        private static readonly Vector3 CanonicalSanctuaryBenchPos = new Vector3(38.84f, 7.57f, 0f);
        private const float CanonicalSanctuaryFloorY = 6.00f;

        private IEnumerator BuildGodhomeAtriumRoutine()
        {
            float waited = 0f;
            while (waited < 5.0f)
            {
                bool transitionDone = GameManager.instance == null || !GameManager.instance.IsInSceneTransition;
                bool heroNotTransitioning = HeroController.instance == null || HeroController.instance.cState == null || !HeroController.instance.cState.transitioning;
                var benchCheck = FindCanonicalSanctuaryBench();
                if (transitionDone && heroNotTransitioning && benchCheck != null)
                    break;

                yield return new WaitForSecondsRealtime(0.1f);
                waited += 0.1f;
            }

            yield return new WaitForSecondsRealtime(0.25f);

            if (!GodhomeManager.IsGodhomeModeActive || GodhomePlugin.HideAllLegacyHintsAndHub) yield break;
            if (GameManager.instance != null &&
                !string.Equals(GameManager.instance.GetSceneNameString(), HubSceneName, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            try
            {
                ApplyGoldenGodhomeAtmosphere();
                ClearClutteringSanctuaryPrompts();
                SpawnSanctuaryMonuments();
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogError($"Error building Godhome Sanctuary: {ex}");
            }
        }

        private static RestBench FindCanonicalSanctuaryBench()
        {
            // ALWAYS pick ONLY the main ground-floor RestBench inside Song_Enclave (around 38.84, 7.57).
            // Prefer ACTIVE ground-floor bench first, and NEVER pick upper-tube/adjacent-scene benches!
            var benches = FindObjectsByType<RestBench>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            RestBench chosenActive = null;
            float bestActiveDistSq = float.MaxValue;
            RestBench chosenFallback = null;
            float bestFallbackDistSq = float.MaxValue;

            foreach (var b in benches)
            {
                if (b == null || b.gameObject == null) continue;
                if (!string.Equals(b.gameObject.scene.name, HubSceneName, StringComparison.OrdinalIgnoreCase)) continue;

                Vector3 pos = b.transform.position;
                if (pos.y < 1.0f || pos.y > 16.0f) continue;

                float dSq = (pos - CanonicalSanctuaryBenchPos).sqrMagnitude;
                if (b.gameObject.activeInHierarchy)
                {
                    if (dSq < bestActiveDistSq)
                    {
                        bestActiveDistSq = dSq;
                        chosenActive = b;
                    }
                }
                else if (dSq < bestFallbackDistSq)
                {
                    bestFallbackDistSq = dSq;
                    chosenFallback = b;
                }
            }
            return chosenActive != null ? chosenActive : chosenFallback;
        }

        private void ApplyGoldenGodhomeAtmosphere()
        {
            try
            {
                CustomSceneManager.SetLighting(new Color(1.0f, 0.91f, 0.68f, 1f), 1.15f);
            }
            catch { }
        }

        /// <summary>
        /// Keeps Song_Enclave serene and unobstructed as a dedicated Godhome Sanctuary
        /// so pilgrim NPCs or Quest Board prompts never overlap our carved Pantheon Tablets.
        /// </summary>
        private static void ClearClutteringSanctuaryPrompts()
        {
            try
            {
                var npcs = FindObjectsByType<NPCControlBase>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var npc in npcs)
                {
                    if (npc == null || npc.gameObject == null || !npc.gameObject.activeSelf) continue;
                    // Never disable any object containing a RestBench!
                    if (npc.GetComponentInChildren<RestBench>(true) != null) continue;
                    npc.gameObject.SetActive(false);
                }

                var boards = FindObjectsByType<QuestItemBoard>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var qb in boards)
                {
                    if (qb == null || qb.gameObject == null || !qb.gameObject.activeSelf) continue;
                    if (qb.GetComponentInChildren<RestBench>(true) != null) continue;
                    qb.gameObject.SetActive(false);
                }
            }
            catch { }
        }

        private float FindGroundY(float x, float referenceY)
        {
            // Cast straight down from waist height onto solid terrain layer (Layer 8 = Terrain in Silksong)
            int terrainMask = 1 << 8;
            var hit = Physics2D.Raycast(new Vector2(x, referenceY + 2.5f), Vector2.down, 8.0f, terrainMask);
            if (hit.collider != null && !hit.collider.isTrigger)
                return hit.point.y;

            // Fallback: scan all non-trigger colliders
            var hits = Physics2D.RaycastAll(new Vector2(x, referenceY + 2.5f), Vector2.down, 8.0f);
            foreach (var h in hits)
            {
                if (h.collider != null && !h.collider.isTrigger && h.collider.gameObject.layer == 8)
                    return h.point.y;
            }
            return referenceY - 0.65f;
        }

        private bool IsWalkableSpot(float x, float referenceY, out float groundY)
        {
            groundY = referenceY - 0.65f;
            int terrainMask = 1 << 8;
            var hit = Physics2D.Raycast(new Vector2(x, referenceY + 2.5f), Vector2.down, 6.0f, terrainMask);
            if (hit.collider == null || hit.collider.isTrigger) return false;
            if (Mathf.Abs(hit.point.y - referenceY) > 2.4f) return false;

            // Ensure there isn't a solid wall right at this X
            var wallCheck = Physics2D.OverlapBox(new Vector2(x, hit.point.y + 1.4f), new Vector2(0.8f, 1.8f), 0f, terrainMask);
            if (wallCheck != null && !wallCheck.isTrigger) return false;

            groundY = hit.point.y;
            return true;
        }

        private float MeasureWalkableSpan(float startX, float referenceY, int dir, float maxDist)
        {
            float lastGood = 0f;
            for (float step = 1.5f; step <= maxDist; step += 1.0f)
            {
                float testX = startX + dir * step;
                if (IsWalkableSpot(testX, referenceY, out _))
                {
                    lastGood = step;
                }
                else
                {
                    // Allow jumping over tiny floor gaps only up to 1 unit; otherwise stop at wall/edge
                    if (step - lastGood >= 1.5f)
                        break;
                }
            }
            return lastGood;
        }

        private void SpawnSanctuaryMonuments()
        {
            if (_hubRoot != null) Destroy(_hubRoot);
            ActiveShrines.Clear();
            _hubRoot = new GameObject("Godhome_Sanctuary_Root");

            var bench = FindCanonicalSanctuaryBench();
            Vector3 anchor = bench != null ? bench.transform.position : CanonicalSanctuaryBenchPos;
            // Always lock to the main ground promenade of Song_Enclave (floorY ≈ 6.00)
            float baseGroundY = FindGroundY(anchor.x, anchor.y);
            if (Mathf.Abs(baseGroundY - CanonicalSanctuaryFloorY) > 4.0f)
            {
                anchor = CanonicalSanctuaryBenchPos;
                baseGroundY = CanonicalSanctuaryFloorY;
            }
            EnsureAuraSprite();

            // Probe open flat floor from the FIXED canonical bench anchor (NEVER dependent on entry gate!)
            float leftSpan = MeasureWalkableSpan(anchor.x, anchor.y, -1, 34f);
            float rightSpan = MeasureWalkableSpan(anchor.x, anchor.y, +1, 34f);
            // If terrain raycast didn't see full spans yet, fall back to Song_Enclave's exact known main promenade spans
            if (leftSpan < 8f) leftSpan = 25.5f;
            if (rightSpan < 15f) rightSpan = 33.5f;
            GodhomePlugin.Log.LogInfo(
                $"[Godhome Sanctuary] Canonical Bench at {anchor}, floorY={baseGroundY:F2}, fixed spans: Left={leftSpan:F1}, Right={rightSpan:F1}");

            // Only rescue Hornet if genuinely out-of-bounds (y < -100) — NEVER teleport during normal room/tube transitions!
            var hero = HeroController.instance;
            var pd = PlayerData.instance;
            if (hero != null && pd != null && !pd.atBench && hero.transform.position.y < -100f)
            {
                hero.transform.position = new Vector3(anchor.x, baseGroundY + 1.0f, hero.transform.position.z);
                GodhomeManager.RecoverHeroFromCutsceneOrBind(hero);
            }

            // Ensure the canonical sanctuary RestBench is fully interactable so Hornet can always sit!
            if (bench != null)
            {
                try
                {
                    var interactables = bench.GetComponentsInChildren<InteractableBase>(true);
                    foreach (var inter in interactables)
                    {
                        if (inter != null && inter.IsDisabled)
                            inter.Activate();
                    }
                }
                catch { }
            }

            // Collect all ground-floor doors / TransitionPoints in Song_Enclave (e.g. Bellshrine_Enclave door!)
            // so NO Pantheon tablet EVER overlaps a doorway!
            var doorXs = new List<float>();
            try
            {
                var transitions = FindObjectsByType<TransitionPoint>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                foreach (var tp in transitions)
                {
                    if (tp == null || tp.gameObject == null) continue;
                    if (!string.Equals(tp.gameObject.scene.name, HubSceneName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (tp.transform.position.y >= 1.0f && tp.transform.position.y <= 15.0f)
                    {
                        doorXs.Add(tp.transform.position.x);
                    }
                }
            }
            catch { }

            // Compute maximum safe distance on the right side BEFORE hitting the Bellshrine door (or any door)
            int pantheonDir = +1;
            int hallDir = -1;
            float maxSafeRightX = anchor.x + rightSpan - 2.0f;
            foreach (float dx in doorXs)
            {
                if (dx > anchor.x + 8.0f)
                {
                    maxSafeRightX = Mathf.Min(maxSafeRightX, dx - 4.6f);
                }
            }

            // 1. Hall of Gods Grand Winged Monument (left of Bench, well clear of Bench & doors)
            float hallX = anchor.x + hallDir * 4.6f;
            CreateMonument(
                "Monument_HallOfGods",
                new Vector3(hallX, FindGroundY(hallX, anchor.y), 0.15f),
                GodhomeArt.TabletHallOfGodsSprite,
                scale: 1.05f,
                tint: new Color(1.0f, 0.96f, 0.85f, 1f),
                auraColor: new Color(1.0f, 0.88f, 0.42f, 0.52f),
                title: "HALL OF GODS",
                shortLabel: "HALL OF GODS",
                hint: "Challenge all 56 Bosses — Attuned / Ascended / Radiant",
                tab: GodhomeTab.HallOfGods,
                pantheonId: null,
                labelHeight: 4.35f);

            // 2. Tuning Altar Carved Tablet (left of Hall of Gods)
            float altarX = anchor.x + hallDir * 9.2f;
            CreateMonument(
                "Monument_TuningAltar",
                new Vector3(altarX, FindGroundY(altarX, anchor.y), 0.15f),
                GodhomeArt.TabletPantheonSprite,
                scale: 0.88f,
                tint: new Color(0.86f, 0.94f, 1.0f, 1f),
                auraColor: new Color(0.65f, 0.92f, 1.0f, 0.45f),
                title: "TUNING ALTAR",
                shortLabel: "TUNING ALTAR",
                hint: "Needle, Masks, God Mode & Full Refill",
                tab: GodhomeTab.Loadout,
                pantheonId: null,
                labelHeight: 3.75f);

            // 2B. Challenge Forge Statue (custom wave arenas using Hunter's Journal creatures)
            float forgeX = anchor.x + hallDir * 13.8f;
            if (IsWalkableSpot(forgeX, anchor.y, out float forgeGroundY))
            {
                CreateMonument(
                    "Monument_ChallengeForge",
                    new Vector3(forgeX, forgeGroundY, 0.15f),
                    GodhomeArt.TabletHallOfGodsSprite,
                    scale: 0.92f,
                    tint: new Color(1.0f, 0.90f, 0.65f, 1f),
                    auraColor: new Color(1.0f, 0.72f, 0.28f, 0.50f),
                    title: "CHALLENGE FORGE",
                    shortLabel: "CHALLENGE FORGE",
                    hint: "Create, Edit & Play Custom Wave Arenas",
                    tab: GodhomeTab.HallOfGods,
                    pantheonId: null,
                    labelHeight: 3.95f,
                    opensChallengeForge: true);
            }

            // 3. All 6 Pantheon Carved Stone Tablets (I, II, III, IV, VI, V) — tightly spaced between the Bench
            //    and the Bellshrine door so Pantheon V NEVER overlaps the Belltower doorway!
            var pantheons = PantheonCatalog.AllPantheons;
            float firstX = anchor.x + pantheonDir * 3.8f;
            float availableWidth = Mathf.Max(14.5f, Mathf.Min(19.0f, maxSafeRightX - firstX));
            float spacing = Mathf.Clamp(availableWidth / Mathf.Max(1, pantheons.Count - 1), 2.85f, 3.65f);

            for (int i = 0; i < pantheons.Count; i++)
            {
                var p = pantheons[i];
                bool isFinalPantheon = p.Id == "pantheon_5";
                float px = firstX + pantheonDir * (i * spacing);
                float py = FindGroundY(px, anchor.y);

                Color tabletTint = isFinalPantheon
                    ? new Color(1.0f, 0.94f, 0.72f, 1f)
                    : (p.Id == "pantheon_6_sea" ? new Color(0.82f, 0.96f, 1.0f, 1f) : new Color(0.96f, 0.93f, 0.86f, 1f));

                Color auraCol = isFinalPantheon
                    ? new Color(1.0f, 0.90f, 0.36f, 0.62f)
                    : (p.Id == "pantheon_6_sea" ? new Color(0.45f, 0.86f, 1.0f, 0.45f) : new Color(1.0f, 0.82f, 0.34f, 0.42f));

                CreateMonument(
                    $"Monument_{p.Id}",
                    new Vector3(px, py, 0.15f),
                    GodhomeArt.TabletPantheonSprite,
                    scale: isFinalPantheon ? 1.04f : 0.88f,
                    tint: tabletTint,
                    auraColor: auraCol,
                    title: $"PANTHEON {p.RomanNumeral} — {p.DisplayName.ToUpperInvariant()}",
                    shortLabel: $"PANTHEON {p.RomanNumeral}",
                    hint: $"{p.DisplayName} ({p.BossIds.Length} Bosses) — Bindings & Ascend",
                    tab: GodhomeTab.Pantheons,
                    pantheonId: p.Id,
                    labelHeight: isFinalPantheon ? 4.35f : 3.80f);
            }

            // Radiant floating gold motes spanning the whole Sanctuary promenade
            SpawnGoldenMotes(anchor + new Vector3(pantheonDir * 6f, 1.8f, 0f));

            // During a Pantheon Rest Bench stop (when HK1 GG_Spa is not active), spawn a real slashable
            // Lifeblood Cocoon right beside the Sanctuary Rest Bench!
            if (GodhomeManager.Instance != null &&
                GodhomeManager.Instance.State == GodhomeRunState.PantheonBenchRest)
            {
                PantheonLifebloodCocoon.SpawnBesideBench(_hubRoot.transform, anchor, baseGroundY, GodhomeManager.Instance.CurrentProgress);
            }

            GodhomePlugin.Log.LogInfo(
                $"[Godhome Sanctuary] Built {ActiveShrines.Count} carved stone monuments in '{HubSceneName}' around Bench {anchor}.");
        }

        private void CreateMonument(
            string objName,
            Vector3 groundPosition,
            Sprite monumentSprite,
            float scale,
            Color tint,
            Color auraColor,
            string title,
            string shortLabel,
            string hint,
            GodhomeTab tab,
            string pantheonId,
            float labelHeight,
            bool opensChallengeForge = false)
        {
            var monumentObj = new GameObject(objName);
            monumentObj.transform.SetParent(_hubRoot.transform);
            monumentObj.transform.position = groundPosition;
            monumentObj.transform.localScale = new Vector3(scale, scale, 1f);

            // Soft golden sanctuary glow behind the stone tablet
            var auraObj = new GameObject("GoldenAura");
            auraObj.transform.SetParent(monumentObj.transform, false);
            auraObj.transform.localPosition = new Vector3(0f, 1.9f, 0.04f);
            auraObj.transform.localScale = new Vector3(3.4f, 4.4f, 1f);
            var auraSr = auraObj.AddComponent<SpriteRenderer>();
            auraSr.sprite = _auraSprite;
            auraSr.color = auraColor;
            auraSr.sortingOrder = -2;

            // Main high-res carved stone monument sprite (bottom-anchored flush to floor!)
            var sr = monumentObj.AddComponent<SpriteRenderer>();
            sr.sprite = monumentSprite != null ? monumentSprite : _auraSprite;
            sr.color = tint;
            sr.sortingOrder = -1;

            var marker = monumentObj.AddComponent<GodhomeShrineMarker>();
            marker.Initialize(title, shortLabel, hint, tab, pantheonId, labelHeight, auraObj.transform);
            marker.OpensChallengeForge = opensChallengeForge;
        }

        private void SpawnGoldenMotes(Vector3 center)
        {
            var psObj = new GameObject("Godhome_GoldenMotes");
            psObj.transform.SetParent(_hubRoot.transform);
            psObj.transform.position = center + new Vector3(0f, 1.2f, -0.5f);

            var ps = psObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.0f, 7.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.20f, 0.65f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.93f, 0.54f, 0.72f),
                new Color(1.0f, 0.78f, 0.28f, 0.30f));
            main.maxParticles = 180;
            main.gravityModifier = -0.035f;

            var emission = ps.emission;
            emission.rateOverTime = 24f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(44f, 8f, 1f);

            var renderer = psObj.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                var mat = new Material(Shader.Find("Sprites/Default"));
                mat.color = new Color(1f, 0.90f, 0.50f, 0.85f);
                renderer.material = mat;
                renderer.sortingOrder = 5;
            }
        }

        private static void EnsureAuraSprite()
        {
            if (_auraSprite != null) return;
            int s = 96;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float dx = (x - s * 0.5f) / (s * 0.5f);
                    float dy = (y - s * 0.5f) / (s * 0.5f);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(1f - dist);
                    alpha = alpha * alpha * alpha;
                    tex.SetPixel(x, y, new Color(1f, 0.94f, 0.68f, alpha));
                }
            }
            tex.Apply();
            UnityEngine.Object.DontDestroyOnLoad(tex);
            _auraSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 64f);
            UnityEngine.Object.DontDestroyOnLoad(_auraSprite);
        }
    }
}
