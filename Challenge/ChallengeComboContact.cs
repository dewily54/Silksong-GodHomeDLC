// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    // A single guard on the runner outlives pooled attacks and destroyed enemies.
    // Observe the native victim FSM rather than initializing or rewriting each
    // attacker's (often inactive) PlayMaker template when a wave starts.
    [DefaultExecutionOrder(1000)]
    public sealed class ChallengeComboContact : MonoBehaviour
    {
        private HeroController _hero;
        private Rigidbody2D _body;
        private PlayMakerFSM _wound;
        private HutongGames.PlayMaker.FsmGameObject _source;
        private GameObject _lastSource;
        private Vector2 _last, _contact;
        private float _contactUntil;
        private bool _hasLast, _wasMulti;

        internal void Begin(HeroController hero)
        {
            _hero = hero;
            _body = hero.GetComponent<Rigidbody2D>();
            _wound = hero.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Roar and Wound States");
            _source = _wound != null ? _wound.FsmVariables.FindFsmGameObject("Multi Wounder") : null;
            _lastSource = _source?.Value;
            _last = hero.transform.position;
            _hasLast = true;
            _contactUntil = 0;
            _wasMulti = false;
            enabled = true;
        }

        private void FixedUpdate() => LimitLaunch();
        private void LateUpdate() => LimitLaunch();

        private void LimitLaunch()
        {
            if (_hero == null || _body == null || ChallengeRoomRunner.Instance == null ||
                !ChallengeRoomRunner.Instance.IsPlaying) return;
            var state = _hero.cState;
            if (state == null || state.dead || state.hazardDeath || state.hazardRespawning || state.transitioning ||
                GameManager.instance == null || GameManager.instance.IsInSceneTransition)
            {
                _hasLast = false;
                _wasMulti = false;
                _contactUntil = 0;
                return;
            }
            Vector2 pos = _hero.transform.position;
            Vector2 velocity = _body.linearVelocity;
            string phase = _wound?.ActiveStateName ?? "";
            bool multi = phase.IndexOf("multi", StringComparison.OrdinalIgnoreCase) >= 0;
            var source = _source?.Value;
            if ((multi && !_wasMulti) || (source != null && source != _lastSource))
            {
                _contact = _hasLast ? _last : pos;
                _contactUntil = Time.time + 0.55f;
            }
            _lastSource = source;
            _wasMulti = multi;
            // Camera framing and editor coordinates are never physical walls.
            // Once control returns, a sprint or dash must not be position-corrected.
            bool hurt = multi || state.recoiling || state.recoilFrozen;
            if (!hurt)
            {
                _last = pos;
                _hasLast = true;
                return;
            }
            bool impact = Time.time < _contactUntil;
            var safe = impact ? _contact + Vector2.ClampMagnitude(pos - _contact, 2.5f) : pos;
            velocity = Vector2.ClampMagnitude(velocity, 12);
            if (safe != pos)
            {
                if (Vector2.Dot(velocity, pos - safe) > 0) velocity = Vector2.zero;
                _body.position = safe;
                _hero.transform.position = new Vector3(safe.x, safe.y, _hero.transform.position.z);
            }
            if (velocity != _body.linearVelocity) _body.linearVelocity = velocity;
            _last = safe;
            _hasLast = true;
        }
    }
}
