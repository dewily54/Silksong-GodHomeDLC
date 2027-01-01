// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace SilkSongGodHome.Hk1
{
    /// <summary>
    /// Asynchronously extracts authentic full-color boss pose sprites directly from Silksong's own
    /// Addressables tk2dcollections bundles (once per session, cached in memory as crisp Texture2D Sprites,
    /// then immediately releasing the bundle handles!).
    /// Used for distinct Hall of Gods variant statues (Lace Phase 2, Savage Beastfly Volcanic,
    /// Skull Tyrant Invasion, Captain Blueblood Hatchery Rock) and full-color Widow.
    /// </summary>
    public static class Hk1Tk2dStatueArt
    {
        public sealed class ArtSpec
        {
            public string BossId;
            public string Group;
            public string CollectionContains;
            public string[] PreferredFrames;
            public Color Tint = Color.white;
        }

        private static readonly ArtSpec[] Specs =
        {
            new ArtSpec
            {
                BossId = "lace_tower",
                Group = "laceboss",
                CollectionContains = "Lace Cln",
                PreferredFrames = new[] { "lace_engarde0000", "engarde", "roar", "idle" }
            },
            new ArtSpec
            {
                BossId = "savage_beastfly_2",
                Group = "areabone",
                CollectionContains = "Bone Flyer Giant Cln",
                PreferredFrames = new[] { "antic_roar0003", "roar", "charge", "idle" },
                Tint = new Color(1.0f, 0.80f, 0.66f, 1f) // Warm volcanic ember glow
            },
            new ArtSpec
            {
                BossId = "skull_tyrant_invasion",
                Group = "areabone",
                CollectionContains = "Skull King Cln",
                PreferredFrames = new[] { "SK_roar0001", "roar", "charge", "idle" }
            },
            new ArtSpec
            {
                BossId = "captain_blueblood_final",
                Group = "patch-areabay",
                CollectionContains = "Bay Pirate Boss Cln",
                PreferredFrames = new[] { "PB_roar0002", "roar", "final", "idle" }
            },
            new ArtSpec
            {
                BossId = "widow",
                Group = "areabell",
                CollectionContains = "Spinner",
                PreferredFrames = new[] { "roar", "scream", "idle", "stand", "claw", "silk" }
            }
        };

        private static readonly Regex BundleKeyRegex =
            new Regex(@"^tk2dcollections(patch)?_assets_(.+?)(_[0-9a-f]{32})?\.bundle$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static Dictionary<string, IResourceLocation> _locations;
        private static readonly Dictionary<string, Sprite> _cachedSprites = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Color> _tintByBoss = Specs.ToDictionary(s => s.BossId, s => s.Tint, StringComparer.OrdinalIgnoreCase);
        private static bool _loading;
        private static bool _loadedAll;

        public static bool TryGetCachedSprite(string bossId, out Sprite sprite, out Color tint)
        {
            tint = _tintByBoss.TryGetValue(bossId ?? "", out var t) ? t : Color.white;
            if (!string.IsNullOrEmpty(bossId) && _cachedSprites.TryGetValue(bossId, out sprite) && sprite != null)
                return true;
            sprite = null;
            return false;
        }

        public static Color GetTintForBoss(string bossId)
        {
            return _tintByBoss.TryGetValue(bossId ?? "", out var t) ? t : Color.white;
        }

        public static IEnumerator LoadAndApplyRoutine(Action onSpritesUpdated)
        {
            if (_loadedAll)
            {
                onSpritesUpdated?.Invoke();
                yield break;
            }
            if (_loading) yield break;
            _loading = true;

            try
            {
                IndexLocations();
                if (_locations == null || _locations.Count == 0)
                    yield break;

                var groupsNeeded = Specs
                    .Where(s => !_cachedSprites.ContainsKey(s.BossId))
                    .Select(s => s.Group)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (groupsNeeded.Count == 0)
                {
                    _loadedAll = true;
                    yield break;
                }

                var handles = new List<(string Group, AsyncOperationHandle<IAssetBundleResource> Handle)>();
                foreach (string group in groupsNeeded)
                {
                    if (!_locations.TryGetValue(group, out var loc) || loc == null) continue;
                    try
                    {
                        var h = Addressables.ResourceManager.ProvideResource<IAssetBundleResource>(loc);
                        handles.Add((group, h));
                    }
                    catch { }
                }

                float deadline = Time.realtimeSinceStartup + 20f;
                while (Time.realtimeSinceStartup < deadline && handles.Any(x => x.Handle.IsValid() && !x.Handle.IsDone))
                {
                    yield return null;
                }

                int extracted = 0;
                foreach (var entry in handles)
                {
                    try
                    {
                        if (!entry.Handle.IsValid() || !entry.Handle.IsDone ||
                            entry.Handle.Status != AsyncOperationStatus.Succeeded)
                            continue;

                        AssetBundle bundle = entry.Handle.Result?.GetAssetBundle();
                        if (bundle == null) continue;
                        string[] assetNames = bundle.GetAllAssetNames();

                        foreach (var spec in Specs.Where(s => string.Equals(s.Group, entry.Group, StringComparison.OrdinalIgnoreCase)))
                        {
                            if (_cachedSprites.ContainsKey(spec.BossId)) continue;
                            Sprite spr = ExtractSpriteFromBundle(bundle, assetNames, spec);
                            if (spr != null)
                            {
                                _cachedSprites[spec.BossId] = spr;
                                extracted++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        GodhomePlugin.Log.LogWarning($"[Godhome HK1 Art] Bundle '{entry.Group}' warning: {ex.Message}");
                    }
                    finally
                    {
                        SafeRelease(entry.Handle);
                    }
                }

                _loadedAll = true;
                if (extracted > 0)
                {
                    GodhomePlugin.Log.LogInfo($"[Godhome HK1 Art] Cached {extracted} custom full-color tk2d statue sprite(s).");
                    onSpritesUpdated?.Invoke();
                }
            }
            finally
            {
                _loading = false;
            }
        }

        private static Sprite ExtractSpriteFromBundle(AssetBundle bundle, string[] assetNames, ArtSpec spec)
        {
            if (bundle == null || assetNames == null || spec == null) return null;

            string prefabPath = assetNames.FirstOrDefault(n =>
                n.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
                n.IndexOf(spec.CollectionContains, StringComparison.OrdinalIgnoreCase) >= 0);

            if (string.IsNullOrEmpty(prefabPath)) return null;

            var go = bundle.LoadAsset<GameObject>(prefabPath);
            var coll = go != null ? go.GetComponent<tk2dSpriteCollectionData>() : null;
            if (coll == null || coll.spriteDefinitions == null || coll.spriteDefinitions.Length == 0)
                return null;

            tk2dSpriteDefinition chosen = null;
            foreach (string probe in spec.PreferredFrames)
            {
                chosen = coll.spriteDefinitions.FirstOrDefault(d =>
                    d != null && d.positions != null && d.positions.Length > 0 &&
                    string.Equals(d.name, probe, StringComparison.OrdinalIgnoreCase));
                if (chosen != null) break;

                chosen = coll.spriteDefinitions.FirstOrDefault(d =>
                    d != null && d.positions != null && d.positions.Length > 0 &&
                    !string.IsNullOrEmpty(d.name) &&
                    d.name.IndexOf(probe, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    d.name.IndexOf("corpse", StringComparison.OrdinalIgnoreCase) < 0 &&
                    d.name.IndexOf("death", StringComparison.OrdinalIgnoreCase) < 0 &&
                    d.name.IndexOf("fx", StringComparison.OrdinalIgnoreCase) < 0);
                if (chosen != null) break;
            }

            if (chosen == null)
            {
                chosen = coll.spriteDefinitions.FirstOrDefault(d =>
                    d != null && d.positions != null && d.positions.Length > 0 &&
                    d.uvs != null && d.indices != null && d.indices.Length >= 3);
            }
            if (chosen == null) return null;

            Texture tex = null;
            int mid = chosen.materialId;
            if (coll.textures != null && mid >= 0 && mid < coll.textures.Length)
                tex = coll.textures[mid];
            if (tex == null && coll.materials != null && mid >= 0 && mid < coll.materials.Length && coll.materials[mid] != null)
                tex = coll.materials[mid].mainTexture;
            if (tex == null && chosen.material != null)
                tex = chosen.material.mainTexture;
            if (tex == null) return null;

            return BakeTk2dDefinitionToSprite(chosen, tex, spec.BossId);
        }

        private static Sprite BakeTk2dDefinitionToSprite(tk2dSpriteDefinition def, Texture tex, string label)
        {
            Vector3[] pos = def.positions;
            Vector2[] uvs = def.uvs;
            int[] tris = def.indices;
            if (pos == null || uvs == null || tris == null || pos.Length == 0 || tris.Length < 3)
                return null;

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < pos.Length; i++)
            {
                min.x = Mathf.Min(min.x, pos[i].x);
                min.y = Mathf.Min(min.y, pos[i].y);
                max.x = Mathf.Max(max.x, pos[i].x);
                max.y = Mathf.Max(max.y, pos[i].y);
            }

            float wUnits = Mathf.Max(0.05f, max.x - min.x);
            float hUnits = Mathf.Max(0.05f, max.y - min.y);

            const float ppu = 64f;
            int rtW = Mathf.Clamp(Mathf.CeilToInt(wUnits * ppu) + 16, 64, 512);
            int rtH = Mathf.Clamp(Mathf.CeilToInt(hUnits * ppu) + 16, 64, 512);

            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) return null;

            var mat = new Material(sh);
            mat.mainTexture = tex;

            var prevActive = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(rtW, rtH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                RenderTexture.active = rt;
                GL.Clear(true, true, new Color(0f, 0f, 0f, 0f));

                GL.PushMatrix();
                GL.LoadOrtho();
                mat.SetPass(0);
                GL.Begin(GL.TRIANGLES);
                GL.Color(Color.white);

                const float pad = 0.03f;
                const float span = 1f - pad * 2f;
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int idx = tris[i + k];
                        if (idx < 0 || idx >= pos.Length || idx >= uvs.Length) continue;
                        float nx = pad + ((pos[idx].x - min.x) / wUnits) * span;
                        float ny = pad + ((pos[idx].y - min.y) / hUnits) * span;
                        GL.TexCoord2(uvs[idx].x, uvs[idx].y);
                        GL.Vertex3(nx, ny, 0f);
                    }
                }
                GL.End();
                GL.PopMatrix();

                var baked = new Texture2D(rtW, rtH, TextureFormat.RGBA32, false, false);
                baked.name = "GodhomeStatue_" + label;
                baked.wrapMode = TextureWrapMode.Clamp;
                baked.filterMode = FilterMode.Bilinear;
                baked.ReadPixels(new Rect(0, 0, rtW, rtH), 0, 0, false);
                baked.Apply(false, false);

                return Sprite.Create(
                    baked,
                    new Rect(0, 0, rtW, rtH),
                    new Vector2(0.5f, 0.5f),
                    ppu,
                    0,
                    SpriteMeshType.FullRect);
            }
            catch
            {
                return null;
            }
            finally
            {
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(mat);
            }
        }

        private static void IndexLocations()
        {
            if (_locations != null) return;
            var found = new Dictionary<string, IResourceLocation>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (IResourceLocator locator in Addressables.ResourceLocators)
                {
                    if (locator == null) continue;
                    foreach (object key in locator.Keys)
                    {
                        if (!(key is string k) || k.IndexOf("tk2dcollections", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;

                        int slash = Math.Max(k.LastIndexOf('/'), k.LastIndexOf('\\'));
                        string leaf = slash >= 0 ? k.Substring(slash + 1) : k;
                        Match m = BundleKeyRegex.Match(leaf);
                        if (!m.Success) continue;

                        string group = (m.Groups[1].Success ? "patch-" : "") + m.Groups[2].Value;
                        if (found.ContainsKey(group)) continue;

                        if (!locator.Locate(k, typeof(IAssetBundleResource), out IList<IResourceLocation> locs) || locs == null)
                            continue;

                        var bl = locs.FirstOrDefault(l => l != null && typeof(IAssetBundleResource).IsAssignableFrom(l.ResourceType));
                        if (bl != null) found[group] = bl;
                    }
                }
            }
            catch { }

            if (found.Count > 0) _locations = found;
        }

        private static void SafeRelease(AsyncOperationHandle<IAssetBundleResource> handle)
        {
            try
            {
                if (!handle.IsValid()) return;
                if (handle.IsDone) Addressables.ResourceManager.Release(handle);
                else handle.Completed += op => { try { if (op.IsValid()) Addressables.ResourceManager.Release(op); } catch { } };
            }
            catch { }
        }
    }
}
