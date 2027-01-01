// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using System.Linq;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeEnemyVault
    {
        private static void PrepareArenaTraits(GameObject go, ChallengeEnemySpawn spawn)
        {
            foreach (var effects in go.GetComponentsInChildren<EnemyDeathEffects>(true))
            {
                bool pooled = effects.IsCorpseRecyclable;
                effects.CorpseEmitted += corpse =>
                {
                    if (corpse == null || ChallengeRoomRunner.Instance?.IsPlaying != true) return;
                    var lease = corpse.GetComponent<ChallengeRemains>() ?? corpse.AddComponent<ChallengeRemains>();
                    lease.Arm(pooled);
                    foreach (var piece in corpse.GetComponentsInChildren<CorpseBitEnd>(true))
                        if (piece.gameObject != corpse) ChallengeRemains.TrackPiece(piece.gameObject);
                };
            }

            // The Slab's prisoners are stored as black silhouettes until their room wakes them.
            if (!spawn.IsVoid && (spawn.JournalId == "Slab Prisoner Fly New" ||
                spawn.JournalId == "Slab Prisoner Leaper New"))
            {
                foreach (var sprite in go.GetComponentsInChildren<tk2dSprite>(true))
                {
                    var c = sprite.color;
                    if (c.maxColorComponent < 0.05f) sprite.color = new Color(1, 1, 1, c.a);
                }
            }

            if (spawn.JournalId == "Dustroach")
            {
                // Its grab runs a separate victim FSM which can outlive the cloned
                // attacker. Leave ordinary leaps and contact damage intact.
                foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (fsm.FsmName == "Detect Grab") fsm.enabled = false;
                    if (fsm.FsmName != "Control" || fsm.Fsm == null) continue;
                    if (!fsm.Fsm.Initialized) fsm.Fsm.InitData();
                    var cancel = fsm.Fsm.GetState("Grab Cancel");
                    if (cancel == null || fsm.Fsm.GlobalTransitions == null) continue;
                    foreach (var tr in fsm.Fsm.GlobalTransitions)
                    {
                        if (tr.EventName != "GRAB HERO" || tr.ToState != "Grab Start") continue;
                        tr.ToState = cancel.Name;
                        tr.ToFsmState = cancel;
                    }
                }
                return;
            }

            if (spawn.JournalId == "Song Knight") go.AddComponent<ChallengeKnightLanding>();
            if (spawn.JournalId == "Song Knight" || spawn.JournalId == "Lace")
            {
                foreach (var control in go.GetComponents<PlayMakerFSM>())
                {
                    if (control.FsmName != "Control" || control.Fsm == null) continue;
                    if (!control.Fsm.Initialized) control.Fsm.InitData();
                    var init = control.Fsm.GetState("Init");
                    if (init == null) continue;
                    if (spawn.JournalId == "Song Knight" && control.Fsm.GetState("Become Active") != null)
                    {
                        // The normal first meeting waits for Hornet to interact and
                        // writes encounter progress before the combat state.
                        foreach (var tr in init.Transitions)
                        {
                            if (tr.EventName != "ENCOUNTERED" && tr.EventName != "UNENCOUNTERED") continue;
                            tr.ToState = "Become Active";
                            tr.ToFsmState = control.Fsm.GetState("Become Active");
                        }
                        ChallengeDancerEncounter.Filter(control, "Battle Start",
                            a => a.GetType().Name != "SetPlayerDataBool" && a.GetType().Name != "DisplayBossTitle");
                    }
                    else if (spawn.JournalId == "Lace" && control.Fsm.GetState("Capture Hero") != null &&
                        control.Fsm.GetState("Start Battle") != null && init.Transitions.Any(t => t.EventName == "FINISHED"))
                    {
                        // Only the Deep Docks variant has the story capture branch.
                        ChallengeDancerEncounter.Route(control, "Init", "Start Battle");
                        ChallengeDancerEncounter.Filter(control, "Start Battle", a =>
                            a.GetType().Name != "TransitionToAudioSnapshot" && a.GetType().Name != "ApplyMusicCue" &&
                            a.GetType().Name != "DisplayBossTitle");
                    }
                }
                return;
            }

            if (spawn.JournalId == "Crawfather" || spawn.JournalId == "Slab Fly Broodmother")
            {
                var control = go.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Control");
                if (control == null || control.Fsm == null) return;
                if (!control.Fsm.Initialized) control.Fsm.InitData();
                // The original summons belong to the vanilla wave controller,
                // which is disabled for custom encounters. Keep ordinary attacks.
                if (spawn.JournalId == "Crawfather")
                {
                    Redirect(control, "Call?", "CALL", "Range Check");
                    ChallengeDancerEncounter.Filter(control, "Roar", a =>
                        a.GetType().Name != "FadeNestedFadeGroup" && a.GetType().Name != "TransitionToAudioSnapshot");
                }
                else
                {
                    foreach (string choice in new[] { "Choice", "Choice P2" })
                    {
                        Redirect(control, choice, "HATCH", "Set Spits");
                        ChallengeDancerEncounter.Filter(control, choice, a => a.GetType().Name != "GetChildCount");
                    }
                    ChallengeDancerEncounter.Filter(control, "Activate", a =>
                        a.GetType().Name != "ApplyMusicCue" && a.GetType().Name != "TransitionToAudioSnapshot");
                }
                return;
            }

            if (spawn.JournalId != "Slab Fly Large") return;
            foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
            {
                if (fsm.FsmName != "Control" || fsm.Fsm == null) continue;
                if (!fsm.Fsm.Initialized) fsm.Fsm.InitData();
                var stomp = fsm.Fsm.GetState("Stomp");
                if (stomp == null || fsm.Fsm.GetState("Catch Start") == null) continue;
                // A normal stomp still lands. Never enter the story capture sequence,
                // even if the native catch sensor fires in the same physics step.
                ChallengeDancerEncounter.Filter(fsm, "Stomp", a => a.GetType().Name != "Trigger2dEvent");
                stomp.Transitions = stomp.Transitions.Where(t => t.ToState != "Catch Start").ToArray();
                var sensor = go.transform.Find("Catch Collider");
                if (sensor != null)
                    foreach (var hit in sensor.GetComponentsInChildren<Collider2D>(true)) hit.enabled = false;
            }
        }

        // Only edit the clone's initial branch. A later dig, jump or teleport
        // is a combat action and must keep its original transitions.
        private static void SkipDuplicateEntrance(GameObject go, string id)
        {
            foreach (var control in go.GetComponents<PlayMakerFSM>())
            {
                var fsm = control.Fsm;
                if (fsm?.States == null) continue;
                var init = fsm.States.FirstOrDefault(s => s.Name == "Init");
                if (init?.Transitions == null || !init.Transitions.Any(t => IsArrival(t.ToState))) continue;
                if (!fsm.Initialized) fsm.InitData();
                init = fsm.GetState("Init");
                var direct = init.Transitions.FirstOrDefault(t => t.EventName == "FINISHED")?.ToState;
                if (id == "Bone Hunter" || id == "Bone Hunter Child") direct = "Activate";
                if (string.IsNullOrEmpty(direct) || IsArrival(direct) || fsm.GetState(direct) == null) continue;
                foreach (var link in init.Transitions)
                {
                    if (!IsArrival(link.ToState)) continue;
                    link.ToState = direct;
                    link.ToFsmState = fsm.GetState(direct);
                }
            }
        }

        private static bool IsArrival(string state) => state == "Ambush Ready" ||
            state == "Dig Ambush Ready" || state == "BG Tele Antic" ||
            state == "Fly In Ready" || state == "Fly In Pause" || state == "Fly In Instant" ||
            state == "Preacher Pray" || state == "Drop Pause" || state == "Jump In Ready";

        private static void Redirect(PlayMakerFSM control, string from, string signal, string to)
        {
            var source = control.Fsm.GetState(from);
            var dest = control.Fsm.GetState(to);
            if (source == null || dest == null) return;
            foreach (var link in source.Transitions)
            {
                if (link.EventName != signal) continue;
                link.ToState = to;
                link.ToFsmState = dest;
            }
        }

        // A native arrival controls its own animation. Give it a visible, harmless
        // lead-in before handing control to the original state machine.
        private static IEnumerator NativeLeadIn(CustomWaveSpawnDriver driver, float duration)
        {
            var go = driver.gameObject;
            var resume = SuspendForEntrance(go);
            var sprite = go.GetComponent<tk2dSprite>() ?? go.GetComponentInChildren<tk2dSprite>(true);
            var mr = sprite != null ? sprite.GetComponent<MeshRenderer>() : go.GetComponent<MeshRenderer>();
            bool visible = mr != null && mr.enabled;
            var color = sprite != null ? sprite.color : Color.white;
            var start = go.transform.position;
            go.SetActive(true);
            if (mr != null) mr.enabled = true;
            for (float t = 0; t < duration && go != null; t += Time.deltaTime)
            {
                if (sprite != null)
                    sprite.color = new Color(color.r, color.g, color.b, Mathf.Lerp(0.15f, color.a, t / duration));
                yield return null;
            }
            if (go == null) yield break;
            go.transform.position = start;
            if (sprite != null) sprite.color = color;
            if (mr != null) mr.enabled = visible && !driver.PreHideRootMr;
            var stag = go.GetComponent<ChallengeStagPlacement>();
            if (stag != null) stag.AvoidHero();
            resume();
        }
    }

    // Cancel the old countdown on pool return so it cannot delete a reused object.
    public sealed class ChallengeRemains : MonoBehaviour
    {
        private float _expires;
        private bool _pooled, _piece;
        internal static void TrackPiece(GameObject piece)
        {
            if (piece == null) return;
            var lease = piece.GetComponent<ChallengeRemains>() ?? piece.AddComponent<ChallengeRemains>();
            if (lease.enabled && lease._expires > Time.time) return;
            lease.Arm(false);
            lease._piece = true;
        }
        internal void Arm(bool pooled)
        {
            _expires = Time.time + 5f;
            _pooled = pooled;
            _piece = false;
            enabled = true;
        }
        private void OnDisable() => enabled = false;
        private void Update()
        {
            if (Time.time < _expires) return;
            enabled = false;
            // Keep reusable children intact when the parent is a pooled corpse.
            if (_piece && GetComponentInParent<Corpse>() != null) gameObject.SetActive(false);
            else if (_pooled) ObjectPool.Recycle(gameObject);
            else Destroy(gameObject);
        }
    }
}
