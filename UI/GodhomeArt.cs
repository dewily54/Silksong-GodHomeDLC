// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace SilkSongGodHome.UI
{
    /// <summary>
    /// Loads embedded Godhome & Binding PNG art directly from SilkSongGodHome.dll.
    /// Because these Textures & Sprites are owned by this assembly and rendered on a
    /// high-priority overlay Canvas (sortingOrder 32760), costume/skin replacer mods
    /// cannot override or obscure our Godhome icon or Binding HUD visuals.
    /// </summary>
    public static class GodhomeArt
    {
        private static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        public static Texture2D GodhomeIconTex => LoadTexture("godhome_icon.png");
        public static Texture2D BindingMaskTex => LoadTexture("binding_mask.png");
        public static Texture2D BindingSilkTex => LoadTexture("binding_silk.png");
        public static Texture2D BindingNeedleTex => LoadTexture("binding_needle.png");
        public static Texture2D BindingToolsTex => LoadTexture("binding_tools.png");
        public static Texture2D TabletPantheonTex => LoadTexture("tablet_pantheon.png");
        public static Texture2D TabletHallOfGodsTex => LoadTexture("tablet_hall_of_gods.png");
        public static Texture2D MenuBgGodhomeTex => LoadTexture("menu_bg_godhome.png");
        public static Texture2D GodhomeDlcSunTex => LoadTexture("godhome_dlc_sun.png");

        public static Sprite GodhomeIconSprite => LoadSprite("godhome_icon.png");
        public static Sprite BindingMaskSprite => LoadSprite("binding_mask.png");
        public static Sprite BindingSilkSprite => LoadSprite("binding_silk.png");
        public static Sprite BindingNeedleSprite => LoadSprite("binding_needle.png");
        public static Sprite BindingToolsSprite => LoadSprite("binding_tools.png");
        public static Sprite TabletPantheonSprite => LoadBottomAnchoredSprite("tablet_pantheon.png", 100f);
        public static Sprite TabletHallOfGodsSprite => LoadBottomAnchoredSprite("tablet_hall_of_gods.png", 100f);
        public static Sprite MenuBgGodhomeSprite => LoadSprite("menu_bg_godhome.png");
        public static Sprite GodhomeDlcSunSprite => LoadSprite("godhome_dlc_sun.png");

        public static Texture2D LoadTexture(string fileName)
        {
            if (Textures.TryGetValue(fileName, out var cached) && cached != null)
                return cached;

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string resName = null;
                foreach (var name in asm.GetManifestResourceNames())
                {
                    if (name.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        resName = name;
                        break;
                    }
                }

                if (resName == null)
                {
                    GodhomePlugin.Log.LogWarning($"Embedded resource not found: {fileName}");
                    return null;
                }

                using Stream stream = asm.GetManifestResourceStream(resName);
                if (stream == null) return null;

                byte[] bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = stream.Read(bytes, read, bytes.Length - read);
                    if (n <= 0) break;
                    read += n;
                }

                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.name = "SilkSongGodHome_" + fileName;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.LoadImage(bytes);
                tex.Apply(false, false);

                // Keep alive across scene transitions & protect from texture cleanup
                UnityEngine.Object.DontDestroyOnLoad(tex);
                Textures[fileName] = tex;
                return tex;
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogError($"Failed loading embedded art '{fileName}': {ex.Message}");
                return null;
            }
        }

        public static Sprite LoadSprite(string fileName)
        {
            if (Sprites.TryGetValue(fileName, out var cached) && cached != null)
                return cached;

            var tex = LoadTexture(fileName);
            if (tex == null) return null;

            var sprite = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f);
            sprite.name = "SilkSongGodHome_Sprite_" + fileName;
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            Sprites[fileName] = sprite;
            return sprite;
        }

        public static Sprite LoadBottomAnchoredSprite(string fileName, float pixelsPerUnit = 100f)
        {
            string key = fileName + "_bottom";
            if (Sprites.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var tex = LoadTexture(fileName);
            if (tex == null) return null;

            var sprite = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.0f),
                pixelsPerUnit);
            sprite.name = "SilkSongGodHome_Monument_" + fileName;
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            Sprites[key] = sprite;
            return sprite;
        }
    }
}
