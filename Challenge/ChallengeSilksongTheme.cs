// SPDX-License-Identifier: MPL-2.0
using System;
using SilkSongGodHome.Data;
using UnityEngine;
using UnityEngine.UI;

namespace SilkSongGodHome.Challenge
{
    /// <summary>
    /// Shared authentic Silksong visual theme for Challenge Forge (Browser, Free-Fly Editor, Wave HUD).
    /// Borrows Silksong's real Pause/Options Menu serif Fonts, TopFleur filigree divider,
    /// and CursorLeft/CursorRight selection flourishes directly from UIManager.
    /// Zero per-frame Texture2D allocations!
    /// </summary>
    public static class ChallengeSilksongTheme
    {
        public static readonly Color PureIvory = new Color(0.96f, 0.94f, 0.90f, 1f);
        public static readonly Color SoftIvory = new Color(0.82f, 0.80f, 0.76f, 1f);
        public static readonly Color SubtleMuted = new Color(0.56f, 0.55f, 0.54f, 1f);
        public static readonly Color PaleGold = new Color(0.95f, 0.84f, 0.52f, 1f);

        private static bool _nativeAssetsChecked;
        private static Sprite _nativeTopFleur;
        private static Sprite _nativeCursorLeft;
        private static Sprite _nativeCursorRight;
        private static Font _silksongTitleFont;
        private static Font _silksongBodyFont;

        private static bool _stylesReady;
        private static GodhomeLanguage _lastLang = (GodhomeLanguage)(-1);

        public static Texture2D ScrimTex { get; private set; }
        public static Texture2D VignetteTopTex { get; private set; }
        public static Texture2D VignetteBotTex { get; private set; }
        public static Texture2D TaperedRuleTex { get; private set; }
        public static Texture2D TaperedGoldRuleTex { get; private set; }
        public static Texture2D PanelTex { get; private set; }
        public static Texture2D CardNormalTex { get; private set; }
        public static Texture2D CardHoverTex { get; private set; }
        public static Texture2D CardGoldTex { get; private set; }
        public static Texture2D PillNormalTex { get; private set; }
        public static Texture2D PillHoverTex { get; private set; }
        public static Texture2D PillActiveTex { get; private set; }
        public static Texture2D FieldBgTex { get; private set; }
        public static Texture2D PortraitFrameTex { get; private set; }
        public static Texture2D TransparentTex { get; private set; }
        public static Texture2D SolidWhiteTex { get; private set; }

        public static GUIStyle Title { get; private set; }
        public static GUIStyle TitleShadow { get; private set; }
        public static GUIStyle Subtitle { get; private set; }
        public static GUIStyle SectionTitle { get; private set; }
        public static GUIStyle Header { get; private set; }
        public static GUIStyle Label { get; private set; }
        public static GUIStyle LabelBold { get; private set; }
        public static GUIStyle Muted { get; private set; }
        public static GUIStyle Panel { get; private set; }
        public static GUIStyle Card { get; private set; }
        public static GUIStyle Pill { get; private set; }
        public static GUIStyle PillActive { get; private set; }
        public static GUIStyle MenuAction { get; private set; }
        public static GUIStyle TextField { get; private set; }
        public static GUIStyle MarkerLabel { get; private set; }
        public static GUIStyle HudPill { get; private set; }

        private static void TryBorrowSilksongMenuAssets()
        {
            if (_nativeAssetsChecked) return;
            var ui = UIManager.instance;
            if (ui == null) return;
            _nativeAssetsChecked = true;

            try
            {
                MenuScreen[] screens = { ui.pauseMenuScreen, ui.optionsMenuScreen, ui.playModeMenuScreen };
                foreach (var sc in screens)
                {
                    if (sc == null) continue;

                    if (_nativeTopFleur == null && sc.topFleur != null)
                    {
                        var img = sc.topFleur.GetComponent<Image>() ?? sc.topFleur.GetComponentInChildren<Image>(true);
                        if (img != null && img.sprite != null)
                            _nativeTopFleur = img.sprite;
                    }

                    foreach (var img in sc.GetComponentsInChildren<Image>(true))
                    {
                        if (img == null || img.sprite == null) continue;
                        string n = img.gameObject.name ?? "";
                        if (_nativeTopFleur == null && n.IndexOf("TopFleur", StringComparison.OrdinalIgnoreCase) >= 0)
                            _nativeTopFleur = img.sprite;
                        else if (_nativeCursorLeft == null && n.IndexOf("CursorLeft", StringComparison.OrdinalIgnoreCase) >= 0)
                            _nativeCursorLeft = img.sprite;
                        else if (_nativeCursorRight == null && n.IndexOf("CursorRight", StringComparison.OrdinalIgnoreCase) >= 0)
                            _nativeCursorRight = img.sprite;
                    }

                    foreach (var txt in sc.GetComponentsInChildren<Text>(true))
                    {
                        if (txt == null || txt.font == null) continue;
                        string n = txt.gameObject.name ?? "";
                        if (_silksongTitleFont == null &&
                            (n.IndexOf("Title", StringComparison.OrdinalIgnoreCase) >= 0 || txt.font.name.IndexOf("Trajan", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            _silksongTitleFont = txt.font;
                        }
                        if (_silksongBodyFont == null &&
                            (n.IndexOf("Label", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             n.IndexOf("Text", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             txt.font.name.IndexOf("Perpetua", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            _silksongBodyFont = txt.font;
                        }
                    }
                }

                if (_silksongBodyFont == null) _silksongBodyFont = _silksongTitleFont;
                if (_silksongTitleFont == null) _silksongTitleFont = _silksongBodyFont;
            }
            catch { }
        }

        private static Font PickSafeFont(Font preferred)
        {
            if (preferred == null) return GUI.skin.font;
            var lang = GodhomeLocale.Current;
            try
            {
                if (lang == GodhomeLanguage.SimplifiedChinese)
                {
                    preferred.RequestCharactersInTexture("万神殿", 16);
                    if (!preferred.HasCharacter('神')) return GUI.skin.font;
                }
                else if (lang == GodhomeLanguage.Turkish)
                {
                    preferred.RequestCharactersInTexture("ğüşöçİĞŞ", 16);
                    if (!preferred.HasCharacter('ğ') || !preferred.HasCharacter('ş')) return GUI.skin.font;
                }
            }
            catch { }
            return preferred;
        }

        public static void EnsureStyles()
        {
            TryBorrowSilksongMenuAssets();
            var curLang = GodhomeLocale.Current;
            if (_stylesReady && _lastLang == curLang && PanelTex != null) return;
            _stylesReady = true;
            _lastLang = curLang;

            if (PanelTex == null)
            {
                ScrimTex = MakeTex(new Color(0.018f, 0.020f, 0.032f, 0.88f));
                VignetteTopTex = MakeVerticalGradientTex(new Color(0f, 0f, 0f, 0.65f), new Color(0f, 0f, 0f, 0f));
                VignetteBotTex = MakeVerticalGradientTex(new Color(0f, 0f, 0f, 0f), new Color(0f, 0f, 0f, 0.72f));
                TaperedRuleTex = MakeTaperedLineTex(new Color(0.95f, 0.93f, 0.88f, 0.72f));
                TaperedGoldRuleTex = MakeTaperedLineTex(new Color(0.95f, 0.84f, 0.52f, 0.85f));
                PanelTex = MakeBorderedTex(new Color(0.032f, 0.035f, 0.052f, 0.90f), new Color(0.92f, 0.88f, 0.78f, 0.30f));
                CardNormalTex = MakeBorderedTex(new Color(0.060f, 0.063f, 0.090f, 0.68f), new Color(0.92f, 0.90f, 0.86f, 0.16f));
                CardHoverTex = MakeBorderedTex(new Color(0.14f, 0.145f, 0.19f, 0.80f), new Color(0.96f, 0.92f, 0.84f, 0.45f));
                CardGoldTex = MakeBorderedTex(new Color(0.24f, 0.19f, 0.08f, 0.85f), new Color(0.96f, 0.86f, 0.54f, 0.78f));
                PillNormalTex = MakeBorderedTex(new Color(0.075f, 0.080f, 0.110f, 0.72f), new Color(0.92f, 0.90f, 0.86f, 0.24f));
                PillHoverTex = MakeBorderedTex(new Color(0.96f, 0.93f, 0.86f, 0.16f), new Color(0.98f, 0.95f, 0.88f, 0.78f));
                PillActiveTex = MakeBorderedTex(new Color(0.92f, 0.80f, 0.46f, 0.24f), new Color(0.96f, 0.86f, 0.56f, 0.88f));
                FieldBgTex = MakeBorderedTex(new Color(0.042f, 0.045f, 0.068f, 0.90f), new Color(0.92f, 0.90f, 0.86f, 0.28f));
                PortraitFrameTex = MakeBorderedTex(new Color(0.030f, 0.032f, 0.048f, 0.92f), new Color(0.92f, 0.86f, 0.72f, 0.42f));
                TransparentTex = MakeTex(new Color(0f, 0f, 0f, 0f));
                SolidWhiteTex = MakeTex(Color.white);
            }

            Font titleFont = PickSafeFont(_silksongTitleFont);
            Font bodyFont = PickSafeFont(_silksongBodyFont);

            Title = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 26,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PureIvory }
            };

            TitleShadow = new GUIStyle(Title)
            {
                normal = { textColor = new Color(0f, 0f, 0f, 0.75f) }
            };

            Subtitle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PaleGold }
            };

            SectionTitle = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 15,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = PaleGold }
            };

            Header = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 14,
                fontStyle = FontStyle.Normal,
                normal = { textColor = PureIvory }
            };

            Label = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = PureIvory }
            };

            LabelBold = new GUIStyle(Label)
            {
                fontStyle = FontStyle.Bold,
                normal = { textColor = PureIvory }
            };

            Muted = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 11,
                wordWrap = true,
                normal = { textColor = SubtleMuted }
            };

            Panel = new GUIStyle(GUI.skin.box)
            {
                font = bodyFont,
                normal = { background = PanelTex, textColor = PureIvory },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(8, 8, 8, 8)
            };

            Card = new GUIStyle(GUI.skin.box)
            {
                font = bodyFont,
                normal = { background = CardNormalTex, textColor = PureIvory },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(12, 12, 10, 10),
                margin = new RectOffset(0, 0, 4, 4)
            };

            Pill = new GUIStyle(GUI.skin.button)
            {
                font = bodyFont,
                fontSize = 12,
                wordWrap = false,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = PillNormalTex, textColor = SoftIvory },
                hover = { background = PillHoverTex, textColor = Color.white },
                active = { background = PillActiveTex, textColor = PaleGold },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(8, 8, 4, 4)
            };

            PillActive = new GUIStyle(Pill)
            {
                font = titleFont,
                normal = { background = PillActiveTex, textColor = PaleGold },
                hover = { background = CardGoldTex, textColor = PureIvory }
            };

            MenuAction = new GUIStyle(GUI.skin.button)
            {
                font = titleFont,
                fontSize = 14,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = TransparentTex, textColor = PureIvory },
                hover = { background = TransparentTex, textColor = Color.white },
                active = { background = TransparentTex, textColor = PaleGold },
                padding = new RectOffset(16, 16, 6, 6)
            };

            TextField = new GUIStyle(GUI.skin.textField)
            {
                font = bodyFont,
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                normal = { background = FieldBgTex, textColor = PureIvory },
                focused = { background = FieldBgTex, textColor = PaleGold },
                hover = { background = FieldBgTex, textColor = PureIvory },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(8, 8, 4, 4)
            };

            MarkerLabel = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PaleGold }
            };

            HudPill = new GUIStyle(GUI.skin.box)
            {
                font = titleFont,
                fontSize = 14,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = PanelTex, textColor = PaleGold },
                border = new RectOffset(2, 2, 2, 2)
            };
        }

        public static void DrawBackdropScrim()
        {
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), ScrimTex);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height * 0.20f), VignetteTopTex);
            GUI.DrawTexture(new Rect(0f, Screen.height * 0.78f, Screen.width, Screen.height * 0.22f), VignetteBotTex);
        }

        public static void DrawTopFleurDivider(float width)
        {
            Rect r = GUILayoutUtility.GetRect(width, 22f, GUILayout.ExpandWidth(true));
            float midX = r.x + r.width * 0.5f;
            float midY = r.y + r.height * 0.5f;
            if (_nativeTopFleur != null)
            {
                float fw = 120f;
                float fh = 20f;
                float lineW = Mathf.Max(40f, (r.width - fw) * 0.44f);
                GUI.DrawTexture(new Rect(midX - fw * 0.5f - lineW - 8f, midY, lineW, 1.5f), TaperedRuleTex);
                GUI.DrawTexture(new Rect(midX + fw * 0.5f + 8f, midY, lineW, 1.5f), TaperedRuleTex);
                DrawSprite(new Rect(midX - fw * 0.5f, midY - fh * 0.5f, fw, fh), _nativeTopFleur);
            }
            else
            {
                GUI.DrawTexture(new Rect(r.x + 28f, midY, r.width - 56f, 1.5f), TaperedGoldRuleTex);
            }
        }

        public static void DrawTaperedDivider(float inset = 24f, bool gold = false)
        {
            Rect r = GUILayoutUtility.GetRect(10f, 4f, GUILayout.ExpandWidth(true));
            float w = Mathf.Max(20f, r.width - inset * 2f);
            GUI.DrawTexture(new Rect(r.x + inset, r.y + 1.5f, w, 1.5f), gold ? TaperedGoldRuleTex : TaperedRuleTex);
        }

        public static bool DrawFlourishButton(string label, bool active, params GUILayoutOption[] options)
        {
            bool clicked = GUILayout.Button(label, MenuAction, options);
            Rect r = GUILayoutUtility.GetLastRect();
            bool hov = r.Contains(Event.current.mousePosition);
            if (active || hov)
            {
                GUI.DrawTexture(new Rect(r.x + 14f, r.yMax - 2f, Mathf.Max(20f, r.width - 28f), 1.5f), TaperedGoldRuleTex);
                if (_nativeCursorLeft != null)
                    DrawSprite(new Rect(r.x - 10f, r.y + r.height * 0.5f - 10f, 20f, 20f), _nativeCursorLeft);
                if (_nativeCursorRight != null)
                    DrawSprite(new Rect(r.xMax - 10f, r.y + r.height * 0.5f - 10f, 20f, 20f), _nativeCursorRight);
            }
            return clicked;
        }

        public static void DrawPortraitBox(Rect rect, Sprite icon)
        {
            GUI.DrawTexture(rect, PortraitFrameTex);
            if (icon != null)
            {
                Rect inner = new Rect(rect.x + 2f, rect.y + 2f, rect.width - 4f, rect.height - 4f);
                ChallengeEnemyVault.DrawSpriteInRect(inner, icon);
            }
        }

        public static void DrawSprite(Rect rect, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return;
            try
            {
                Texture2D tex = sprite.texture;
                Rect tr = sprite.textureRect;
                Rect uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
                GUI.DrawTextureWithTexCoords(rect, tex, uv, true);
            }
            catch { }
        }

        private static Texture2D MakeTex(Color col)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.SetPixels(new[] { col, col, col, col });
            t.Apply();
            UnityEngine.Object.DontDestroyOnLoad(t);
            return t;
        }

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            const int s = 12;
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    bool edge = x == 0 || y == 0 || x == s - 1 || y == s - 1;
                    t.SetPixel(x, y, edge ? border : fill);
                }
            }
            t.Apply();
            UnityEngine.Object.DontDestroyOnLoad(t);
            return t;
        }

        private static Texture2D MakeVerticalGradientTex(Color top, Color bottom)
        {
            const int h = 32;
            var t = new Texture2D(1, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float f = y / (float)(h - 1);
                t.SetPixel(0, y, Color.Lerp(bottom, top, f));
            }
            t.Apply();
            UnityEngine.Object.DontDestroyOnLoad(t);
            return t;
        }

        private static Texture2D MakeTaperedLineTex(Color col)
        {
            const int w = 128;
            var t = new Texture2D(w, 2, TextureFormat.RGBA32, false);
            for (int x = 0; x < w; x++)
            {
                float norm = (x / (float)(w - 1)) * 2f - 1f;
                float a = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(norm)), 0.85f);
                Color c = new Color(col.r, col.g, col.b, col.a * a);
                t.SetPixel(x, 0, c);
                t.SetPixel(x, 1, c);
            }
            t.Apply();
            UnityEngine.Object.DontDestroyOnLoad(t);
            return t;
        }
    }
}
