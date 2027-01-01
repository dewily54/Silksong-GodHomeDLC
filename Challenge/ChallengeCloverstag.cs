// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using HutongGames.PlayMaker;
using UnityEngine;
using static SilkSongGodHome.Challenge.ChallengeDancerEncounter;

namespace SilkSongGodHome.Challenge
{
    public sealed class ChallengeStagPlacement : MonoBehaviour
    {
        internal float Left, Right;
        internal Func<float, float> FloorAt;
        internal void AvoidHero(Transform marker = null)
        {
            var hero = HeroController.instance;
            if (hero == null) return;
            if (marker == null) marker = transform;
            float x = ChallengeDancerSpec.SafeStagX(marker.position.x, hero.transform.position.x, Left, Right);
            marker.position = new Vector3(x, FloorAt(x), marker.position.z);
        }
    }

    public partial class ChallengeEnemyVault
    {
        private GameObject PrepareStag(GameObject go, Transform source, ChallengeEnemySpawn spawn, Bounds bounds)
        {
            // Control and Protect from underneath nail both look up siblings
            // through GetParent. Keep them local to this one spawn.
            var layout = new GameObject("Boss Scene");
            layout.SetActive(false);
            layout.transform.SetParent(go.transform.parent, false);
            try
            {
                var original = source != null ? source.Find("Tele Points") : null;
                var alert = source != null ? source.Find("Below Range") : null;
                if (original == null || alert == null) throw new InvalidOperationException("Missing Clover_19 markers");
                var arena = ChallengeDancerSpec.Resolve(spawn, bounds.min.x, bounds.max.x);
                float width = arena.Span;
                float x = arena.Centre(spawn.X);
                float y = Floor(x, spawn.Y);
                layout.transform.position = new Vector3(x, y, 0);
                go.transform.SetParent(layout.transform, true);
                go.transform.position = layout.transform.position;
                var range = Instantiate(alert.gameObject, layout.transform);
                range.name = alert.name;
                range.transform.localPosition = new Vector3(0, -4f, 0);
                range.SetActive(true);

                var points = new GameObject("Tele Points").transform;
                points.SetParent(layout.transform, false);
                // No water or lilypad is required on a dry challenge floor.
                // Keep the original relative spacing and project onto terrain.
                var dry = original.Cast<Transform>().Where(t => t.name != "Telepoint Lilypad").ToArray();
                float min = dry.Min(t => t.localPosition.x), max = dry.Max(t => t.localPosition.x);
                var targets = new Transform[dry.Length];
                var offsets = new float[dry.Length];
                for (int i = 0; i < dry.Length; i++)
                {
                    var marker = dry[i];
                    offsets[i] = (Mathf.InverseLerp(min, max, marker.localPosition.x) - 0.5f) * width;
                    float px = x + offsets[i];
                    var point = targets[i] = new GameObject(marker.name).transform;
                    point.SetParent(points, false);
                    point.position = new Vector3(px, Floor(px, y), 0);
                }
                // A handful of positioning actions still move the unused prop.
                new GameObject("Lilypad Plat").transform.SetParent(layout.transform, false);
                var control = GetFsm(go.transform, "Control");
                Filter(control, "Init", a => a.GetType().Name != "WaitForHeroInPosition");
                Route(control, "Init", "Roar End");
                Filter(control, "Roar End", a => a.GetType().Name != "ApplyMusicCue" &&
                    a.GetType().Name != "TransitionToAudioSnapshot");
                // The original 10-unit exclusion can reject every point in a compact room.
                var tele = control.Fsm.GetState("Get Tele Point");
                OnEntering(tele, () =>
                {
                    var hero = HeroController.instance;
                    if (hero == null) return;
                    float next = arena.Centre(hero.transform.position.x);
                    if (Mathf.Abs(next - x) < 0.05f) return;
                    x = next;
                    for (int i = 0; i < targets.Length; i++)
                    {
                        float px = next + offsets[i];
                        targets[i].position = new Vector3(px, Floor(px, y), 0);
                    }
                });
                foreach (var test in tele.Actions.OfType<HutongGames.PlayMaker.Actions.FloatCompare>())
                    if (!test.float2.UseVariable) test.float2.Value = Mathf.Min(test.float2.Value, width * 0.25f);
                var placement = go.AddComponent<ChallengeStagPlacement>();
                placement.Left = arena.Left;
                placement.Right = arena.Right;
                placement.FloorAt = px => Floor(px, y);
                OnEntering(control.Fsm.GetState("Tele In 1"), () =>
                {
                    var point = control.FsmVariables.FindFsmGameObject("Tele Point")?.Value;
                    if (point != null) placement.AvoidHero(point.transform);
                    var d = go.GetComponent<CustomWaveSpawnDriver>();
                    if (d != null) d.SafeUntil = Time.time + 0.46f * spawn.EntranceTime;
                });
                var arrival = control.Fsm.GetState("Tele In 1");
                var anim = go.GetComponent<tk2dSpriteAnimator>();
                if (anim != null && spawn.EntranceTime > 1f)
                {
                    // Change the playback rate of this instance only. Shared clips
                    // and the animation speeds of later attacks are left intact.
                    OnEntering(arrival, () =>
                    {
                        if (anim.CurrentClip != null && anim.ClipFps > 0)
                            anim.ClipFps = anim.CurrentClip.fps / spawn.EntranceTime;
                    }, arrival.Actions.Length);
                }
                var casting = GetFsm(go.transform, "Cast Control");
                var cast = casting.FsmVariables;
                // The original room uses literal projectile heights (11..23)
                // even when the Cast Control variables have already been moved.
                foreach (var fsm in new[] { control, casting })
                foreach (var state in fsm.FsmStates)
                {
                    string name = state.Name;
                    if (!(name.StartsWith("P1 ") || name.StartsWith("P2 ") || name.StartsWith("Cluster ") ||
                        name == "Y Mid" || name == "Y Aim" || name == "Aim Choice")) continue;
                    if (!state.ActionsLoaded) state.LoadActions();
                    foreach (var action in state.Actions)
                    {
                        if (action == null) continue;
                        foreach (var field in action.GetType().GetFields())
                        {
                            if (field.FieldType != typeof(FsmFloat) || !(field.GetValue(action) is FsmFloat v) || v.UseVariable) continue;
                            float n = v.Value;
                            if (field.Name == "compareTo" && (n == 30 || n == 45))
                                v.Value = (arena.Left + arena.Right) / 2 + (n == 30 ? -1 : 1) * width * 0.26f;
                            else if ((field.Name == "y" || field.Name == "min" || field.Name == "max" || field.Name == "compareTo") &&
                                n >= 11 && n <= 23)
                                v.Value = y - 2.9f + 0.7f + (n - 11) * 0.82f;
                        }
                    }
                }
                cast.FindFsmFloat("Y Min").Value = y - 2.2f;
                cast.FindFsmFloat("Y Max").Value = y + 7.64f;
                var driver = go.AddComponent<CustomWaveSpawnDriver>();
                driver.Spawn = spawn.Clone();
                driver.StagLayout = layout;
                return go;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Cannot prepare white Cloverstag: {ex}");
                Destroy(layout);
                if (go.transform.parent != layout.transform) Destroy(go);
                return null;
            }

            float Floor(float at, float fallback)
            {
                foreach (var hit in Physics2D.RaycastAll(new Vector2(at, fallback + 1.5f), Vector2.down, bounds.size.y + 8f, 1 << 8))
                    if (hit.collider != null && !hit.collider.isTrigger && hit.normal.y > 0.5f)
                        return hit.point.y + 2.9f;
                return fallback;
            }
        }
    }
}
