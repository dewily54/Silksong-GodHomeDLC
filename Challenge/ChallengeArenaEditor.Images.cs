// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private readonly Dictionary<ChallengeEnemySpawn, Renderer> _images = new Dictionary<ChallengeEnemySpawn, Renderer>();
        private List<ChallengeEnemySpawn> Spawns => CurrentDraft.Waves[_activeWaveIdx].Spawns;

        // Only copy visual data. Never activate a donor's AI, damage, audio or persistence.
        private static Renderer CreateArenaImage(ChallengeEnemySpawn spawn)
        {
            var template = ChallengeEnemyVault.Instance?.GetTemplate(spawn.JournalId);
            if (template?.PrefabClone == null) return null;
            GameObject obj = null;
            try
            {
                var root = template.PrefabClone;
                var source = root.GetComponent<tk2dSprite>() ?? root.GetComponentInChildren<tk2dSprite>(true);
                var sprite = root.GetComponent<SpriteRenderer>() ?? root.GetComponentInChildren<SpriteRenderer>(true);
                if (source == null && (sprite == null || sprite.sprite == null)) return null;
                obj = new GameObject("Challenge preview " + spawn.JournalId);
                obj.layer = root.layer;
                Renderer renderer;
                if (source != null)
                {
                    var collection = source.Collection;
                    int id = source.spriteId;
                    var anim = source.GetComponent<tk2dSpriteAnimator>();
                    if (anim != null && anim.Library != null)
                    {
                        var pose = spawn.JournalId == "Song Knight" ? anim.GetClipByName("Battle Idle") :
                            ChallengeDancerSpec.IsQueen(spawn.JournalId) ? anim.GetClipByName("Movement 1") : null;
                        pose ??= anim.GetClipByName("Idle") ?? anim.GetClipByName("Fly") ?? anim.GetClipByName("Hover");
                        if (pose?.frames != null && pose.frames.Length > 0)
                        {
                            collection = pose.frames[0].spriteCollection;
                            id = pose.frames[0].spriteId;
                        }
                    }
                    if (collection == null || id < 0) { Destroy(obj); return null; }
                    var image = tk2dSprite.AddComponent(obj, collection, id);
                    image.scale = source.scale;
                    image.color = Color.white;
                    renderer = image.GetComponent<Renderer>();
                }
                else
                {
                    var image = obj.AddComponent<SpriteRenderer>();
                    image.sprite = sprite.sprite;
                    image.flipX = sprite.flipX;
                    image.flipY = sprite.flipY;
                    renderer = image;
                }
                renderer.sortingOrder = 100;
                foreach (var col in obj.GetComponents<Collider2D>()) col.enabled = false;
                var size = template.OriginalWorldScale;
                obj.transform.localScale = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), 1f);
                PlaceImage(renderer, spawn);
                return renderer;
            }
            catch (Exception ex)
            {
                if (obj != null) Destroy(obj);
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Preview for {spawn.JournalId}: {ex.Message}");
                return null;
            }
        }

        private static void PlaceImage(Renderer renderer, ChallengeEnemySpawn s)
        {
            if (renderer == null) return;
            var t = renderer.transform;
            t.position = new Vector3(s.X, s.Y, 0f);
            var scale = t.localScale;
            scale.x = (s.FacingRight ? 1 : -1) * Mathf.Abs(scale.x);
            t.localScale = scale;
        }

        private void ClearArenaImages()
        {
            foreach (var r in _images.Values)
                if (r != null) { r.gameObject.SetActive(false); Destroy(r.gameObject); }
            _images.Clear();
        }

        private void ClearEditorScene()
        {
            RestoreEditorLens();
            CancelGesture();
            _menuTarget = NoTarget;
            ClearSpawnEdit();
            RestoreHeroVisibility();
            ClearArenaImages();
        }

        private static Rect ImageRect(Camera cam, Renderer image, float x, float y)
        {
            var p = cam.WorldToScreenPoint(new Vector3(x, y, 0f));
            if (image == null || image.bounds.size.sqrMagnitude < 0.001f)
                return new Rect(p.x - 24, Screen.height - p.y - 24, 48, 48);
            var b = image.bounds;
            var lo = cam.WorldToScreenPoint(b.min);
            var hi = cam.WorldToScreenPoint(b.max);
            return Rect.MinMaxRect(lo.x - 4f, Screen.height - hi.y - 4f,
                hi.x + 4f, Screen.height - lo.y + 4f);
        }

        private static void DrawEnemyFrame(Rect rect, Renderer image, ChallengeEnemySpawn s)
        {
            if (image == null)
            {
                var entry = ChallengeEnemyVault.Instance?.FindJournalEntry(s.JournalId);
                if (entry?.Record?.EnemySprite != null) Theme.DrawSprite(rect, entry.Record.EnemySprite);
                else if (entry?.IconSprite != null) Theme.DrawSprite(rect, entry.IconSprite);
                else GUI.Label(rect, Truncate(s.DisplayName, 8), Theme.MarkerLabel);
            }
            DrawSelectionFrame(rect);
        }

        private Rect HeroRect(Camera cam) =>
            ImageRect(cam, HeroController.instance?.GetComponent<Renderer>(), _heroPos.x, _heroPos.y);

        private void DrawHeroFrame(Camera cam)
        {
            var rect = HeroRect(cam);
            DrawSelectionFrame(rect);
            bool right = (_editingHero ? _draftStart : CurrentDraft.HeroStart)?.FacingRight ?? true;
            GUI.Label(new Rect(rect.center.x - 65f, rect.y - 23f, 130f, 20f),
                right ? "Hornet  →" : "←  Hornet", Theme.HudPill);
        }

        private int DrawSceneImages(Camera cam, Vector2 mouse)
        {
            int hover = NoTarget;
            float nearest = float.MaxValue;
            void Hit(Rect rect, int target)
            {
                if (!rect.Contains(mouse)) return;
                float distance = (rect.center - mouse).sqrMagnitude;
                if (distance <= nearest) { hover = target; nearest = distance; }
            }
            for (int i = 0; i < Spawns.Count; i++)
            {
                var s = Spawns[i];
                if (!_images.TryGetValue(s, out var image)) _images[s] = image = CreateArenaImage(s);
                var rect = ImageRect(cam, image, s.X, s.Y);
                DrawEnemyFrame(rect, image, s);
                if (ChallengeDancerSpec.NeedsLayout(s.JournalId))
                {
                    var area = ChallengeDancerSpec.Resolve(s, _arenaBounds.min.x, _arenaBounds.max.x);
                    Vector3 left = cam.WorldToScreenPoint(new Vector3(area.Left, s.Y));
                    Vector3 right = cam.WorldToScreenPoint(new Vector3(area.Right, s.Y));
                    GUI.DrawTexture(new Rect(left.x, rect.yMax + 3, right.x - left.x, 2), Theme.TaperedGoldRuleTex);
                    string role = ChallengeDancerSpec.IsPair(s.JournalId) ? GuideText("Duo", "İkili", "双人") : ChallengeDancerSpec.IsQueen(s.JournalId) ? GuideText("Boss", "Boss", "首领") : GuideText("Teleport", "Işınlanma", "传送");
                    GUI.Label(new Rect(rect.center.x - 83, rect.y - 23, 166, 21), $"{role}   •   X {area.Left:0.#} … {area.Right:0.#}", Theme.HudPill);
                }
                Hit(rect, i);
            }
            if (_activeWaveIdx == 0)
            {
                DrawHeroFrame(cam);
                Hit(HeroRect(cam), HeroTarget);
            }
            return hover;
        }
    }
}
