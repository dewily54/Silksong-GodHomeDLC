// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Linq;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Hub
{
    /// <summary>
    /// Spawns a slashable Lifeblood (Plasmium) Cocoon at Pantheon Rest Stops:
    /// - When HK1 Godhome is active (GG_Spa): configures & activates HK1's native Lifeblood cocoon ('blue stuff').
    /// - When HK1 is not installed (Song_Enclave Sanctuary): spawns a glowing procedural Lifeblood Cocoon right
    ///   beside the Sanctuary Rest Bench! Slashing it bursts out glowing Lifeblood orbs that fly to Hornet
    ///   and grant real blue Lifeblood masks (3 by default, up to 5 with Binding completions!).
    /// </summary>
    public class PantheonLifebloodCocoon : MonoBehaviour, IHitResponder
    {
        public int SeedCount = 3;
        private bool _burst;
        private SpriteRenderer _cocoonSr;
        private SpriteRenderer _glowSr;
        private Collider2D _col;
        private Vector3 _basePos;

        private static Sprite _cocoonSprite;
        private static Sprite _orbSprite;

        public static int CalculateCompletedBindingCount(GodhomeSlotProgress progress)
        {
            if (progress == null || progress.PantheonRecords == null) return 0;
            int marks = 0;
            var counted = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in progress.PantheonRecords)
            {
                if (r == null || !r.Cleared || string.IsNullOrEmpty(r.PantheonId)) continue;
                var canon = PantheonCatalog.GetById(r.PantheonId);
                if (canon == null || !counted.Add(canon.Id)) continue;

                if (r.AllBindingsCleared)
                {
                    marks += 4;
                }
                else
                {
                    if (r.NeedleBindingCleared) marks++;
                    if (r.MaskBindingCleared) marks++;
                    if (r.SilkBindingCleared) marks++;
                    if (r.ToolsBindingCleared) marks++;
                }
            }
            return marks;
        }

        public static int CalculateSeedCount(GodhomeSlotProgress progress)
        {
            // Authentic Hollow Knight Godhome binding tiers (applies both in HK1 GG_Spa AND
            // automatically at Song_Enclave rest stops when HK1 Godhome is disabled!):
            // 8–11 bindings -> 3 Lifeblood, 12–15 bindings -> 4 Lifeblood, 16+ bindings -> 5 Lifeblood.
            int marks = CalculateCompletedBindingCount(progress);
            if (marks >= 16) return 5;
            if (marks >= 12) return 4;
            if (marks >= 8) return 3;
            return 0;
        }

        /// <summary>
        /// Spawns a Lifeblood Cocoon beside the given Rest Bench position in Song_Enclave during PantheonBenchRest.
        /// </summary>
        public static void SpawnBesideBench(Transform parent, Vector3 benchPos, float floorY, GodhomeSlotProgress progress)
        {
            int seeds = CalculateSeedCount(progress);
            if (seeds <= 0) return;

            EnsureSprites();

            var go = new GameObject("Godhome_Rest_LifebloodCocoon");
            if (parent != null) go.transform.SetParent(parent, false);
            // Place nicely to the left of the bench, hanging slightly above floor height so it's easy to slash
            go.transform.position = new Vector3(benchPos.x - 2.35f, floorY + 1.55f, 0.05f);
            go.layer = LayerMask.NameToLayer("Enemies") >= 0 ? LayerMask.NameToLayer("Enemies") : 11;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _cocoonSprite;
            sr.color = new Color(0.75f, 0.96f, 1.0f, 1f);
            sr.sortingOrder = 2;

            var glowGo = new GameObject("LifebloodGlow");
            glowGo.transform.SetParent(go.transform, false);
            glowGo.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            glowGo.transform.localScale = new Vector3(2.8f, 3.2f, 1f);
            var glowSr = glowGo.AddComponent<SpriteRenderer>();
            glowSr.sprite = _orbSprite;
            glowSr.color = new Color(0.25f, 0.78f, 1.0f, 0.48f);
            glowSr.sortingOrder = 1;

            var col = go.AddComponent<CircleCollider2D>();
            col.radius = 0.85f;
            col.isTrigger = true;

            var cocoon = go.AddComponent<PantheonLifebloodCocoon>();
            cocoon.SeedCount = seeds;
            cocoon._cocoonSr = sr;
            cocoon._glowSr = glowSr;
            cocoon._col = col;
            cocoon._basePos = go.transform.position;

            GodhomePlugin.Log.LogInfo($"[Godhome Lifeblood] Spawned Pantheon Rest Lifeblood Cocoon ({seeds} seeds) beside bench.");
        }

        /// <summary>
        /// Activates HK1's native Lifeblood cocoon inside GG_Spa if HK1 Godhome is active.
        /// </summary>
        public static void ConfigureHk1SpaCocoon(Scene spaScene, GodhomeSlotProgress progress)
        {
            if (!spaScene.IsValid() || !spaScene.isLoaded) return;
            int seeds = CalculateSeedCount(progress);

            try
            {
                var roots = spaScene.GetRootGameObjects();
                var blueStuff = roots.FirstOrDefault(r => r != null && r.name == "blue stuff");
                if (blueStuff == null) return;

                if (blueStuff.TryGetComponent<DeactivateIfPlayerdataFalse>(out var gate))
                    gate.enabled = false;
                if (blueStuff.TryGetComponent<PlayMakerFSM>(out var fsm))
                    fsm.enabled = false;

                blueStuff.SetActive(seeds > 0);
                if (seeds <= 0) return;

                // Attach our reliable hit-burst cocoon right on top of HK1's cocoon position so slashing ALWAYS grants blue health!
                var nativeCocoon = blueStuff.GetComponentInChildren<HealthCocoon>(true);
                Vector3 pos = nativeCocoon != null ? nativeCocoon.transform.position : blueStuff.transform.position;
                if (nativeCocoon != null)
                {
                    nativeCocoon.enabled = false;
                    nativeCocoon.gameObject.SetActive(false);
                }

                SpawnAtWorldPos(spaScene, pos, seeds);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ConfigureHk1SpaCocoon warning: {ex.Message}");
            }
        }

        private static void SpawnAtWorldPos(Scene scene, Vector3 pos, int seeds)
        {
            EnsureSprites();
            var go = new GameObject("Godhome_Hk1Spa_LifebloodCocoon");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = pos;
            go.layer = LayerMask.NameToLayer("Enemies") >= 0 ? LayerMask.NameToLayer("Enemies") : 11;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _cocoonSprite;
            sr.color = new Color(0.75f, 0.96f, 1.0f, 1f);
            sr.sortingOrder = 2;

            var glowGo = new GameObject("LifebloodGlow");
            glowGo.transform.SetParent(go.transform, false);
            glowGo.transform.localScale = new Vector3(2.8f, 3.2f, 1f);
            var glowSr = glowGo.AddComponent<SpriteRenderer>();
            glowSr.sprite = _orbSprite;
            glowSr.color = new Color(0.25f, 0.78f, 1.0f, 0.48f);
            glowSr.sortingOrder = 1;

            var col = go.AddComponent<CircleCollider2D>();
            col.radius = 0.95f;
            col.isTrigger = true;

            var cocoon = go.AddComponent<PantheonLifebloodCocoon>();
            cocoon.SeedCount = seeds;
            cocoon._cocoonSr = sr;
            cocoon._glowSr = glowSr;
            cocoon._col = col;
            cocoon._basePos = pos;
        }

        private void Update()
        {
            if (_burst) return;
            float bob = Mathf.Sin(Time.time * 2.4f) * 0.10f;
            transform.position = _basePos + new Vector3(0f, bob, 0f);
            if (_glowSr != null)
            {
                float pulse = 0.42f + 0.16f * Mathf.Sin(Time.time * 3.1f);
                _glowSr.color = new Color(0.25f, 0.80f, 1.0f, pulse);
            }
        }

        public IHitResponder.HitResponse Hit(HitInstance damageInstance)
        {
            if (_burst) return IHitResponder.Response.None;
            BurstAndGrantLifeblood();
            return IHitResponder.Response.GenericHit;
        }

        private void BurstAndGrantLifeblood()
        {
            if (_burst) return;
            _burst = true;
            if (_col != null) _col.enabled = false;
            if (_cocoonSr != null) _cocoonSr.enabled = false;
            if (_glowSr != null) _glowSr.enabled = false;

            StartCoroutine(SpawnLifebloodOrbsRoutine());
        }

        private IEnumerator SpawnLifebloodOrbsRoutine()
        {
            EnsureSprites();
            int toGrant = Mathf.Clamp(SeedCount, 1, 5);
            var hero = HeroController.instance;

            for (int i = 0; i < toGrant; i++)
            {
                StartCoroutine(FlyOrbToHero(transform.position, i, toGrant));
                yield return new WaitForSeconds(0.11f);
            }

            yield return new WaitForSeconds(0.9f);
            Destroy(gameObject);
        }

        private IEnumerator FlyOrbToHero(Vector3 origin, int index, int total)
        {
            var orbGo = new GameObject($"LifebloodOrb_{index}");
            orbGo.transform.position = origin;
            var sr = orbGo.AddComponent<SpriteRenderer>();
            sr.sprite = _orbSprite;
            sr.color = new Color(0.38f, 0.88f, 1.0f, 0.96f);
            sr.sortingOrder = 10;
            orbGo.transform.localScale = new Vector3(0.75f, 0.75f, 1f);

            float angle = (index / (float)Mathf.Max(1, total)) * Mathf.PI + 0.35f;
            Vector3 burstTarget = origin + new Vector3(Mathf.Cos(angle) * 2.0f, Mathf.Sin(angle) * 1.6f + 0.6f, 0f);

            // Phase 1: Pop outward from cocoon
            float t = 0f;
            while (t < 0.28f)
            {
                t += Time.deltaTime;
                orbGo.transform.position = Vector3.Lerp(origin, burstTarget, t / 0.28f);
                yield return null;
            }

            // Phase 2: Home smoothly into Hornet and grant 1 Lifeblood mask!
            t = 0f;
            Vector3 startPos = orbGo.transform.position;
            while (t < 0.40f)
            {
                t += Time.deltaTime;
                var hero = HeroController.instance;
                Vector3 dest = hero != null ? hero.transform.position + new Vector3(0f, 0.4f, 0f) : startPos;
                orbGo.transform.position = Vector3.Lerp(startPos, dest, t / 0.40f);
                yield return null;
            }

            var pdNow = PlayerData.instance;
            int currentBlue = Mathf.Max(pdNow != null ? pdNow.healthBlue : 0, BlueHealth.ActiveCount);
            if (currentBlue < GodhomeManager.MaxSafeBlueHealth)
            {
                GodhomeManager.IsAddingGodhomeBlueHealth = true;
                try
                {
                    if (GameManager.instance != null) GameManager.instance.QueuedBlueHealth = 0;
                    EventRegister.SendEvent(EventRegisterEvents.AddBlueHealth);
                }
                catch
                {
                    if (pdNow != null && pdNow.healthBlue < GodhomeManager.MaxSafeBlueHealth)
                    {
                        pdNow.healthBlue++;
                        try { EventRegister.SendEvent(EventRegisterEvents.UpdateBlueHealth); } catch { }
                    }
                }
                finally
                {
                    GodhomeManager.IsAddingGodhomeBlueHealth = false;
                }

                // Wait one frame for the spawned BlueHealth HUD icon to activate, keep PlayerData strictly
                // synced to live HUD masks (never creating phantom blue HP), and pull masks to front!
                yield return null;
                if (PlayerData.instance != null)
                {
                    int liveCount = Mathf.Clamp(BlueHealth.ActiveCount, 0, GodhomeManager.MaxSafeBlueHealth);
                    if (liveCount > 0)
                    {
                        PlayerData.instance.healthBlue = liveCount;
                    }
                }
                GodhomeManager.BringBlueHealthMasksToFront();
            }

            Destroy(orbGo);
        }

        private static void EnsureSprites()
        {
            if (_orbSprite == null)
            {
                int s = 64;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                for (int y = 0; y < s; y++)
                {
                    float ny = (y - s * 0.5f) / (s * 0.5f);
                    for (int x = 0; x < s; x++)
                    {
                        float nx = (x - s * 0.5f) / (s * 0.5f);
                        float d = Mathf.Sqrt(nx * nx + ny * ny);
                        float a = Mathf.Clamp01(1f - d);
                        float core = Mathf.Clamp01(1f - d / 0.42f);
                        tex.SetPixel(x, y, new Color(
                            Mathf.Lerp(0.22f, 0.92f, core),
                            Mathf.Lerp(0.76f, 1.0f, core),
                            1.0f,
                            a * a));
                    }
                }
                tex.Apply();
                UnityEngine.Object.DontDestroyOnLoad(tex);
                _orbSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 64f);
                UnityEngine.Object.DontDestroyOnLoad(_orbSprite);
            }

            if (_cocoonSprite == null)
            {
                int w = 96, h = 128;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                for (int y = 0; y < h; y++)
                {
                    float ny = (y - h * 0.5f) / (h * 0.44f);
                    for (int x = 0; x < w; x++)
                    {
                        float nx = (x - w * 0.5f) / (w * 0.36f);
                        // Teardrop Lifeblood cocoon silhouette
                        float squeeze = 1f + 0.25f * ny;
                        float d = Mathf.Sqrt((nx * squeeze) * (nx * squeeze) + ny * ny);
                        if (d > 1f)
                        {
                            tex.SetPixel(x, y, Color.clear);
                            continue;
                        }
                        float rim = Mathf.Clamp01(1f - d);
                        float vein = 0.5f + 0.5f * Mathf.Sin(nx * 9f + ny * 4f);
                        float highlight = Mathf.Clamp01(1f - Mathf.Sqrt((nx + 0.28f) * (nx + 0.28f) + (ny - 0.25f) * (ny - 0.25f)) * 1.4f);
                        float r = Mathf.Clamp01(0.10f + highlight * 0.72f + rim * 0.14f);
                        float g = Mathf.Clamp01(0.58f + highlight * 0.40f + vein * 0.12f);
                        float b = Mathf.Clamp01(0.92f + highlight * 0.08f);
                        float a = Mathf.Clamp01((1f - d) * 4.5f);
                        tex.SetPixel(x, y, new Color(r, g, b, a));
                    }
                }
                tex.Apply();
                UnityEngine.Object.DontDestroyOnLoad(tex);
                _cocoonSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 80f);
                UnityEngine.Object.DontDestroyOnLoad(_cocoonSprite);
            }
        }
    }
}
