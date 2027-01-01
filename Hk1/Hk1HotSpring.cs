// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SilkSongGodHome.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Hk1
{
    /// <summary>
    /// Brings Hollow Knight's Godhome hot springs (GG_Atrium lake, GG_Atrium_Roof, GG_Spa) to life in Silksong:
    /// - Attaches a real Silksong SurfaceWaterRegion so Hornet floats, swims, and plays spa animations smoothly!
    /// - Gently heals Hornet's Masks, refills her Silk, and replenishes her Tools while she rests in the spring.
    /// - Lifts Hornet's BoxCollider bottom slightly while swimming in HK1's shallower spring basin so she floats
    ///   at the exact water surface instead of standing on the basin floor, and restores it cleanly on exit!
    /// </summary>
    public sealed class Hk1HotSpring : MonoBehaviour
    {
        private const float HealthDelay = 1.15f;
        private const float HealthInterval = 0.9f;
        private const float SilkDelay = 0.55f;
        private const float SilkInterval = 0.35f;

        private BoxCollider2D _water;
        private Hk1SpringSurface _surface;
        private Collider2D _heroBody;
        private float _healthRemaining = HealthDelay;
        private float _silkRemaining = SilkDelay;
        private bool _refilledTools;

        public static void Prepare(GameObject[] roots)
        {
            if (roots == null || !GodhomeManager.IsGodhomeModeActive) return;

            GameObject region = roots
                .Where(r => r != null)
                .SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(t => t != null && t.name == "Spa Region")?.gameObject;

            if (region == null || !region.TryGetComponent<BoxCollider2D>(out var water) ||
                region.GetComponent<Hk1HotSpring>() != null)
            {
                return;
            }

            // Disable HK1's Knight-only Heal HP / Heal Soul FSMs & Spa Region CallMethodProper calls
            foreach (var pm in region.GetComponents<PlayMakerFSM>())
            {
                if (pm != null && (pm.FsmName == "Heal HP" || pm.FsmName == "Heal Soul"))
                {
                    pm.enabled = false;
                }
            }

            // Disable HK1's lake SetPosition lift (built for the Knight's float FSM; Hornet uses SurfaceWaterRegion!)
            foreach (var root in roots)
            {
                if (root == null) continue;
                foreach (var pm in root.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (pm == null || pm.Fsm == null || pm.Fsm.States == null) continue;
                    if (pm.name == Hk1SpringSurface.LakeName && pm.FsmName == Hk1SpringSurface.LakeName)
                    {
                        foreach (var st in pm.Fsm.States)
                        {
                            if (st == null || st.Actions == null) continue;
                            if (st.Name == "Splash In Norm" || st.Name == "Splash In Big")
                            {
                                foreach (var a in st.Actions)
                                {
                                    if (a is HutongGames.PlayMaker.Actions.SetPosition sp)
                                        sp.Enabled = false;
                                }
                            }
                        }
                    }
                    else if (pm.name == "Spa Region" && pm.FsmName == "Spa Region")
                    {
                        foreach (var st in pm.Fsm.States)
                        {
                            if (st == null || st.Actions == null) continue;
                            foreach (var a in st.Actions)
                            {
                                if (a != null && a.GetType().Name == "CallMethodProper")
                                {
                                    object mVal = AccessTools.Field(a.GetType(), "methodName")?.GetValue(a);
                                    string mn = mVal is HutongGames.PlayMaker.FsmString fs ? fs.Value : mVal as string;
                                    if (mn == "AddHealth" || mn == "AddMPCharge" || mn == "TryAddMPChargeSpa")
                                        a.Enabled = false;
                                }
                            }
                        }
                    }
                }
            }

            var spring = region.AddComponent<Hk1HotSpring>();
            spring._water = water;
            spring._surface = Hk1SpringSurface.Attach(region, water, roots);
        }

        private void OnEnable()
        {
            if (_surface != null) _surface.gameObject.SetActive(true);
        }

        private void OnDisable()
        {
            ResetTimers();
            if (_surface != null) _surface.gameObject.SetActive(false);
        }

        private void ResetTimers()
        {
            _healthRemaining = HealthDelay;
            _silkRemaining = SilkDelay;
            _refilledTools = false;
        }

        private void Update()
        {
            var gm = GameManager.instance;
            var hero = HeroController.instance;
            var pd = PlayerData.instance;
            if (!Hk1Bridge.IsHk1GodhomeActive || !GodhomeManager.IsGodhomeModeActive ||
                gm == null || hero == null || pd == null ||
                gm.IsInSceneTransition || pd.atBench || !_water.enabled ||
                (hero.cState != null && (hero.cState.dead || hero.cState.hazardRespawning)))
            {
                ResetTimers();
                return;
            }

            if (gm.IsGamePaused()) return;

            if (_heroBody == null || _heroBody.gameObject != hero.gameObject)
                _heroBody = hero.GetComponent<Collider2D>();

            if (_heroBody == null || !_heroBody.enabled || !_water.Distance(_heroBody).isOverlapped)
            {
                ResetTimers();
                return;
            }

            // Gently heal Masks (and refill Tools ONLY in hub hot springs — NOT in Pantheon Rest Room,
            // where tools replenish ONCE on first entry so Plasmium Phial cannot be spammed infinitely!)
            _healthRemaining -= Time.deltaTime;
            if (_healthRemaining <= 0f)
            {
                _healthRemaining = HealthInterval;
                if (!_refilledTools)
                {
                    var mgr = GodhomeManager.Instance;
                    if (mgr == null || mgr.State != GodhomeRunState.PantheonBenchRest)
                    {
                        GodhomeManager.ReplenishAllToolsFree();
                    }
                    _refilledTools = true;
                }
                if (pd.health < pd.maxHealth)
                {
                    pd.health++;
                    try { EventRegister.SendEvent(EventRegisterEvents.HeroHealed); } catch { }
                }
            }

            // Gently refill Silk (including Spool Extender capacity)
            _silkRemaining -= Time.deltaTime;
            if (_silkRemaining <= 0f)
            {
                _silkRemaining = SilkInterval;
                int maxSilk = Mathf.Max(9, pd.CurrentSilkMax);
                if (pd.silk < maxSilk)
                {
                    try { hero.AddSilk(1, false); }
                    catch
                    {
                        pd.silk = Mathf.Min(pd.silk + 1, maxSilk);
                        try { SilkSpool.Instance?.RefreshSilk(); } catch { }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Attaches a real Silksong SurfaceWaterRegion over HK1's hot spring / Atrium lake so Hornet
    /// floats and swims smoothly using Silksong's native HeroWaterController!
    /// </summary>
    public sealed class Hk1SpringSurface : MonoBehaviour
    {
        public const string ObjectName = "Godhome Spring Surface";
        public const string LakeName = "Surface Water Region";
        private const float SurfaceAboveRegion = 0.31f;
        private const float FeetLift = 0.4f;

        private static readonly FieldInfo SpaAnimsField = AccessTools.Field(typeof(SurfaceWaterRegion), "useSpaAnims");
        private static readonly FieldInfo RejectLureField = AccessTools.Field(typeof(ReelbugSource), "rejectReelbugLure");
        private static readonly FieldInfo HeroColliderInsideField = AccessTools.Field(typeof(SurfaceWaterRegion), "heroColliderInside");

        public BoxCollider2D Box { get; private set; }
        public SurfaceWaterRegion Region { get; private set; }

        private static bool _enteringOurs;
        private static SurfaceWaterRegion _enteredRegion;
        private static BoxCollider2D _lifted;
        private static Vector2 _liftedSize;
        private static Vector2 _liftedOffset;

        public static bool Owns(SurfaceWaterRegion region) =>
            region != null && region.GetComponent<Hk1SpringSurface>() != null;

        public static void NoteEnter(SurfaceWaterRegion region)
        {
            _enteredRegion = region;
            _enteringOurs = region != null && Owns(region);
        }

        public static void LiftFeet(HeroWaterController water)
        {
            if (!_enteringOurs || _lifted != null || water == null) return;
            if (water.GetComponent<Collider2D>() is not BoxCollider2D box) return;

            _lifted = box;
            _liftedSize = box.size;
            _liftedOffset = box.offset;
            box.size = new Vector2(_liftedSize.x, _liftedSize.y - FeetLift);
            box.offset = new Vector2(_liftedOffset.x, _liftedOffset.y + FeetLift * 0.5f);
        }

        public static void DropFeet()
        {
            if (_lifted == null) return;
            try
            {
                _lifted.size = _liftedSize;
                _lifted.offset = _liftedOffset;
            }
            catch { }
            _lifted = null;
        }

        private void OnDisable()
        {
            if (Region != null)
            {
                try { HeroColliderInsideField?.SetValue(Region, null); } catch { }
            }
            var gm = GameManager.instance;
            var hero = HeroController.instance;
            if (Region == null || _enteredRegion != Region || gm == null || gm.IsInSceneTransition || hero == null || !hero.isActiveAndEnabled)
                return;

            var water = hero.GetComponent<HeroWaterController>();
            if (water != null && water.IsInWater)
            {
                try
                {
                    water.ExitWaterRegion(false);
                    StatusVignette.SetTempStatusSpeedModifier(StatusVignette.TempStatusTypes.Inked, 1f);
                }
                catch { }
            }
        }

        public static Hk1SpringSurface Attach(GameObject spring, BoxCollider2D water, GameObject[] roots)
        {
            Bounds b = water.bounds;
            float surface = spring.transform.position.y + SurfaceAboveRegion;
            if (b.size.x < 1f || surface - b.min.y < 0.5f || surface > b.max.y + 1f)
                return null;

            float minX = b.min.x, maxX = b.max.x, minY = b.min.y;
            foreach (var lake in roots.Where(r => r != null && r.name == LakeName))
            {
                if (lake.TryGetComponent<BoxCollider2D>(out var lb) &&
                    lb.bounds.max.y > surface - 1.5f && lb.bounds.max.y < surface + 0.5f)
                {
                    minX = Mathf.Min(minX, lb.bounds.min.x);
                    maxX = Mathf.Max(maxX, lb.bounds.max.x);
                    minY = Mathf.Min(minY, lb.bounds.min.y);
                }
            }

            var go = new GameObject(ObjectName);
            go.SetActive(false);
            SceneManager.MoveGameObjectToScene(go, spring.scene);
            go.layer = spring.layer;
            go.transform.position = new Vector3((minX + maxX) * 0.5f, surface, spring.transform.position.z);

            var box = go.AddComponent<BoxCollider2D>();
            box.isTrigger = true;
            box.size = new Vector2(maxX - minX, surface - minY);
            box.offset = new Vector2(0f, -box.size.y * 0.5f);

            var marker = go.AddComponent<Hk1SpringSurface>();
            var region = go.AddComponent<SurfaceWaterRegion>();
            region.Color = Color.white;
            try { SpaAnimsField?.SetValue(region, true); } catch { }
            try { RejectLureField?.SetValue(region, true); } catch { }

            marker.Box = box;
            marker.Region = region;
            go.SetActive(true);

            GodhomePlugin.Log.LogInfo(
                $"[Godhome HK1 Spring] Attached Silksong water surface in '{spring.scene.name}' (surfaceY={surface:F2}, spanX={minX:F1}..{maxX:F1}).");
            return marker;
        }
    }

    [HarmonyPatch(typeof(SurfaceWaterRegion))]
    public static class Hk1SpringSurfacePatches
    {
        [HarmonyPrefix]
        [HarmonyPatch("Awake")]
        public static bool Awake_Prefix(SurfaceWaterRegion __instance) => !Hk1SpringSurface.Owns(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SurfaceWaterRegion.DoSplashIn), typeof(Transform), typeof(Vector3), typeof(bool), typeof(bool))]
        public static bool SplashIn_Prefix(SurfaceWaterRegion __instance) => !Hk1SpringSurface.Owns(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SurfaceWaterRegion.DoSplashInSmall))]
        public static bool SplashInSmall_Prefix(SurfaceWaterRegion __instance) => !Hk1SpringSurface.Owns(__instance);

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SurfaceWaterRegion.DoSplashOut), typeof(Transform), typeof(Vector2), typeof(bool))]
        public static bool SplashOut_Prefix(SurfaceWaterRegion __instance) => !Hk1SpringSurface.Owns(__instance);
    }

    [HarmonyPatch(typeof(HeroWaterController))]
    public static class Hk1SpringSwimPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(HeroWaterController.EnterWaterRegion))]
        public static void BeforeEnter_Prefix(SurfaceWaterRegion surfaceWater) => Hk1SpringSurface.NoteEnter(surfaceWater);

        [HarmonyPostfix]
        [HarmonyPatch("EnteredWater")]
        public static void AfterEntered_Postfix(HeroWaterController __instance)
        {
            if (__instance != null && __instance.CurrentState != HeroWaterController.States.Inactive)
                Hk1SpringSurface.LiftFeet(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch("ExitedWater")]
        public static void AfterExited_Postfix() => Hk1SpringSurface.DropFeet();
    }
}
