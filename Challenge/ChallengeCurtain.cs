// SPDX-License-Identifier: MPL-2.0
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Challenge
{
    // Lives on the plugin, independently of the arena and its asset bundles.
    public sealed class ChallengeCurtain : MonoBehaviour
    {
        internal static ChallengeCurtain Instance;
        private float _alpha, _deadline;
        private int _version;
        private Vector3 _burst;
        private float _deathTime = -10;
        internal void Defeat(Vector3 position)
        {
            if (Time.unscaledTime - _deathTime < 0.2f) return;
            _burst = position;
            _deathTime = Time.unscaledTime;
        }

        private void DrawBurst(float age)
        {
            ChallengeSilksongTheme.EnsureStyles();
            var cam = GameCameras.instance?.mainCamera;
            if (cam == null) return;
            var at = cam.WorldToScreenPoint(_burst);
            if (at.z <= 0) return;
            var center = new Vector2(at.x, Screen.height - at.y);
            float size = Screen.height / 900f;
            float u = Mathf.Clamp01(age / 0.72f);
            var matrix = GUI.matrix;
            var color = GUI.color;
            for (int i = 0; i < 26; i++)
            {
                GUI.matrix = matrix;
                GUIUtility.RotateAroundPivot(i * 137.508f, center);
                float dist = size * (12 + (1 - (1-u)*(1-u)) * (64 + i % 6 * 19));
                float len = size * (1-u) * (i % 3 == 0 ? 74 : 21);
                GUI.color = new Color(1, 0.91f, 0.68f, 1-u);
                GUI.DrawTexture(new Rect(center.x + dist, center.y - 2 * size, len, 4 * size), ChallengeSilksongTheme.TaperedGoldRuleTex);
            }
            GUI.matrix = matrix;
            GUI.color = color;
        }
        private void Awake() => Instance = this;

        internal IEnumerator FadeToWhite()
        {
            int version = ++_version;
            _deadline = Time.realtimeSinceStartup + 90;
            if (_alpha < 0.98f) UI.GodhomeTransitionFx.Instance?.PlayChallengeChime();
            float initial = _alpha;
            for (float t = 0; t < 0.45f && version == _version; t += Mathf.Min(0.05f, Time.unscaledDeltaTime))
            {
                _alpha = Mathf.SmoothStep(initial, 1, t / 0.45f);
                yield return null;
            }
            if (version == _version) _alpha = 1;
        }

        internal void Cover()
        {
            ++_version;
            _alpha = 1;
            _deadline = Time.realtimeSinceStartup + 90;
        }

        internal void Reveal()
        {
            if (_alpha > 0) StartCoroutine(Fade(++_version));
        }

        internal void HoldUntilHub()
        {
            Cover();
            StartCoroutine(WaitForHub(SceneManager.GetActiveScene(), _version));
        }

        private IEnumerator WaitForHub(Scene outgoing, int version)
        {
            float end = Time.realtimeSinceStartup + 35;
            while (_version == version && Time.realtimeSinceStartup < end)
            {
                var next = SceneManager.GetActiveScene();
                if (!outgoing.isLoaded && next != outgoing && next.isLoaded && !ChallengeEnemyVault.IsDonor(next) &&
                    GameManager.instance != null && !GameManager.instance.IsInSceneTransition) break;
                yield return null;
            }
            if (_version == version) Reveal();
        }

        private IEnumerator Fade(int version)
        {
            yield return null;
            yield return null;
            while (_version == version && _alpha > 0)
            {
                _alpha = Mathf.Max(0, _alpha - Mathf.Min(Time.unscaledDeltaTime, 0.04f) / 0.32f);
                yield return null;
            }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (Time.unscaledTime - _deathTime < 0.72f) DrawBurst(Time.unscaledTime - _deathTime);
            if (_alpha <= 0) return;
            if (Time.realtimeSinceStartup > _deadline) { _alpha = 0; return; }
            int depth = GUI.depth;
            var color = GUI.color;
            GUI.depth = -30000;
            GUI.color = new Color(1, 0.99f, 0.96f, _alpha);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.depth = depth;
        }
    }
}
