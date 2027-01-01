// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using HutongGames.PlayMaker;
using SilkSongGodHome.Data;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeEnemyVault
    {
        // Instantiate the common ancestor once so Unity remaps Partner,
        // Current Pos, the dive paths and the two FSMs to the same instance.
        private bool HarvestDancers(string scene, GameObject[] roots)
        {
            string id = scene == "Clover_10" ? ChallengeDancerSpec.Clover :
                scene == "Cog_Dancers_boss" ? ChallengeDancerSpec.Cogwork : null;
            if (id == null || ChallengeEnemySources.Unsupported(id) || HasTemplate(id)) return false;
            var source = roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(t => t.name == "Dancer Control" && t.Find("Dancer A") != null && t.Find("Dancer B") != null);
            if (source == null) return false;
            var copy = CloneTemplate(source.gameObject, id);
            if (copy == null) return false;
            copy.name = "Dancer Control";
            var a = copy.transform.Find("Dancer A");
            var b = copy.transform.Find("Dancer B");
            if (a.GetComponent<HealthManager>() == null || b.GetComponent<HealthManager>() == null ||
                copy.transform.Find("Centre") == null || copy.transform.Find("Pos12") == null)
            {
                Destroy(copy);
                return false;
            }
            _templates[id] = new HarvestedEnemyTemplate
            {
                JournalId = id, DisplayName = FindJournalEntry(id)?.DisplayName ?? id, DonorScene = scene,
                SourceObjectName = "Dancer Control", EncounterRoot = copy, PrefabClone = a.gameObject,
                OriginalWorldScale = a.lossyScale, BaseHp = a.GetComponent<HealthManager>().hp, QualityRank = int.MaxValue
            };
            return true;
        }

        private GameObject PrepareDancers(HarvestedEnemyTemplate template, BattleWave wave,
            ChallengeEnemySpawn spawn, BossDifficulty difficulty, Bounds bounds)
        {
            if (template.EncounterRoot == null) return null;
            var root = Instantiate(template.EncounterRoot, wave.transform);
            try
            {
                root.name = "Dancer Control";
                foreach (string child in new[] { "Dancer A", "Dancer B" })
                {
                    var actor = root.transform.Find(child).gameObject;
                    var hm = actor.GetComponent<HealthManager>();
                    HmBattleSceneField?.SetValue(hm, null);
                    hm.isDead = false;
                    hm.ignorePersistence = true;
                    hm.ClearItemDropsBattleScene();
                    var death = actor.GetComponent<EnemyDeathEffects>();
                    if (death != null)
                    {
                        EdeDoNotSetHasKilledField?.SetValue(death, true);
                        if (string.Equals(spawn.JournalId, ChallengeDancerSpec.Clover, StringComparison.OrdinalIgnoreCase))
                        {
                            death.doNotSpawnCorpse = true;
                            death.setPlayerDataBool = "";
                        }
                        death.SetupBattleScene();
                    }
                    ApplyVoidSettingBeforeActivate(actor, spawn.IsVoid);
                    actor.SetActive(true);
                }
                float scale = difficulty == BossDifficulty.Radiant ? GodhomePlugin.RadiantHpMultiplier.Value :
                    difficulty == BossDifficulty.Ascended ? GodhomePlugin.AscendedHpMultiplier.Value : 1f;
                PrepareArenaTraits(root, spawn);
                var driver = root.AddComponent<CustomWaveSpawnDriver>();
                driver.Spawn = spawn.Clone();
                driver.ArenaBounds = bounds;
                driver.Encounter = root.AddComponent<ChallengeDancerEncounter>();
                driver.Encounter.Configure(driver.Spawn, bounds, Mathf.Max(1, scale) * Mathf.Clamp(spawn.HpMultiplier, 0.25f, 10f));
                return root;
            }
            catch (Exception ex)
            {
                Destroy(root);
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Cannot prepare {spawn.JournalId}: {ex}");
                return null;
            }
        }
    }

    public sealed class ChallengeDancerEncounter : MonoBehaviour
    {
        private PlayMakerFSM _control, _beat, _a, _b;
        private bool _clover, _started, _isVoid;
        private string _state;
        private float _unchanged;
        private float _bottom;
        private ChallengeDancerSpec.Arena _arena;
        private Transform[] _markers;
        private float _centre, _targetCentre;
        public bool Complete { get; private set; }

        internal static PlayMakerFSM GetFsm(Transform t, string name)
        {
            var fsm = t.GetComponents<PlayMakerFSM>().First(f => f.FsmName == name);
            if (!fsm.Fsm.Initialized) fsm.Fsm.InitData();
            fsm.enabled = true;
            return fsm;
        }

        internal static void Filter(PlayMakerFSM fsm, string name, Func<FsmStateAction, bool> keep)
        {
            var state = fsm.Fsm.GetState(name);
            if (state == null) return;
            if (!state.ActionsLoaded) state.LoadActions();
            state.Actions = state.Actions.Where(a => a != null && keep(a)).ToArray();
        }

        internal static void Route(PlayMakerFSM fsm, string source, string destination)
        {
            var target = fsm.Fsm.GetState(destination) ?? throw new InvalidOperationException(destination);
            var tr = fsm.Fsm.GetState(source).Transitions.First(t => t.EventName == "FINISHED");
            tr.ToState = destination;
            tr.ToFsmState = target;
        }

        // A register broadcast would also advance other copies of this encounter.
        private sealed class BeforeState : FsmStateAction
        {
            public Action Refresh;
            public override void OnEnter() { Refresh(); Finish(); }
        }

        internal static void OnEntering(FsmState state, Action refresh, int index = 0)
        {
            if (!state.ActionsLoaded) state.LoadActions();
            var hook = new BeforeState { Refresh = refresh };
            hook.Init(state);
            var actions = state.Actions.ToList();
            actions.Insert(index, hook);
            state.Actions = actions.ToArray();
        }

        private void TrackHero()
        {
            var hero = HeroController.instance;
            if (!_started || Complete || hero == null) return;
            _targetCentre = _arena.Centre(hero.transform.position.x);
        }

        private void SlideFormation()
        {
            // Bow and Catch read live positions. Do not jump their anchors
            // to a new target, or move them while a partner is joining.
            if (_state != null && _state.StartsWith("Combo", StringComparison.Ordinal)) return;
            if (InFlight(_a) || InFlight(_b)) return;
            float next = Mathf.MoveTowards(_centre, _targetCentre, Mathf.Min(0.1f, 5f * Time.deltaTime));
            if (Mathf.Abs(next - _centre) < 0.01f) return;
            // Leave hitboxes, visual effects and the live actors in world space.
            foreach (var marker in _markers)
                if (marker != null) marker.position += Vector3.right * (next - _centre);
            _centre = next;
            SetCentre(_a);
            SetCentre(_b);
            static bool InFlight(PlayMakerFSM actor)
            {
                if (actor == null || !actor.isActiveAndEnabled) return false;
                return actor.ActiveStateName is "Stomp" or "Drop Dash" or "Jump v2" or "Dash v2" or
                    "To Middle" or "Join" or "Catch" or "Clover Tornado";
            }
            void SetCentre(PlayMakerFSM actor)
            {
                if (actor == null) return;
                var value = actor.FsmVariables.FindFsmFloat("Centre X");
                if (value != null) value.Value = next;
            }
        }

        private sealed class PairBeat : FsmStateAction
        {
            public PlayMakerFSM A, B;
            public override void OnEnter()
            {
                if (A != null && A.isActiveAndEnabled) A.SendEvent("BEAT");
                if (B != null && B.isActiveAndEnabled) B.SendEvent("BEAT");
                Finish();
            }
        }

        internal void Configure(ChallengeEnemySpawn spawn, Bounds bounds, float healthScale)
        {
            _clover = spawn.JournalId.Equals(ChallengeDancerSpec.Clover, StringComparison.OrdinalIgnoreCase);
            _isVoid = spawn.IsVoid;
            var a = transform.Find("Dancer A");
            var b = transform.Find("Dancer B");
            _arena = ChallengeDancerSpec.Resolve(spawn, bounds.min.x, bounds.max.x);
            float width = _arena.Span;
            float x = _targetCentre = _centre = _arena.Centre(spawn.X);
            // The transform is near the top of the dancer. Measure both
            // colliders before activation (Collider2D.bounds is empty here).
            float clearance = 0f;
            foreach (var actor in new[] { a, b })
            {
                var box = actor.GetComponent<BoxCollider2D>();
                if (box != null)
                    clearance = Mathf.Max(clearance, (box.size.y * 0.5f - box.offset.y) * Mathf.Abs(actor.lossyScale.y));
            }
            if (clearance <= 0) clearance = 3.18f;
            float bottom = spawn.Y;
            float travel = _arena.Right - _arena.Left;
            int samples = Mathf.Clamp(Mathf.CeilToInt(travel / 2), 8, 64);
            for (int i = 0; i <= samples; i++)
            {
                var from = new Vector2(_arena.Left + travel * i / samples, spawn.Y + 1.5f);
                foreach (var hit in Physics2D.RaycastAll(from, Vector2.down, bounds.size.y + 10, 1 << 8))
                {
                    if (hit.collider == null || hit.collider.isTrigger || hit.normal.y < 0.5f) continue;
                    bottom = Mathf.Max(bottom, hit.point.y + clearance + 0.08f);
                    break;
                }
            }
            _bottom = bottom;

            var origin = transform.Find("Pos10").localPosition;
            transform.position = new Vector3(x - origin.x, bottom - origin.y, 0);
            // Adjust marker positions, never actor, hitbox or projectile scales.
            foreach (Transform t in transform)
            {
                if (t.name == "Dive Patterns")
                {
                    foreach (Transform set in t)
                        foreach (Transform pattern in set)
                            foreach (Transform point in pattern) FitX(point);
                }
                else FitX(t);
            }
            void FitX(Transform marker)
            {
                var p = marker.position;
                p.x = x + (p.x - x) * width / 19f;
                marker.position = p;
            }

            foreach (var f in GetComponents<PlayMakerFSM>())
                if (f.FsmName != "Control" && f.FsmName != "Beat Control") f.enabled = false;
            _control = GetFsm(transform, "Control");
            _beat = GetFsm(transform, "Beat Control");
            _a = GetFsm(a, "Control");
            _b = GetFsm(b, "Control");
            PrepareActor(_a, b.gameObject, bottom);
            PrepareActor(_b, a.gameObject, bottom);
            _markers = transform.Cast<Transform>().Where(t => t.name.StartsWith("Pos", StringComparison.Ordinal) ||
                t.name == "Centre" || t.name == "Dive Patterns" || t.name == "Join Glow" || t.name == "Join Ring").ToArray();

            for (int i = 1; i <= 4; i++)
            {
                var hp = _control.FsmVariables.FindFsmInt($"Phase {i} HP");
                if (hp != null && hp.Value > 0) hp.Value = Mathf.Max(1, Mathf.RoundToInt(hp.Value * healthScale));
            }

            // Keep the sequence and combat actions, bypass campaign gates,
            // camera lock, music changes, memory flags and the pendulum.
            Filter(_control, "Init", action =>
            {
                if (action is HutongGames.PlayMaker.Actions.FindNamedChild find)
                    return !string.IsNullOrEmpty(find.storeResult.Name) && transform.Find(find.storeResult.Name) != null;
                return action.GetType().Name != "GetGuidReferenceHolderGameObject" && action.GetType().Name != "GetParent";
            });
            Route(_control, "Deactivate Positions", "Beat Start");
            Filter(_control, "Beat Start", action => action.GetType().Name != "WaitBool");
            Filter(_control, "Dancers Stunned", action => action.GetType().Name != "SetFsmBool" &&
                action.GetType().Name != "SendEventToRegister" && action.GetType().Name != "SendEventByName");
            foreach (string phase in new[] { "Start Phase 1", "Start Phase 2", "Start Phase 3", "Start Phase 4" })
                Filter(_control, phase, action => action.GetType().Name != "SendEventByName");
            foreach (string phase in new[] { "Windup 2", "Windup 3", "Windup 4" })
                Filter(_control, phase, action => !(action is HutongGames.PlayMaker.Actions.SendEventByName send) ||
                    send.eventTarget?.gameObject?.GameObject?.Name != "pendulum_pivot");
            foreach (string phase in new[] { "Set Phase 2", "Set Phase 3", "Set Final Phase" })
                Filter(_control, phase, action => !(action is HutongGames.PlayMaker.Actions.SetFsmFloat f) ||
                    f.gameObject?.GameObject?.Name != "pendulum_pivot");
            foreach (string state in new[] { "Music", "Dancer Death", "Final Kill" })
                Filter(_control, state, action => action.GetType().Name != "ApplyMusicCue" &&
                    action.GetType().Name != "TransitionToAudioSnapshot");
            Filter(_control, "End", _ => false);
            if (_clover)
            {
                // The terminal DIE event creates a story corpse and starts
                // the memory exit before the runner can observe this state.
                Filter(_control, "Dancer Death", _ => false);
            }
            Filter(_beat, "Beat", action => action.GetType().Name != "SendEventToRegisterV2");
            var pulse = _beat.Fsm.GetState("Beat");
            var beat = new PairBeat { A = _a, B = _b };
            beat.Init(pulse);
            pulse.Actions = pulse.Actions.Concat(new FsmStateAction[] { beat }).ToArray();
        }

        private void PrepareActor(PlayMakerFSM actor, GameObject partner, float bottom)
        {
            var variables = actor.FsmVariables;
            variables.FindFsmGameObject("Partner").Value = partner;
            variables.FindFsmBool("Clover Fight").Value = _clover;
            variables.FindFsmFloat("Bot Y").Value = bottom;
            variables.FindFsmFloat("Ground Y").Value = bottom + 0.09f;
            variables.FindFsmFloat("Dash Ground Y").Value = bottom + 2.8f;
            // Compare the actual target in world space. The native aim check
            // also reads the original room's coordinates when choosing a dive.
            if (!_clover)
            {
                var next = variables.FindFsmGameObject("Next Pos");
                var stomp = variables.FindFsmBool("Stomping");
                var dash = variables.FindFsmBool("Dashing");
                var drop = variables.FindFsmBool("Drop Dashing");
                OnEntering(actor.Fsm.GetState("Move Type"), () =>
                {
                    if (next?.Value == null || stomp == null || dash == null || drop == null) return;
                    Vector3 target = next.Value.transform.position;
                    Vector3 from = actor.transform.position;
                    if (Mathf.Abs(target.y - bottom) > 0.2f || from.y - target.y < 2f) return;
                    stomp.Value = Mathf.Abs(target.x - from.x) <= 0.25f;
                    drop.Value = !stomp.Value;
                    dash.Value = false;
                });
            }
            if (_clover)
            {
                Filter(actor, "Death Stagger", _ => false);
                Filter(actor, "Green Prince Death", _ => false);
            }
            // Bow used to snap back to a marker which moved during the dash.
            Filter(actor, "Bow", action => action.GetType().Name != "SetPositionToObject");
            foreach (string name in new[] { "Do Roar", "Clover Roar", "C Roar" })
                Filter(actor, name, action => action.GetType().Name != "StartRoarEmitter" &&
                    action.GetType().Name != "DisplayBossTitle");
        }

        internal void Begin()
        {
            _started = true;
            gameObject.SetActive(true);
            if (_isVoid)
                ChallengeEnemyVault.Instance?.ApplyVoidVfxIfEnabled(gameObject, transform.Find("Centre").position, true);
        }

        private void LateUpdate()
        {
            if (!_started || Complete) return;
            SlideFormation();
            KeepAboveFloor(_a);
            KeepAboveFloor(_b);
        }

        private void KeepAboveFloor(PlayMakerFSM actor)
        {
            if (actor == null || !actor.isActiveAndEnabled) return;
            var pos = actor.transform.position;
            if (pos.y >= _bottom || pos.y < _bottom - 12f) return;
            // Keep intentional offscreen teleports intact and allow Stun Fall
            // to cross its LAND threshold before correcting the visible pose.
            var renderer = actor.GetComponent<Renderer>();
            if (renderer == null || !renderer.enabled) return;
            pos.y = _bottom;
            actor.transform.position = pos;
        }

        private void Update()
        {
            if (!_started || Complete) return;
            var state = _control != null ? _control.ActiveStateName : "";
            if (ChallengeDancerSpec.Finished(_clover, state))
            {
                Complete = true;
                if (_clover)
                {
                    var center = transform.Find("Centre");
                    ChallengeCurtain.Instance?.Defeat(center != null ? center.position : transform.position);
                }
                if (_clover) gameObject.SetActive(false);
                Destroy(gameObject, _clover ? 0f : 0.85f);
                return;
            }
            if (_state != state)
            {
                _state = state;
                _unchanged = 0;
                if (state.StartsWith("Sequence ", StringComparison.Ordinal) ||
                    state.StartsWith("Dive Pattern", StringComparison.Ordinal) || state == "Combo Look")
                    TrackHero();
            }
            _unchanged += Time.deltaTime;
            if (state == "Dormant" && _unchanged > 0.2f)
            {
                _a.gameObject.SetActive(true);
                _b.gameObject.SetActive(true);
                _control.Fsm.SetState("Beat Start");
            }
            if (_unchanged < 15f) return;
            GodhomePlugin.Log.LogWarning($"[ChallengeForge] Dance stalled at '{state}' ({_a?.ActiveStateName}, {_b?.ActiveStateName}).");
            var run = ChallengeRoomRunner.Instance;
            if (run == null || !run.IsPlaying) return;
            if (run.IsTestPlay) run.StopTestAndReturnToEditor();
            else Core.GodhomeManager.Instance?.AbortToHub("Dancer encounter could not continue");
        }
    }
}
