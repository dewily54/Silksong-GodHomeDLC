// SPDX-License-Identifier: MPL-2.0
using System;
using System.Reflection;
using HutongGames.PlayMaker;
using UnityEngine;
using static SilkSongGodHome.Challenge.ChallengeDancerEncounter;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeEnemyVault
    {
        private GameObject PrepareQueen(GameObject go, Transform source, ChallengeEnemySpawn spawn, Bounds bounds)
        {
            var layout = new GameObject("Boss Scene");
            layout.SetActive(false);
            layout.transform.SetParent(go.transform.parent, false);
            try
            {
                var arena = ChallengeDancerSpec.Resolve(spawn, bounds.min.x, bounds.max.x);
                float mid = (arena.Left + arena.Right) / 2;
                float x = Mathf.Clamp(spawn.X, arena.Left + 2, arena.Right - 2);
                float land = spawn.Y;
                // Reuse the local terrain at each attack position on uneven floors.
                foreach (var hit in Physics2D.RaycastAll(new Vector2(x, spawn.Y + 1.5f), Vector2.down, bounds.size.y + 8, 1 << 8))
                {
                    if (hit.collider == null || hit.collider.isTrigger || hit.normal.y < 0.5f) continue;
                    land = hit.point.y + 2.23f;
                    break;
                }

                // The memory scene's controller mixes local X (59.5) and world X
                // (148.5). Keep its local origin and remap the world-space checks.
                layout.transform.position = new Vector3(mid - 59.5f, 0, 0);
                go.transform.SetParent(layout.transform, true);
                go.transform.position = new Vector3(x, land + 3, 0);
                var limit = go.GetComponent<ConstrainPosition>() ?? go.AddComponent<ConstrainPosition>();
                if (limit != null)
                {
                    limit.localSpace = false;
                    limit.xMin = arena.Left + 0.8f;
                    limit.xMax = arena.Right - 0.8f;
                    limit.yMin = land;
                    limit.yMax = land + 24;
                }
                float scale = arena.Span / 27.8f;
                foreach (string name in new[] { "Wall Range L", "Wall Range R", "Arena Centre",
                    "Wallslide Range", "Grind Spikes L", "Grind Spikes R" })
                {
                    var src = source.Find(name);
                    if (src == null) throw new InvalidOperationException(name);
                    var copy = Instantiate(src.gameObject, layout.transform);
                    copy.name = name;
                    var pos = src.localPosition;
                    pos.y += land - 21.13f;
                    pos.x = 59.5f + (pos.x - 59.5f) * scale;
                    copy.transform.localPosition = pos;
                    if (name.StartsWith("Grind", StringComparison.Ordinal))
                    {
                        var size = src.localScale;
                        size.x *= scale;
                        copy.transform.localScale = size;
                    }
                }
                var control = GetFsm(go.transform, "Control");
                var effects = go.GetComponent<EnemyDeathEffects>();
                if (effects != null)
                {
                    effects.doNotSpawnCorpse = true;
                    effects.setPlayerDataBool = "";
                }
                control.FsmVariables.FindFsmFloat("Land Y").Value = land;
                OnEntering(control.Fsm.GetState("Spear Slam"), () =>
                {
                    var pos = go.transform.position;
                    pos.y = control.FsmVariables.FindFsmFloat("Land Y").Value;
                    go.transform.position = pos;
                    var rb = go.GetComponent<Rigidbody2D>();
                    if (rb != null) { rb.position = pos; rb.linearVelocity = Vector2.zero; }
                });
                Filter(control, "Init", a => !(a is HutongGames.PlayMaker.Actions.FindNamedChild child) ||
                    (!string.IsNullOrEmpty(child.storeResult.Name) && layout.transform.Find(child.storeResult.Name) != null));
                Route(control, "Init", "Entry Fall");
                Route(control, "Entry Land", "Start Idle");
                foreach (string name in new[] { "P2 Roar", "P3 Roar" })
                    Filter(control, name, a => a.GetType().Name != "StartRoarEmitter");
                foreach (var f in go.GetComponents<PlayMakerFSM>())
                    if (f.FsmName == "Music Start") f.enabled = false;
                foreach (string name in new[] { "Spin Aim", "Start Idle", "Air Throw Facing", "Air Sickles",
                    "Air Sickles 2", "Spear Slam", "Wall Dive" })
                {
                    var state = control.Fsm.GetState(name);
                    if (state == null) continue;
                    if (!state.ActionsLoaded) state.LoadActions();
                    foreach (var action in state.Actions)
                    {
                        if (action == null) continue;
                        foreach (var field in action.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                        {
                            if (field.FieldType != typeof(FsmFloat) || !(field.GetValue(action) is FsmFloat v) || v.UseVariable) continue;
                            float n = v.Value;
                            if (name == "Spin Aim" && (n == 143 || n == 154)) v.Value = mid + (n - 148.5f) * scale;
                            else if ((name == "Start Idle" || name == "Air Throw Facing") && (n == 51 || n == 52 || n == 68))
                                v.Value = 59.5f + (n - 59.5f) * scale;
                            else if (n == 25.8f || n == 18.9f || n == 21.4f) v.Value = land + n - 21.13f;
                        }
                    }
                }
                var wall = go.AddComponent<ChallengeQueenWall>();
                wall.Control = control;
                wall.FloorY = land;
                wall.Limit = limit;
                wall.Left = layout.transform.Find("Grind Spikes L").gameObject;
                wall.Right = layout.transform.Find("Grind Spikes R").gameObject;
                wall.Body = go.GetComponent<Rigidbody2D>();
                wall.Landing = control.FsmVariables.FindFsmFloat("Land Y");
                // On the original map a trigger on the grinder contacts each
                // spike. Remapped widths can leave gaps between physics steps.
                OnEntering(control.Fsm.GetState("Dash Grind"), wall.StartGrind);
                var driver = go.AddComponent<CustomWaveSpawnDriver>();
                driver.Spawn = spawn.Clone();
                driver.StagLayout = layout;
                return go;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Cannot prepare Karmelita: {ex}");
                if (go.transform.parent != layout.transform) Destroy(go);
                Destroy(layout);
                return null;
            }
        }
    }

    public sealed class ChallengeQueenWall : MonoBehaviour
    {
        internal PlayMakerFSM Control;
        internal ConstrainPosition Limit;
        internal float FloorY;
        internal GameObject Left, Right;
        internal Rigidbody2D Body;
        internal FsmFloat Landing;
        private PlayMakerFSM[] _spikes;
        private float _lastX, _sampleX = float.NegativeInfinity;

        internal void StartGrind()
        {
            var group = Control.FsmVariables.FindFsmGameObject("Grind Spikes Crt")?.Value;
            if (group != Left && group != Right)
                group = transform.position.x > (Limit.xMin + Limit.xMax) * 0.5f ? Left : Right;
            group.SetActive(true);
            _spikes = group.GetComponentsInChildren<PlayMakerFSM>(true);
            _lastX = transform.position.x;
        }

        private void LateUpdate()
        {
            if (Control == null || Limit == null || Body == null || !Control.isActiveAndEnabled) return;
            string phase = Control.ActiveStateName;
            var p = transform.position;
            if (Mathf.Abs(_sampleX - p.x) > 0.25f)
            {
                _sampleX = p.x;
                foreach (var hit in Physics2D.RaycastAll(new Vector2(p.x, FloorY + 0.3f), Vector2.down, 4f, 1 << 8))
                {
                    if (hit.collider == null || hit.collider.isTrigger || hit.normal.y < 0.6f) continue;
                    Landing.Value = hit.point.y + 2.23f;
                    break;
                }
            }
            float ground = Limit.yMin = Landing.Value;
            if (p.y < ground)
            {
                p.y = ground;
                transform.position = p;
                Body.position = p;
            }
            if (phase == "Dash Grind" && _spikes != null)
            {
                foreach (var spike in _spikes)
                {
                    if (spike == null || !spike.isActiveAndEnabled || spike.ActiveStateName != "Idle" ||
                        spike.transform.parent != Left.transform && spike.transform.parent != Right.transform) continue;
                    float x = spike.transform.position.x;
                    if (x >= Mathf.Min(p.x, _lastX) - 0.65f && x <= Mathf.Max(p.x, _lastX) + 0.65f)
                        spike.SendEvent("ENTER");
                }
                _lastX = p.x;
            }
            if ((phase == "Spin Attack" || phase == "Entry Fall" || phase == "Throw Fall" ||
                 phase == "Stun Air" || phase == "Spin Recoil" || phase == "Wall Dive") &&
                p.y <= ground + 0.08f && Body.linearVelocity.y <= 0)
            {
                Body.position = new Vector2(p.x, ground);
                Body.linearVelocity = Vector2.zero;
                Control.SendEvent("LAND");
                return;
            }
            if (phase != "Jump Back" && phase != "Dash Grind") return;
            float dx = Body.linearVelocity.x;
            if ((dx < 0 && transform.position.x <= Limit.xMin + 0.12f) ||
                (dx > 0 && transform.position.x >= Limit.xMax - 0.12f))
                Control.SendEvent("WALL");
        }
    }
}
