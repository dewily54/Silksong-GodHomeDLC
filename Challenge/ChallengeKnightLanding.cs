// SPDX-License-Identifier: MPL-2.0
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    // Correct only a shallow penetration after a fast dive. Side walls,
    // upward movement, hidden states and deliberate jumps are left alone.
    [DefaultExecutionOrder(900)]
    public sealed class ChallengeKnightLanding : MonoBehaviour
    {
        private Rigidbody2D _body;
        private Collider2D[] _colliders;
        private CustomWaveSpawnDriver _driver;
        private readonly RaycastHit2D[] _hits = new RaycastHit2D[6];

        private void Awake()
        {
            _body = GetComponent<Rigidbody2D>();
            _colliders = GetComponentsInChildren<Collider2D>(true);
            _driver = GetComponent<CustomWaveSpawnDriver>();
        }

        private void LateUpdate()
        {
            if (_body == null || !_body.simulated || _body.linearVelocity.y > 0.1f ||
                _driver == null || !_driver.Launched || ChallengeRoomRunner.Instance?.IsPlaying != true) return;
            foreach (var col in _colliders)
            {
                if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy ||
                    col.attachedRigidbody != _body) continue;
                Bounds box = col.bounds;
                if (box.size.y < 0.6f) continue;
                var origin = new Vector2(box.center.x, box.min.y + 1.65f);
                int count = Physics2D.RaycastNonAlloc(origin, Vector2.down, _hits, 1.7f, 1 << 8);
                for (int i = 0; i < count; i++)
                {
                    var hit = _hits[i];
                    if (hit.collider == null || hit.collider.isTrigger || hit.distance < 0.02f || hit.normal.y < 0.85f) continue;
                    float lift = hit.point.y - box.min.y;
                    if (lift <= 0.035f) return;
                    var pos = transform.position;
                    pos.y += lift + 0.01f;
                    _body.position = pos;
                    transform.position = pos;
                    if (_body.linearVelocity.y < 0) _body.linearVelocity = new Vector2(_body.linearVelocity.x, 0);
                    return;
                }
                return;
            }
        }
    }
}
