// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    // Scoped to the spawned clone. Never change the campaign's blackThreadWorld flag.
    public sealed class ChallengeVoid : MonoBehaviour
    {
        private static readonly System.Reflection.FieldInfo Chosen = AccessTools.Field(typeof(BlackThreadState), "chosenAttack");
        private static readonly System.Reflection.FieldInfo Pool = AccessTools.Field(typeof(BlackThreadState), "spawnedAttackObjs");
        private static readonly System.Reflection.FieldInfo Singer = AccessTools.Field(typeof(BlackThreadState), "singFsm");
        private static readonly System.Reflection.FieldInfo Threaded = AccessTools.Field(typeof(BlackThreadState), "isThreaded");
        private static readonly System.Reflection.FieldInfo World = AccessTools.Field(typeof(BlackThreadState), "isBlackThreadWorld");
        private static readonly System.Reflection.MethodInfo Effects = AccessTools.Method(typeof(BlackThreadState), "PreSpawnBlackThreadEffects");
        private static readonly System.Reflection.MethodInfo Setup = AccessTools.Method(typeof(BlackThreadState), "FirstThreadedSetUp");

        private static bool Prepare(BlackThreadState state)
        {
            if (!state.isActiveAndEnabled) return false;
            state.OnStart();
            if (!state.enabled || !(Singer.GetValue(state) is PlayMakerFSM singer) ||
                singer == null || !singer.isActiveAndEnabled) return false;
            state.ChooseAttack(false);
            var attack = Chosen.GetValue(state) as BlackThreadAttack;
            if (attack == null || attack.Prefab == null) return false;
            // OnStart returns early outside the Black Thread world. DoAttack only
            // activates entries already present in this per-enemy dictionary.
            var pool = (Dictionary<BlackThreadAttack, GameObject>)Pool.GetValue(state);
            if (!pool.TryGetValue(attack, out var obj) || obj == null)
            {
                obj = Instantiate(attack.Prefab, state.transform);
                obj.SetActive(false);
                obj.transform.localPosition = Vector3.zero;
                pool[attack] = obj;
            }
            World.SetValue(state, true);
            Threaded.SetValue(state, true);
            Effects.Invoke(state, null);
            Setup.Invoke(state, null);
            if (!state.IsVisiblyThreaded) state.BecomeThreadedNoSing();
            else AccessTools.Method(typeof(BlackThreadState), "StartAttackTest").Invoke(state, null);
            return true;
        }

        private IEnumerator Start()
        {
            yield return null;
            // The Bellbearer paints its body black in Fly In Ready / FG and
            // restores white in Activate. Never cache its silhouette as Void's
            // initial color. A custom landing can bypass Activate entirely.
            bool bellbearer = GetComponent<CustomWaveSpawnDriver>()?.Spawn?.JournalId == ChallengeEnemySources.Bellbearer;
            if (bellbearer)
            {
                var control = PlayMakerFSM.FindFsmOnGameObject(gameObject, "Control");
                var bodySprite = GetComponent<tk2dSprite>() ?? GetComponentInChildren<tk2dSprite>(true);
                for (float waited = 0; waited < 5f; waited += Time.deltaTime)
                {
                    var current = control != null ? control.ActiveStateName : null;
                    if ((control == null || !string.IsNullOrEmpty(current)) && current != "FG" && current != "Sleep" && current != "Wake 2" && current != "Wake End 2" &&
                        !ChallengeEnemyVault.IsEntranceInProgressState(current) &&
                        (bodySprite == null || bodySprite.color.maxColorComponent > 0.1f)) break;
                    yield return null;
                }
                var health = GetComponent<HealthManager>();
                if (ChallengeRoomRunner.Instance?.IsPlaying != true || (health != null && (health.isDead || health.hp <= 0)))
                    yield break;
                if (bodySprite != null && bodySprite.color.maxColorComponent <= 0.1f)
                    bodySprite.color = Color.white;
            }
            bool ready = false;
            foreach (var state in GetComponentsInChildren<BlackThreadState>(false))
            {
                try
                {
                    if (bellbearer) state.enabled = true;
                    ready |= Prepare(state);
                }
                catch (Exception ex) { GodhomePlugin.Log.LogWarning($"Void setup failed on {name}: {ex.GetBaseException().Message}"); }
            }
            if (ready) yield break;

            // Some journal entries have no BlackThreadState or singing FSM.
            // Use one game-provided attack, retaining its range and lifetime.
            var hm = GetComponent<HealthManager>() ?? GetComponentInChildren<HealthManager>(true);
            var attacks = GlobalSettings.Effects.BlackThreadAttacksDefault;
            if (hm == null || attacks == null || attacks.Length == 0) yield break;
            GameObject effect = null;
            BlackThreadAttack selected = null;
            var body = hm.GetComponent<Collider2D>();
            var sprite = hm.GetComponent<MeshRenderer>();
            yield return new WaitForSeconds(3f);
            while (hm != null && !hm.isDead && hm.hp > 0 && ChallengeRoomRunner.Instance?.IsPlaying == true)
            {
                yield return new WaitForSeconds(0.5f);
                var hero = HeroController.instance;
                if (hero == null || hero.cState == null || hero.cState.dead || hero.cState.transitioning ||
                    hm == null || hm.isDead || hm.hp <= 0 || !hm.isActiveAndEnabled ||
                    (body != null && !body.enabled) || (sprite != null && (!sprite.enabled || !sprite.isVisible)) ||
                    (effect != null && effect.activeSelf)) continue;
                var origin = body != null ? body.bounds.center : hm.transform.position;
                var target = hero.transform.position;
                if (Physics2D.Linecast(origin, target, 1 << 8).collider != null) continue;
                int first = UnityEngine.Random.Range(0, attacks.Length);
                for (int i = 0; i < attacks.Length; i++)
                {
                    var attack = attacks[(first + i) % attacks.Length];
                    if (attack == null || attack.Prefab == null || !attack.IsInRange(origin, target)) continue;
                    // Give actors without a native singing animation a visible wind-up.
                    var cue = GlobalSettings.Effects.BlackThreadEnemyStartEffect;
                    if (cue != null) Destroy(Instantiate(cue, origin, Quaternion.identity), 2.5f);
                    yield return new WaitForSeconds(0.55f);
                    if (hm == null || hm.isDead || hm.hp <= 0 || hero == null ||
                        ChallengeRoomRunner.Instance?.IsPlaying != true) yield break;
                    if (!hm.isActiveAndEnabled || hero.cState == null || hero.cState.dead ||
                        hero.cState.transitioning || (body != null && !body.enabled) ||
                        (sprite != null && (!sprite.enabled || !sprite.isVisible))) break;
                    origin = body != null ? body.bounds.center : hm.transform.position;
                    target = hero.transform.position;
                    if (!attack.IsInRange(origin, target) ||
                        Physics2D.Linecast(origin, target, 1 << 8).collider != null) break;
                    if (effect == null || attack != selected)
                    {
                        if (effect != null) Destroy(effect);
                        selected = attack;
                        effect = Instantiate(attack.Prefab, hm.transform);
                        effect.SetActive(false);
                    }
                    effect.transform.position = origin;
                    var scale = attack.Prefab.transform.localScale;
                    scale.x = Mathf.Abs(scale.x);
                    if ((target.x < origin.x) != (hm.transform.lossyScale.x < 0)) scale.x *= -1;
                    effect.transform.localScale = scale;
                    if (attack.CounterRotate) effect.transform.rotation = Quaternion.identity;
                    effect.SetActive(true);
                    yield return new WaitForSeconds(attack.Duration + 4f);
                    break;
                }
            }
        }
    }
}
