// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using SilkSongGodHome.Audio;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hk1;
using SilkSongGodHome.Hub;
using UnityEngine;
using UnityEngine.UI;

namespace SilkSongGodHome.UI
{
    public enum GodhomeTab
    {
        HallOfGods = 0,
        Pantheons = 1,
        Loadout = 2
    }

    /// <summary>
    /// Authentic Hollow Knight: Silksong Pause / Main / Options Menu styled Godhome UI:
    /// - Full-screen deep midnight velvet scrim with subtle vertical vignette (matching Silksong's ESC / Options overlay)
    /// - Real in-game Silksong serif menu font, TopFleur ornamental filigree divider, and flanking CursorLeft/CursorRight flourishes
    /// - Clean borderless monochrome-ivory & antique-pearl aesthetic (zero clunky opaque IMGUI boxes!)
    /// - Two-column Silksong Options layout for Loadout & Settings, illustrated Hall of Gods, and Pantheon I–VI guide
    /// </summary>
    public class GodhomeUI : MonoBehaviour
    {
        public static GodhomeUI Instance { get; private set; }

        public bool IsMenuOpen { get; private set; }
        private bool _showHudOverlay = false; // Hidden by default — toggle anytime with [F1]
        private GodhomeTab _activeTab = GodhomeTab.HallOfGods;
        private string _focusedPantheonId;
        private int _categoryFilter = -1; // -1 = All
        private string _searchFilter = "";
        private string _hk1PathInput;
        private string _importSavePathInput = "";
        private PantheonBindings _selectedBindings = PantheonBindings.None;
        private Vector2 _bossScrollPos;
        private Vector2 _pantheonScrollPos;
        private Vector2 _optionsScrollPos;
        private int _devJumpPantheonIdx = 5; // Default to Pantheon V (56 bosses)
        private int _devJumpBossIdx = 0;

        // Cached native Silksong UI assets (borrowed read-only from UIManager!)
        private bool _nativeAssetsChecked;
        private Font _silksongTitleFont;
        private Font _silksongBodyFont;
        private Sprite _nativeTopFleur;
        private Sprite _nativeCursorLeft;
        private Sprite _nativeCursorRight;
        private GodhomeLanguage _lastStyledLang = (GodhomeLanguage)(-1);

        // Procedural Silksong monochrome-ivory & velvet textures
        private bool _stylesReady;
        private Texture2D _scrimTex;
        private Texture2D _vignetteTopTex;
        private Texture2D _vignetteBotTex;
        private Texture2D _taperedRuleTex;
        private Texture2D _taperedGoldRuleTex;
        private Texture2D _hairlineTex;
        private Texture2D _rowNormalTex;
        private Texture2D _rowHoverTex;
        private Texture2D _rowLockedTex;
        private Texture2D _portraitFrameTex;
        private Texture2D _pillNormalTex;
        private Texture2D _pillHoverTex;
        private Texture2D _pillActiveTex;
        private Texture2D _pillLockedTex;
        private Texture2D _transparentTex;
        private Texture2D _fieldBgTex;
        private Texture2D _sliderTrackTex;
        private Texture2D _sliderThumbTex;
        private Texture2D _toastBgTex;

        // Styles
        private GUIStyle _titleStyle;
        private GUIStyle _titleShadowStyle;
        private GUIStyle _subtitleStyle;
        private GUIStyle _sectionTitleStyle;
        private GUIStyle _tabNormalStyle;
        private GUIStyle _tabActiveStyle;
        private GUIStyle _menuActionStyle;
        private GUIStyle _cardStyle;
        private GUIStyle _lockedCardStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _lockedHeaderStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _optionLabelStyle;
        private GUIStyle _optionValueStyle;
        private GUIStyle _descStyle;
        private GUIStyle _mutedStyle;
        private GUIStyle _pillBtnStyle;
        private GUIStyle _pillActiveBtnStyle;
        private GUIStyle _pillLockedBtnStyle;
        private GUIStyle _textFieldStyle;
        private GUIStyle _bannerTitleStyle;
        private GUIStyle _bannerSubStyle;
        private GUIStyle _hudStyle;
        private GUIStyle _pauseTopBtnStyle;
        private GUIStyle _sliderBarStyle;
        private GUIStyle _sliderThumbStyle;

        // Silksong Pause/Options Menu exact monochrome-ivory + antique pearl-gold palette
        private static readonly Color PureIvory = new Color(0.96f, 0.94f, 0.90f, 1f);
        private static readonly Color SoftIvory = new Color(0.84f, 0.81f, 0.77f, 0.90f);
        private static readonly Color PaleGold = new Color(0.94f, 0.84f, 0.56f, 1f);
        private static readonly Color SubtleMuted = new Color(0.66f, 0.64f, 0.66f, 0.90f);
        private static readonly Color LockedTint = new Color(0.76f, 0.44f, 0.46f, 0.92f);

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            try
            {
                if (IsMenuOpen && HeroController.instance != null)
                    HeroController.instance.RemoveInputBlocker(this);
            }
            catch { }
        }

        public void OpenMenuToTab(GodhomeTab tab)
        {
            _focusedPantheonId = null;
            _activeTab = tab;
            SetMenuOpen(true);
        }

        public void OpenFocusedPantheon(string pantheonId)
        {
            _focusedPantheonId = pantheonId;
            _activeTab = GodhomeTab.Pantheons;
            SetMenuOpen(true);
        }

        public void SetMenuOpen(bool open)
        {
            if (IsMenuOpen == open) return;
            IsMenuOpen = open;
            if (!open) _focusedPantheonId = null;

            try
            {
                HarmonyLib.AccessTools.Method(typeof(InputHandler), "SetCursorEnabled")?
                    .Invoke(null, new object[] { open });
            }
            catch { }

            // Closing F6 must release its blocker even if cursor handling fails.
            try
            {
                if (HeroController.instance != null)
                {
                    if (open) HeroController.instance.AddInputBlocker(this);
                    else HeroController.instance.RemoveInputBlocker(this);
                }
            }
            catch { }

            bool keepCursorVisible = open ||
                (GameManager.instance != null && (GameManager.instance.IsGamePaused() || GameManager.instance.IsMenuScene()));
            Cursor.visible = keepCursorVisible;
            Cursor.lockState = keepCursorVisible ? CursorLockMode.None : CursorLockMode.Confined;
        }

        private void LateUpdate()
        {
            if (IsMenuOpen)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private void Update()
        {
            if (!GodhomeManager.IsGodhomeModeActive)
            {
                if (IsMenuOpen) SetMenuOpen(false);
                return;
            }

            if (Challenge.ChallengeArenaEditor.BlocksShortcuts) return;
            if (Input.GetKeyDown(KeyCode.F1))
            {
                _showHudOverlay = !_showHudOverlay;
            }
            else if (Input.GetKeyDown(GodhomePlugin.ToggleMenuKey.Value) && !GodhomePauseMenu.IsCapturingKey)
            {
                SetMenuOpen(!IsMenuOpen);
            }
            else if (GodhomeManager.Instance?.ActivePantheonResult != null &&
                     Time.unscaledTime - GodhomeManager.Instance.ActivePantheonResultShownTime >= 1.0f &&
                     (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                      Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape)))
            {
                GodhomeManager.Instance.DismissPantheonResult();
            }
            else if (IsMenuOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                SetMenuOpen(false);
            }
            else if (!IsMenuOpen &&
                     GodhomeManager.Instance != null &&
                     GodhomeManager.Instance.State == GodhomeRunState.PantheonBenchRest &&
                     GodhomeManager.Instance.ActivePantheon != null &&
                     (GameManager.instance == null || !GameManager.instance.IsGamePaused()) &&
                     (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
            {
                GodhomeManager.Instance.ContinuePantheonFromRest();
            }
        }

        /// <summary>
        /// Borrows Silksong's real Pause/Options Menu serif Font, TopFleur filigree divider sprite,
        /// and CursorLeft/CursorRight selection flourish sprites directly from UIManager!
        /// </summary>
        private void TryBorrowSilksongMenuAssets()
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

        private Font PickSafeFont(Font preferred)
        {
            if (preferred == null) return GUI.skin.font;
            // Ensure Turkish diacritics / Simplified Chinese glyphs render cleanly (never missing boxes!)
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

        private void EnsureStyles()
        {
            TryBorrowSilksongMenuAssets();
            var curLang = GodhomeLocale.Current;
            if (_stylesReady && _lastStyledLang == curLang) return;
            _stylesReady = true;
            _lastStyledLang = curLang;

            if (_scrimTex == null)
            {
                _scrimTex = MakeTex(new Color(0.018f, 0.020f, 0.032f, 0.88f));
                _vignetteTopTex = MakeVerticalGradientTex(new Color(0f, 0f, 0f, 0.65f), new Color(0f, 0f, 0f, 0f));
                _vignetteBotTex = MakeVerticalGradientTex(new Color(0f, 0f, 0f, 0f), new Color(0f, 0f, 0f, 0.72f));
                _taperedRuleTex = MakeTaperedLineTex(new Color(0.95f, 0.93f, 0.88f, 0.72f));
                _taperedGoldRuleTex = MakeTaperedLineTex(new Color(0.95f, 0.84f, 0.52f, 0.85f));
                _hairlineTex = MakeTex(new Color(0.94f, 0.92f, 0.88f, 0.12f));
                _rowNormalTex = MakeBorderedTex(new Color(0.065f, 0.068f, 0.095f, 0.58f), new Color(0.92f, 0.90f, 0.86f, 0.12f));
                _rowHoverTex = MakeBorderedTex(new Color(0.14f, 0.145f, 0.19f, 0.72f), new Color(0.96f, 0.92f, 0.84f, 0.42f));
                _rowLockedTex = MakeBorderedTex(new Color(0.065f, 0.045f, 0.055f, 0.56f), new Color(0.75f, 0.34f, 0.38f, 0.28f));
                _portraitFrameTex = MakeBorderedTex(new Color(0.035f, 0.036f, 0.052f, 0.88f), new Color(0.92f, 0.86f, 0.72f, 0.36f));
                _pillNormalTex = MakeBorderedTex(new Color(0.08f, 0.085f, 0.115f, 0.65f), new Color(0.92f, 0.90f, 0.86f, 0.24f));
                _pillHoverTex = MakeBorderedTex(new Color(0.96f, 0.93f, 0.86f, 0.16f), new Color(0.98f, 0.95f, 0.88f, 0.78f));
                _pillActiveTex = MakeBorderedTex(new Color(0.92f, 0.80f, 0.46f, 0.22f), new Color(0.96f, 0.86f, 0.56f, 0.88f));
                _pillLockedTex = MakeBorderedTex(new Color(0.07f, 0.055f, 0.065f, 0.45f), new Color(0.65f, 0.32f, 0.35f, 0.32f));
                _transparentTex = MakeTex(new Color(0f, 0f, 0f, 0f));
                _fieldBgTex = MakeBorderedTex(new Color(0.045f, 0.048f, 0.070f, 0.85f), new Color(0.92f, 0.90f, 0.86f, 0.28f));
                _sliderTrackTex = MakeTex(new Color(0.92f, 0.90f, 0.86f, 0.24f));
                _sliderThumbTex = MakeBorderedTex(new Color(0.96f, 0.93f, 0.86f, 0.95f), new Color(0.95f, 0.84f, 0.52f, 1f));
                _toastBgTex = MakeBorderedTex(new Color(0.025f, 0.027f, 0.042f, 0.88f), new Color(0.94f, 0.90f, 0.82f, 0.34f));
            }

            Font titleFont = PickSafeFont(_silksongTitleFont);
            Font bodyFont = PickSafeFont(_silksongBodyFont);

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 27,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PureIvory }
            };

            _titleShadowStyle = new GUIStyle(_titleStyle)
            {
                normal = { textColor = new Color(0f, 0f, 0f, 0.75f) }
            };

            _subtitleStyle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PaleGold }
            };

            _sectionTitleStyle = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 15,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PureIvory }
            };

            _tabNormalStyle = new GUIStyle(GUI.skin.button)
            {
                font = titleFont,
                fontSize = 14,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = _transparentTex, textColor = SoftIvory },
                hover = { background = _transparentTex, textColor = Color.white },
                active = { background = _transparentTex, textColor = PaleGold },
                padding = new RectOffset(14, 14, 6, 6)
            };

            _tabActiveStyle = new GUIStyle(_tabNormalStyle)
            {
                normal = { background = _transparentTex, textColor = Color.white },
                hover = { background = _transparentTex, textColor = Color.white }
            };

            _menuActionStyle = new GUIStyle(GUI.skin.button)
            {
                font = titleFont,
                fontSize = 15,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = _transparentTex, textColor = PureIvory },
                hover = { background = _transparentTex, textColor = Color.white },
                active = { background = _transparentTex, textColor = PaleGold },
                padding = new RectOffset(18, 18, 6, 6)
            };

            _cardStyle = new GUIStyle(GUI.skin.box)
            {
                font = bodyFont,
                normal = { background = _rowNormalTex, textColor = PureIvory },
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(14, 14, 11, 15),
                margin = new RectOffset(0, 0, 5, 5)
            };

            _lockedCardStyle = new GUIStyle(_cardStyle)
            {
                normal = { background = _rowLockedTex, textColor = SubtleMuted }
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 14,
                fontStyle = FontStyle.Normal,
                padding = new RectOffset(0, 0, 1, 4),
                clipping = TextClipping.Overflow,
                normal = { textColor = PureIvory }
            };

            _lockedHeaderStyle = new GUIStyle(_headerStyle)
            {
                normal = { textColor = LockedTint }
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 12,
                wordWrap = true,
                padding = new RectOffset(0, 0, 2, 5),
                clipping = TextClipping.Overflow,
                normal = { textColor = PureIvory }
            };

            _optionLabelStyle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = true,
                padding = new RectOffset(0, 0, 2, 4),
                normal = { textColor = PureIvory }
            };

            _optionValueStyle = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PaleGold }
            };

            _descStyle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 12,
                wordWrap = true,
                padding = new RectOffset(0, 0, 2, 6),
                clipping = TextClipping.Overflow,
                normal = { textColor = SoftIvory }
            };

            _mutedStyle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 11,
                wordWrap = true,
                padding = new RectOffset(0, 0, 2, 6),
                clipping = TextClipping.Overflow,
                normal = { textColor = SubtleMuted }
            };

            _pillBtnStyle = new GUIStyle(GUI.skin.button)
            {
                font = bodyFont,
                fontSize = 12,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _pillNormalTex, textColor = PureIvory },
                hover = { background = _pillHoverTex, textColor = Color.white },
                active = { background = _pillActiveTex, textColor = PaleGold },
                padding = new RectOffset(10, 10, 5, 5)
            };

            _pillActiveBtnStyle = new GUIStyle(_pillBtnStyle)
            {
                normal = { background = _pillActiveTex, textColor = PaleGold },
                hover = { background = _pillHoverTex, textColor = Color.white }
            };

            _pillLockedBtnStyle = new GUIStyle(_pillBtnStyle)
            {
                normal = { background = _pillLockedTex, textColor = LockedTint },
                hover = { background = _pillLockedTex, textColor = LockedTint },
                active = { background = _pillLockedTex, textColor = LockedTint }
            };

            _textFieldStyle = new GUIStyle(GUI.skin.textField)
            {
                font = bodyFont,
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                border = new RectOffset(2, 2, 2, 2),
                normal = { background = _fieldBgTex, textColor = PureIvory },
                focused = { background = _rowHoverTex, textColor = Color.white },
                hover = { background = _fieldBgTex, textColor = Color.white },
                padding = new RectOffset(8, 8, 4, 4)
            };

            _bannerTitleStyle = new GUIStyle(GUI.skin.label)
            {
                font = titleFont,
                fontSize = 24,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = PureIvory }
            };

            _bannerSubStyle = new GUIStyle(GUI.skin.label)
            {
                font = bodyFont,
                fontSize = 14,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = SoftIvory }
            };

            _hudStyle = new GUIStyle(GUI.skin.box)
            {
                font = bodyFont,
                normal = { background = _toastBgTex, textColor = PureIvory },
                border = new RectOffset(2, 2, 2, 2),
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(12, 12, 6, 6)
            };

            _pauseTopBtnStyle = new GUIStyle(GUI.skin.button)
            {
                font = titleFont,
                fontSize = 14,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = _transparentTex, textColor = PureIvory },
                hover = { background = _transparentTex, textColor = Color.white },
                active = { background = _transparentTex, textColor = PaleGold },
                padding = new RectOffset(16, 16, 4, 4)
            };

            _sliderBarStyle = new GUIStyle(GUI.skin.horizontalSlider)
            {
                normal = { background = _sliderTrackTex },
                fixedHeight = 4,
                margin = new RectOffset(4, 4, 12, 8)
            };

            _sliderThumbStyle = new GUIStyle(GUI.skin.horizontalSliderThumb)
            {
                normal = { background = _sliderThumbTex },
                hover = { background = _sliderThumbTex },
                active = { background = _sliderThumbTex },
                fixedWidth = 12,
                fixedHeight = 16
            };
        }

        private static Texture2D MakeTex(Color col)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.SetPixels(new[] { col, col, col, col });
            t.Apply();
            return t;
        }

        private static Texture2D MakeVerticalGradientTex(Color top, Color bottom)
        {
            const int h = 32;
            var t = new Texture2D(2, h, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < h; y++)
            {
                float u = y / (float)(h - 1);
                Color c = Color.Lerp(bottom, top, u);
                t.SetPixel(0, y, c);
                t.SetPixel(1, y, c);
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeTaperedLineTex(Color peakColor)
        {
            const int w = 128;
            var t = new Texture2D(w, 2, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            for (int x = 0; x < w; x++)
            {
                float norm = (x / (float)(w - 1)) * 2f - 1f; // -1..1
                float falloff = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(norm)), 1.45f);
                Color c = new Color(peakColor.r, peakColor.g, peakColor.b, peakColor.a * falloff);
                t.SetPixel(x, 0, c);
                t.SetPixel(x, 1, c);
            }
            t.Apply();
            return t;
        }

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            const int s = 8;
            var t = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    bool isEdge = x == 0 || y == 0 || x == s - 1 || y == s - 1;
                    px[y * s + x] = isEdge ? border : fill;
                }
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        private static void DrawRawSprite(Rect dest, Sprite sprite, Color tint)
        {
            if (sprite == null || sprite.texture == null) return;
            Texture tex = sprite.texture;
            Rect tr = sprite.textureRect;
            if (tr.width <= 0.5f || tr.height <= 0.5f || tex.width <= 0 || tex.height <= 0) return;

            Rect uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
            Color prev = GUI.color;
            GUI.color = tint;
            GUI.DrawTextureWithTexCoords(dest, tex, uv, true);
            GUI.color = prev;
        }

        /// <summary>
        /// Draws Silksong's authentic Pause/Options Menu TopFleur ornamental divider
        /// (using the game's real TopFleur sprite when available, or a tapered ivory filigree fallback).
        /// </summary>
        private void DrawTopFleurDivider(float width)
        {
            if (_nativeTopFleur != null && _nativeTopFleur.texture != null)
            {
                float aspect = _nativeTopFleur.textureRect.width / Mathf.Max(1f, _nativeTopFleur.textureRect.height);
                float drawH = 22f;
                float drawW = Mathf.Min(width * 0.72f, drawH * aspect);
                Rect r = GUILayoutUtility.GetRect(width, drawH, GUILayout.ExpandWidth(true));
                Rect spriteRect = new Rect(r.x + (r.width - drawW) * 0.5f, r.y, drawW, drawH);
                DrawRawSprite(spriteRect, _nativeTopFleur, new Color(0.96f, 0.94f, 0.90f, 0.86f));
                return;
            }

            Rect lineRect = GUILayoutUtility.GetRect(1, 14, GUILayout.ExpandWidth(true));
            float midY = lineRect.y + 7f;
            float lineW = Mathf.Min(lineRect.width - 32f, 520f);
            float lx = lineRect.x + (lineRect.width - lineW) * 0.5f;
            GUI.DrawTexture(new Rect(lx, midY, lineW, 1.5f), _taperedRuleTex);
            var prevAlign = _subtitleStyle.alignment;
            _subtitleStyle.alignment = TextAnchor.MiddleCenter;
            GUI.Label(new Rect(lineRect.x, lineRect.y - 2f, lineRect.width, 18f), "❖", _subtitleStyle);
            _subtitleStyle.alignment = prevAlign;
        }

        private void DrawTaperedDivider(float margin = 0f, bool gold = false)
        {
            Rect r = GUILayoutUtility.GetRect(1, 5, GUILayout.ExpandWidth(true));
            float x = r.x + margin;
            float w = Mathf.Max(4f, r.width - margin * 2f);
            GUI.DrawTexture(new Rect(x, r.y + 2f, w, 1.5f), gold ? _taperedGoldRuleTex : _taperedRuleTex);
        }

        private void DrawHairline()
        {
            Rect r = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
            GUI.DrawTexture(r, _hairlineTex);
        }

        /// <summary>
        /// Draws a Silksong Pause/Main Menu style borderless text button that reveals flanking
        /// CursorLeft / CursorRight selection flourishes (and optional luminous underline) on hover/active!
        /// </summary>
        private bool DrawSilksongMenuButton(string label, bool isActive, GUIStyle style, params GUILayoutOption[] options)
        {
            Rect rect = GUILayoutUtility.GetRect(new GUIContent(label), style, options);
            bool hovered = rect.Contains(Event.current.mousePosition);
            bool showFlourish = hovered || isActive;

            if (showFlourish)
            {
                Vector2 textSize = style.CalcSize(new GUIContent(label));
                float halfText = textSize.x * 0.5f;
                float cx = rect.x + rect.width * 0.5f;
                float cy = rect.y + rect.height * 0.5f;

                if (_nativeCursorLeft != null && _nativeCursorRight != null)
                {
                    float fh = Mathf.Min(20f, rect.height - 6f);
                    float fwL = fh * (_nativeCursorLeft.textureRect.width / Mathf.Max(1f, _nativeCursorLeft.textureRect.height));
                    float fwR = fh * (_nativeCursorRight.textureRect.width / Mathf.Max(1f, _nativeCursorRight.textureRect.height));
                    Color tint = hovered ? Color.white : new Color(0.95f, 0.88f, 0.72f, 0.82f);
                    DrawRawSprite(new Rect(cx - halfText - fwL - 8f, cy - fh * 0.5f, fwL, fh), _nativeCursorLeft, tint);
                    DrawRawSprite(new Rect(cx + halfText + 8f, cy - fh * 0.5f, fwR, fh), _nativeCursorRight, tint);
                }
                else
                {
                    var prevAlign = _subtitleStyle.alignment;
                    _subtitleStyle.alignment = TextAnchor.MiddleCenter;
                    GUI.Label(new Rect(cx - halfText - 22f, rect.y, 18f, rect.height), "›", _subtitleStyle);
                    GUI.Label(new Rect(cx + halfText + 4f, rect.y, 18f, rect.height), "‹", _subtitleStyle);
                    _subtitleStyle.alignment = prevAlign;
                }

                if (isActive)
                {
                    float ulW = Mathf.Min(rect.width - 16f, textSize.x + 28f);
                    GUI.DrawTexture(new Rect(cx - ulW * 0.5f, rect.yMax - 2f, ulW, 1.5f), _taperedGoldRuleTex);
                }
            }

            return GUI.Button(rect, label, style);
        }

        private void DrawSpriteInFrame(Rect frameRect, Sprite sprite)
        {
            GUI.DrawTexture(frameRect, _portraitFrameTex);
            if (sprite == null || sprite.texture == null)
            {
                var oldAlign = _mutedStyle.alignment;
                _mutedStyle.alignment = TextAnchor.MiddleCenter;
                GUI.Label(frameRect, "◆", _mutedStyle);
                _mutedStyle.alignment = oldAlign;
                return;
            }

            Texture tex = sprite.texture;
            Rect tr = sprite.textureRect;
            if (tr.width <= 0.5f || tr.height <= 0.5f || tex.width <= 0 || tex.height <= 0) return;

            Rect uv = new Rect(
                tr.x / tex.width,
                tr.y / tex.height,
                tr.width / tex.width,
                tr.height / tex.height);

            float pad = 4f;
            float availW = Mathf.Max(4f, frameRect.width - pad * 2f);
            float availH = Mathf.Max(4f, frameRect.height - pad * 2f);
            float aspect = tr.width / tr.height;

            float drawW, drawH;
            if (availW / availH > aspect)
            {
                drawH = availH;
                drawW = drawH * aspect;
            }
            else
            {
                drawW = availW;
                drawH = drawW / aspect;
            }

            Rect drawRect = new Rect(
                frameRect.x + (frameRect.width - drawW) * 0.5f,
                frameRect.y + (frameRect.height - drawH) * 0.5f,
                drawW,
                drawH);

            GUI.DrawTextureWithTexCoords(drawRect, tex, uv, true);
        }

        private void OnGUI()
        {
            if (!GodhomeManager.IsGodhomeModeActive) return;
            EnsureStyles();

            var mgr = GodhomeManager.Instance;
            if (mgr == null) return;

            var gm = GameManager.instance;
            var uim = UIManager.instance;
            bool isGameplay = gm != null && gm.IsGameplayScene() && !gm.IsInSceneTransition;
            bool isGamePaused = (gm != null && gm.IsGamePaused()) ||
                (uim != null && uim.uiState != GlobalEnums.UIState.PLAYING);
            bool isStrictlyInPauseMenu =
                isGameplay &&
                gm.GameState == GlobalEnums.GameState.PAUSED &&
                uim != null && uim.uiState == GlobalEnums.UIState.PAUSED &&
                !GodhomePauseMenu.IsAnyGodhomeScreenOpen;
            bool inHk1NativeHub = Hk1Bridge.IsHk1GodhomeActive && Hk1Bridge.IsCurrentlyInHk1Scene();
            bool hideGuiHints = GodhomePlugin.HideLegacyGuiHints;
            bool hideAllHintsAndHub = GodhomePlugin.HideAllLegacyHintsAndHub;

            if (isStrictlyInPauseMenu && !IsMenuOpen && !hideGuiHints)
            {
                DrawSilksongPauseMenuButton();
            }

            if (mgr.ActivePantheonResult != null && !IsMenuOpen)
            {
                DrawPantheonResultScreen(mgr, mgr.ActivePantheonResult);
            }

            // Only show the standalone "Press Enter to Continue" rest bar when HK1 Godhome is NOT active
            // and GUI hints are not hidden (pressing Enter still works regardless!).
            if (mgr.State == GodhomeRunState.PantheonBenchRest && mgr.ActivePantheon != null && !IsMenuOpen &&
                !Hk1Bridge.IsHk1GodhomeActive && !hideGuiHints)
            {
                DrawPantheonRestBar(mgr);
            }

            if (!isGamePaused && isGameplay)
            {
                if (mgr.IsInGodhomeFight && mgr.CurrentBoss != null)
                {
                    if (_showHudOverlay)
                        DrawLiveFightHud(mgr);
                    else if (mgr.DeveloperModeEnabled && !hideGuiHints)
                        DrawDevModeCornerBadge(mgr);
                }

                if (mgr.IsInHubScene && !inHk1NativeHub && !IsMenuOpen && !hideAllHintsAndHub &&
                    (mgr.State == GodhomeRunState.IdleInHub || mgr.State == GodhomeRunState.PantheonBenchRest))
                {
                    DrawWorldMonumentLabels(mgr);
                    if (mgr.State == GodhomeRunState.IdleInHub && !hideGuiHints)
                    {
                        DrawHubPrompt(mgr);
                    }
                }
                else if (mgr.IsInHubScene && mgr.DeveloperModeEnabled && !IsMenuOpen && !_showHudOverlay && !hideGuiHints)
                {
                    DrawDevModeCornerBadge(mgr);
                }

                if (mgr.ActiveBanner != null && !hideGuiHints)
                {
                    DrawBanner(mgr.ActiveBanner);
                }
            }

            if (IsMenuOpen)
            {
                DrawGodhomeMenu(mgr);
            }
        }

        private void DrawSilksongPauseMenuButton()
        {
            float w1 = 290f;
            float w2 = 168f;
            float gap = 14f;
            float totalW = w1 + gap + w2;
            float h = 32f;
            float x = (Screen.width - totalW) * 0.5f;
            float y = 16f;

            GUI.DrawTexture(new Rect(x - 16f, y - 2f, totalW + 32f, h + 6f), _toastBgTex);
            GUI.DrawTexture(new Rect(x, y, totalW, 1.5f), _taperedRuleTex);

            Rect r1 = new Rect(x, y + 2f, w1, h);
            bool hov1 = r1.Contains(Event.current.mousePosition);
            if (hov1) GUI.DrawTexture(new Rect(r1.x + 24f, r1.yMax - 2f, r1.width - 48f, 1.5f), _taperedGoldRuleTex);
            if (GUI.Button(r1, string.Format(GodhomeLocale.T("PAUSE_MENU_BTN"), GodhomePlugin.ToggleMenuKey.Value), _pauseTopBtnStyle))
            {
                SetMenuOpen(true);
            }

            string hudState = _showHudOverlay ? "ON" : "OFF";
            Rect r2 = new Rect(x + w1 + gap, y + 2f, w2, h);
            bool hov2 = r2.Contains(Event.current.mousePosition);
            if (hov2) GUI.DrawTexture(new Rect(r2.x + 18f, r2.yMax - 2f, r2.width - 36f, 1.5f), _taperedGoldRuleTex);
            if (GUI.Button(r2, string.Format(GodhomeLocale.T("PAUSE_HUD_BTN"), "F1", hudState), _pauseTopBtnStyle))
            {
                _showHudOverlay = !_showHudOverlay;
            }

            GUI.DrawTexture(new Rect(x, y + h + 3f, totalW, 1.5f), _taperedRuleTex);
        }

        private void DrawDevModeCornerBadge(GodhomeManager mgr)
        {
            if (!mgr.DeveloperModeEnabled) return;
            bool godOn = mgr.IsGodModeEnabled;
            string label = godOn
                ? $"{GodhomeLocale.T("DEV_BADGE")}  |  ★ GOD MODE"
                : GodhomeLocale.T("DEV_BADGE");
            float w = godOn ? 248f : 158f;
            if (GUI.Button(new Rect(Screen.width - w - 16f, 14f, w, 28f), label, godOn ? _pillActiveBtnStyle : _pillBtnStyle))
            {
                OpenMenuToTab(GodhomeTab.Loadout);
            }
        }

        private void DrawPantheonResultScreen(GodhomeManager mgr, PantheonResultData res)
        {
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _scrimTex);

            float w = 580f;
            float h = 310f;
            float x = (Screen.width - w) * 0.5f;
            float y = (Screen.height - h) * 0.5f;

            GUI.DrawTexture(new Rect(x, y, w, h), _toastBgTex);
            GUI.DrawTexture(new Rect(x + 28f, y + 12f, w - 56f, 1.5f), _taperedGoldRuleTex);
            GUI.DrawTexture(new Rect(x + 28f, y + h - 14f, w - 56f, 1.5f), _taperedGoldRuleTex);

            GUI.Label(new Rect(x + 20f, y + 26f, w - 40f, 36f), $"PANTHEON {res.RomanNumeral} CONQUERED", _bannerTitleStyle);
            GUI.Label(new Rect(x + 20f, y + 64f, w - 40f, 24f), res.PantheonName.ToUpperInvariant(), _subtitleStyle);

            string bindingsText = res.Bindings == PantheonBindings.All ? "ALL 4 BINDINGS"
                : res.Bindings == PantheonBindings.None ? "None"
                : res.Bindings.ToString();

            var oldAlign = _labelStyle.alignment;
            _labelStyle.alignment = TextAnchor.MiddleCenter;
            GUI.Label(new Rect(x + 20f, y + 108f, w - 40f, 24f), $"Bosses Vanquished:  {res.BossesDefeated}   •   Clear Time:  {GodhomeManager.FormatTime(res.TotalTime)}", _labelStyle);
            GUI.Label(new Rect(x + 20f, y + 138f, w - 40f, 24f), $"Crest:  {res.CrestName}   •   Bindings:  {bindingsText}", _labelStyle);
            _labelStyle.alignment = oldAlign;

            if (res.Hitless || res.Bindings == PantheonBindings.All)
            {
                string glory = (res.Hitless && res.Bindings == PantheonBindings.All) ? "★ HITLESS  •  ALL BINDINGS ASCENSION ★"
                    : res.Hitless ? "★ HITLESS ASCENSION ★"
                    : "✦ ALL BINDINGS MASTERED ✦";
                var oldHAlign = _subtitleStyle.alignment;
                _subtitleStyle.alignment = TextAnchor.MiddleCenter;
                GUI.Label(new Rect(x + 20f, y + 178f, w - 40f, 26f), glory, _subtitleStyle);
                _subtitleStyle.alignment = oldHAlign;
            }

            // 1.0 second dismiss guard so mashing keys right after the final boss never skips the summary!
            bool canDismiss = Time.unscaledTime - mgr.ActivePantheonResultShownTime >= 1.0f;
            if (canDismiss)
            {
                if (GUI.Button(new Rect(x + (w - 220f) * 0.5f, y + 228f, 220f, 38f), "CONTINUE  [ENTER]", _menuActionStyle))
                {
                    mgr.DismissPantheonResult();
                }
            }
            else
            {
                var oldMa = _mutedStyle.alignment;
                _mutedStyle.alignment = TextAnchor.MiddleCenter;
                GUI.Label(new Rect(x + (w - 220f) * 0.5f, y + 236f, 220f, 24f), "...", _mutedStyle);
                _mutedStyle.alignment = oldMa;
            }
        }

        private void DrawLiveFightHud(GodhomeManager mgr)
        {
            string modeLabel = mgr.ActivePantheon != null
                ? $"PANTHEON {mgr.ActivePantheon.RomanNumeral} ({mgr.CurrentPantheonBossIndex + 1}/{mgr.ActivePantheon.BossIds.Length})"
                : $"HALL OF GODS — {mgr.CurrentDifficulty.ToString().ToUpperInvariant()}";

            string hitless = !mgr.TookDamageInFight ? " | ★ HITLESS" : "";
            string text = $"{modeLabel}  •  {mgr.CurrentBoss.DisplayName}  •  {GodhomeManager.FormatTime(mgr.FightElapsed)}{hitless}  [{GodhomePlugin.QuickReturnHubKey.Value}: Atrium]";

            bool devOn = mgr.DeveloperModeEnabled;
            float devW = devOn ? (mgr.IsGodModeEnabled ? 248f : 158f) : 0f;
            float gap = devOn ? 8f : 0f;
            float w = Mathf.Min(Screen.width - 420f - devW - gap, 680f);
            float startX = Screen.width - w - devW - gap - 16f;
            GUI.Box(new Rect(startX, 14f, w, 32f), text, _hudStyle);

            if (devOn)
            {
                DrawDevModeCornerBadge(mgr);
            }
        }

        private void DrawPantheonRestBar(GodhomeManager mgr)
        {
            float w = 620f;
            float x = (Screen.width - w) * 0.5f;
            Rect box = new Rect(x, 18, w, 92);
            GUI.DrawTexture(box, _toastBgTex);
            GUI.DrawTexture(new Rect(x + 24f, 22f, w - 48f, 1.5f), _taperedRuleTex);

            var nextBoss = mgr.CurrentPantheonBossIndex < mgr.ActivePantheon.BossIds.Length
                ? BossCatalog.GetById(mgr.ActivePantheon.BossIds[mgr.CurrentPantheonBossIndex])
                : null;

            GUI.Label(new Rect(x + 12, 26, w - 24, 24),
                $"PANTHEON {mgr.ActivePantheon.RomanNumeral} — REST SANCTUARY ({mgr.CurrentPantheonBossIndex}/{mgr.ActivePantheon.BossIds.Length})",
                _sectionTitleStyle);

            if (GUI.Button(new Rect(x + 20, 60, 390, 34),
                $"[ENTER]  CONTINUE → {nextBoss?.DisplayName ?? "Next Boss"}", _pillActiveBtnStyle))
            {
                SetMenuOpen(false);
                mgr.ContinuePantheonFromRest();
            }

            if (GUI.Button(new Rect(x + 422, 60, 178, 34), "ABORT PANTHEON", _pillBtnStyle))
            {
                SetMenuOpen(false);
                mgr.AbortToHub("Pantheon aborted");
            }
        }

        private void DrawWorldMonumentLabels(GodhomeManager mgr)
        {
            var cam = Camera.main;
            if (cam == null) return;

            var progress = mgr.CurrentProgress;
            var shrines = GodhomeHubBuilder.ActiveShrines;
            for (int i = 0; i < shrines.Count; i++)
            {
                var s = shrines[i];
                if (s == null || !s.gameObject.activeInHierarchy) continue;

                Vector3 worldPos = s.transform.position + new Vector3(0f, s.LabelHeightOffset, 0f);
                Vector3 sp = cam.WorldToScreenPoint(worldPos);
                if (sp.z <= 0f || sp.x < -120f || sp.x > Screen.width + 120f || sp.y < -60f || sp.y > Screen.height + 60f)
                    continue;

                float guiX = sp.x;
                float guiY = Screen.height - sp.y;
                bool isNearby = GodhomeHubBuilder.CurrentNearbyShrine == s;

                string badge = "";
                if (!string.IsNullOrEmpty(s.TargetPantheonId) && progress != null)
                {
                    var rec = progress.GetOrCreatePantheon(s.TargetPantheonId);
                    if (rec.Cleared) badge = " ★";
                    else if (!PantheonCatalog.IsPantheonUnlocked(s.TargetPantheonId, progress)) badge = " [LOCKED]";
                }

                string labelText = s.ShortLabel + badge;
                var oldAlign = _headerStyle.alignment;
                var oldSize = _headerStyle.fontSize;
                var oldWrap = _headerStyle.wordWrap;
                _headerStyle.alignment = TextAnchor.MiddleCenter;
                _headerStyle.fontSize = isNearby ? 13 : 11;
                _headerStyle.wordWrap = false;

                float textW = _headerStyle.CalcSize(new GUIContent(labelText)).x;
                float w = Mathf.Max(isNearby ? 196f : 148f, textW + 28f);
                float h = isNearby ? 46f : 28f;
                Rect r = new Rect(guiX - w * 0.5f, guiY - h * 0.5f, w, h);

                GUI.DrawTexture(r, _toastBgTex);
                GUI.DrawTexture(new Rect(r.x + 12f, r.y + 2f, r.width - 24f, 1.5f), _taperedRuleTex);

                GUI.Label(new Rect(r.x + 6f, r.y + 4f, r.width - 12f, 22f), labelText, _headerStyle);
                _headerStyle.alignment = oldAlign;
                _headerStyle.fontSize = oldSize;
                _headerStyle.wordWrap = oldWrap;

                if (isNearby)
                {
                    var oldMAlign = _mutedStyle.alignment;
                    var oldMWrap = _mutedStyle.wordWrap;
                    _mutedStyle.alignment = TextAnchor.MiddleCenter;
                    _mutedStyle.wordWrap = false;
                    GUI.Label(new Rect(r.x + 6f, r.y + 24f, r.width - 12f, 18f), "[E / W / UP]  Interact", _mutedStyle);
                    _mutedStyle.alignment = oldMAlign;
                    _mutedStyle.wordWrap = oldMWrap;
                }
            }
        }

        private void DrawHubPrompt(GodhomeManager mgr)
        {
            bool devOn = mgr.DeveloperModeEnabled;
            float devW = devOn ? (mgr.IsGodModeEnabled ? 248f : 158f) : 0f;
            float gap = devOn ? 8f : 0f;

            if (_showHudOverlay)
            {
                float hw = 340f;
                Rect hintRect = new Rect(Screen.width - hw - devW - gap - 16f, 14f, hw, 30f);
                GUI.Box(hintRect, $"GODHOME ATRIUM  •  [{GodhomePlugin.ToggleMenuKey.Value}] Menu  •  [F1] Hide", _hudStyle);
            }

            if (devOn)
            {
                DrawDevModeCornerBadge(mgr);
            }

            var shrine = GodhomeHubBuilder.CurrentNearbyShrine;
            if (shrine != null)
            {
                string titleText = $"[UP / E]  {shrine.ShrineTitle}";
                string hintText = shrine.PromptHint ?? "";

                var oldAlign = _headerStyle.alignment;
                var oldWrap = _headerStyle.wordWrap;
                _headerStyle.alignment = TextAnchor.MiddleCenter;
                _headerStyle.wordWrap = false;

                var oldMAlign = _mutedStyle.alignment;
                var oldMWrap = _mutedStyle.wordWrap;
                _mutedStyle.alignment = TextAnchor.MiddleCenter;
                _mutedStyle.wordWrap = false;

                float titleW = _headerStyle.CalcSize(new GUIContent(titleText)).x;
                float hintW = _mutedStyle.CalcSize(new GUIContent(hintText)).x;
                float w = Mathf.Clamp(Mathf.Max(460f, Mathf.Max(titleW, hintW) + 52f), 460f, Screen.width - 40f);
                float x = (Screen.width - w) * 0.5f;
                float y = Screen.height - 118f;

                GUI.DrawTexture(new Rect(x, y, w, 68f), _toastBgTex);
                GUI.DrawTexture(new Rect(x + 20f, y + 4f, w - 40f, 1.5f), _taperedRuleTex);
                GUI.Label(new Rect(x + 14f, y + 10f, w - 28f, 28f), titleText, _headerStyle);
                GUI.Label(new Rect(x + 14f, y + 38f, w - 28f, 22f), hintText, _mutedStyle);

                _headerStyle.alignment = oldAlign;
                _headerStyle.wordWrap = oldWrap;
                _mutedStyle.alignment = oldMAlign;
                _mutedStyle.wordWrap = oldMWrap;
            }
        }

        private void DrawBanner(RunResultBanner banner)
        {
            float w = 620f;
            float h = 104f;
            float x = (Screen.width - w) * 0.5f;
            float y = 16f;

            GUI.DrawTexture(new Rect(x, y, w, h), _toastBgTex);
            GUI.DrawTexture(new Rect(x + 36, y + 6, w - 72, 1.5f), _taperedGoldRuleTex);
            GUI.DrawTexture(new Rect(x + 36, y + h - 8, w - 72, 1.5f), _taperedGoldRuleTex);

            var oldColor = _bannerTitleStyle.normal.textColor;
            _bannerTitleStyle.normal.textColor = banner.AccentColor;
            GUI.Label(new Rect(x + 16, y + 14, w - 32, 34), banner.Title, _bannerTitleStyle);
            _bannerTitleStyle.normal.textColor = oldColor;

            GUI.Label(new Rect(x + 16, y + 50, w - 32, 24), banner.Subtitle, _bannerSubStyle);
            if (!string.IsNullOrEmpty(banner.Detail))
            {
                GUI.Label(new Rect(x + 16, y + 74, w - 32, 22), banner.Detail, _subtitleStyle);
            }
        }

        // ==================== SILKSONG PAUSE / OPTIONS MENU OVERLAY ====================

        private void DrawGodhomeMenu(GodhomeManager mgr)
        {
            // 1. Full-screen atmospheric dark veil + top/bottom vignette (exact Silksong Pause/Options look!)
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _scrimTex);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height * 0.22f), _vignetteTopTex);
            GUI.DrawTexture(new Rect(0, Screen.height * 0.76f, Screen.width, Screen.height * 0.24f), _vignetteBotTex);

            float w = Mathf.Min(960f, Screen.width - 72f);
            float h = Mathf.Min(760f, Screen.height - 48f);
            Rect canvas = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            GUILayout.BeginArea(canvas);

            // 2. Centered Silksong Main/Options Menu Title + Real TopFleur Ornament
            var progress = mgr.CurrentProgress;
            float pct = progress.CalculateCompletionPercent(BossCatalog.AllBosses.Count, PantheonCatalog.AllPantheons.Count);

            string titleText = _activeTab switch
            {
                GodhomeTab.HallOfGods => GodhomeLocale.T("TAB_HALL"),
                GodhomeTab.Pantheons => GodhomeLocale.T("TAB_PANTHEONS"),
                _ => GodhomeLocale.T("TAB_LOADOUT")
            };

            Rect titleRect = GUILayoutUtility.GetRect(w, 38f, GUILayout.ExpandWidth(true));
            GUI.Label(new Rect(titleRect.x + 1.5f, titleRect.y + 1.5f, titleRect.width, titleRect.height), titleText, _titleShadowStyle);
            GUI.Label(titleRect, titleText, _titleStyle);

            GUILayout.Label(string.Format(GodhomeLocale.T("SUBTITLE_FMT"), $"{pct:0.#}"), _subtitleStyle);
            GUILayout.Space(2);
            DrawTopFleurDivider(w);
            GUILayout.Space(6);

            // 3. Minimalist Silksong Borderless Navigation Strip (with flanking cursor flourishes!)
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (DrawSilksongMenuButton(GodhomeLocale.T("TAB_HALL"), _activeTab == GodhomeTab.HallOfGods,
                _activeTab == GodhomeTab.HallOfGods ? _tabActiveStyle : _tabNormalStyle, GUILayout.Height(34), GUILayout.MinWidth(200)))
            {
                _focusedPantheonId = null;
                _activeTab = GodhomeTab.HallOfGods;
            }
            GUILayout.Space(18);
            if (DrawSilksongMenuButton(GodhomeLocale.T("TAB_PANTHEONS"), _activeTab == GodhomeTab.Pantheons,
                _activeTab == GodhomeTab.Pantheons ? _tabActiveStyle : _tabNormalStyle, GUILayout.Height(34), GUILayout.MinWidth(210)))
            {
                _focusedPantheonId = null;
                _activeTab = GodhomeTab.Pantheons;
            }
            GUILayout.Space(18);
            if (DrawSilksongMenuButton(GodhomeLocale.T("TAB_LOADOUT"), _activeTab == GodhomeTab.Loadout,
                _activeTab == GodhomeTab.Loadout ? _tabActiveStyle : _tabNormalStyle, GUILayout.Height(34), GUILayout.MinWidth(210)))
            {
                _focusedPantheonId = null;
                _activeTab = GodhomeTab.Loadout;
            }
            GUILayout.Space(18);
            if (DrawSilksongMenuButton("CHALLENGE FORGE", false, _tabNormalStyle, GUILayout.Height(34), GUILayout.MinWidth(200)))
            {
                SetMenuOpen(false);
                GodhomePauseMenu.OpenChallengesFromWorld();
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            DrawTaperedDivider(40f, gold: false);
            GUILayout.Space(8);

            // 4. Mid-Pantheon Rest Bar (if resting mid-gauntlet)
            if (mgr.State == GodhomeRunState.PantheonBenchRest && mgr.ActivePantheon != null)
            {
                var nextBoss = mgr.CurrentPantheonBossIndex >= 0 && mgr.CurrentPantheonBossIndex < mgr.ActivePantheon.BossIds.Length
                    ? BossCatalog.GetById(mgr.ActivePantheon.BossIds[mgr.CurrentPantheonBossIndex])
                    : null;

                GUILayout.BeginHorizontal(_cardStyle);
                GUILayout.BeginVertical();
                GUILayout.Label(
                    string.Format(GodhomeLocale.T("REST_HEADER"), mgr.ActivePantheon.RomanNumeral, mgr.CurrentPantheonBossIndex, mgr.ActivePantheon.BossIds.Length),
                    _headerStyle);
                GUILayout.Label(string.Format(GodhomeLocale.T("REST_NEXT"), nextBoss?.DisplayName ?? "Next Boss"), _mutedStyle);
                GUILayout.EndVertical();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(string.Format(GodhomeLocale.T("REST_CONTINUE"), nextBoss?.DisplayName ?? "Next"), _pillActiveBtnStyle, GUILayout.Height(36), GUILayout.MinWidth(210)))
                {
                    SetMenuOpen(false);
                    mgr.ContinuePantheonFromRest();
                }
                GUILayout.Space(8);
                if (GUILayout.Button(GodhomeLocale.T("ABORT"), _pillBtnStyle, GUILayout.Width(96), GUILayout.Height(36)))
                {
                    SetMenuOpen(false);
                    mgr.AbortToHub("Pantheon aborted");
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(6);
            }

            // 5. Active Tab Content
            switch (_activeTab)
            {
                case GodhomeTab.HallOfGods:
                    DrawHallOfGodsTab(mgr, progress);
                    break;
                case GodhomeTab.Pantheons:
                    DrawPantheonsTab(mgr, progress);
                    break;
                case GodhomeTab.Loadout:
                    DrawLoadoutTab(mgr, progress);
                    break;
            }

            // 6. Authentic Silksong ESC/Options Menu Bottom Footer
            GUILayout.Space(8);
            DrawTaperedDivider(60f, gold: false);
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (DrawSilksongMenuButton(GodhomeLocale.T("BTN_RETURN_ATRIUM").ToUpperInvariant(), false, _menuActionStyle, GUILayout.Height(34), GUILayout.MinWidth(230)))
            {
                SetMenuOpen(false);
                mgr.AbortToHub("Returned to Godhome Atrium");
            }
            GUILayout.Space(36);
            if (DrawSilksongMenuButton(GodhomeLocale.T("CLOSE"), false, _menuActionStyle, GUILayout.Height(34), GUILayout.MinWidth(160)))
            {
                SetMenuOpen(false);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        private void DrawHallOfGodsTab(GodhomeManager mgr, GodhomeSlotProgress progress)
        {
            GUILayout.BeginHorizontal();
            DrawFilterButton("All (56)", -1);
            DrawFilterButton("Act I", (int)BossCategory.Act1);
            DrawFilterButton("Act II", (int)BossCategory.Act2);
            DrawFilterButton("Hidden", (int)BossCategory.HiddenAndOptional);
            DrawFilterButton("Act III / Memory", (int)BossCategory.Act3AndMemory);
            DrawFilterButton("Sea of Sorrow", (int)BossCategory.SeaOfSorrow);
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Search", _optionLabelStyle, GUILayout.Width(62), GUILayout.Height(26));
            _searchFilter = GUILayout.TextField(_searchFilter, _textFieldStyle, GUILayout.Width(240), GUILayout.Height(26));
            GUILayout.Space(6);
            if (GUILayout.Button("Clear", _pillBtnStyle, GUILayout.Width(64), GUILayout.Height(26)))
                _searchFilter = "";
            GUILayout.FlexibleSpace();
            GUILayout.Label("◆ Attuned   ◆ Ascended (2x Dmg)   ★ Radiant (1-Hit)", _mutedStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(6);

            _bossScrollPos = GUILayout.BeginScrollView(_bossScrollPos, GUILayout.ExpandHeight(true));
            foreach (var boss in BossCatalog.AllBosses)
            {
                if (_categoryFilter >= 0 && (int)boss.Category != _categoryFilter) continue;
                if (!string.IsNullOrEmpty(_searchFilter) &&
                    boss.DisplayName.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var rec = progress.GetOrCreateBoss(boss.Id);
                GUILayout.BeginHorizontal(_cardStyle, GUILayout.MinHeight(74));

                Rect portraitRect = GUILayoutUtility.GetRect(52, 52, GUILayout.Width(52), GUILayout.Height(52));
                DrawSpriteInFrame(portraitRect, Hk1WorkshopStatues.GetUiPortraitForBoss(boss));
                GUILayout.Space(12);

                GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
                GUILayout.Label(boss.DisplayName, _headerStyle);
                string medals =
                    $"{(rec.AttunedCleared ? "◆" : "◇")} Attuned   " +
                    $"{(rec.AscendedCleared ? "◆" : "◇")} Ascended   " +
                    $"{(rec.RadiantCleared ? "★" : "☆")} Radiant";
                string best = rec.BestRadiantTime > 0 ? $"   |   Best Radiant: {GodhomeManager.FormatTime(rec.BestRadiantTime)}"
                    : rec.BestAttunedTime > 0 ? $"   |   Best: {GodhomeManager.FormatTime(rec.BestAttunedTime)}" : "";
                GUILayout.Label(boss.Subtitle, _mutedStyle);
                GUILayout.Label(medals + best, _descStyle);
                GUILayout.EndVertical();

                GUILayout.Space(8);
                GUILayout.BeginVertical(GUILayout.Width(306));
                GUILayout.Space(9);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Attuned", rec.AttunedCleared ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Width(94), GUILayout.Height(32)))
                {
                    SetMenuOpen(false);
                    mgr.StartHallOfGodsFight(boss, BossDifficulty.Attuned);
                }
                GUILayout.Space(4);
                if (GUILayout.Button("Ascended", rec.AscendedCleared ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Width(96), GUILayout.Height(32)))
                {
                    SetMenuOpen(false);
                    mgr.StartHallOfGodsFight(boss, BossDifficulty.Ascended);
                }
                GUILayout.Space(4);
                if (GUILayout.Button("RADIANT", rec.RadiantCleared ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Width(98), GUILayout.Height(32)))
                {
                    SetMenuOpen(false);
                    mgr.StartHallOfGodsFight(boss, BossDifficulty.Radiant);
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();

                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        private void DrawFilterButton(string label, int filterVal)
        {
            bool active = _categoryFilter == filterVal;
            if (GUILayout.Button(label, active ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Height(26)))
                _categoryFilter = filterVal;
        }

        private void DrawPantheonsTab(GodhomeManager mgr, GodhomeSlotProgress progress)
        {
            // Minimalist Silksong Bindings Row
            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label(GodhomeLocale.T("PANTH_BINDINGS_HEADER"), _sectionTitleStyle);
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            DrawBindingCard("Needle\n(Base Dmg)", GodhomeArt.BindingNeedleTex, PantheonBindings.Needle, ref _selectedBindings);
            GUILayout.Space(6);
            DrawBindingCard("Mask\n(5 Masks)", GodhomeArt.BindingMaskTex, PantheonBindings.Mask, ref _selectedBindings);
            GUILayout.Space(6);
            DrawBindingCard("Silk\n(Single Bind)", GodhomeArt.BindingSilkTex, PantheonBindings.Silk, ref _selectedBindings);
            GUILayout.Space(6);
            DrawBindingCard("Tools\n(No Tools)", GodhomeArt.BindingToolsTex, PantheonBindings.Tools, ref _selectedBindings);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(6);

            _pantheonScrollPos = GUILayout.BeginScrollView(_pantheonScrollPos, GUILayout.ExpandHeight(true));
            if (!string.IsNullOrEmpty(_focusedPantheonId))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("◆ CARVED STONE TABLET — DIRECT PANTHEON ENTRY", _mutedStyle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Show All 6 Pantheons", _pillBtnStyle, GUILayout.Width(175), GUILayout.Height(26)))
                    _focusedPantheonId = null;
                GUILayout.EndHorizontal();
                GUILayout.Space(4);
            }

            foreach (var p in PantheonCatalog.AllPantheons)
            {
                if (!string.IsNullOrEmpty(_focusedPantheonId) && p.Id != _focusedPantheonId)
                    continue;

                var rec = progress.GetOrCreatePantheon(p.Id);
                bool unlocked = PantheonCatalog.IsPantheonUnlocked(p.Id, progress);
                int benchCount = p.BenchAfterIndices != null ? p.BenchAfterIndices.Length : 0;
                bool isP5 = p.Id == "pantheon_5";

                GUILayout.BeginVertical(unlocked ? _cardStyle : _lockedCardStyle);

                GUILayout.BeginHorizontal();
                GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
                string titlePrefix = unlocked
                    ? $"PANTHEON {p.RomanNumeral}  —  {p.DisplayName.ToUpperInvariant()}"
                    : $"LOCKED  •  PANTHEON {p.RomanNumeral}  —  {p.DisplayName.ToUpperInvariant()}";
                GUILayout.Label(titlePrefix, unlocked ? _headerStyle : _lockedHeaderStyle);

                GUILayout.Label(p.GetLocalizedDescription(), _descStyle);
                GUILayout.Space(3);

                string meta = string.Format(GodhomeLocale.T("PANTH_META_FMT"), p.BossIds.Length, benchCount);
                if (isP5) meta += GodhomeLocale.T("PANTH_ASCENDED_HP");

                if (!unlocked)
                {
                    string lockReq = p.Id == "pantheon_5" ? GodhomeLocale.T("LOCK_REQ_P5") : GodhomeLocale.T("LOCK_REQ_P4");
                    GUILayout.Label(lockReq, _lockedHeaderStyle);
                }
                else
                {
                    string status = rec.Cleared ? "★ CONQUERED" : "Unconquered";
                    if (rec.AllBindingsCleared) status += "  |  ✦ ALL BINDINGS";
                    if (rec.HitlessCleared) status += "  |  ✦ HITLESS";
                    string bGems =
                        $"  •  Bindings: " +
                        $"[{(rec.NeedleBindingCleared ? "N" : "-")}] " +
                        $"[{(rec.MaskBindingCleared ? "M" : "-")}] " +
                        $"[{(rec.SilkBindingCleared ? "S" : "-")}] " +
                        $"[{(rec.ToolsBindingCleared ? "T" : "-")}]";
                    string best = rec.BestTime > 0 ? $"  •  Best: {GodhomeManager.FormatTime(rec.BestTime)}" : "";
                    GUILayout.Label(meta + "   •   " + status + bGems + best, _labelStyle);
                }
                GUILayout.Space(3);
                GUILayout.EndVertical();

                GUILayout.Space(12);
                GUILayout.BeginVertical(GUILayout.Width(150));
                GUILayout.Space(10);
                if (unlocked)
                {
                    if (DrawSilksongMenuButton(GodhomeLocale.T("BTN_ASCEND"), false, _menuActionStyle, GUILayout.Width(150), GUILayout.Height(40)))
                    {
                        SetMenuOpen(false);
                        mgr.StartPantheon(p, _selectedBindings);
                    }
                }
                else
                {
                    GUILayout.Button(GodhomeLocale.T("BTN_LOCKED"), _pillLockedBtnStyle, GUILayout.Width(140), GUILayout.Height(38));
                }
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();

                GUILayout.Space(5);
                DrawHairline();
                GUILayout.Space(5);

                var names = new List<string>();
                for (int i = 0; i < p.BossIds.Length; i++)
                {
                    var b = BossCatalog.GetById(p.BossIds[i]);
                    names.Add(b != null ? b.DisplayName : p.BossIds[i]);
                    if (p.BenchAfterIndices != null && Array.IndexOf(p.BenchAfterIndices, i) >= 0)
                        names.Add("[BENCH]");
                }
                GUILayout.Label(string.Join(" → ", names), _mutedStyle);
                GUILayout.Space(5);

                GUILayout.EndVertical();
            }
            GUILayout.Space(16);
            GUILayout.EndScrollView();
        }

        private void DrawBindingCard(string label, Texture2D icon, PantheonBindings flag, ref PantheonBindings target)
        {
            bool active = target.HasFlag(flag);
            GUIStyle style = active ? _pillActiveBtnStyle : _pillBtnStyle;

            GUILayout.BeginHorizontal(style, GUILayout.Height(46));
            if (icon != null)
            {
                GUILayout.Label(icon, GUILayout.Width(34), GUILayout.Height(34));
            }
            if (GUILayout.Button(active ? $"✦ {label}" : label, _tabNormalStyle, GUILayout.Height(38)))
            {
                if (active) target &= ~flag;
                else target |= flag;
            }
            GUILayout.EndHorizontal();
        }

        // ==================== AUTHENTIC SILKSONG OPTIONS MENU LAYOUT ====================

        private void DrawOptionSectionHeader(string title, bool gold = false)
        {
            GUILayout.Space(8);
            GUILayout.Label(title, _sectionTitleStyle);
            DrawTaperedDivider(110f, gold: gold);
            GUILayout.Space(6);
        }

        private void DrawOptionToggleRow(string label, bool currentValue, Action<bool> onChanged)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            GUILayout.Label(label.Trim(), _optionLabelStyle, GUILayout.ExpandWidth(true), GUILayout.Height(32));
            GUILayout.Space(12);
            string stateText = currentValue ? "✦  ON" : "OFF";
            if (GUILayout.Button(stateText, currentValue ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Width(116), GUILayout.Height(28)))
            {
                onChanged?.Invoke(!currentValue);
            }
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            DrawHairline();
        }

        private void DrawLoadoutTab(GodhomeManager mgr, GodhomeSlotProgress progress)
        {
            _optionsScrollPos = GUILayout.BeginScrollView(_optionsScrollPos, GUILayout.ExpandHeight(true));

            // HIDDEN DEVELOPER MODE SECTION (ONLY shown when unlocked via 5x F2!)
            if (mgr.DeveloperModeEnabled)
            {
                DrawOptionSectionHeader(GodhomeLocale.T("DEV_HEADER"), gold: true);

                DrawOptionToggleRow(GodhomeLocale.T("DEV_GOD_MODE"), progress.GodModeInvulnerable, _ => mgr.ToggleGodMode());
                DrawOptionToggleRow(GodhomeLocale.T("DEV_INF_SILK"), mgr.DevInfiniteSilk, next => mgr.DevInfiniteSilk = next);

                GUILayout.BeginHorizontal(GUILayout.Height(36));
                GUILayout.Space(16);
                GUILayout.Label(string.Format(GodhomeLocale.T("DEV_DMG_MULT"), mgr.DevDamageMultiplier), _optionLabelStyle, GUILayout.Width(220), GUILayout.Height(32));
                mgr.DevDamageMultiplier = Mathf.Round(GUILayout.HorizontalSlider(mgr.DevDamageMultiplier, 0.5f, 20f, _sliderBarStyle, _sliderThumbStyle, GUILayout.Width(170)) * 2f) * 0.5f;
                GUILayout.FlexibleSpace();
                foreach (float preset in new[] { 1f, 2f, 5f, 10f, 50f })
                {
                    bool sel = Mathf.Approximately(mgr.DevDamageMultiplier, preset);
                    if (GUILayout.Button($"{preset:0}x", sel ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Width(46), GUILayout.Height(26)))
                        mgr.DevDamageMultiplier = preset;
                }
                GUILayout.Space(16);
                GUILayout.EndHorizontal();
                DrawHairline();

                // Developer Pantheon Boss Jump (start any Pantheon from any boss index!)
                if (PantheonCatalog.AllPantheons.Count > 0)
                {
                    _devJumpPantheonIdx = Mathf.Clamp(_devJumpPantheonIdx, 0, PantheonCatalog.AllPantheons.Count - 1);
                    var jp = PantheonCatalog.AllPantheons[_devJumpPantheonIdx];
                    int maxBossIdx = Mathf.Max(0, (jp.BossIds?.Length ?? 1) - 1);
                    _devJumpBossIdx = Mathf.Clamp(_devJumpBossIdx, 0, maxBossIdx);
                    string jumpBossId = jp.BossIds != null && jp.BossIds.Length > 0 ? jp.BossIds[_devJumpBossIdx] : "";
                    var jumpBoss = BossCatalog.GetById(jumpBossId);
                    string jumpBossName = jumpBoss != null ? jumpBoss.DisplayName : jumpBossId;

                    GUILayout.Space(6);
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(16);
                    GUILayout.Label(GodhomeLocale.T("DEV_JUMP_HEADER"), _optionLabelStyle);
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal(GUILayout.Height(30));
                    GUILayout.Space(16);
                    for (int pi = 0; pi < PantheonCatalog.AllPantheons.Count; pi++)
                    {
                        var pe = PantheonCatalog.AllPantheons[pi];
                        bool selP = pi == _devJumpPantheonIdx;
                        if (GUILayout.Button($"P {pe.RomanNumeral}", selP ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Height(26)))
                        {
                            _devJumpPantheonIdx = pi;
                            _devJumpBossIdx = 0;
                        }
                        if (pi < PantheonCatalog.AllPantheons.Count - 1) GUILayout.Space(4);
                    }
                    GUILayout.Space(16);
                    GUILayout.EndHorizontal();

                    GUILayout.Space(4);
                    GUILayout.BeginHorizontal(GUILayout.Height(30));
                    GUILayout.Space(16);
                    if (GUILayout.Button("-5", _pillBtnStyle, GUILayout.Width(38), GUILayout.Height(26)))
                        _devJumpBossIdx = Mathf.Max(0, _devJumpBossIdx - 5);
                    if (GUILayout.Button("‹", _pillBtnStyle, GUILayout.Width(32), GUILayout.Height(26)))
                        _devJumpBossIdx = Mathf.Max(0, _devJumpBossIdx - 1);
                    GUILayout.Space(8);
                    GUILayout.Label($"#{_devJumpBossIdx + 1} / {maxBossIdx + 1}  —  {jumpBossName}", _optionValueStyle, GUILayout.ExpandWidth(true), GUILayout.Height(26));
                    GUILayout.Space(8);
                    if (GUILayout.Button("›", _pillBtnStyle, GUILayout.Width(32), GUILayout.Height(26)))
                        _devJumpBossIdx = Mathf.Min(maxBossIdx, _devJumpBossIdx + 1);
                    if (GUILayout.Button("+5", _pillBtnStyle, GUILayout.Width(38), GUILayout.Height(26)))
                        _devJumpBossIdx = Mathf.Min(maxBossIdx, _devJumpBossIdx + 5);
                    GUILayout.Space(16);
                    GUILayout.EndHorizontal();

                    if (maxBossIdx > 0)
                    {
                        GUILayout.BeginHorizontal(GUILayout.Height(22));
                        GUILayout.Space(16);
                        _devJumpBossIdx = Mathf.RoundToInt(GUILayout.HorizontalSlider(_devJumpBossIdx, 0, maxBossIdx, _sliderBarStyle, _sliderThumbStyle, GUILayout.ExpandWidth(true)));
                        GUILayout.Space(16);
                        GUILayout.EndHorizontal();
                    }

                    GUILayout.Space(4);
                    GUILayout.BeginHorizontal(GUILayout.Height(32));
                    GUILayout.Space(16);
                    string startLbl = string.Format(GodhomeLocale.T("DEV_JUMP_START"), jp.RomanNumeral, _devJumpBossIdx + 1, jumpBossName);
                    if (GUILayout.Button(startLbl, _pillActiveBtnStyle, GUILayout.Height(30)))
                    {
                        SetMenuOpen(false);
                        mgr.StartPantheon(jp, _selectedBindings, fromHk1WorldInteract: false, startBossIndex: _devJumpBossIdx);
                    }
                    GUILayout.Space(16);
                    GUILayout.EndHorizontal();
                    DrawHairline();
                }

                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                GUILayout.Space(16);
                GUILayout.Label("✦ Pantheon IV & V locks bypassed while Developer Mode is active.", _mutedStyle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(GodhomeLocale.T("DEV_CLOSE_BTN"), _pillLockedBtnStyle, GUILayout.Width(210), GUILayout.Height(28)))
                {
                    mgr.DisableDeveloperMode();
                }
                GUILayout.Space(16);
                GUILayout.EndHorizontal();
            }

            // 1. LANGUAGE (Silksong Options Row)
            DrawOptionSectionHeader(GodhomeLocale.T("SEC_LANGUAGE"));
            var curLang = GodhomeLocale.Current;
            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            if (GUILayout.Button("English (Default)", curLang == GodhomeLanguage.English ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Height(28)))
                GodhomeLocale.SetLanguage(GodhomeLanguage.English);
            GUILayout.Space(8);
            if (GUILayout.Button("Türkçe", curLang == GodhomeLanguage.Turkish ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Height(28)))
                GodhomeLocale.SetLanguage(GodhomeLanguage.Turkish);
            GUILayout.Space(8);
            if (GUILayout.Button("简体中文 (AI翻译 / AI-Translated)", curLang == GodhomeLanguage.SimplifiedChinese ? _pillActiveBtnStyle : _pillBtnStyle, GUILayout.Height(28)))
                GodhomeLocale.SetLanguage(GodhomeLanguage.SimplifiedChinese);
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Space(16);
            GUILayout.Label(GodhomeLocale.T("LANG_AI_NOTE"), _mutedStyle);
            GUILayout.EndHorizontal();

            // 2. HORNET LOADOUT & SANCTUARY (Silksong Options Sliders)
            DrawOptionSectionHeader(GodhomeLocale.T("SEC_COMBAT"));
            bool inFight = mgr.IsInGodhomeFight;
            if (inFight)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(16);
                GUILayout.Label(GodhomeLocale.T("PM_OUT_OF_FIGHT_ONLY"), _mutedStyle);
                GUILayout.EndHorizontal();
            }

            bool prevGuiEnabled = GUI.enabled;
            GUI.enabled = !inFight;

            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            GUILayout.Label(string.Format(GodhomeLocale.T("NEEDLE_LVL"), progress.CustomNeedleUpgrade), _optionLabelStyle, GUILayout.Width(280), GUILayout.Height(32));
            GUILayout.FlexibleSpace();
            int newNeedle = Mathf.RoundToInt(GUILayout.HorizontalSlider(progress.CustomNeedleUpgrade, 0, 4, _sliderBarStyle, _sliderThumbStyle, GUILayout.Width(220)));
            GUILayout.Label($"{newNeedle} / 4", _optionValueStyle, GUILayout.Width(54), GUILayout.Height(30));
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            if (!inFight && newNeedle != progress.CustomNeedleUpgrade)
            {
                progress.CustomNeedleUpgrade = newNeedle;
                GodhomeStorage.Save(progress);
                mgr.RestoreCustomLoadoutStats();
            }
            DrawHairline();

            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            GUILayout.Label(string.Format(GodhomeLocale.T("MAX_MASKS"), progress.CustomMaxHealth), _optionLabelStyle, GUILayout.Width(280), GUILayout.Height(32));
            GUILayout.FlexibleSpace();
            int newHp = Mathf.RoundToInt(GUILayout.HorizontalSlider(progress.CustomMaxHealth, 4, 10, _sliderBarStyle, _sliderThumbStyle, GUILayout.Width(220)));
            GUILayout.Label($"{newHp} / 10", _optionValueStyle, GUILayout.Width(54), GUILayout.Height(30));
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            if (!inFight && newHp != progress.CustomMaxHealth)
            {
                progress.CustomMaxHealth = newHp;
                GodhomeStorage.Save(progress);
                mgr.RestoreCustomLoadoutStats();
                mgr.RefreshGodhomeHud();
            }
            DrawHairline();

            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            GUILayout.Label(string.Format(GodhomeLocale.T("TOOL_DMG_LVL"), progress.CustomToolKitUpgrade), _optionLabelStyle, GUILayout.Width(280), GUILayout.Height(32));
            GUILayout.FlexibleSpace();
            int newToolDmg = Mathf.RoundToInt(GUILayout.HorizontalSlider(progress.CustomToolKitUpgrade, 0, 4, _sliderBarStyle, _sliderThumbStyle, GUILayout.Width(220)));
            GUILayout.Label($"{newToolDmg} / 4", _optionValueStyle, GUILayout.Width(54), GUILayout.Height(30));
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            if (!inFight && newToolDmg != progress.CustomToolKitUpgrade)
            {
                progress.CustomToolKitUpgrade = newToolDmg;
                GodhomeStorage.Save(progress);
                mgr.RestoreCustomLoadoutStats();
            }
            DrawHairline();

            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            GUILayout.Label(string.Format(GodhomeLocale.T("TOOL_CAP_LVL"), progress.CustomToolPouchUpgrade), _optionLabelStyle, GUILayout.Width(280), GUILayout.Height(32));
            GUILayout.FlexibleSpace();
            int newToolCap = Mathf.RoundToInt(GUILayout.HorizontalSlider(progress.CustomToolPouchUpgrade, 0, 4, _sliderBarStyle, _sliderThumbStyle, GUILayout.Width(220)));
            GUILayout.Label($"{newToolCap} / 4", _optionValueStyle, GUILayout.Width(54), GUILayout.Height(30));
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            if (!inFight && newToolCap != progress.CustomToolPouchUpgrade)
            {
                progress.CustomToolPouchUpgrade = newToolCap;
                GodhomeStorage.Save(progress);
                mgr.RestoreCustomLoadoutStats();
            }
            DrawHairline();

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUILayout.Space(16);
            if (GUILayout.Button(GodhomeLocale.T("BTN_UNLOCK_ALL"), _pillActiveBtnStyle, GUILayout.Height(32)) && !inFight)
            {
                mgr.EnsureFullGodhomeLoadout();
                mgr.RefreshGodhomeHud();
                mgr.ShowBanner("GODHOME LOADOUT SYNCED", "All Crests, Memory Lockets, Vesticrest Slots, Tools & HUD Refreshed", "", PaleGold, 3.5f);
            }
            GUILayout.Space(16);
            GUILayout.EndHorizontal();

            GUI.enabled = prevGuiEnabled;

            // 3. HOLLOW KNIGHT 1 MAP & AUDIO (Silksong Options Rows)
            DrawOptionSectionHeader(GodhomeLocale.T("SEC_HK1"));

            DrawOptionToggleRow(GodhomeLocale.T("TOGGLE_HK1"), GodhomePlugin.EnableHk1Godhome.Value, nextAllowHk1 =>
            {
                GodhomePlugin.EnableHk1Godhome.Value = nextAllowHk1;
                GodhomePlugin.Instance?.Config.Save();
                if (!nextAllowHk1 && Hk1Bridge.IsCurrentlyInHk1Scene())
                {
                    SetMenuOpen(false);
                    mgr.ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: true);
                }
                else if (nextAllowHk1)
                {
                    Hk1Bridge.Initialize(forceRetry: true);
                    if (Hk1Bridge.IsHk1GodhomeActive && mgr.State == GodhomeRunState.IdleInHub && !Hk1Bridge.IsCurrentlyInHk1Scene())
                    {
                        SetMenuOpen(false);
                        mgr.ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: true);
                    }
                }
            });

            GUILayout.BeginHorizontal();
            GUILayout.Space(16);
            GUILayout.Label(string.Format(GodhomeLocale.T("STATUS_FMT"), Hk1Bridge.StatusMessage), _mutedStyle);
            GUILayout.EndHorizontal();

            if (_hk1PathInput == null)
                _hk1PathInput = GodhomePlugin.Hk1GameDir?.Value ?? Hk1Bridge.DetectedGameDir ?? "";

            GUILayout.BeginHorizontal(GUILayout.Height(32));
            GUILayout.Space(16);
            GUILayout.Label(GodhomeLocale.T("HK1_FOLDER"), _optionLabelStyle, GUILayout.Width(110), GUILayout.Height(26));
            _hk1PathInput = GUILayout.TextField(_hk1PathInput ?? "", _textFieldStyle, GUILayout.ExpandWidth(true), GUILayout.Height(26));
            GUILayout.Space(6);
            if (GUILayout.Button(GodhomeLocale.T("PM_BROWSE_BTN"), _pillBtnStyle, GUILayout.Width(88), GUILayout.Height(26)))
            {
                string picked = Util.NativeFileDialogs.PickFolder(GodhomeLocale.T("PM_PICK_HK1_TITLE"));
                if (!string.IsNullOrEmpty(picked))
                {
                    _hk1PathInput = picked;
                    string msg = Hk1Bridge.TestAndApplyCustomPath(_hk1PathInput);
                    mgr.ShowBanner("HOLLOW KNIGHT 1 CHECK", msg, "", Hk1Bridge.IsHk1GodhomeActive ? PaleGold : Color.white, 5.0f);
                }
            }
            GUILayout.Space(6);
            if (GUILayout.Button(GodhomeLocale.T("BTN_TEST_HK1"), _pillActiveBtnStyle, GUILayout.Width(155), GUILayout.Height(26)))
            {
                string msg = Hk1Bridge.TestAndApplyCustomPath(_hk1PathInput);
                mgr.ShowBanner("HOLLOW KNIGHT 1 CHECK", msg, "", Hk1Bridge.IsHk1GodhomeActive ? PaleGold : Color.white, 5.0f);
                if (Hk1Bridge.IsHk1GodhomeActive && mgr.State == GodhomeRunState.IdleInHub && !Hk1Bridge.IsCurrentlyInHk1Scene())
                {
                    SetMenuOpen(false);
                    mgr.ReturnToHub(PantheonBenchRest: false);
                }
            }
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            DrawHairline();

            GUILayout.BeginHorizontal(GUILayout.Height(34));
            GUILayout.Space(16);
            string musicReadyText = GodhomeBossMusic.IsReady ? GodhomeLocale.T("READY") : GodhomeLocale.T("LOCAL_MUSIC");
            GUILayout.Label(string.Format(GodhomeLocale.T("BOSS_MUSIC_FMT"), GodhomeBossMusic.CurrentMode, musicReadyText), _optionLabelStyle, GUILayout.ExpandWidth(true), GUILayout.Height(30));
            if (!GodhomeBossMusic.IsReady)
                GUILayout.Label("Original", _optionLabelStyle, GUILayout.Width(175), GUILayout.Height(28));
            else if (GUILayout.Button($"‹  {GodhomeBossMusic.CurrentMode}  ›", _pillBtnStyle, GUILayout.Width(175), GUILayout.Height(28)))
            {
                string mode = GodhomeBossMusic.CycleBossMusicMode();
                mgr.ShowBanner("BOSS MUSIC MODE", $"Now set to: {mode}", "Godhome = NPC/Side Bosses • AllNonUnique = All Non-Unique • Original = Vanilla", PaleGold, 3.2f);
            }
            GUILayout.Space(16);
            GUILayout.EndHorizontal();
            DrawHairline();

            DrawOptionToggleRow(GodhomeLocale.T("TOGGLE_FX"), GodhomePlugin.EnableGodhomeTransitionFx.Value, nextFx =>
            {
                GodhomePlugin.EnableGodhomeTransitionFx.Value = nextFx;
                GodhomePlugin.Instance?.Config.Save();
            });

            // 4. IMPORT PERSONAL SILKSONG SAVE LOADOUT
            DrawOptionSectionHeader(GodhomeLocale.T("SEC_IMPORT"));
            GUILayout.BeginHorizontal();
            GUILayout.Space(16);
            string importNote = progress.UsingImportedPlayerSave ? GodhomeLocale.T("IMPORT_ACTIVE") : GodhomeLocale.T("IMPORT_HINT");
            GUILayout.Label(importNote, _mutedStyle);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal(GUILayout.Height(32));
            prevGuiEnabled = GUI.enabled;
            GUI.enabled = !inFight;
            GUILayout.Space(16);
            GUILayout.Label(GodhomeLocale.T("SAVE_FILE"), _optionLabelStyle, GUILayout.Width(110), GUILayout.Height(26));
            _importSavePathInput = GUILayout.TextField(_importSavePathInput ?? "", _textFieldStyle, GUILayout.ExpandWidth(true), GUILayout.Height(26));
            GUILayout.Space(6);
            if (GUILayout.Button(GodhomeLocale.T("PM_BROWSE_BTN"), _pillBtnStyle, GUILayout.Width(88), GUILayout.Height(26)) && !inFight)
            {
                string picked = Util.NativeFileDialogs.PickSaveFile(GodhomeLocale.T("PM_PICK_SAVE_TITLE"));
                if (!string.IsNullOrEmpty(picked))
                {
                    _importSavePathInput = picked;
                }
            }
            GUILayout.Space(6);
            if (GUILayout.Button(GodhomeLocale.T("BTN_LOAD_RELOAD"), _pillActiveBtnStyle, GUILayout.Width(128), GUILayout.Height(26)) && !inFight)
            {
                bool ok = PlayerSaveImporter.TryImportSaveFile(_importSavePathInput, out string msg);
                if (ok) SetMenuOpen(false);
                mgr.ShowBanner(ok ? "SAVE IMPORTED" : "IMPORT FAILED", msg, "", ok ? PaleGold : LockedTint, 5.0f);
            }
            if (progress.UsingImportedPlayerSave)
            {
                GUILayout.Space(6);
                if (GUILayout.Button(GodhomeLocale.T("BTN_RESTORE_UNLOCK"), _pillBtnStyle, GUILayout.Width(155), GUILayout.Height(26)) && !inFight)
                {
                    progress.UsingImportedPlayerSave = false;
                    GodhomeStorage.Save(progress);
                    mgr.EnsureFullGodhomeLoadout(forceUnlockAll: true);
                    mgr.RefreshGodhomeHud();
                    mgr.ShowBanner("FULL GODHOME LOADOUT RESTORED", "All Crests, Tools, Masks & Needle unlocked again.", "", PaleGold, 3.5f);
                }
            }
            GUI.enabled = prevGuiEnabled;
            GUILayout.Space(16);
            GUILayout.EndHorizontal();

            // 5. CONTROLS (ZERO mention of F2 / F8 / Developer Mode!)
            DrawOptionSectionHeader(GodhomeLocale.T("SEC_CONTROLS"));
            GUILayout.BeginHorizontal();
            GUILayout.Space(16);
            GUILayout.BeginVertical();
            GUILayout.Label(string.Format(GodhomeLocale.T("CONTROLS_LINE1"), GodhomePlugin.ToggleMenuKey.Value, GodhomePlugin.QuickReturnHubKey.Value), _labelStyle);
            GUILayout.Label(GodhomeLocale.T("CONTROLS_LINE2"), _mutedStyle);
            GUILayout.EndVertical();
            GUILayout.Space(16);
            GUILayout.EndHorizontal();

            GUILayout.Space(10);
            GUILayout.EndScrollView();
        }
    }
}
