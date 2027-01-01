// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SilkSongGodHome.Hk1
{
#pragma warning disable CS0649, CS0414
    /// <summary>
    /// Lightweight MonoBehaviour shims for Hollow Knight 1 Godhome scene components
    /// remapped via UnitySceneRepacker so GG_Workshop, GG_Atrium, GG_Atrium_Roof,
    /// GG_Spa, GG_Blue_Room, and GG_End_Sequence deserialize cleanly with zero missing-script stalls.
    /// </summary>
    public class GodhomeHk1BossStatueLoadManager : MonoBehaviour
    {
    }

    public class GodhomeHk1ObjectPoolSetting : MonoBehaviour
    {
        [SerializeField] private bool awakeForPoolCreation;
        public bool AwakeForPoolCreation => awakeForPoolCreation;
    }

    public class GodhomeHk1RemapTK2DSpriteAnimator : MonoBehaviour
    {
        [Serializable]
        public struct AnimationRemap
        {
            public string sourceClip;
            public string targetClip;
        }

        [SerializeField] private tk2dSpriteAnimator sourceAnimator;
        [SerializeField] private tk2dSpriteAnimator targetAnimator;
        [SerializeField] private bool syncFrames;
        [SerializeField] private List<AnimationRemap> animationsList;

        private Dictionary<string, string> _animations;
        private bool _shouldAnimate;
        private string _lastSourceClip;

        private void Start()
        {
            _shouldAnimate = sourceAnimator != null && targetAnimator != null;
            _animations = new Dictionary<string, string>(StringComparer.Ordinal);
            if (animationsList != null)
            {
                for (int i = 0; i < animationsList.Count; i++)
                {
                    var entry = animationsList[i];
                    if (!string.IsNullOrEmpty(entry.sourceClip) && !string.IsNullOrEmpty(entry.targetClip))
                        _animations[entry.sourceClip] = entry.targetClip;
                }
            }
        }

        private void Update()
        {
            if (!_shouldAnimate || sourceAnimator == null || targetAnimator == null) return;
            var clip = sourceAnimator.CurrentClip;
            if (clip == null) return;
            string name = clip.name;
            if (name != _lastSourceClip)
            {
                _lastSourceClip = name;
                if (_animations != null && _animations.TryGetValue(name, out string targetClip))
                {
                    if (syncFrames)
                        targetAnimator.PlayFromFrame(targetClip, sourceAnimator.CurrentFrame);
                    else
                        targetAnimator.Play(targetClip);
                }
            }
        }
    }

    public class GodhomeHk1LookAnimNPC : MonoBehaviour
    {
    }

    public class GodhomeHk1DeactivateGameObjectPerBuildType : MonoBehaviour
    {
    }

    public class GodhomeHk1EndBossSceneTimer : MonoBehaviour
    {
        [SerializeField] private float delay = 1f;
    }
#pragma warning restore CS0649, CS0414
}
