// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hk1;
using SilkSongGodHome.Util;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SilkSongGodHome.UI
{
    /// <summary>
    /// Native Silksong Pause Menu & Main Menu Options integration:
    /// - Main Menu -> Options: injects a vanilla-white "Godhome Settings" button underneath "Keyboard"
    ///   opening a spacious, scrollable, non-technical Global Options screen with native Windows folder picker
    ///   and a clear progression warning for "Allow in Normal Saves".
    /// - In-Game ESC Pause Menu (Godhome saves only): injects a vanilla-white "Godhome Settings" PauseMenuButton
    ///   underneath "Options", opening rich visual native Silksong MenuScreens:
    ///   • Hub with Godhome emblem & completion stats
    ///   • Pantheons with wide description card & visual Binding Icon toggles
    ///   • Hall of Gods with smooth mouse-wheel ScrollRect, mini Boss Portraits, mastery badges & best times
    ///   • Loadout & Settings with visual Mask/Needle icons & native Windows file/folder pickers
    ///   • Live-reactive Developer Options (hidden until secret 5x F2)
    /// - Full Mouse (hover, click, smooth scroll-wheel), Keyboard, and Gamepad support on Layer 5 (UI).
    /// - Classic F6 menu remains completely intact.
    /// </summary>
    [HarmonyPatch]
    public static class GodhomePauseMenu
    {
        private enum ActiveSubScreen
        {
            None = 0,
            Hub = 1,
            Pantheons = 2,
            HallOfGods = 3,
            Settings = 4,
            Developer = 5,
            MainMenuGlobalOptions = 6,
            AdvancedSettings = 7,
            ChallengeRooms = 8,
            ChallengeDetail = 9,
            ChallengeCreate = 10
        }

        private sealed class NativeScreenHolder
        {
            public MenuScreen Screen;
            public GameObject Root;
            public RectTransform ContentArea;
            public RectTransform TopPinnedContainer;
            public ScrollRect Scroll;
            public RectTransform ScrollContent;
            public GameObject ButtonTemplate;
            public MenuButton BackButton;
            public TMP_Text TitleTmp;
            public Text TitleUi;
            public TMP_Text SubtitleTmp;
            public Text SubtitleUi;
            public TMP_Text FocusDescTmp;
            public Text FocusDescUi;
            public MenuButtonList ButtonList;
            public TMP_FontAsset SampleTmpFont;
            public Font SampleUiFont;
            public readonly List<MenuButton> PinnedButtons = new List<MenuButton>();
            public readonly List<MenuButton> DynamicButtons = new List<MenuButton>();
            public bool UseScrollList;
            public bool VanillaStyle;
            public float RowWidth = 1080f;
            public float RowHeight = 64f;
            public float RowSpacing = 10f;
            public float RowFontSize = 31f;
            public float OptionFontSize = 42f;
            public float DescFontSize = 26f;
        }

        private sealed class HorizontalMoveBridge : MonoBehaviour, IMoveHandler
        {
            public Action<int> OnStep;

            public void OnMove(AxisEventData eventData)
            {
                if (OnStep == null || eventData == null) return;
                if (eventData.moveDir == MoveDirection.Left)
                {
                    OnStep(-1);
                    eventData.Use();
                }
                else if (eventData.moveDir == MoveDirection.Right)
                {
                    OnStep(1);
                    eventData.Use();
                }
            }
        }

        private sealed class PointerHoverAndScrollBridge : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IScrollHandler, ISelectHandler, IDeselectHandler
        {
            public ScrollRect ParentScroll;
            public Image RowBgImage;
            public Color NormalBg;
            public Color HoverBg;
            public TMP_Text HighlightTmp;
            public Text HighlightUi;
            public Color NormalTextColor;
            public Color SelectedTextColor;
            public bool UseTextHighlight;

            public void OnPointerEnter(PointerEventData eventData)
            {
                var sel = GetComponent<Selectable>();
                if (sel != null && sel.IsInteractable() && EventSystem.current != null)
                {
                    if (EventSystem.current.currentSelectedGameObject != gameObject)
                    {
                        EventSystem.current.SetSelectedGameObject(gameObject);
                    }
                }
                if (RowBgImage != null) RowBgImage.color = HoverBg;
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (RowBgImage != null)
                    RowBgImage.color = NormalBg;
            }

            public void OnSelect(BaseEventData eventData)
            {
                if (RowBgImage != null) RowBgImage.color = HoverBg;
                if (UseTextHighlight)
                {
                    if (HighlightTmp != null) HighlightTmp.color = SelectedTextColor;
                    if (HighlightUi != null) HighlightUi.color = SelectedTextColor;
                }
                UpdateFocusDescriptionForObject(gameObject);
            }

            public void OnDeselect(BaseEventData eventData)
            {
                if (RowBgImage != null) RowBgImage.color = NormalBg;
                if (UseTextHighlight)
                {
                    if (HighlightTmp != null) HighlightTmp.color = NormalTextColor;
                    if (HighlightUi != null) HighlightUi.color = NormalTextColor;
                }
                if (EventSystem.current == null ||
                    EventSystem.current.currentSelectedGameObject == null ||
                    EventSystem.current.currentSelectedGameObject == gameObject)
                {
                    UpdateFocusDescriptionForObject(null);
                }
            }

            public void OnScroll(PointerEventData eventData)
            {
                if (ParentScroll != null)
                {
                    ParentScroll.OnScroll(eventData);
                }
            }
        }

        /// <summary>
        /// Ensures mouse cursor visibility, inputModule.allowMouseInput, smooth mouse-wheel scrolling,
        /// and automatic ScrollRect follow for keyboard arrow navigation whenever a Godhome screen is open.
        /// </summary>
        private sealed class GodhomeMenuInputGuard : MonoBehaviour
        {
            public ScrollRect ActiveScroll;
            private GameObject _lastSelected;

            private void OnEnable()
            {
                // A menu opened via keyboard/gamepad (Enter/Submit) must start with the cursor HIDDEN.
                // GodhomeCursorState.Tick() flips to mouse mode only on real mouse movement/click.
                ApplyCursorMode();
            }

            private static void ApplyCursorMode()
            {
                SetSilksongKeyboardMode(GodhomeCursorState.KeyboardMode);
            }

            private void Update()
            {
                if (!IsAnyGodhomeScreenOpen) return;

                if (Cursor.lockState != CursorLockMode.None)
                    Cursor.lockState = CursorLockMode.None;

                // Shared state is updated every frame from InputHandler.Update; mirror it onto
                // Silksong's state machine + HollowKnightInputModule so hidden cursor can never hover/select rows.
                ApplyCursorMode();

                var uim = UIManager.instance;

                if (ActiveScroll != null && ActiveScroll.content != null && ActiveScroll.viewport != null)
                {
                    float scrollY = Input.mouseScrollDelta.y;
                    if (Mathf.Abs(scrollY) > 0.001f)
                    {
                        float contentH = ActiveScroll.content.rect.height;
                        float viewH = ActiveScroll.viewport.rect.height;
                        float scrollable = contentH - viewH;
                        if (scrollable > 4f)
                        {
                            float deltaNorm = (scrollY * 115f) / scrollable;
                            ActiveScroll.verticalNormalizedPosition = Mathf.Clamp01(ActiveScroll.verticalNormalizedPosition + deltaNorm);
                        }
                    }

                    // Keep keyboard-selected row smoothly visible inside the ScrollRect viewport
                    var es = EventSystem.current;
                    var curSel = es != null ? es.currentSelectedGameObject : null;
                    if (curSel != null && curSel != _lastSelected)
                    {
                        _lastSelected = curSel;
                        if (curSel.transform.IsChildOf(ActiveScroll.content))
                        {
                            EnsureRectVisibleInScroll(ActiveScroll, curSel.transform as RectTransform);
                        }
                    }
                }
            }

            private static void EnsureRectVisibleInScroll(ScrollRect scroll, RectTransform item)
            {
                if (scroll == null || scroll.content == null || scroll.viewport == null || item == null) return;
                float contentH = scroll.content.rect.height;
                float viewH = scroll.viewport.rect.height;
                float scrollable = contentH - viewH;
                if (scrollable <= 4f) return;

                // Item position relative to content top (content pivot is y=1, anchored top)
                float itemCenterFromTop = -item.anchoredPosition.y;
                float itemHalf = item.rect.height * 0.5f + 14f;
                float viewTop = (1f - scroll.verticalNormalizedPosition) * scrollable;
                float viewBottom = viewTop + viewH;

                float targetTop = viewTop;
                if (itemCenterFromTop - itemHalf < viewTop)
                    targetTop = itemCenterFromTop - itemHalf;
                else if (itemCenterFromTop + itemHalf > viewBottom)
                    targetTop = itemCenterFromTop + itemHalf - viewH;

                scroll.verticalNormalizedPosition = Mathf.Clamp01(1f - (targetTop / scrollable));
            }
        }

        private sealed class KeyCaptureListener : MonoBehaviour
        {
            public Action<KeyCode> OnCaptured;
            public Action OnCancelled;

            private void Update()
            {
                if (OnCaptured == null) return;
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    var cancel = OnCancelled;
                    OnCaptured = null;
                    OnCancelled = null;
                    cancel?.Invoke();
                    return;
                }
                foreach (KeyCode k in BindableKeys)
                {
                    if (Input.GetKeyDown(k))
                    {
                        var cb = OnCaptured;
                        OnCaptured = null;
                        OnCancelled = null;
                        cb?.Invoke(k);
                        return;
                    }
                }
            }
        }

        private sealed class HallBossRowVisual
        {
            public MenuButton Button;
            public BossEntry Boss;
            public Image PortraitImage;
            public Image BgImage;
            public TMP_Text NameTmp;
            public Text NameUi;
            public TMP_Text BadgeTmp;
            public Text BadgeUi;
        }

        private sealed class BindingRowVisual
        {
            public MenuButton Button;
            public Image BgImage;
            public TMP_Text LabelTmp;
            public Text LabelUi;
            public TMP_Text StatusTmp;
            public Text StatusUi;
        }

        private sealed class SettingRowVisual
        {
            public MenuButton Button;
            public TMP_Text LabelTmp;
            public TMP_Text ValueTmp;
            public Text LabelUi;
            public Text ValueUi;
            public float LabelWidth;
            public float ValueWidth;
        }

        private static readonly Dictionary<MenuButton, SettingRowVisual> _settingRows =
            new Dictionary<MenuButton, SettingRowVisual>();
        private static readonly Dictionary<GameObject, (string Desc, Color Color)> _focusDescriptions =
            new Dictionary<GameObject, (string Desc, Color Color)>();

        private static readonly KeyCode[] BindableKeys =
        {
            KeyCode.F1, KeyCode.F2, KeyCode.F3, KeyCode.F4, KeyCode.F5, KeyCode.F6,
            KeyCode.F7, KeyCode.F8, KeyCode.F9, KeyCode.F10, KeyCode.F11, KeyCode.F12,
            KeyCode.Tab, KeyCode.BackQuote, KeyCode.Insert, KeyCode.Home, KeyCode.PageUp,
            KeyCode.PageDown, KeyCode.End, KeyCode.Delete, KeyCode.Minus, KeyCode.Equals,
            KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Backslash, KeyCode.Semicolon,
            KeyCode.Quote, KeyCode.Comma, KeyCode.Period, KeyCode.Slash,
            KeyCode.Alpha0, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4,
            KeyCode.Alpha5, KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9
        };

        // Palette — pure Silksong ivory/white with radiant Godhome gold accents
        private static readonly Color VanillaWhite = Color.white;
        private static readonly Color WarmIvory = new Color(0.95f, 0.93f, 0.88f, 1f);
        private static readonly Color SoftDimText = new Color(0.78f, 0.77f, 0.75f, 1f);
        private static readonly Color LockedText = new Color(0.54f, 0.54f, 0.56f, 1f);
        private static readonly Color GodhomeGold = new Color(0.98f, 0.84f, 0.42f, 1f);
        private static readonly Color RadiantGold = new Color(1.0f, 0.88f, 0.40f, 1f);
        private static readonly Color AscendedAmber = new Color(0.96f, 0.72f, 0.42f, 1f);
        private static readonly Color WarningAmber = new Color(1.0f, 0.74f, 0.30f, 1f);
        private static readonly Color FocusDescColor = new Color(0.84f, 0.84f, 0.86f, 0.96f);
        private static readonly Color RowNormalBg = Color.clear;
        private static readonly Color RowHoverBg = Color.clear;
        private static readonly Color RowActiveGoldBg = Color.clear;
        private static readonly Color PanelCardBg = Color.clear;
        private static readonly Color PortraitFrameBg = new Color(0.03f, 0.03f, 0.05f, 0.72f);
        private static readonly Color PinnedNormalBg = Color.clear;
        private static readonly Color PinnedHoverBg = Color.clear;

        private static void AddGoldEdgeLines(GameObject row)
        {
            // Intentionally no decorative yellow lines — keep pure vanilla Silksong look!
        }

        private const int UiLayer = 5;

        private static readonly FieldInfo MenuButtonListEntriesField =
            AccessTools.Field(typeof(MenuButtonList), "entries");
        private static readonly FieldInfo MenuButtonListIsDirtyField =
            AccessTools.Field(typeof(MenuButtonList), "isDirty");
        private static readonly FieldInfo MenuButtonListLastSelectedField =
            AccessTools.Field(typeof(MenuButtonList), "lastSelected");
        private static readonly FieldInfo MenuSelectableDescTextField =
            AccessTools.Field(typeof(MenuSelectable), "descriptionText");
        private static readonly Type EntryType =
            typeof(MenuButtonList).GetNestedType("Entry", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo EntrySelectableField =
            AccessTools.Field(EntryType, "selectable");
        private static readonly FieldInfo MenuScreenDefaultHighlightField =
            AccessTools.Field(typeof(MenuScreen), "defaultHighlight");
        private static readonly FieldInfo MenuScreenBackButtonField =
            AccessTools.Field(typeof(MenuScreen), "backButton");
        private static readonly FieldInfo UiManagerIhField =
            AccessTools.Field(typeof(UIManager), "ih");
        private static readonly MethodInfo UiManagerShowMenuMethod =
            AccessTools.Method(typeof(UIManager), "ShowMenu", new[] { typeof(MenuScreen) });
        private static readonly MethodInfo UiManagerHideMenuMethod =
            AccessTools.Method(typeof(UIManager), "HideMenu", new[] { typeof(MenuScreen), typeof(bool) });
        private static readonly MethodInfo MenuSelectablePlayCancelSoundMethod =
            AccessTools.Method(typeof(MenuSelectable), "PlayCancelSound");
        private static readonly MethodInfo MenuSelectablePlaySubmitSoundMethod =
            AccessTools.Method(typeof(MenuSelectable), "PlaySubmitSound");
        private static readonly MethodInfo MenuSelectableForceDeselectMethod =
            AccessTools.Method(typeof(MenuSelectable), "ForceDeselect");
        private static readonly FieldInfo PauseButtonFlashEffectField =
            AccessTools.Field(typeof(PauseMenuButton), "flashEffect");
        private static readonly FieldInfo MenuButtonFlashEffectField =
            AccessTools.Field(typeof(MenuButton), "flashEffect");
        private static readonly FieldInfo InputHandlerControllerPressedField =
            AccessTools.Field(typeof(InputHandler), "_controllerPressed");
        private static readonly MethodInfo InputHandlerSetCursorVisibleMethod =
            AccessTools.Method(typeof(InputHandler), "SetCursorVisible", new[] { typeof(bool) });

        private static MenuButton _mainMenuOptionsGodhomeButton;
        private static GameObject _mainMenuOptionsGodhomeRow;

        private static NativeScreenHolder _hubScreen;
        private static NativeScreenHolder _pantheonsScreen;
        private static NativeScreenHolder _hallScreen;
        private static NativeScreenHolder _settingsScreen;
        private static NativeScreenHolder _advancedScreen;
        private static NativeScreenHolder _devScreen;
        private static NativeScreenHolder _globalOptionsScreen;
        private static NativeScreenHolder _challengesScreen;
        private static NativeScreenHolder _challengeDetailScreen;
        private static NativeScreenHolder _challengeCreateScreen;

        private static bool _challengeOpenedStandalone;
        private static Challenge.CustomChallengeRoomData _selectedChallenge;
        private static List<Challenge.CustomChallengeRoomData> _cachedChallenges = new List<Challenge.CustomChallengeRoomData>();
        private static BossDifficulty _challengePlayDiff = BossDifficulty.Attuned;
        private static bool _challengeUseRecLoadout = true;
        private static bool _challengeDeleteArmed;
        private static string _challengeStatusBanner = "";
        private static MenuButton _chalDiffBtn;
        private static MenuButton _chalLoadoutBtn;
        private static MenuButton _chalBeginBtn;
        private static MenuButton _chalEditBtn;
        private static MenuButton _chalExportBtn;
        private static MenuButton _chalDeleteBtn;

        private static Sprite _solidWhiteSprite;
        private static KeyCaptureListener _keyCapture;
        private static int _capturingKeySlot; // 0=none, 1=ToggleMenuKey, 2=QuickReturnHubKey
        public static bool IsCapturingKey => _capturingKeySlot != 0;
        private static ActiveSubScreen _activeScreen = ActiveSubScreen.None;
        private static bool _isTransitioning;

        // Interactive state
        private static int _selectedPantheonIdx;
        private static PantheonBindings _selectedBindings = PantheonBindings.None;
        private static int _selectedCategoryIdx;
        private static BossDifficulty _selectedDifficulty = BossDifficulty.Attuned;
        private static string _settingsFeedback = "";
        private static int _devJumpPantheonIdx;
        private static int _devJumpBossIdx;

        // Hub buttons
        private static MenuButton _hubContinueBtn;
        private static MenuButton _hubAbortBtn;
        private static MenuButton _hubPantheonsBtn;
        private static MenuButton _hubHallBtn;
        private static MenuButton _hubChallengeBtn;
        private static MenuButton _hubSettingsBtn;
        private static MenuButton _hubAdvancedBtn;
        private static MenuButton _hubDevBtn;

        public static bool IsAnyGodhomeScreenOpen => _activeScreen != ActiveSubScreen.None;

        private static Sprite GetSolidWhiteSprite()
        {
            if (_solidWhiteSprite != null) return _solidWhiteSprite;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var cols = new[] { Color.white, Color.white, Color.white, Color.white };
            tex.SetPixels(cols);
            tex.Apply();
            UnityEngine.Object.DontDestroyOnLoad(tex);
            _solidWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
            UnityEngine.Object.DontDestroyOnLoad(_solidWhiteSprite);
            return _solidWhiteSprite;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            var tr = go.transform;
            for (int i = 0; i < tr.childCount; i++)
            {
                SetLayerRecursive(tr.GetChild(i).gameObject, layer);
            }
        }

        // ==================== HARMONY PATCHES ====================

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToPauseMenu))]
        [HarmonyPrefix]
        public static void UIManager_UIGoToPauseMenu_Prefix(UIManager __instance)
        {
            HideAllScreensInstant();
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToPauseMenu))]
        [HarmonyPostfix]
        public static void UIManager_UIGoToPauseMenu_Postfix(UIManager __instance)
        {
            if (__instance != null)
            {
                __instance.StartCoroutine(EnsurePauseMenuMouseReadyRoutine(__instance));
            }
        }

        private static readonly FieldInfo UiManagerIsFadingMenuField =
            AccessTools.Field(typeof(UIManager), "isFadingMenu");

        /// <summary>
        /// Guarantees mouse hover & click work immediately on the VERY FIRST ESC pause after entering a save
        /// (fixes Silksong's PauseGameToggle leaving UI input / raycast / EventSystem module inactive until a submenu round-trip).
        /// </summary>
        private static IEnumerator EnsurePauseMenuMouseReadyRoutine(UIManager uim)
        {
            if (uim == null) yield break;
            float waited = 0f;
            while (waited < 0.85f)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                waited += 0.05f;
                var gm = GameManager.instance;
                if (gm == null || !gm.isPaused || IsAnyGodhomeScreenOpen) yield break;
                bool fading = UiManagerIsFadingMenuField != null && UiManagerIsFadingMenuField.GetValue(uim) is bool f && f;
                if (!fading && uim.pauseMenuScreen != null && uim.pauseMenuScreen.gameObject.activeInHierarchy)
                {
                    break;
                }
            }

            var gmEnd = GameManager.instance;
            if (gmEnd == null || !gmEnd.isPaused || IsAnyGodhomeScreenOpen || uim.pauseMenuScreen == null)
                yield break;

            try
            {
                // Make sure no leftover sibling MenuScreen (like optionsMenuScreen or saveProfileScreen) still blocks raycasts
                if (uim.optionsMenuScreen != null && uim.optionsMenuScreen != uim.pauseMenuScreen && !uim.optionsMenuScreen.gameObject.activeInHierarchy)
                    ForceHideMenuScreenImmediate(uim.optionsMenuScreen);

                var cg = uim.pauseMenuScreen.ScreenCanvasGroup ?? uim.pauseMenuScreen.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.alpha = 1f;
                    cg.interactable = true;
                    cg.blocksRaycasts = true;
                }
                uim.pauseMenuScreen.transform.SetAsLastSibling();

                EnsureUiInputAndMouseReady(uim);

                var es = EventSystem.current;
                if (es != null)
                {
                    es.sendNavigationEvents = true;
                    if (es.currentInputModule == null && uim.inputModule != null)
                    {
                        uim.inputModule.ActivateModule();
                    }
                }
            }
            catch { }
        }

        [HarmonyPatch(typeof(UIManager), "GoToPauseMenu")]
        [HarmonyPrefix]
        public static void UIManager_GoToPauseMenu_Prefix(UIManager __instance)
        {
            HideAllScreensInstant();
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToOptionsMenu))]
        [HarmonyPrefix]
        public static void UIManager_UIGoToOptionsMenu_Prefix(UIManager __instance)
        {
            HideAllScreensInstant();
            EnsureMainMenuOptionsButton(__instance);
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToOptionsMenu))]
        [HarmonyPostfix]
        public static void UIManager_UIGoToOptionsMenu_Postfix(UIManager __instance)
        {
            if (__instance != null && __instance.optionsMenuScreen != null)
            {
                __instance.StartCoroutine(EnsureVanillaScreenMouseReadyRoutine(__instance, __instance.optionsMenuScreen));
            }
        }

        [HarmonyPatch(typeof(UIManager), "ShowMenu", new[] { typeof(MenuScreen) })]
        [HarmonyPostfix]
        public static void UIManager_ShowMenu_Postfix(UIManager __instance, MenuScreen menu)
        {
            if (__instance != null && menu != null && !IsAnyGodhomeScreenOpen)
            {
                var gm = GameManager.instance;
                if (gm != null && gm.isPaused)
                {
                    __instance.StartCoroutine(EnsureVanillaScreenMouseReadyRoutine(__instance, menu));
                }
            }
        }

        /// <summary>
        /// Ensures ANY vanilla Silksong MenuScreen opened from the in-game Pause Menu (Options, Game, Audio,
        /// Video, Controller, Keyboard) immediately has working mouse hover & click!
        /// </summary>
        private static IEnumerator EnsureVanillaScreenMouseReadyRoutine(UIManager uim, MenuScreen screen)
        {
            if (uim == null || screen == null) yield break;
            float waited = 0f;
            while (waited < 0.85f)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                waited += 0.05f;
                if (IsAnyGodhomeScreenOpen || screen == null) yield break;
                bool fading = UiManagerIsFadingMenuField != null && UiManagerIsFadingMenuField.GetValue(uim) is bool f && f;
                if (!fading && screen.gameObject.activeInHierarchy)
                    break;
            }

            if (IsAnyGodhomeScreenOpen || screen == null || !screen.gameObject.activeInHierarchy)
                yield break;

            try
            {
                var cg = screen.ScreenCanvasGroup ?? screen.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.alpha = 1f;
                    cg.interactable = true;
                    cg.blocksRaycasts = true;
                }
                if (screen == uim.optionsMenuScreen)
                {
                    RewireOptionsScreenVerticalNavigation(uim.optionsMenuScreen);
                    SelectFirstOptionsEntryIfNothingSelected(uim.optionsMenuScreen);
                }
                EnsureUiInputAndMouseReady(uim);
            }
            catch { }
        }

        [HarmonyPatch(typeof(UIManager), "GoToOptionsMenu")]
        [HarmonyPrefix]
        public static void UIManager_GoToOptionsMenu_Prefix(UIManager __instance)
        {
            EnsureMainMenuOptionsButton(__instance);
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIClosePauseMenu))]
        [HarmonyPrefix]
        public static void UIManager_UIClosePauseMenu_Prefix()
        {
            HideAllScreensInstant();
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIClearPauseMenu))]
        [HarmonyPrefix]
        public static void UIManager_UIClearPauseMenu_Prefix()
        {
            HideAllScreensInstant();
        }

        [HarmonyPatch(typeof(UIManager), "HideCurrentMenu")]
        [HarmonyPrefix]
        public static void UIManager_HideCurrentMenu_Prefix()
        {
            if (IsAnyGodhomeScreenOpen)
            {
                HideAllScreensInstant();
            }
        }

        [HarmonyPatch(typeof(UIManager), "UIGoBack")]
        [HarmonyPrefix]
        public static bool UIManager_UIGoBack_Prefix(ref bool __result)
        {
            if (!IsAnyGodhomeScreenOpen) return true;
            if (_capturingKeySlot != 0)
            {
                CancelKeyCapture();
                __result = true;
                return false;
            }
            NavigateBackOneLevel();
            __result = true;
            return false;
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.TogglePauseGame))]
        [HarmonyPrefix]
        public static bool UIManager_TogglePauseGame_Prefix()
        {
            if (Challenge.ChallengeArenaEditor.TryHandleSpawnBack()) return false;
            if (!IsAnyGodhomeScreenOpen) return true;
            if (_capturingKeySlot != 0)
            {
                CancelKeyCapture();
                return false;
            }
            NavigateBackOneLevel();
            return false;
        }

        [HarmonyPatch(typeof(MenuSelectable), nameof(MenuSelectable.OnCancel))]
        [HarmonyPrefix]
        public static bool MenuSelectable_OnCancel_Prefix(MenuSelectable __instance)
        {
            if (!IsAnyGodhomeScreenOpen || __instance == null) return true;
            if (!BelongsToGodhomeScreen(__instance.transform)) return true;

            try { MenuSelectablePlayCancelSoundMethod?.Invoke(__instance, null); } catch { }
            if (_capturingKeySlot != 0)
            {
                CancelKeyCapture();
                return false;
            }
            NavigateBackOneLevel();
            return false;
        }

        // ==================== LIVE DEVELOPER MODE REACTIVITY ====================

        public static void OnDeveloperModeChanged(bool enabled)
        {
            try
            {
                if (_activeScreen == ActiveSubScreen.Developer && !enabled)
                {
                    SwitchScreen(ActiveSubScreen.Hub);
                    return;
                }

                if (_hubScreen != null && _hubScreen.Root != null)
                {
                    RefreshHubScreen();
                    if (_activeScreen == ActiveSubScreen.Hub && _hubScreen.ButtonList != null)
                    {
                        _hubScreen.ButtonList.SetupActive();
                    }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"GodhomePauseMenu.OnDeveloperModeChanged warning: {ex.Message}");
            }
        }

        // ==================== OPTIONS MENU INJECTION (MAIN MENU + IN-GAME) ====================

        private static void EnsureMainMenuOptionsButton(UIManager uim)
        {
            try
            {
                if (uim == null || uim.optionsMenuScreen == null) return;
                bool inMainMenu = GameManager.instance == null || !GameManager.instance.IsGameplayScene();
                // Show Godhome Settings in Main Menu -> Options (always) and in-game ESC -> Options (Godhome saves only).
                // Never touches pauseMenuScreen so it stays 100% compatible with other Pause Menu mods!
                bool showHere = inMainMenu || GodhomeManager.IsGodhomeModeActive;

                if (_mainMenuOptionsGodhomeButton != null && _mainMenuOptionsGodhomeRow != null)
                {
                    SetButtonText(_mainMenuOptionsGodhomeRow, GodhomeLocale.T("PM_GODHOME_SETTINGS"), VanillaWhite);
                    _mainMenuOptionsGodhomeRow.SetActive(showHere);
                    _mainMenuOptionsGodhomeButton.gameObject.SetActive(showHere);
                    var mblEx = uim.optionsMenuScreen.GetComponentInChildren<MenuButtonList>(true);
                    if (mblEx != null)
                    {
                        if (showHere)
                        {
                            MenuButton backBtnEx = MenuScreenBackButtonField?.GetValue(uim.optionsMenuScreen) as MenuButton;
                            Selectable lastContentEx = null;
                            if (MenuButtonListEntriesField?.GetValue(mblEx) is Array arrEx && EntrySelectableField != null)
                            {
                                for (int i = 0; i < arrEx.Length; i++)
                                {
                                    var s = EntrySelectableField.GetValue(arrEx.GetValue(i)) as Selectable;
                                    if (s != null && s != backBtnEx && s != _mainMenuOptionsGodhomeButton &&
                                        s.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) < 0)
                                        lastContentEx = s;
                                }
                            }
                            InsertIntoMenuButtonList(mblEx, lastContentEx, _mainMenuOptionsGodhomeButton);
                        }
                        else
                        {
                            // Remove the hidden Godhome Settings entry from MenuButtonList.entries so MenuButtonList.OnEnable()
                            // NEVER wires Keyboard.selectOnDown -> disabled Godhome Settings instead of Back!
                            RemoveFromMenuButtonList(mblEx, _mainMenuOptionsGodhomeButton);
                        }
                        try { MenuButtonListIsDirtyField?.SetValue(mblEx, true); } catch { }
                        if (uim.optionsMenuScreen.gameObject.activeInHierarchy)
                            mblEx.SetupActive();
                    }
                    RewireOptionsScreenVerticalNavigation(uim.optionsMenuScreen);
                    return;
                }

                MenuButton backBtn = MenuScreenBackButtonField?.GetValue(uim.optionsMenuScreen) as MenuButton;
                var mbl = uim.optionsMenuScreen.GetComponentInChildren<MenuButtonList>(true);

                var orderedContentBtns = new List<MenuButton>();
                if (mbl != null && MenuButtonListEntriesField?.GetValue(mbl) is Array entriesArr && EntrySelectableField != null)
                {
                    for (int i = 0; i < entriesArr.Length; i++)
                    {
                        var sel = EntrySelectableField.GetValue(entriesArr.GetValue(i)) as MenuButton;
                        if (sel == null || sel == backBtn) continue;
                        if (sel.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        orderedContentBtns.Add(sel);
                    }
                }
                if (orderedContentBtns.Count == 0)
                {
                    foreach (var mb in uim.optionsMenuScreen.GetComponentsInChildren<MenuButton>(true))
                    {
                        if (mb == null || mb == backBtn) continue;
                        if (mb.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        orderedContentBtns.Add(mb);
                    }
                }
                if (orderedContentBtns.Count == 0) return;

                MenuButton lastBtn = orderedContentBtns[orderedContentBtns.Count - 1];
                var selList = new List<Selectable>(orderedContentBtns.Count);
                foreach (var b in orderedContentBtns) selList.Add(b);
                Transform listRoot = FindCommonParent(selList, lastBtn.transform.parent);
                Transform lastRow = FindDirectChildOf(lastBtn.transform, listRoot) ?? lastBtn.transform;

                GameObject cloneRow = UnityEngine.Object.Instantiate(lastRow.gameObject, listRoot);
                cloneRow.name = "GodhomeGlobalOptionsButton";
                cloneRow.transform.SetSiblingIndex(lastRow.GetSiblingIndex() + 1);
                SetLayerRecursive(cloneRow, UiLayer);

                StripLocalizationComponents(cloneRow);
                StripEventTriggers(cloneRow);
                SetButtonText(cloneRow, GodhomeLocale.T("PM_GODHOME_SETTINGS"), VanillaWhite);

                var menuBtn = cloneRow.GetComponentInChildren<MenuButton>(true);
                if (menuBtn != null)
                {
                    menuBtn.buttonType = MenuButton.MenuButtonType.Proceed;
                    menuBtn.OnSubmitPressed = new UnityEvent();
                    menuBtn.OnSubmitPressed.AddListener(OpenGodhomeFromOptionsMenu);
                    EnsureRaycastableGraphic(menuBtn.gameObject, makeChildrenNonRaycast: true);
                    EnsureHoverBridge(menuBtn.gameObject, null, null, Color.clear, Color.clear);
                    _mainMenuOptionsGodhomeButton = menuBtn;
                    _mainMenuOptionsGodhomeRow = cloneRow;

                    PositionInsertedRowIfManualLayout(listRoot, lastRow, cloneRow.transform);

                    if (mbl != null)
                    {
                        if (showHere)
                            InsertIntoMenuButtonList(mbl, lastBtn, menuBtn);
                        else
                            RemoveFromMenuButtonList(mbl, menuBtn);
                        try { MenuButtonListIsDirtyField?.SetValue(mbl, true); } catch { }
                    }
                }

                cloneRow.SetActive(showHere);
                if (mbl != null && uim.optionsMenuScreen.gameObject.activeInHierarchy)
                    mbl.SetupActive();
                RewireOptionsScreenVerticalNavigation(uim.optionsMenuScreen);

                GodhomePlugin.Log.LogInfo(
                    $"[Godhome] Injected vanilla-white 'Godhome Settings' under '{lastBtn.name}' in Main Menu Options (listRoot='{listRoot.name}', count={orderedContentBtns.Count}).");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"EnsureMainMenuOptionsButton warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Explicitly links ONLY the currently active buttons in Silksong's Options screen (including Back!)
        /// so hiding 'Godhome Settings' in-game NEVER leaves 'Keyboard' pointing down to a disabled button!
        /// </summary>
        private static void RewireOptionsScreenVerticalNavigation(MenuScreen optionsScreen)
        {
            if (optionsScreen == null) return;
            try
            {
                // Keep it correct FOREVER: MenuButtonList.OnEnable()/SetupActive() re-runs on every open and could
                // re-link Keyboard -> (hidden) Godhome Settings -> dead end instead of Back.
                if (optionsScreen.GetComponent<OptionsNavEnforcer>() == null)
                    optionsScreen.gameObject.AddComponent<OptionsNavEnforcer>().Screen = optionsScreen;

                ApplyOptionsNavigation(optionsScreen);
            }
            catch { }
        }

        private static void SelectFirstOptionsEntryIfNothingSelected(MenuScreen optionsScreen)
        {
            try
            {
                var es = EventSystem.current;
                if (es == null || optionsScreen == null) return;
                var cur = es.currentSelectedGameObject;
                if (cur != null && cur.activeInHierarchy && cur.transform.IsChildOf(optionsScreen.transform)) return;

                var mbl = optionsScreen.GetComponentInChildren<MenuButtonList>(true);
                if (mbl != null && MenuButtonListEntriesField?.GetValue(mbl) is Array arr && EntrySelectableField != null)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var sel = EntrySelectableField.GetValue(arr.GetValue(i)) as Selectable;
                        if (sel != null && sel.gameObject.activeInHierarchy && sel.interactable)
                        {
                            es.SetSelectedGameObject(sel.gameObject);
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        private sealed class OptionsNavEnforcer : MonoBehaviour
        {
            public MenuScreen Screen;
            private void LateUpdate()
            {
                if (Screen == null || !Screen.gameObject.activeInHierarchy || IsAnyGodhomeScreenOpen) return;
                ApplyOptionsNavigation(Screen);
            }
        }

        private static void ApplyOptionsNavigation(MenuScreen optionsScreen)
        {
            try
            {
                var mbl = optionsScreen.GetComponentInChildren<MenuButtonList>(true);
                MenuButton backBtn = MenuScreenBackButtonField?.GetValue(optionsScreen) as MenuButton;
                var active = new List<Selectable>();

                if (mbl != null && MenuButtonListEntriesField?.GetValue(mbl) is Array entriesArr && EntrySelectableField != null)
                {
                    for (int i = 0; i < entriesArr.Length; i++)
                    {
                        var sel = EntrySelectableField.GetValue(entriesArr.GetValue(i)) as Selectable;
                        if (sel != null && sel != backBtn && sel.gameObject.activeInHierarchy && sel.interactable && !active.Contains(sel))
                            active.Add(sel);
                    }
                }

                if (backBtn != null && backBtn.gameObject.activeInHierarchy && backBtn.interactable)
                {
                    active.Add(backBtn);
                }

                if (active.Count < 2) return;

                for (int i = 0; i < active.Count; i++)
                {
                    var nav = active[i].navigation;
                    var up = active[(i - 1 + active.Count) % active.Count];
                    var down = active[(i + 1) % active.Count];
                    if (nav.mode == Navigation.Mode.Explicit && nav.selectOnUp == up && nav.selectOnDown == down)
                        continue;
                    nav.mode = Navigation.Mode.Explicit;
                    nav.selectOnUp = up;
                    nav.selectOnDown = down;
                    active[i].navigation = nav;
                }
            }
            catch { }
        }

        private static void OpenGodhomeFromOptionsMenu()
        {
            if (_isTransitioning) return;
            bool inMainMenu = GameManager.instance == null || !GameManager.instance.IsGameplayScene();
            if (inMainMenu)
                OpenGlobalOptionsFromOptionsMenu();
            else
                OpenHubFromOptionsMenu();
        }

        private static void OpenGlobalOptionsFromOptionsMenu()
        {
            if (_isTransitioning) return;
            var uim = UIManager.instance;
            if (uim == null) return;

            EnsureAllSubScreensBuilt(uim);
            if (_globalOptionsScreen == null || _globalOptionsScreen.Screen == null) return;

            RefreshGlobalOptionsScreen();
            uim.StartCoroutine(TransitionCoroutine(uim, uim.optionsMenuScreen, _globalOptionsScreen, ActiveSubScreen.MainMenuGlobalOptions));
        }

        // ==================== SCREEN NAVIGATION ====================

        private static void OpenHubFromOptionsMenu()
        {
            if (_isTransitioning || !GodhomeManager.IsGodhomeModeActive) return;
            var uim = UIManager.instance;
            if (uim == null) return;

            if (GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen)
                GodhomeUI.Instance.SetMenuOpen(false);

            EnsureAllSubScreensBuilt(uim);
            if (_hubScreen == null || _hubScreen.Screen == null) return;

            RefreshHubScreen();
            uim.StartCoroutine(TransitionCoroutine(uim, uim.optionsMenuScreen, _hubScreen, ActiveSubScreen.Hub));
        }

        private static Selectable GetHubButtonForSubScreen(ActiveSubScreen sub) => sub switch
        {
            ActiveSubScreen.Pantheons => _hubPantheonsBtn,
            ActiveSubScreen.HallOfGods => _hubHallBtn,
            ActiveSubScreen.ChallengeRooms => _hubChallengeBtn,
            ActiveSubScreen.Settings => _hubSettingsBtn,
            ActiveSubScreen.AdvancedSettings => _hubAdvancedBtn,
            ActiveSubScreen.Developer => _hubDevBtn,
            _ => null
        };

        private static void SetFocusDescription(MenuButton btn, string desc, Color? color = null)
        {
            if (btn == null) return;
            _focusDescriptions[btn.gameObject] = (desc ?? "", color ?? FocusDescColor);
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == btn.gameObject)
            {
                UpdateFocusDescriptionForObject(btn.gameObject);
            }
        }

        private static void UpdateFocusDescriptionForObject(GameObject selectedGo)
        {
            var h = GetHolder(_activeScreen);
            if (h == null) return;

            if (selectedGo != null &&
                _focusDescriptions.TryGetValue(selectedGo, out var entry) &&
                !string.IsNullOrEmpty(entry.Desc))
            {
                if (h.FocusDescTmp != null) { h.FocusDescTmp.text = entry.Desc; h.FocusDescTmp.color = entry.Color; }
                if (h.FocusDescUi != null) { h.FocusDescUi.text = entry.Desc; h.FocusDescUi.color = entry.Color; }
            }
            else
            {
                if (h.FocusDescTmp != null) h.FocusDescTmp.text = "";
                if (h.FocusDescUi != null) h.FocusDescUi.text = "";
            }
        }

        private static void DetectNativeSilksongOptionFonts(
            UIManager uim,
            GameObject buttonTemplate,
            out float optionFontSize,
            out float descFontSize)
        {
            float optFound = 0f;
            float descFound = 0f;

            try
            {
                if (uim?.gameOptionsMenuScreen != null)
                {
                    var opt = uim.gameOptionsMenuScreen.GetComponentInChildren<MenuOptionHorizontal>(true);
                    if (opt != null)
                    {
                        if (opt.optionText != null && opt.optionText.fontSize > 10f)
                        {
                            optFound = opt.optionText.fontSize;
                        }
                        if (optFound <= 10f)
                        {
                            var lblTmp = opt.GetComponentInChildren<TMP_Text>(true);
                            if (lblTmp != null && lblTmp.fontSize > 10f)
                                optFound = lblTmp.fontSize;
                        }
                        if (MenuSelectableDescTextField?.GetValue(opt) is Animator descAnim && descAnim != null)
                        {
                            var dt = descAnim.GetComponentInChildren<TMP_Text>(true);
                            if (dt != null && dt.fontSize > 10f) descFound = dt.fontSize;
                            else
                            {
                                var du = descAnim.GetComponentInChildren<Text>(true);
                                if (du != null && du.fontSize > 10f) descFound = du.fontSize;
                            }
                        }
                    }
                }
            }
            catch { }

            if (optFound <= 10f && buttonTemplate != null)
            {
                try
                {
                    var t = buttonTemplate.GetComponentInChildren<TMP_Text>(true);
                    if (t != null && t.fontSize > 10f) optFound = t.fontSize;
                    else
                    {
                        var u = buttonTemplate.GetComponentInChildren<Text>(true);
                        if (u != null && u.fontSize > 10f) optFound = u.fontSize;
                    }
                }
                catch { }
            }

            optionFontSize = Mathf.Clamp(optFound > 10f ? optFound : 42f, 34f, 48f);
            descFontSize = Mathf.Clamp(descFound > 10f ? descFound : Mathf.Round(optionFontSize * 0.62f), 22f, 30f);
        }

        private static void SwitchScreen(ActiveSubScreen target, Selectable preferredFocus = null)
        {
            if (_isTransitioning) return;
            var uim = UIManager.instance;
            if (uim == null) return;

            EnsureAllSubScreensBuilt(uim);
            NativeScreenHolder fromHolder = GetHolder(_activeScreen);
            NativeScreenHolder toHolder = GetHolder(target);
            if (toHolder == null || toHolder.Screen == null) return;

            RefreshHolder(target);
            MenuScreen fromScreen = fromHolder != null ? fromHolder.Screen : uim.optionsMenuScreen;
            uim.StartCoroutine(TransitionCoroutine(uim, fromScreen, toHolder, target, preferredFocus));
        }

        public static void NavigateBackOneLevel()
        {
            if (_isTransitioning || _activeScreen == ActiveSubScreen.None) return;
            var uim = UIManager.instance;
            if (uim == null) return;

            CancelKeyCapture();
            ActiveSubScreen returningFrom = _activeScreen;

            if (returningFrom == ActiveSubScreen.ChallengeDetail ||
                returningFrom == ActiveSubScreen.ChallengeCreate)
            {
                SwitchScreen(ActiveSubScreen.ChallengeRooms);
            }
            else if (returningFrom == ActiveSubScreen.ChallengeRooms)
            {
                if (_challengeOpenedStandalone)
                {
                    _challengeOpenedStandalone = false;
                    ClosePauseAndExecute(null);
                }
                else
                {
                    SwitchScreen(ActiveSubScreen.Hub, _hubChallengeBtn);
                }
            }
            else if (returningFrom == ActiveSubScreen.MainMenuGlobalOptions ||
                returningFrom == ActiveSubScreen.Hub)
            {
                uim.StartCoroutine(ReturnToOptionsMenuCoroutine(uim));
            }
            else
            {
                SwitchScreen(ActiveSubScreen.Hub, GetHubButtonForSubScreen(returningFrom));
            }
        }

        private static void ForceHideMenuScreenImmediate(MenuScreen screen)
        {
            if (screen == null) return;
            try
            {
                var cg = screen.ScreenCanvasGroup ?? screen.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.alpha = 0f;
                    cg.interactable = false;
                    cg.blocksRaycasts = false;
                }
                screen.gameObject.SetActive(false);
            }
            catch { }
        }

        private static void SetSilksongKeyboardMode(bool keyboardMode)
        {
            try
            {
                InputHandlerControllerPressedField?.SetValue(null, keyboardMode);
                if (InputHandler.Instance != null)
                    InputHandlerSetCursorVisibleMethod?.Invoke(InputHandler.Instance, new object[] { !keyboardMode });
                Cursor.visible = !keyboardMode;
                Cursor.lockState = CursorLockMode.None;
                var uim = UIManager.instance;
                if (uim != null && uim.inputModule != null)
                {
                    uim.inputModule.allowMouseInput = !keyboardMode;
                }
            }
            catch { }
        }

        private static void EnsureUiInputAndMouseReady(UIManager uim)
        {
            try
            {
                // Only call StartUIInput() if UI input is not already active — calling StartUIInput() or
                // clearing _controllerPressed unconditionally causes Silksong to unhide the mouse cursor
                // every time the player selects a menu item with the keyboard!
                InputHandler ih = (uim != null ? UiManagerIhField?.GetValue(uim) as InputHandler : null) ?? InputHandler.Instance;
                if (ih != null && !ih.acceptingInput)
                {
                    ih.StartUIInput();
                }

                bool kbMode = InputHandlerControllerPressedField != null &&
                              InputHandlerControllerPressedField.GetValue(null) is bool cp && cp;

                // Preserve current keyboard/mouse mode: never force allowMouseInput=true when in keyboard mode!
                if (uim != null && uim.inputModule != null)
                {
                    uim.inputModule.allowMouseInput = !kbMode && Cursor.visible;
                }

                if (uim != null && uim.UICanvas != null)
                {
                    var ray = uim.UICanvas.GetComponent<GraphicRaycaster>();
                    if (ray != null && !ray.enabled) ray.enabled = true;
                }

                var es = EventSystem.current;
                if (es != null)
                {
                    es.sendNavigationEvents = true;
                    if (es.currentInputModule == null && uim != null && uim.inputModule != null)
                    {
                        uim.inputModule.ActivateModule();
                    }
                }

                // Unlock cursor so mouse works whenever moved, WITHOUT forcing Cursor.visible = true
                // during keyboard/controller navigation (preserves Silksong's native auto-hide cursor!).
                Cursor.lockState = CursorLockMode.None;
            }
            catch { }
        }

        private static IEnumerator TransitionCoroutine(
            UIManager uim,
            MenuScreen fromScreen,
            NativeScreenHolder toHolder,
            ActiveSubScreen targetEnum,
            Selectable preferredFocus = null)
        {
            _isTransitioning = true;
            try
            {
                if (fromScreen != null)
                {
                    if (UiManagerHideMenuMethod != null &&
                        UiManagerHideMenuMethod.Invoke(uim, new object[] { fromScreen, true }) is IEnumerator hideEnum)
                    {
                        yield return uim.StartCoroutine(hideEnum);
                    }
                    ForceHideMenuScreenImmediate(fromScreen);
                }

                if (uim.optionsMenuScreen != null && uim.optionsMenuScreen != toHolder.Screen)
                    ForceHideMenuScreenImmediate(uim.optionsMenuScreen);
                if (uim.pauseMenuScreen != null && uim.pauseMenuScreen != toHolder.Screen)
                    ForceHideMenuScreenImmediate(uim.pauseMenuScreen);

                _activeScreen = targetEnum;

                // Determine exact target focus and write it to MenuButtonList.lastSelected & MenuScreen.defaultHighlight
                // BEFORE activating toHolder.Root so OnEnable()/ShowMenu() NEVER jump to the top button!
                Selectable targetFocus = (preferredFocus != null && preferredFocus.gameObject.activeSelf && preferredFocus.interactable)
                    ? preferredFocus
                    : FindFirstActiveButton(toHolder);

                try { MenuScreenDefaultHighlightField?.SetValue(toHolder.Screen, targetFocus); } catch { }
                try { MenuButtonListLastSelectedField?.SetValue(toHolder.ButtonList, targetFocus as MenuSelectable); } catch { }

                if (toHolder.Root != null)
                {
                    SetLayerRecursive(toHolder.Root, UiLayer);
                    toHolder.Root.SetActive(true);
                    toHolder.Root.transform.SetAsLastSibling();
                }

                LayoutAndWireScreen(toHolder, targetFocus);

                if (UiManagerShowMenuMethod != null &&
                    UiManagerShowMenuMethod.Invoke(uim, new object[] { toHolder.Screen }) is IEnumerator showEnum)
                {
                    yield return uim.StartCoroutine(showEnum);
                }

                var cg = toHolder.Screen.ScreenCanvasGroup ?? toHolder.Root?.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    cg.alpha = 1f;
                    cg.interactable = true;
                    cg.blocksRaycasts = true;
                }

                if (toHolder.Scroll != null)
                {
                    toHolder.Scroll.verticalNormalizedPosition = 1f;
                }

                EnsureUiInputAndMouseReady(uim);
                if (targetFocus != null && targetFocus.gameObject.activeInHierarchy && EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(targetFocus.gameObject);
                    UpdateFocusDescriptionForObject(targetFocus.gameObject);
                }
                else
                {
                    UpdateFocusDescriptionForObject(null);
                }
            }
            finally
            {
                _isTransitioning = false;
            }
        }

        private static IEnumerator ReturnToOptionsMenuCoroutine(UIManager uim)
        {
            _isTransitioning = true;
            try
            {
                var cur = GetHolder(_activeScreen);
                _activeScreen = ActiveSubScreen.None;

                if (cur != null && cur.Screen != null)
                {
                    if (UiManagerHideMenuMethod != null &&
                        UiManagerHideMenuMethod.Invoke(uim, new object[] { cur.Screen, true }) is IEnumerator hideEnum)
                    {
                        yield return uim.StartCoroutine(hideEnum);
                    }
                    ForceHideMenuScreenImmediate(cur.Screen);
                }

                if (uim.optionsMenuScreen != null)
                {
                    // Set lastSelected & defaultHighlight BEFORE activating Options so focus lands cleanly
                    // on "Godhome Settings" with zero 1-frame jump to the top button!
                    if (_mainMenuOptionsGodhomeButton != null)
                    {
                        try { MenuScreenDefaultHighlightField?.SetValue(uim.optionsMenuScreen, _mainMenuOptionsGodhomeButton); } catch { }
                        var mblPre = uim.optionsMenuScreen.GetComponentInChildren<MenuButtonList>(true);
                        if (mblPre != null)
                        {
                            try { MenuButtonListLastSelectedField?.SetValue(mblPre, _mainMenuOptionsGodhomeButton); } catch { }
                        }
                    }

                    uim.optionsMenuScreen.gameObject.SetActive(true);
                    EnsureMainMenuOptionsButton(uim);
                    if (UiManagerShowMenuMethod != null &&
                        UiManagerShowMenuMethod.Invoke(uim, new object[] { uim.optionsMenuScreen }) is IEnumerator showEnum)
                    {
                        yield return uim.StartCoroutine(showEnum);
                    }
                    var cg = uim.optionsMenuScreen.ScreenCanvasGroup ?? uim.optionsMenuScreen.GetComponent<CanvasGroup>();
                    if (cg != null)
                    {
                        cg.alpha = 1f;
                        cg.interactable = true;
                        cg.blocksRaycasts = true;
                    }
                    var mbl = uim.optionsMenuScreen.GetComponentInChildren<MenuButtonList>(true);
                    if (mbl != null) mbl.SetupActive();
                    RewireOptionsScreenVerticalNavigation(uim.optionsMenuScreen);

                    EnsureUiInputAndMouseReady(uim);
                    if (_mainMenuOptionsGodhomeButton != null && _mainMenuOptionsGodhomeButton.gameObject.activeInHierarchy && EventSystem.current != null)
                    {
                        EventSystem.current.SetSelectedGameObject(_mainMenuOptionsGodhomeButton.gameObject);
                    }
                }
            }
            finally
            {
                _isTransitioning = false;
            }
        }

        public static void HideAllScreensInstant()
        {
            CancelKeyCapture();
            _activeScreen = ActiveSubScreen.None;
            _isTransitioning = false;
            HideHolderInstant(_hubScreen);
            HideHolderInstant(_pantheonsScreen);
            HideHolderInstant(_hallScreen);
            HideHolderInstant(_settingsScreen);
            HideHolderInstant(_advancedScreen);
            HideHolderInstant(_devScreen);
            HideHolderInstant(_globalOptionsScreen);
            HideHolderInstant(_challengesScreen);
            HideHolderInstant(_challengeDetailScreen);
            HideHolderInstant(_challengeCreateScreen);
        }

        private static void HideHolderInstant(NativeScreenHolder h)
        {
            if (h == null || h.Root == null) return;
            ForceHideMenuScreenImmediate(h.Screen);
            h.Root.SetActive(false);
        }

        private static void ClosePauseAndExecute(Action action)
        {
            HideAllScreensInstant();
            var uim = UIManager.instance;
            if (uim != null)
            {
                if (uim.optionsMenuScreen != null)
                    ForceHideMenuScreenImmediate(uim.optionsMenuScreen);
                if (action == null)
                {
                    try { uim.UIClosePauseMenu(); } catch { }
                }
                else
                {
                    // Do NOT call UIClosePauseMenu() when action immediately starts SafeSceneTransitionRoutine!
                    // UIClosePauseMenu() starts an async PauseGameToggleByMenu() coroutine that double-toggles
                    // back into PAUSED (actorSnapshotPaused), muting the Godhome transition tink chime!
                    if (uim.pauseMenuScreen != null)
                        ForceHideMenuScreenImmediate(uim.pauseMenuScreen);
                }
            }
            action?.Invoke();
        }

        private static bool BelongsToGodhomeScreen(Transform tf)
        {
            if (tf == null) return false;
            return IsChildOfHolder(tf, _hubScreen) ||
                   IsChildOfHolder(tf, _pantheonsScreen) ||
                   IsChildOfHolder(tf, _hallScreen) ||
                   IsChildOfHolder(tf, _settingsScreen) ||
                   IsChildOfHolder(tf, _advancedScreen) ||
                   IsChildOfHolder(tf, _devScreen) ||
                   IsChildOfHolder(tf, _globalOptionsScreen) ||
                   IsChildOfHolder(tf, _challengesScreen) ||
                   IsChildOfHolder(tf, _challengeDetailScreen) ||
                   IsChildOfHolder(tf, _challengeCreateScreen);
        }

        private static bool IsChildOfHolder(Transform tf, NativeScreenHolder h) =>
            h != null && h.Root != null && (tf == h.Root.transform || tf.IsChildOf(h.Root.transform));

        private static NativeScreenHolder GetHolder(ActiveSubScreen s) => s switch
        {
            ActiveSubScreen.Hub => _hubScreen,
            ActiveSubScreen.Pantheons => _pantheonsScreen,
            ActiveSubScreen.HallOfGods => _hallScreen,
            ActiveSubScreen.Settings => _settingsScreen,
            ActiveSubScreen.AdvancedSettings => _advancedScreen,
            ActiveSubScreen.Developer => _devScreen,
            ActiveSubScreen.MainMenuGlobalOptions => _globalOptionsScreen,
            ActiveSubScreen.ChallengeRooms => _challengesScreen,
            ActiveSubScreen.ChallengeDetail => _challengeDetailScreen,
            ActiveSubScreen.ChallengeCreate => _challengeCreateScreen,
            _ => null
        };

        // ==================== SUB-SCREEN CONSTRUCTION ====================

        private static void EnsureAllSubScreensBuilt(UIManager uim)
        {
            if (uim == null) return;
            MenuScreen templateScreen = uim.optionsMenuScreen != null ? uim.optionsMenuScreen : uim.pauseMenuScreen;
            if (templateScreen == null) return;

            if (_hubScreen == null || _hubScreen.Root == null)
            {
                _hubScreen = CreateClonedSubScreen(templateScreen, "GodhomeHubMenuScreen", GodhomeLocale.T("PM_TITLE_HUB"), useScroll: false, pinnedTopHeight: 0f);
                _hubScreen.RowWidth = 960f;
                _hubScreen.RowHeight = 76f;
                _hubScreen.RowSpacing = 12f;
                _hubScreen.RowFontSize = 0f; // exact native MenuButton font size (matches the Back button 1:1!)
                BuildHubButtons(_hubScreen);
            }
            if (_pantheonsScreen == null || _pantheonsScreen.Root == null)
            {
                _pantheonsScreen = CreateClonedSubScreen(templateScreen, "GodhomePantheonsMenuScreen", GodhomeLocale.T("PM_TITLE_PANTHEONS"), useScroll: false, pinnedTopHeight: 0f);
                _pantheonsScreen.RowWidth = 1040f;
                _pantheonsScreen.RowHeight = 64f;
                _pantheonsScreen.RowSpacing = 10f;
                _pantheonsScreen.RowFontSize = 0f;
                BuildPantheonsButtons(_pantheonsScreen);
            }
            if (_hallScreen == null || _hallScreen.Root == null)
            {
                _hallScreen = CreateClonedSubScreen(templateScreen, "GodhomeHallOfGodsMenuScreen", GodhomeLocale.T("PM_TITLE_HALL"), useScroll: true, pinnedTopHeight: 128f);
                _hallScreen.RowWidth = 1120f;
                _hallScreen.RowHeight = 68f;
                _hallScreen.RowSpacing = 8f;
                _hallScreen.RowFontSize = 0f;
                if (_hallScreen.ContentArea != null)
                {
                    _hallScreen.ContentArea.offsetMax = new Vector2(660f, -296f);
                    _hallScreen.ContentArea.offsetMin = new Vector2(-660f, 224f);
                }
                BuildHallOfGodsButtons(_hallScreen);
            }
            if (_settingsScreen == null || _settingsScreen.Root == null)
            {
                _settingsScreen = CreateClonedSubScreen(templateScreen, "GodhomeSettingsMenuScreen", GodhomeLocale.T("PM_TITLE_SETTINGS"), useScroll: true, pinnedTopHeight: 0f);
                _settingsScreen.RowWidth = 1040f;
                _settingsScreen.RowHeight = 62f;
                _settingsScreen.RowSpacing = 8f;
                _settingsScreen.RowFontSize = 0f;
                BuildSettingsButtons(_settingsScreen);
            }
            if (_advancedScreen == null || _advancedScreen.Root == null)
            {
                _advancedScreen = CreateClonedSubScreen(templateScreen, "GodhomeAdvancedSettingsMenuScreen", GodhomeLocale.T("PM_TITLE_ADVANCED"), useScroll: true, pinnedTopHeight: 0f);
                _advancedScreen.RowWidth = 1040f;
                _advancedScreen.RowHeight = 62f;
                _advancedScreen.RowSpacing = 8f;
                _advancedScreen.RowFontSize = 0f;
                BuildAdvancedButtons(_advancedScreen);
            }
            if (_devScreen == null || _devScreen.Root == null)
            {
                _devScreen = CreateClonedSubScreen(templateScreen, "GodhomeDeveloperMenuScreen", GodhomeLocale.T("PM_TITLE_DEV"), useScroll: true, pinnedTopHeight: 0f);
                _devScreen.RowWidth = 1040f;
                _devScreen.RowHeight = 62f;
                _devScreen.RowSpacing = 8f;
                _devScreen.RowFontSize = 0f;
                BuildDeveloperButtons(_devScreen);
            }
            if (_globalOptionsScreen == null || _globalOptionsScreen.Root == null)
            {
                _globalOptionsScreen = CreateClonedSubScreen(templateScreen, "GodhomeGlobalOptionsMenuScreen", GodhomeLocale.T("PM_TITLE_GLOBAL"), useScroll: true, pinnedTopHeight: 0f);
                // Pure vanilla Silksong Options look: plain white rows, native fleur cursors, native font size, no card boxes
                _globalOptionsScreen.VanillaStyle = true;
                _globalOptionsScreen.RowWidth = 1040f;
                _globalOptionsScreen.RowHeight = 62f;
                _globalOptionsScreen.RowSpacing = 8f;
                _globalOptionsScreen.RowFontSize = 0f; // keep the template's native Options font size
                if (_globalOptionsScreen.Scroll != null)
                {
                    var bgImg = _globalOptionsScreen.Scroll.GetComponent<Image>();
                    if (bgImg != null) bgImg.color = new Color(0f, 0f, 0f, 0f);
                }
                // Subtle soft rectangular readability backing behind Godhome Options (2x height) ONLY while GODHOME theme is active
                Patches.MainMenuGodhomePatches.AttachSoftScrim(
                    _globalOptionsScreen.Root.transform,
                    "GodhomeOptionsPanelTextScrim",
                    new Vector2(0f, -45f),
                    new Vector2(1180f, 1560f),
                    0.36f);
                BuildGlobalOptionsButtons(_globalOptionsScreen);
            }
            if (_challengesScreen == null || _challengesScreen.Root == null)
            {
                _challengesScreen = CreateClonedSubScreen(templateScreen, "GodhomeChallengeRoomsMenuScreen", GodhomeLocale.T("PM_TITLE_CHALLENGES"), useScroll: true, pinnedTopHeight: 128f);
                _challengesScreen.RowWidth = 1160f;
                _challengesScreen.RowHeight = 74f;
                _challengesScreen.RowSpacing = 16f;
                _challengesScreen.RowFontSize = 0f;
                BuildChallengeRoomsButtons(_challengesScreen);
            }
            if (_challengeDetailScreen == null || _challengeDetailScreen.Root == null)
            {
                _challengeDetailScreen = CreateClonedSubScreen(templateScreen, "GodhomeChallengeDetailMenuScreen", GodhomeLocale.T("PM_TITLE_CHALLENGES"), useScroll: false, pinnedTopHeight: 0f);
                _challengeDetailScreen.RowWidth = 1040f;
                _challengeDetailScreen.RowHeight = 62f;
                _challengeDetailScreen.RowSpacing = 10f;
                _challengeDetailScreen.RowFontSize = 0f;
                BuildChallengeDetailButtons(_challengeDetailScreen);
            }
            if (_challengeCreateScreen == null || _challengeCreateScreen.Root == null)
            {
                _challengeCreateScreen = CreateClonedSubScreen(templateScreen, "GodhomeChallengeCreateMenuScreen", GodhomeLocale.T("PM_TITLE_CHAL_CREATE"), useScroll: true, pinnedTopHeight: 0f);
                _challengeCreateScreen.RowWidth = 1120f;
                _challengeCreateScreen.RowHeight = 62f;
                _challengeCreateScreen.RowSpacing = 8f;
                _challengeCreateScreen.RowFontSize = 0f;
                BuildChallengeCreateButtons(_challengeCreateScreen);
            }
        }

        private static NativeScreenHolder CreateClonedSubScreen(
            MenuScreen template,
            string screenName,
            string titleText,
            bool useScroll,
            float pinnedTopHeight)
        {
            GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
            clone.name = screenName;
            clone.SetActive(false);
            SetLayerRecursive(clone, UiLayer);

            var cg = clone.GetComponent<CanvasGroup>();
            if (cg != null)
            {
                cg.alpha = 0f;
                cg.interactable = false;
                cg.blocksRaycasts = false;
            }

            var holder = new NativeScreenHolder
            {
                Root = clone,
                Screen = clone.GetComponent<MenuScreen>(),
                ButtonList = clone.GetComponentInChildren<MenuButtonList>(true),
                UseScrollList = useScroll
            };

            MenuButton backBtn = holder.Screen != null
                ? MenuScreenBackButtonField?.GetValue(holder.Screen) as MenuButton
                : null;

            var contentBtns = new List<MenuButton>();
            var contentSelectables = new List<Selectable>();
            foreach (var mb in clone.GetComponentsInChildren<MenuButton>(true))
            {
                if (mb == null) continue;
                if (backBtn == null && mb.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    backBtn = mb;
                    continue;
                }
                if (mb == backBtn) continue;
                contentBtns.Add(mb);
                contentSelectables.Add(mb);
            }

            // Locate Title text & borrow Silksong's native serif font
            foreach (var tmp in clone.GetComponentsInChildren<TMP_Text>(true))
            {
                if (tmp == null) continue;
                if (holder.SampleTmpFont == null && tmp.font != null) holder.SampleTmpFont = tmp.font;
                if (tmp.GetComponentInParent<MenuButton>() != null) continue;
                if (tmp.name.IndexOf("Title", StringComparison.OrdinalIgnoreCase) >= 0 || holder.TitleTmp == null)
                {
                    holder.TitleTmp = tmp;
                    StripLocalizationComponents(tmp.gameObject);
                    tmp.text = titleText;
                    tmp.color = VanillaWhite;
                    tmp.raycastTarget = false;
                    // Give Title generous width so localized titles never clip
                    var trt = tmp.rectTransform;
                    if (trt != null)
                    {
                        trt.sizeDelta = new Vector2(Mathf.Max(trt.sizeDelta.x, 1280f), Mathf.Max(trt.sizeDelta.y, 70f));
                    }
                    if (tmp.name.IndexOf("Title", StringComparison.OrdinalIgnoreCase) >= 0) break;
                }
            }
            if (holder.TitleTmp == null)
            {
                foreach (var ut in clone.GetComponentsInChildren<Text>(true))
                {
                    if (ut == null) continue;
                    if (holder.SampleUiFont == null && ut.font != null) holder.SampleUiFont = ut.font;
                    if (ut.GetComponentInParent<MenuButton>() != null) continue;
                    holder.TitleUi = ut;
                    StripLocalizationComponents(ut.gameObject);
                    ut.text = titleText;
                    ut.color = VanillaWhite;
                    ut.raycastTarget = false;
                    var trt = ut.rectTransform;
                    if (trt != null)
                    {
                        trt.sizeDelta = new Vector2(Mathf.Max(trt.sizeDelta.x, 1280f), Mathf.Max(trt.sizeDelta.y, 70f));
                    }
                    break;
                }
            }

            // Create a WIDE, spacious subtitle / description box strictly BELOW Title & TopFleur (never overlapping Title!)
            if (holder.TitleTmp != null)
            {
                var subGo = new GameObject("GodhomeSubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
                subGo.transform.SetParent(clone.transform, false);
                SetLayerRecursive(subGo, UiLayer);
                var subTmp = subGo.GetComponent<TextMeshProUGUI>();
                subTmp.font = holder.TitleTmp.font ?? holder.SampleTmpFont;
                subTmp.text = "";
                subTmp.fontSize = 21f;
                subTmp.color = WarmIvory;
                subTmp.alignment = TextAlignmentOptions.Center;
                subTmp.textWrappingMode = TextWrappingModes.Normal;
                subTmp.overflowMode = TextOverflowModes.Overflow;
                subTmp.raycastTarget = false;
                var rt = subTmp.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -216f);
                rt.sizeDelta = new Vector2(1380f, 68f);
                holder.SubtitleTmp = subTmp;
            }
            else if (holder.TitleUi != null)
            {
                var subGo = new GameObject("GodhomeSubtitleText", typeof(RectTransform), typeof(Text));
                subGo.transform.SetParent(clone.transform, false);
                SetLayerRecursive(subGo, UiLayer);
                var subUi = subGo.GetComponent<Text>();
                subUi.font = holder.TitleUi.font ?? holder.SampleUiFont;
                subUi.text = "";
                subUi.fontSize = 21;
                subUi.color = WarmIvory;
                subUi.alignment = TextAnchor.MiddleCenter;
                subUi.horizontalOverflow = HorizontalWrapMode.Wrap;
                subUi.verticalOverflow = VerticalWrapMode.Overflow;
                subUi.raycastTarget = false;
                var rt = subUi.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -216f);
                rt.sizeDelta = new Vector2(1380f, 68f);
                holder.SubtitleUi = subUi;
            }

            if (contentBtns.Count > 0)
            {
                // Full-width ContentArea positioned strictly between Subtitle (bottom=-284) and Focus Description Bar (top=+224)
                var areaGo = new GameObject("GodhomeContentArea", typeof(RectTransform));
                areaGo.transform.SetParent(clone.transform, false);
                SetLayerRecursive(areaGo, UiLayer);
                var areaRt = areaGo.GetComponent<RectTransform>();
                areaRt.anchorMin = new Vector2(0.5f, 0f);
                areaRt.anchorMax = new Vector2(0.5f, 1f);
                areaRt.pivot = new Vector2(0.5f, 0.5f);
                areaRt.offsetMin = new Vector2(-660f, 224f);
                areaRt.offsetMax = new Vector2(660f, -292f);
                holder.ContentArea = areaRt;

                // Extract ONE clean MenuButton template
                var templateBtnGo = UnityEngine.Object.Instantiate(contentBtns[0].gameObject, areaRt);
                templateBtnGo.name = "_GodhomeButtonTemplate";
                SetLayerRecursive(templateBtnGo, UiLayer);
                StripLocalizationComponents(templateBtnGo);
                StripEventTriggers(templateBtnGo);
                templateBtnGo.SetActive(false);
                holder.ButtonTemplate = templateBtnGo;

                DetectNativeSilksongOptionFonts(UIManager.instance, holder.ButtonTemplate, out holder.OptionFontSize, out holder.DescFontSize);

                // Native-style bottom Focus Description Bar (shown ONLY while an option has focus, right above Back!)
                if (holder.TitleTmp != null || holder.SampleTmpFont != null)
                {
                    var fGo = new GameObject("GodhomeFocusDescription", typeof(RectTransform), typeof(TextMeshProUGUI));
                    fGo.transform.SetParent(clone.transform, false);
                    SetLayerRecursive(fGo, UiLayer);
                    var fTmp = fGo.GetComponent<TextMeshProUGUI>();
                    fTmp.font = holder.TitleTmp?.font ?? holder.SampleTmpFont;
                    fTmp.text = "";
                    fTmp.fontSize = holder.DescFontSize;
                    fTmp.color = FocusDescColor;
                    fTmp.alignment = TextAlignmentOptions.Center;
                    fTmp.textWrappingMode = TextWrappingModes.Normal;
                    fTmp.overflowMode = TextOverflowModes.Overflow;
                    fTmp.raycastTarget = false;
                    var frt = fTmp.rectTransform;
                    frt.anchorMin = new Vector2(0.5f, 0f);
                    frt.anchorMax = new Vector2(0.5f, 0f);
                    frt.pivot = new Vector2(0.5f, 0.5f);
                    frt.anchoredPosition = new Vector2(0f, 166f);
                    frt.sizeDelta = new Vector2(1260f, 88f);
                    holder.FocusDescTmp = fTmp;
                }
                else
                {
                    var fGo = new GameObject("GodhomeFocusDescription", typeof(RectTransform), typeof(Text));
                    fGo.transform.SetParent(clone.transform, false);
                    SetLayerRecursive(fGo, UiLayer);
                    var fUi = fGo.GetComponent<Text>();
                    fUi.font = holder.TitleUi?.font ?? holder.SampleUiFont;
                    fUi.text = "";
                    fUi.fontSize = Mathf.RoundToInt(holder.DescFontSize);
                    fUi.color = FocusDescColor;
                    fUi.alignment = TextAnchor.MiddleCenter;
                    fUi.horizontalOverflow = HorizontalWrapMode.Wrap;
                    fUi.verticalOverflow = VerticalWrapMode.Overflow;
                    fUi.raycastTarget = false;
                    var frt = fUi.rectTransform;
                    frt.anchorMin = new Vector2(0.5f, 0f);
                    frt.anchorMax = new Vector2(0.5f, 0f);
                    frt.pivot = new Vector2(0.5f, 0.5f);
                    frt.anchoredPosition = new Vector2(0f, 166f);
                    frt.sizeDelta = new Vector2(1260f, 88f);
                    holder.FocusDescUi = fUi;
                }

                // Optional top pinned filter container (for Hall of Gods Category / Difficulty bar)
                if (pinnedTopHeight > 0f)
                {
                    var pinGo = new GameObject("GodhomePinnedTop", typeof(RectTransform));
                    pinGo.transform.SetParent(areaRt, false);
                    SetLayerRecursive(pinGo, UiLayer);
                    var pinRt = pinGo.GetComponent<RectTransform>();
                    pinRt.anchorMin = new Vector2(0f, 1f);
                    pinRt.anchorMax = new Vector2(1f, 1f);
                    pinRt.pivot = new Vector2(0.5f, 1f);
                    pinRt.anchoredPosition = Vector2.zero;
                    pinRt.sizeDelta = new Vector2(0f, pinnedTopHeight);
                    holder.TopPinnedContainer = pinRt;
                }

                // Optional smooth Mouse-Wheel ScrollRect + sleek vertical scrollbar
                if (useScroll)
                {
                    BuildScrollRect(holder, areaRt, pinnedTopHeight);
                }

                // Destroy ALL leftover cloned Options buttons & their wrapper rows (keeping BackButton intact!)
                Transform oldListRoot = FindCommonParent(contentSelectables, contentBtns[0].transform.parent);
                foreach (var oldBtn in contentBtns)
                {
                    if (oldBtn == null) continue;
                    Transform rowToDestroy = (oldListRoot != null && oldListRoot != clone.transform)
                        ? (FindDirectChildOf(oldBtn.transform, oldListRoot) ?? oldBtn.transform)
                        : oldBtn.transform;
                    if (backBtn != null && (rowToDestroy == backBtn.transform || backBtn.transform.IsChildOf(rowToDestroy)))
                    {
                        oldBtn.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(oldBtn.gameObject);
                    }
                    else if (rowToDestroy != null && rowToDestroy != clone.transform && rowToDestroy != areaRt)
                    {
                        rowToDestroy.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(rowToDestroy.gameObject);
                    }
                }
            }

            // Wire Back button cleanly with mouse hover & click support
            if (backBtn != null)
            {
                StripLocalizationComponents(backBtn.gameObject);
                StripEventTriggers(backBtn.gameObject);
                SetButtonText(backBtn.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);
                EnsureRaycastableGraphic(backBtn.gameObject, makeChildrenNonRaycast: true);
                EnsureHoverBridge(backBtn.gameObject, null, null, Color.clear, Color.clear);
                backBtn.cancelAction = CancelAction.Custom;
                backBtn.OnSubmitPressed = new UnityEvent();
                backBtn.OnSubmitPressed.AddListener(NavigateBackOneLevel);

                // Pin the Back button to its own clean slot at the bottom-center of the screen,
                // strictly BELOW the content/scroll area so long lists can never cover it.
                try
                {
                    var brt = backBtn.transform as RectTransform;
                    if (brt != null)
                    {
                        Vector2 keepSize = brt.rect.size;
                        brt.SetParent(clone.transform, false);
                        brt.localScale = Vector3.one;
                        brt.localRotation = Quaternion.identity;
                        brt.anchorMin = new Vector2(0.5f, 0f);
                        brt.anchorMax = new Vector2(0.5f, 0f);
                        brt.pivot = new Vector2(0.5f, 0.5f);
                        brt.sizeDelta = new Vector2(Mathf.Clamp(keepSize.x, 260f, 520f), Mathf.Clamp(keepSize.y, 50f, 80f));
                        brt.anchoredPosition = new Vector2(0f, 76f);
                        var lp = brt.localPosition;
                        brt.localPosition = new Vector3(lp.x, lp.y, 0f);
                    }
                }
                catch { }
                backBtn.transform.SetAsLastSibling();
                holder.BackButton = backBtn;
            }

            // Attach input & scroll guard directly on the MenuScreen root
            var guard = clone.GetComponent<GodhomeMenuInputGuard>() ?? clone.AddComponent<GodhomeMenuInputGuard>();
            guard.ActiveScroll = holder.Scroll;

            SetLayerRecursive(clone, UiLayer);
            return holder;
        }

        private static void BuildScrollRect(NativeScreenHolder holder, RectTransform areaRt, float topInset)
        {
            var scrollGo = new GameObject("GodhomeScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
            scrollGo.transform.SetParent(areaRt, false);
            SetLayerRecursive(scrollGo, UiLayer);
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(0f, 0f);
            scrollRt.offsetMax = new Vector2(0f, -topInset);

            var scrollBg = scrollGo.GetComponent<Image>();
            scrollBg.sprite = GetSolidWhiteSprite();
            scrollBg.color = Color.clear;
            scrollBg.raycastTarget = true;

            // Viewport with RectMask2D (crisp clipping, zero stencil buffer issues with hudCamera!)
            var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            vpGo.transform.SetParent(scrollRt, false);
            SetLayerRecursive(vpGo, UiLayer);
            var vpRt = vpGo.GetComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.offsetMin = new Vector2(10f, 6f);
            vpRt.offsetMax = new Vector2(-30f, -6f);

            // Scroll Content anchored to top
            var contentGo = new GameObject("ScrollContent", typeof(RectTransform));
            contentGo.transform.SetParent(vpRt, false);
            SetLayerRecursive(contentGo, UiLayer);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0.5f, 1f);
            contentRt.anchorMax = new Vector2(0.5f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(1200f, 600f);

            // Sleek Ivory/Gold vertical Scrollbar on the right edge
            var sbGo = new GameObject("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            sbGo.transform.SetParent(scrollRt, false);
            SetLayerRecursive(sbGo, UiLayer);
            var sbRt = sbGo.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(1f, 0.5f);
            sbRt.offsetMin = new Vector2(-18f, 10f);
            sbRt.offsetMax = new Vector2(-6f, -10f);
            var sbTrack = sbGo.GetComponent<Image>();
            sbTrack.sprite = GetSolidWhiteSprite();
            sbTrack.color = new Color(1f, 1f, 1f, 0.12f);

            var slideAreaGo = new GameObject("SlidingArea", typeof(RectTransform));
            slideAreaGo.transform.SetParent(sbRt, false);
            SetLayerRecursive(slideAreaGo, UiLayer);
            var slideRt = slideAreaGo.GetComponent<RectTransform>();
            slideRt.anchorMin = Vector2.zero;
            slideRt.anchorMax = Vector2.one;
            slideRt.offsetMin = Vector2.zero;
            slideRt.offsetMax = Vector2.zero;

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(slideRt, false);
            SetLayerRecursive(handleGo, UiLayer);
            var handleRt = handleGo.GetComponent<RectTransform>();
            handleRt.anchorMin = Vector2.zero;
            handleRt.anchorMax = Vector2.one;
            handleRt.offsetMin = Vector2.zero;
            handleRt.offsetMax = Vector2.zero;
            var handleImg = handleGo.GetComponent<Image>();
            handleImg.sprite = GetSolidWhiteSprite();
            handleImg.color = new Color(0.95f, 0.85f, 0.55f, 0.72f);

            var sb = sbGo.GetComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handleRt;
            sb.targetGraphic = handleImg;
            sb.navigation = new Navigation { mode = Navigation.Mode.None };

            var sr = scrollGo.GetComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = contentRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 48f;
            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            holder.Scroll = sr;
            holder.ScrollContent = contentRt;
        }

        private static MenuButton AddButton(
            NativeScreenHolder holder,
            string name,
            string label,
            Action onClick,
            Action<int> onHorizontalStep = null,
            Color? textColor = null,
            bool pinnedTop = false,
            bool addCardBg = true,
            Sprite leftIcon = null)
        {
            Transform parent = pinnedTop && holder.TopPinnedContainer != null
                ? (Transform)holder.TopPinnedContainer
                : (holder.UseScrollList && holder.ScrollContent != null ? (Transform)holder.ScrollContent : (Transform)holder.ContentArea);

            if (holder == null || holder.ButtonTemplate == null || parent == null) return null;

            GameObject go = UnityEngine.Object.Instantiate(holder.ButtonTemplate, parent);
            go.name = name;
            go.SetActive(true);
            SetLayerRecursive(go, UiLayer);

            StripLocalizationComponents(go);
            StripEventTriggers(go);
            SetButtonText(go, label, textColor ?? VanillaWhite);

            if (holder.VanillaStyle) { addCardBg = false; leftIcon = null; }

            Image bgImg = EnsureRaycastableGraphic(go, makeChildrenNonRaycast: true);
            if (pinnedTop && bgImg != null)
            {
                // Highly visible gold-framed filter bars (Category / Difficulty)
                bgImg.sprite = GetSolidWhiteSprite();
                bgImg.color = PinnedNormalBg;
                EnsureHoverBridge(go, null, bgImg, PinnedNormalBg, PinnedHoverBg);
                AddGoldEdgeLines(go);
                addCardBg = false;
            }
            else if (addCardBg && bgImg != null)
            {
                bgImg.sprite = GetSolidWhiteSprite();
                bgImg.color = RowNormalBg;
            }
            if (!pinnedTop) EnsureHoverBridge(
                go,
                holder.Scroll,
                addCardBg ? bgImg : null,
                addCardBg ? RowNormalBg : Color.clear,
                addCardBg ? RowHoverBg : Color.clear);

            if (leftIcon != null)
            {
                var iconGo = new GameObject("GodhomeRowIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(go.transform, false);
                SetLayerRecursive(iconGo, UiLayer);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = new Vector2(0f, 0.5f);
                irt.anchorMax = new Vector2(0f, 0.5f);
                irt.pivot = new Vector2(0f, 0.5f);
                irt.anchoredPosition = new Vector2(28f, 0f);
                irt.sizeDelta = new Vector2(44f, 44f);
                var img = iconGo.GetComponent<Image>();
                img.sprite = leftIcon;
                img.preserveAspect = true;
                img.color = GodhomeGold;
                img.raycastTarget = false;
            }

            var mb = go.GetComponent<MenuButton>();
            if (mb != null)
            {
                // Use MenuButtonType.Activate for cycling/toggle options (onHorizontalStep != null) so pressing
                // Submit/Enter NEVER triggers Proceed's StopUIInput() + ForceDeselect() and locks out keyboard nav!
                mb.buttonType = onHorizontalStep != null
                    ? MenuButton.MenuButtonType.Activate
                    : MenuButton.MenuButtonType.Proceed;
                mb.cancelAction = CancelAction.Custom;
                mb.OnSubmitPressed = new UnityEvent();
                mb.OnSubmitPressed.AddListener(() =>
                {
                    onClick?.Invoke();
                    if (onHorizontalStep != null && mb != null && mb.gameObject.activeInHierarchy)
                    {
                        var es = EventSystem.current;
                        if (es != null) es.SetSelectedGameObject(mb.gameObject);
                    }
                });
                if (pinnedTop) holder.PinnedButtons.Add(mb);
                else holder.DynamicButtons.Add(mb);
            }

            if (onHorizontalStep != null)
            {
                var bridge = go.AddComponent<HorizontalMoveBridge>();
                bridge.OnStep = onHorizontalStep;
            }

            return mb;
        }

        // ==================== 1. HUB SCREEN ====================

        private static void BuildHubButtons(NativeScreenHolder h)
        {
            _hubContinueBtn = AddButton(h, "Btn_ContinuePantheon", "", () =>
            {
                var mgr = GodhomeManager.Instance;
                if (mgr != null && mgr.State == GodhomeRunState.PantheonBenchRest)
                    ClosePauseAndExecute(() => mgr.ContinuePantheonFromRest());
            }, textColor: GodhomeGold);

            _hubAbortBtn = AddButton(h, "Btn_AbortRun", "", () =>
            {
                if (Challenge.ChallengeRoomRunner.Instance != null && Challenge.ChallengeRoomRunner.Instance.IsTestPlay)
                {
                    ClosePauseAndExecute(() => Challenge.ChallengeRoomRunner.Instance?.StopTestAndReturnToEditor());
                    return;
                }
                var mgr = GodhomeManager.Instance;
                if (mgr != null)
                    ClosePauseAndExecute(() => mgr.AbortToHub("Returned to Godhome Atrium"));
            });

            _hubPantheonsBtn = AddButton(h, "Btn_Pantheons", "", () => SwitchScreen(ActiveSubScreen.Pantheons));
            _hubHallBtn = AddButton(h, "Btn_HallOfGods", "", () => SwitchScreen(ActiveSubScreen.HallOfGods));
            _hubChallengeBtn = AddButton(h, "Btn_ChallengeRooms", "", () =>
            {
                _challengeOpenedStandalone = false;
                _challengeStatusBanner = "";
                SwitchScreen(ActiveSubScreen.ChallengeRooms);
            }, textColor: GodhomeGold);
            _hubSettingsBtn = AddButton(h, "Btn_Settings", "", () => SwitchScreen(ActiveSubScreen.Settings));
            _hubAdvancedBtn = AddButton(h, "Btn_AdvancedSettings", "", () => SwitchScreen(ActiveSubScreen.AdvancedSettings));
            _hubDevBtn = AddButton(h, "Btn_DeveloperOptions", "", () => SwitchScreen(ActiveSubScreen.Developer), textColor: GodhomeGold);
        }

        private static void RefreshHubScreen()
        {
            if (_hubScreen == null) return;
            var mgr = GodhomeManager.Instance;
            int pct = mgr?.CurrentProgress != null
                ? Mathf.RoundToInt(mgr.CurrentProgress.CalculateCompletionPercent(BossCatalog.AllBosses.Count, PantheonCatalog.AllPantheons.Count))
                : 0;

            int bossesCleared = 0;
            int panthCleared = 0;
            if (mgr?.CurrentProgress != null)
            {
                foreach (var b in BossCatalog.AllBosses)
                {
                    var r = mgr.CurrentProgress.GetOrCreateBoss(b.Id);
                    if (r.AttunedCleared || r.AscendedCleared || r.RadiantCleared) bossesCleared++;
                }
                foreach (var p in PantheonCatalog.AllPantheons)
                {
                    if (mgr.CurrentProgress.GetOrCreatePantheon(p.Id).Cleared) panthCleared++;
                }
            }

            SetTitle(_hubScreen, GodhomeLocale.T("PM_TITLE_HUB"));
            SetSubtitle(_hubScreen, $"{string.Format(GodhomeLocale.T("SUBTITLE_FMT"), pct)}   •   {bossesCleared}/{BossCatalog.AllBosses.Count} Bosses   •   {panthCleared}/{PantheonCatalog.AllPantheons.Count} Pantheons");

            bool inRest = mgr != null && mgr.State == GodhomeRunState.PantheonBenchRest && mgr.ActivePantheon != null;
            bool inTestPlay = Challenge.ChallengeRoomRunner.Instance != null && Challenge.ChallengeRoomRunner.Instance.IsTestPlay;
            bool inChallenge = Challenge.ChallengeRoomRunner.Instance != null && Challenge.ChallengeRoomRunner.Instance.IsPlaying;
            bool inActiveRun = (mgr != null && (mgr.IsInGodhomeFight || inRest)) || inTestPlay || inChallenge;
            bool devOn = mgr != null && mgr.DeveloperModeEnabled;

            if (_hubContinueBtn != null)
            {
                _hubContinueBtn.gameObject.SetActive(inRest);
                if (inRest)
                {
                    string nextName = (mgr.CurrentPantheonBossIndex >= 0 && mgr.CurrentPantheonBossIndex < mgr.ActivePantheon.BossIds.Length)
                        ? (BossCatalog.GetById(mgr.ActivePantheon.BossIds[mgr.CurrentPantheonBossIndex])?.DisplayName ?? "Next Boss")
                        : "Finish";
                    SetButtonText(_hubContinueBtn.gameObject, string.Format(GodhomeLocale.T("PM_BTN_CONTINUE_REST"), nextName), GodhomeGold);
                    SetFocusDescription(_hubContinueBtn, GodhomeLocale.T("OPT_HUB_CONT_DESC"));
                }
            }

            if (_hubAbortBtn != null)
            {
                _hubAbortBtn.gameObject.SetActive(inActiveRun);
                if (inTestPlay)
                {
                    SetButtonText(_hubAbortBtn.gameObject, GodhomeLocale.T("PM_BTN_STOP_TEST"), GodhomeGold);
                    SetFocusDescription(_hubAbortBtn, GodhomeLocale.T("OPT_HUB_STOP_TEST_DESC"));
                }
                else
                {
                    SetButtonText(_hubAbortBtn.gameObject, GodhomeLocale.T("PM_BTN_ABORT_RUN"), VanillaWhite);
                    SetFocusDescription(_hubAbortBtn, GodhomeLocale.T("OPT_HUB_ABORT_DESC"));
                }
            }

            if (_hubPantheonsBtn != null)
            {
                SetButtonText(_hubPantheonsBtn.gameObject, GodhomeLocale.T("PM_BTN_PANTHEONS"), VanillaWhite);
                SetFocusDescription(_hubPantheonsBtn, GodhomeLocale.T("OPT_HUB_PANTH_DESC"));
            }
            if (_hubHallBtn != null)
            {
                SetButtonText(_hubHallBtn.gameObject, GodhomeLocale.T("PM_BTN_HALL"), VanillaWhite);
                SetFocusDescription(_hubHallBtn, GodhomeLocale.T("OPT_HUB_HALL_DESC"));
            }
            if (_hubChallengeBtn != null)
            {
                SetButtonText(_hubChallengeBtn.gameObject, GodhomeLocale.T("PM_BTN_CHALLENGES"), GodhomeGold);
                SetFocusDescription(_hubChallengeBtn, GodhomeLocale.T("OPT_HUB_CHAL_DESC"));
            }
            if (_hubSettingsBtn != null)
            {
                SetButtonText(_hubSettingsBtn.gameObject, GodhomeLocale.T("PM_BTN_SETTINGS"), VanillaWhite);
                SetFocusDescription(_hubSettingsBtn, GodhomeLocale.T("OPT_HUB_SET_DESC"));
            }
            if (_hubAdvancedBtn != null)
            {
                SetButtonText(_hubAdvancedBtn.gameObject, GodhomeLocale.T("PM_BTN_ADVANCED"), VanillaWhite);
                SetFocusDescription(_hubAdvancedBtn, GodhomeLocale.T("OPT_HUB_ADV_DESC"));
            }

            if (_hubDevBtn != null)
            {
                _hubDevBtn.gameObject.SetActive(devOn);
                SetButtonText(_hubDevBtn.gameObject, "★  " + GodhomeLocale.T("PM_BTN_DEV"), GodhomeGold);
                SetFocusDescription(_hubDevBtn, GodhomeLocale.T("OPT_HUB_DEV_DESC"));
            }

            if (_hubScreen.BackButton != null)
                SetButtonText(_hubScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);

            LayoutAndWireScreen(_hubScreen);
        }

        // ==================== 2. PANTHEONS SCREEN (WITH VISUAL BINDING ICONS & WIDE DESCRIPTION) ====================

        private static MenuButton _panthSelectBtn;
        private static BindingRowVisual _panthNeedleRow;
        private static BindingRowVisual _panthMaskRow;
        private static BindingRowVisual _panthSilkRow;
        private static BindingRowVisual _panthToolsRow;
        private static MenuButton _panthStartBtn;

        private static BindingRowVisual CreateBindingRow(NativeScreenHolder h, string name, PantheonBindings flag)
        {
            var btn = AddButton(h, name, "", () =>
            {
                _selectedBindings ^= flag;
                RefreshPantheonsScreen();
            }, _ =>
            {
                _selectedBindings ^= flag;
                RefreshPantheonsScreen();
            });

            var visual = new BindingRowVisual
            {
                Button = btn,
                BgImage = btn.GetComponent<Image>()
            };

            // Rescue Silksong's native Left/Right fleur cursors BEFORE hiding template label objects
            RescueAndAnchorRowCursors(btn, 24f);
            DeactivateTemplateLabels(btn);

            if (h.SampleTmpFont != null)
            {
                var lblGo = new GameObject("BindingLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
                lblGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(lblGo, UiLayer);
                var lrt = lblGo.GetComponent<RectTransform>();
                lrt.anchorMin = new Vector2(0f, 0f);
                lrt.anchorMax = new Vector2(0.75f, 1f);
                lrt.offsetMin = new Vector2(58f, 0f);
                lrt.offsetMax = new Vector2(-10f, 0f);
                var ltmp = lblGo.GetComponent<TextMeshProUGUI>();
                ltmp.font = h.SampleTmpFont;
                ltmp.fontSize = h.OptionFontSize;
                ltmp.alignment = TextAlignmentOptions.MidlineLeft;
                ltmp.raycastTarget = false;
                visual.LabelTmp = ltmp;

                var stGo = new GameObject("BindingStatus", typeof(RectTransform), typeof(TextMeshProUGUI));
                stGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(stGo, UiLayer);
                var srt = stGo.GetComponent<RectTransform>();
                srt.anchorMin = new Vector2(0.75f, 0f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.offsetMin = new Vector2(0f, 0f);
                srt.offsetMax = new Vector2(-58f, 0f);
                var stmp = stGo.GetComponent<TextMeshProUGUI>();
                stmp.font = h.SampleTmpFont;
                stmp.fontSize = h.OptionFontSize;
                stmp.alignment = TextAlignmentOptions.MidlineRight;
                stmp.raycastTarget = false;
                visual.StatusTmp = stmp;
            }
            else
            {
                var lblGo = new GameObject("BindingLabel", typeof(RectTransform), typeof(Text));
                lblGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(lblGo, UiLayer);
                var lrt = lblGo.GetComponent<RectTransform>();
                lrt.anchorMin = new Vector2(0f, 0f);
                lrt.anchorMax = new Vector2(0.75f, 1f);
                lrt.offsetMin = new Vector2(58f, 0f);
                lrt.offsetMax = new Vector2(-10f, 0f);
                var lu = lblGo.GetComponent<Text>();
                lu.font = h.SampleUiFont;
                lu.fontSize = Mathf.RoundToInt(h.OptionFontSize);
                lu.alignment = TextAnchor.MiddleLeft;
                lu.raycastTarget = false;
                visual.LabelUi = lu;

                var stGo = new GameObject("BindingStatus", typeof(RectTransform), typeof(Text));
                stGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(stGo, UiLayer);
                var srt = stGo.GetComponent<RectTransform>();
                srt.anchorMin = new Vector2(0.75f, 0f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.offsetMin = new Vector2(0f, 0f);
                srt.offsetMax = new Vector2(-58f, 0f);
                var su = stGo.GetComponent<Text>();
                su.font = h.SampleUiFont;
                su.fontSize = Mathf.RoundToInt(h.OptionFontSize);
                su.alignment = TextAnchor.MiddleRight;
                su.raycastTarget = false;
                visual.StatusUi = su;
            }

            btn.leftCursor?.transform.SetAsLastSibling();
            btn.rightCursor?.transform.SetAsLastSibling();

            return visual;
        }

        private static void BuildPantheonsButtons(NativeScreenHolder h)
        {
            _panthSelectBtn = AddSettingRow(h, "Btn_SelectPantheon", () => StepPantheon(1), StepPantheon);
            _panthNeedleRow = CreateBindingRow(h, "Btn_BindNeedle", PantheonBindings.Needle);
            _panthMaskRow = CreateBindingRow(h, "Btn_BindMask", PantheonBindings.Mask);
            _panthSilkRow = CreateBindingRow(h, "Btn_BindSilk", PantheonBindings.Silk);
            _panthToolsRow = CreateBindingRow(h, "Btn_BindTools", PantheonBindings.Tools);

            _panthStartBtn = AddButton(h, "Btn_BeginPantheon", "", () =>
            {
                var mgr = GodhomeManager.Instance;
                var all = PantheonCatalog.AllPantheons;
                if (mgr == null || all == null || all.Count == 0) return;
                var p = all[Mathf.Clamp(_selectedPantheonIdx, 0, all.Count - 1)];
                if (!PantheonCatalog.IsPantheonUnlocked(p.Id, mgr.CurrentProgress))
                {
                    string req = p.Id == "pantheon_5" ? GodhomeLocale.T("LOCK_REQ_P5") : GodhomeLocale.T("LOCK_REQ_P4");
                    SetSubtitle(_pantheonsScreen, req);
                    return;
                }
                ClosePauseAndExecute(() => mgr.StartPantheon(p, _selectedBindings, fromHk1WorldInteract: false));
            }, textColor: GodhomeGold);
        }

        private static void StepPantheon(int delta)
        {
            int count = PantheonCatalog.AllPantheons.Count;
            if (count <= 0) return;
            _selectedPantheonIdx = (_selectedPantheonIdx + delta + count) % count;
            RefreshPantheonsScreen();
        }

        private static void UpdateBindingVisual(BindingRowVisual row, string nameFmtKey, string descKey, bool isOn)
        {
            if (row == null) return;
            string on = GodhomeLocale.T("PM_ON");
            string off = GodhomeLocale.T("PM_OFF");
            string raw = string.Format(GodhomeLocale.T(nameFmtKey), "").Trim().TrimEnd(':').Trim();

            if (row.LabelTmp != null) { row.LabelTmp.text = raw; row.LabelTmp.color = isOn ? GodhomeGold : VanillaWhite; }
            if (row.LabelUi != null) { row.LabelUi.text = raw; row.LabelUi.color = isOn ? GodhomeGold : VanillaWhite; }
            if (row.StatusTmp != null) { row.StatusTmp.text = isOn ? on : off; row.StatusTmp.color = isOn ? GodhomeGold : SoftDimText; }
            if (row.StatusUi != null) { row.StatusUi.text = isOn ? on : off; row.StatusUi.color = isOn ? GodhomeGold : SoftDimText; }
            if (row.BgImage != null)
            {
                var bg = isOn ? RowActiveGoldBg : RowNormalBg;
                row.BgImage.color = bg;
                var hov = row.Button.GetComponent<PointerHoverAndScrollBridge>();
                if (hov != null) hov.NormalBg = bg;
            }
            SetFocusDescription(row.Button, GodhomeLocale.T(descKey));
        }

        private static void RefreshPantheonsScreen()
        {
            if (_pantheonsScreen == null) return;
            var mgr = GodhomeManager.Instance;
            var all = PantheonCatalog.AllPantheons;
            if (all == null || all.Count == 0) return;

            _selectedPantheonIdx = Mathf.Clamp(_selectedPantheonIdx, 0, all.Count - 1);
            var p = all[_selectedPantheonIdx];
            bool unlocked = PantheonCatalog.IsPantheonUnlocked(p.Id, mgr?.CurrentProgress);
            var rec = mgr?.CurrentProgress?.GetOrCreatePantheon(p.Id);

            string badges = "";
            if (rec != null && rec.Cleared) badges += "  ★";
            if (rec != null && rec.AllBindingsCleared) badges += "  ✦ ALL";
            if (rec != null && rec.HitlessCleared) badges += "  ★ NO-HIT";

            int restCount = p.BenchAfterIndices != null ? p.BenchAfterIndices.Length : 0;
            string meta = string.Format(GodhomeLocale.T("PANTH_META_FMT"), p.BossIds.Length, restCount);
            if (p.Id == "pantheon_5") meta += GodhomeLocale.T("PANTH_ASCENDED_HP");

            SetTitle(_pantheonsScreen, GodhomeLocale.T("PM_TITLE_PANTHEONS"));
            string desc = unlocked
                ? $"{p.GetLocalizedDescription()}\n{meta}"
                : (p.Id == "pantheon_5" ? GodhomeLocale.T("LOCK_REQ_P5") : GodhomeLocale.T("LOCK_REQ_P4"));
            SetSubtitle(_pantheonsScreen, desc);

            SetSettingRow(_panthSelectBtn, GodhomeLocale.T("OPT_PANTH_SELECT_LBL"), $"{p.RomanNumeral}: {p.DisplayName}{badges}", GodhomeLocale.T("OPT_PANTH_SELECT_DESC"),
                valueColor: unlocked ? GodhomeGold : LockedText);
            UpdateBindingVisual(_panthNeedleRow, "PM_NEEDLE_BIND", "OPT_BIND_NEEDLE_DESC", _selectedBindings.HasFlag(PantheonBindings.Needle));
            UpdateBindingVisual(_panthMaskRow, "PM_MASK_BIND", "OPT_BIND_MASK_DESC", _selectedBindings.HasFlag(PantheonBindings.Mask));
            UpdateBindingVisual(_panthSilkRow, "PM_SILK_BIND", "OPT_BIND_SILK_DESC", _selectedBindings.HasFlag(PantheonBindings.Silk));
            UpdateBindingVisual(_panthToolsRow, "PM_TOOLS_BIND", "OPT_BIND_TOOLS_DESC", _selectedBindings.HasFlag(PantheonBindings.Tools));
            SetButtonText(_panthStartBtn.gameObject, unlocked ? GodhomeLocale.T("PM_BEGIN_PANTHEON") : ("[" + GodhomeLocale.T("BTN_LOCKED") + "]"), unlocked ? GodhomeGold : LockedText);
            SetFocusDescription(_panthStartBtn, GodhomeLocale.T("OPT_PANTH_START_DESC"));

            if (_pantheonsScreen.BackButton != null)
                SetButtonText(_pantheonsScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);
        }

        // ==================== 3. HALL OF GODS SCREEN (SCROLLABLE LIST WITH MINI BOSS PORTRAITS!) ====================

        private static MenuButton _hallCatBtn;
        private static MenuButton _hallDiffBtn;
        private static readonly List<HallBossRowVisual> _hallBossRows = new List<HallBossRowVisual>();

        private static void BuildHallOfGodsButtons(NativeScreenHolder h)
        {
            // Top pinned Category & Difficulty selectors (native single-line rows, no < > brackets!)
            _hallCatBtn = AddSettingRow(h, "Btn_HallCategory", () => StepCategory(1), StepCategory, pinnedTop: true);
            _hallDiffBtn = AddSettingRow(h, "Btn_HallDifficulty", () => StepDifficulty(1), StepDifficulty, pinnedTop: true);

            // Pre-build one rich visual row per boss (56 bosses total) inside the smooth mouse-wheel ScrollRect!
            _hallBossRows.Clear();
            foreach (var boss in BossCatalog.AllBosses)
            {
                BossEntry capturedBoss = boss;
                var btn = AddButton(h, $"Btn_HallBoss_{boss.Id}", "", () =>
                {
                    var mgr = GodhomeManager.Instance;
                    if (capturedBoss != null && mgr != null)
                    {
                        ClosePauseAndExecute(() => mgr.StartHallOfGodsFight(capturedBoss, _selectedDifficulty, fromHk1WorldInteract: false));
                    }
                });

                // Rescue Silksong's native Left/Right fleur cursors BEFORE hiding template label objects
                RescueAndAnchorRowCursors(btn, 24f);
                DeactivateTemplateLabels(btn);

                var row = new HallBossRowVisual
                {
                    Button = btn,
                    Boss = capturedBoss,
                    BgImage = btn.GetComponent<Image>()
                };

                // Portrait dark border frame
                var frameGo = new GameObject("PortraitFrame", typeof(RectTransform), typeof(Image));
                frameGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(frameGo, UiLayer);
                var frt = frameGo.GetComponent<RectTransform>();
                frt.anchorMin = new Vector2(0f, 0.5f);
                frt.anchorMax = new Vector2(0f, 0.5f);
                frt.pivot = new Vector2(0f, 0.5f);
                frt.anchoredPosition = new Vector2(56f, 0f);
                frt.sizeDelta = new Vector2(60f, 60f);
                var frameImg = frameGo.GetComponent<Image>();
                frameImg.sprite = GetSolidWhiteSprite();
                frameImg.color = PortraitFrameBg;
                frameImg.raycastTarget = false;

                // Mini Boss Portrait sprite inside frame
                var portGo = new GameObject("PortraitSprite", typeof(RectTransform), typeof(Image));
                portGo.transform.SetParent(frameGo.transform, false);
                SetLayerRecursive(portGo, UiLayer);
                var prt = portGo.GetComponent<RectTransform>();
                prt.anchorMin = new Vector2(0.06f, 0.06f);
                prt.anchorMax = new Vector2(0.94f, 0.94f);
                prt.offsetMin = Vector2.zero;
                prt.offsetMax = Vector2.zero;
                var portImg = portGo.GetComponent<Image>();
                portImg.preserveAspect = true;
                portImg.raycastTarget = false;
                row.PortraitImage = portImg;

                if (h.SampleTmpFont != null)
                {
                    var nameGo = new GameObject("BossNameText", typeof(RectTransform), typeof(TextMeshProUGUI));
                    nameGo.transform.SetParent(btn.transform, false);
                    SetLayerRecursive(nameGo, UiLayer);
                    var nrt = nameGo.GetComponent<RectTransform>();
                    nrt.anchorMin = new Vector2(0f, 0f);
                    nrt.anchorMax = new Vector2(0.65f, 1f);
                    nrt.offsetMin = new Vector2(132f, 0f);
                    nrt.offsetMax = new Vector2(-10f, 0f);
                    var ntmp = nameGo.GetComponent<TextMeshProUGUI>();
                    ntmp.font = h.SampleTmpFont;
                    ntmp.fontSize = Mathf.Clamp(h.OptionFontSize * 0.82f, 30f, 38f);
                    ntmp.color = VanillaWhite;
                    ntmp.alignment = TextAlignmentOptions.MidlineLeft;
                    ntmp.textWrappingMode = TextWrappingModes.NoWrap;
                    ntmp.overflowMode = TextOverflowModes.Ellipsis;
                    ntmp.raycastTarget = false;
                    row.NameTmp = ntmp;

                    var badgeGo = new GameObject("BossBadgeText", typeof(RectTransform), typeof(TextMeshProUGUI));
                    badgeGo.transform.SetParent(btn.transform, false);
                    SetLayerRecursive(badgeGo, UiLayer);
                    var brt = badgeGo.GetComponent<RectTransform>();
                    brt.anchorMin = new Vector2(0.62f, 0f);
                    brt.anchorMax = new Vector2(1f, 1f);
                    brt.offsetMin = new Vector2(0f, 0f);
                    brt.offsetMax = new Vector2(-58f, 0f);
                    var btmp = badgeGo.GetComponent<TextMeshProUGUI>();
                    btmp.font = h.SampleTmpFont;
                    btmp.fontSize = Mathf.Clamp(h.OptionFontSize * 0.68f, 24f, 30f);
                    btmp.color = SoftDimText;
                    btmp.alignment = TextAlignmentOptions.MidlineRight;
                    btmp.textWrappingMode = TextWrappingModes.NoWrap;
                    btmp.raycastTarget = false;
                    row.BadgeTmp = btmp;
                }
                else
                {
                    var nameGo = new GameObject("BossNameText", typeof(RectTransform), typeof(Text));
                    nameGo.transform.SetParent(btn.transform, false);
                    SetLayerRecursive(nameGo, UiLayer);
                    var nrt = nameGo.GetComponent<RectTransform>();
                    nrt.anchorMin = new Vector2(0f, 0f);
                    nrt.anchorMax = new Vector2(0.65f, 1f);
                    nrt.offsetMin = new Vector2(132f, 0f);
                    nrt.offsetMax = new Vector2(-10f, 0f);
                    var nu = nameGo.GetComponent<Text>();
                    nu.font = h.SampleUiFont;
                    nu.fontSize = Mathf.RoundToInt(Mathf.Clamp(h.OptionFontSize * 0.82f, 30f, 38f));
                    nu.color = VanillaWhite;
                    nu.alignment = TextAnchor.MiddleLeft;
                    nu.raycastTarget = false;
                    row.NameUi = nu;

                    var badgeGo = new GameObject("BossBadgeText", typeof(RectTransform), typeof(Text));
                    badgeGo.transform.SetParent(btn.transform, false);
                    SetLayerRecursive(badgeGo, UiLayer);
                    var brt = badgeGo.GetComponent<RectTransform>();
                    brt.anchorMin = new Vector2(0.62f, 0f);
                    brt.anchorMax = new Vector2(1f, 1f);
                    brt.offsetMin = new Vector2(0f, 0f);
                    brt.offsetMax = new Vector2(-58f, 0f);
                    var bu = badgeGo.GetComponent<Text>();
                    bu.font = h.SampleUiFont;
                    bu.fontSize = Mathf.RoundToInt(Mathf.Clamp(h.OptionFontSize * 0.68f, 24f, 30f));
                    bu.color = SoftDimText;
                    bu.alignment = TextAnchor.MiddleRight;
                    bu.raycastTarget = false;
                    row.BadgeUi = bu;
                }

                var focusBridge = btn.GetComponent<PointerHoverAndScrollBridge>();
                if (focusBridge != null)
                {
                    focusBridge.HighlightTmp = row.NameTmp;
                    focusBridge.HighlightUi = row.NameUi;
                    focusBridge.NormalTextColor = VanillaWhite;
                    focusBridge.SelectedTextColor = GodhomeGold;
                    focusBridge.UseTextHighlight = true;
                }

                btn.leftCursor?.transform.SetAsLastSibling();
                btn.rightCursor?.transform.SetAsLastSibling();

                _hallBossRows.Add(row);
            }
        }

        private static bool BossMatchesCategory(BossEntry b)
        {
            if (b == null) return false;
            return _selectedCategoryIdx == 0 ||
                   (_selectedCategoryIdx == 1 && b.Category == BossCategory.Act1) ||
                   (_selectedCategoryIdx == 2 && b.Category == BossCategory.Act2) ||
                   (_selectedCategoryIdx == 3 && b.Category == BossCategory.HiddenAndOptional) ||
                   (_selectedCategoryIdx == 4 && b.Category == BossCategory.Act3AndMemory) ||
                   (_selectedCategoryIdx == 5 && b.Category == BossCategory.SeaOfSorrow);
        }

        private static void StepCategory(int delta)
        {
            _selectedCategoryIdx = (_selectedCategoryIdx + delta + 6) % 6;
            RefreshHallOfGodsScreen();
            if (_hallScreen?.Scroll != null) _hallScreen.Scroll.verticalNormalizedPosition = 1f;
        }

        private static void StepDifficulty(int delta)
        {
            int cur = (int)_selectedDifficulty;
            _selectedDifficulty = (BossDifficulty)((cur + delta + 3) % 3);
            RefreshHallOfGodsScreen();
        }

        private static void RefreshHallOfGodsScreen()
        {
            if (_hallScreen == null) return;
            var mgr = GodhomeManager.Instance;

            // Trigger async tk2d variant portrait preload if not yet cached
            try
            {
                var host = GodhomePlugin.Instance;
                if (host != null)
                {
                    host.StartCoroutine(Hk1Tk2dStatueArt.LoadAndApplyRoutine(RefreshHallPortraitsOnly));
                }
            }
            catch { }

            string catLabel = _selectedCategoryIdx switch
            {
                1 => "Act I",
                2 => "Act II",
                3 => "Hidden & Optional",
                4 => "Act III & Memory",
                5 => "Sea of Sorrow",
                _ => $"All ({BossCatalog.AllBosses.Count})"
            };

            Color diffCol = _selectedDifficulty switch
            {
                BossDifficulty.Radiant => RadiantGold,
                BossDifficulty.Ascended => AscendedAmber,
                _ => VanillaWhite
            };

            int shown = 0;
            foreach (var row in _hallBossRows)
            {
                bool match = BossMatchesCategory(row.Boss);
                row.Button.gameObject.SetActive(match);
                if (!match) continue;
                shown++;

                // Load full-color mini boss portrait!
                Sprite spr = Hk1WorkshopStatues.GetUiPortraitForBoss(row.Boss);
                if (row.PortraitImage != null)
                {
                    if (spr != null)
                    {
                        row.PortraitImage.sprite = spr;
                        row.PortraitImage.color = Hk1Tk2dStatueArt.GetTintForBoss(row.Boss.Id);
                        row.PortraitImage.enabled = true;
                    }
                    else
                    {
                        row.PortraitImage.sprite = null;
                        row.PortraitImage.enabled = false;
                    }
                }

                var rec = mgr?.CurrentProgress?.GetOrCreateBoss(row.Boss.Id);
                string badgeText;
                Color badgeColor;
                if (rec != null && rec.RadiantCleared)
                {
                    badgeText = "★ RADIANT";
                    badgeColor = RadiantGold;
                }
                else if (rec != null && rec.AscendedCleared)
                {
                    badgeText = "◆ ASCENDED";
                    badgeColor = AscendedAmber;
                }
                else if (rec != null && rec.AttunedCleared)
                {
                    badgeText = "◇ ATTUNED";
                    badgeColor = WarmIvory;
                }
                else
                {
                    badgeText = "—";
                    badgeColor = LockedText;
                }

                float bestT = -1f;
                if (rec != null)
                {
                    bestT = _selectedDifficulty switch
                    {
                        BossDifficulty.Radiant => rec.BestRadiantTime,
                        BossDifficulty.Ascended => rec.BestAscendedTime,
                        _ => rec.BestAttunedTime
                    };
                    if (bestT <= 0f)
                    {
                        bestT = rec.BestRadiantTime > 0f ? rec.BestRadiantTime
                            : rec.BestAscendedTime > 0f ? rec.BestAscendedTime
                            : rec.BestAttunedTime;
                    }
                }
                if (bestT > 0f && bestT < 99999f)
                {
                    badgeText += $"   •   {GodhomeManager.FormatTime(bestT)}";
                }

                bool isSelected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == row.Button.gameObject;
                Color nameColor = isSelected ? GodhomeGold : VanillaWhite;
                if (row.NameTmp != null) { row.NameTmp.text = row.Boss.DisplayName; row.NameTmp.color = nameColor; }
                if (row.NameUi != null) { row.NameUi.text = row.Boss.DisplayName; row.NameUi.color = nameColor; }
                if (row.BadgeTmp != null) { row.BadgeTmp.text = badgeText; row.BadgeTmp.color = badgeColor; }
                if (row.BadgeUi != null) { row.BadgeUi.text = badgeText; row.BadgeUi.color = badgeColor; }
            }

            SetTitle(_hallScreen, GodhomeLocale.T("PM_TITLE_HALL"));
            SetSubtitle(_hallScreen, $"{catLabel}  •  {_selectedDifficulty}  •  {shown} Bosses\n{GodhomeLocale.T("PM_SCROLL_HINT")}");

            SetSettingRow(_hallCatBtn, GodhomeLocale.T("OPT_CAT_LBL"), catLabel, GodhomeLocale.T("OPT_CAT_DESC"));
            SetSettingRow(_hallDiffBtn, GodhomeLocale.T("OPT_DIFF_LBL"), _selectedDifficulty.ToString(), GodhomeLocale.T("OPT_DIFF_DESC"), valueColor: diffCol);

            if (_hallScreen.BackButton != null)
                SetButtonText(_hallScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);

            LayoutAndWireScreen(_hallScreen);
        }

        private static void RefreshHallPortraitsOnly()
        {
            foreach (var row in _hallBossRows)
            {
                if (row?.PortraitImage == null || row.Boss == null) continue;
                Sprite spr = Hk1WorkshopStatues.GetUiPortraitForBoss(row.Boss);
                if (spr != null)
                {
                    row.PortraitImage.sprite = spr;
                    row.PortraitImage.color = Hk1Tk2dStatueArt.GetTintForBoss(row.Boss.Id);
                    row.PortraitImage.enabled = true;
                }
            }
        }

        // ==================== 4. IN-GAME LOADOUT & SETTINGS SCREEN (SCROLLABLE + NATIVE FILE PICKERS!) ====================

        private static MenuButton _setMasksBtn;
        private static MenuButton _setNeedleBtn;
        private static MenuButton _setToolDmgBtn;
        private static MenuButton _setToolCapBtn;
        private static MenuButton _setUnlockAllBtn;
        private static MenuButton _setImportSaveBtn;
        private static MenuButton _setReturnHubBtn;

        private static MenuButton AddSettingRow(
            NativeScreenHolder h,
            string name,
            Action onClick,
            Action<int> onHorizontalStep = null,
            bool pinnedTop = false)
        {
            MenuButton btn = AddButton(h, name, "", onClick, onHorizontalStep, textColor: VanillaWhite, pinnedTop: pinnedTop, addCardBg: false);
            if (btn == null) return null;

            RescueAndAnchorRowCursors(btn, edgeInset: 20f, yOffset: 0f);
            DeactivateTemplateLabels(btn);

            var visual = new SettingRowVisual { Button = btn };

            if (h.SampleTmpFont != null)
            {
                var lblGo = new GameObject("SettingLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
                lblGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(lblGo, UiLayer);
                var lrt = lblGo.GetComponent<RectTransform>();
                lrt.anchorMin = new Vector2(0f, 0f);
                lrt.anchorMax = new Vector2(0.68f, 1f);
                lrt.offsetMin = new Vector2(52f, 0f);
                lrt.offsetMax = new Vector2(-12f, 0f);
                var ltmp = lblGo.GetComponent<TextMeshProUGUI>();
                ltmp.font = h.SampleTmpFont;
                ltmp.fontSize = h.OptionFontSize;
                ltmp.color = VanillaWhite;
                ltmp.alignment = TextAlignmentOptions.MidlineLeft;
                ltmp.textWrappingMode = TextWrappingModes.NoWrap;
                ltmp.overflowMode = TextOverflowModes.Overflow;
                ltmp.raycastTarget = false;
                visual.LabelTmp = ltmp;

                var valGo = new GameObject("SettingValue", typeof(RectTransform), typeof(TextMeshProUGUI));
                valGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(valGo, UiLayer);
                var vrt = valGo.GetComponent<RectTransform>();
                vrt.anchorMin = new Vector2(0.58f, 0f);
                vrt.anchorMax = new Vector2(1f, 1f);
                vrt.offsetMin = new Vector2(0f, 0f);
                vrt.offsetMax = new Vector2(-52f, 0f);
                var vtmp = valGo.GetComponent<TextMeshProUGUI>();
                vtmp.font = h.SampleTmpFont;
                vtmp.fontSize = h.OptionFontSize;
                vtmp.color = VanillaWhite;
                vtmp.alignment = TextAlignmentOptions.MidlineRight;
                vtmp.textWrappingMode = TextWrappingModes.NoWrap;
                vtmp.overflowMode = TextOverflowModes.Overflow;
                vtmp.raycastTarget = false;
                visual.ValueTmp = vtmp;
            }
            else
            {
                var lblGo = new GameObject("SettingLabel", typeof(RectTransform), typeof(Text));
                lblGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(lblGo, UiLayer);
                var lrt = lblGo.GetComponent<RectTransform>();
                lrt.anchorMin = new Vector2(0f, 0f);
                lrt.anchorMax = new Vector2(0.68f, 1f);
                lrt.offsetMin = new Vector2(52f, 0f);
                lrt.offsetMax = new Vector2(-12f, 0f);
                var lui = lblGo.GetComponent<Text>();
                lui.font = h.SampleUiFont;
                lui.fontSize = Mathf.RoundToInt(h.OptionFontSize);
                lui.color = VanillaWhite;
                lui.alignment = TextAnchor.MiddleLeft;
                lui.horizontalOverflow = HorizontalWrapMode.Overflow;
                lui.verticalOverflow = VerticalWrapMode.Overflow;
                lui.raycastTarget = false;
                visual.LabelUi = lui;

                var valGo = new GameObject("SettingValue", typeof(RectTransform), typeof(Text));
                valGo.transform.SetParent(btn.transform, false);
                SetLayerRecursive(valGo, UiLayer);
                var vrt = valGo.GetComponent<RectTransform>();
                vrt.anchorMin = new Vector2(0.58f, 0f);
                vrt.anchorMax = new Vector2(1f, 1f);
                vrt.offsetMin = new Vector2(0f, 0f);
                vrt.offsetMax = new Vector2(-52f, 0f);
                var vui = valGo.GetComponent<Text>();
                vui.font = h.SampleUiFont;
                vui.fontSize = Mathf.RoundToInt(h.OptionFontSize);
                vui.color = VanillaWhite;
                vui.alignment = TextAnchor.MiddleRight;
                vui.horizontalOverflow = HorizontalWrapMode.Overflow;
                vui.verticalOverflow = VerticalWrapMode.Overflow;
                vui.raycastTarget = false;
                visual.ValueUi = vui;
            }

            if (h == _challengesScreen || h == _challengeCreateScreen)
            {
                // Keep room names and arena details in separate columns, even
                // for long imported titles or a different UI font.
                void FitColumn(Graphic text, bool left)
                {
                    if (text == null) return;
                    var rt = text.rectTransform;
                    float split = h == _challengesScreen ? 0.48f : 0.56f;
                    rt.anchorMin = new Vector2(left ? 0f : split, 0f);
                    rt.anchorMax = new Vector2(left ? split : 1f, 1f);
                    rt.offsetMin = new Vector2(left ? 52f : 18f, 0f);
                    rt.offsetMax = new Vector2(left ? -18f : -52f, 0f);
                    if (text is TMP_Text tmp)
                    {
                        tmp.richText = false;
                        tmp.enableAutoSizing = true;
                        tmp.textWrappingMode = TextWrappingModes.NoWrap;
                        tmp.fontSizeMin = 16f;
                        tmp.fontSizeMax = left ? 32f : 26f;
                        tmp.overflowMode = TextOverflowModes.Ellipsis;
                    }
                    else if (text is Text ui)
                    {
                        float width = h.RowWidth * (left ? split : 1f - split) - 70f;
                        if (left) visual.LabelWidth = width;
                        else visual.ValueWidth = width;
                        ui.supportRichText = false;
                        ui.resizeTextMinSize = 16;
                        ui.resizeTextMaxSize = left ? 32 : 26;
                        ui.horizontalOverflow = HorizontalWrapMode.Overflow;
                        ui.verticalOverflow = VerticalWrapMode.Truncate;
                    }
                }
                FitColumn(visual.LabelTmp, true);
                FitColumn(visual.LabelUi, true);
                FitColumn(visual.ValueTmp, false);
                FitColumn(visual.ValueUi, false);
            }
            _settingRows[btn] = visual;
            return btn;
        }

        // Legacy Text does not constrain best fit horizontally in Overflow mode.
        private static void FitSingleLine(Text text, float width)
        {
            if (width <= 0f || text == null || text.font == null) return;
            text.fontSize = text.resizeTextMaxSize;
            while (text.fontSize > text.resizeTextMinSize && text.preferredWidth > width)
                text.fontSize--;
            if (text.preferredWidth <= width) return;
            string full = text.text;
            int lo = 0, hi = full.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                text.text = full.Substring(0, mid) + "…";
                if (text.preferredWidth <= width) lo = mid;
                else hi = mid - 1;
            }
            if (lo > 0 && char.IsHighSurrogate(full[lo - 1])) lo--;
            text.text = full.Substring(0, lo) + "…";
        }

        private static void SetSettingRow(
            MenuButton btn,
            string label,
            string value,
            string description,
            Color? labelColor = null,
            Color? valueColor = null,
            Color? descColor = null)
        {
            if (btn == null || !_settingRows.TryGetValue(btn, out var row) || row == null) return;
            Color lc = labelColor ?? VanillaWhite;
            Color vc = valueColor ?? VanillaWhite;

            if (row.LabelTmp != null) { row.LabelTmp.text = label; row.LabelTmp.color = lc; }
            if (row.LabelUi != null) { row.LabelUi.text = label; row.LabelUi.color = lc; }
            if (row.ValueTmp != null) { row.ValueTmp.text = value; row.ValueTmp.color = vc; }
            if (row.ValueUi != null) { row.ValueUi.text = value; row.ValueUi.color = vc; }
            FitSingleLine(row.LabelUi, row.LabelWidth);
            FitSingleLine(row.ValueUi, row.ValueWidth);
            SetFocusDescription(btn, description, descColor);
        }

        private static void BuildSettingsButtons(NativeScreenHolder h)
        {
            _setMasksBtn = AddSettingRow(h, "Btn_MaxMasks", () => StepMaxMasks(1), StepMaxMasks);
            _setNeedleBtn = AddSettingRow(h, "Btn_NeedleLvl", () => StepNeedle(1), StepNeedle);
            _setToolDmgBtn = AddSettingRow(h, "Btn_ToolDamage", () => StepToolDamage(1), StepToolDamage);
            _setToolCapBtn = AddSettingRow(h, "Btn_ToolCapacity", () => StepToolCapacity(1), StepToolCapacity);

            _setUnlockAllBtn = AddSettingRow(h, "Btn_UnlockAll", () =>
            {
                var mgr = GodhomeManager.Instance;
                if (mgr == null || mgr.IsInGodhomeFight) return;
                mgr.CurrentProgress.UsingImportedPlayerSave = false;
                GodhomeStorage.Save(mgr.CurrentProgress);
                mgr.EnsureFullGodhomeLoadout(forceUnlockAll: true);
                mgr.RefreshGodhomeHud(logDetails: false);
                _settingsFeedback = "All Crests, Memory Lockets & Tools unlocked!";
                RefreshSettingsScreen();
            });

            _setImportSaveBtn = AddSettingRow(h, "Btn_ImportSaveFile", () =>
            {
                var mgr = GodhomeManager.Instance;
                if (mgr == null || mgr.IsInGodhomeFight) return;
                string file = NativeFileDialogs.PickSaveFile(GodhomeLocale.T("PM_PICK_SAVE_TITLE"));
                if (!string.IsNullOrEmpty(file))
                {
                    bool ok = PlayerSaveImporter.TryImportSaveFile(file, out string msg);
                    _settingsFeedback = msg;
                    if (ok)
                    {
                        ClosePauseAndExecute(null);
                        return;
                    }
                }
                EnsureUiInputAndMouseReady(UIManager.instance);
                RefreshSettingsScreen();
            });

            _setReturnHubBtn = AddSettingRow(h, "Btn_ReturnAtrium", () =>
            {
                var mgr = GodhomeManager.Instance;
                if (mgr != null)
                    ClosePauseAndExecute(() => mgr.AbortToHub("Returned to Godhome Atrium"));
            });
        }

        private static void StepMaxMasks(int delta)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || mgr.IsInGodhomeFight) return;
            int cur = Mathf.Clamp(mgr.CurrentProgress.CustomMaxHealth, 4, 10);
            int next = cur + delta;
            if (next > 10) next = 4;
            if (next < 4) next = 10;
            mgr.CurrentProgress.CustomMaxHealth = next;
            GodhomeStorage.Save(mgr.CurrentProgress);
            if (!mgr.IsInGodhomeFight)
            {
                mgr.RestoreCustomLoadoutStats();
                mgr.RefreshGodhomeHud(logDetails: false);
            }
            RefreshSettingsScreen();
        }

        private static void StepNeedle(int delta)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || mgr.IsInGodhomeFight) return;
            int cur = Mathf.Clamp(mgr.CurrentProgress.CustomNeedleUpgrade, 0, 4);
            int next = (cur + delta + 5) % 5;
            mgr.CurrentProgress.CustomNeedleUpgrade = next;
            GodhomeStorage.Save(mgr.CurrentProgress);
            if (!mgr.IsInGodhomeFight)
            {
                mgr.RestoreCustomLoadoutStats();
            }
            RefreshSettingsScreen();
        }

        private static void StepToolDamage(int delta)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || mgr.IsInGodhomeFight) return;
            int cur = Mathf.Clamp(mgr.CurrentProgress.CustomToolKitUpgrade, 0, 4);
            int next = (cur + delta + 5) % 5;
            mgr.CurrentProgress.CustomToolKitUpgrade = next;
            GodhomeStorage.Save(mgr.CurrentProgress);
            if (!mgr.IsInGodhomeFight)
            {
                mgr.RestoreCustomLoadoutStats();
            }
            RefreshSettingsScreen();
        }

        private static void StepToolCapacity(int delta)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null || mgr.IsInGodhomeFight) return;
            int cur = Mathf.Clamp(mgr.CurrentProgress.CustomToolPouchUpgrade, 0, 4);
            int next = (cur + delta + 5) % 5;
            mgr.CurrentProgress.CustomToolPouchUpgrade = next;
            GodhomeStorage.Save(mgr.CurrentProgress);
            if (!mgr.IsInGodhomeFight)
            {
                mgr.RestoreCustomLoadoutStats();
            }
            RefreshSettingsScreen();
        }

        private static void StepLanguage(int delta)
        {
            GodhomeLanguage[] langs = { GodhomeLanguage.English, GodhomeLanguage.Turkish, GodhomeLanguage.SimplifiedChinese };
            int idx = Array.IndexOf(langs, GodhomeLocale.Current);
            if (idx < 0) idx = 0;
            idx = (idx + delta + langs.Length) % langs.Length;
            GodhomeLocale.SetLanguage(langs[idx]);
            if (_mainMenuOptionsGodhomeRow != null)
                SetButtonText(_mainMenuOptionsGodhomeRow, GodhomeLocale.T("PM_GODHOME_SETTINGS"), VanillaWhite);
            RefreshHubScreen();
            RefreshSettingsScreen();
        }

        private static void StepMusicMode(int delta)
        {
            Audio.GodhomeBossMusic.StepBossMusicMode(delta);
            RefreshSettingsScreen();
        }

        private static void StepMainMenuMusicMode(int delta)
        {
            Patches.MainMenuGodhomePatches.StepMainMenuMusicMode(delta);
        }

        private static string GetLocalizedMainMenuMusicLabel()
        {
            return Patches.MainMenuGodhomePatches.CurrentMainMenuMusicMode switch
            {
                "Godhome" => GodhomeLocale.T("PM_MENU_MUSIC_GODHOME"),
                "Original" => GodhomeLocale.T("PM_MENU_MUSIC_ORIGINAL"),
                _ => GodhomeLocale.T("PM_MENU_MUSIC_AUTO")
            };
        }

        private static void StepLegacyHintsMode(int delta)
        {
            string[] modes = { "Off", "GUI", "All" };
            int idx = Array.FindIndex(modes, m => string.Equals(m, GodhomePlugin.LegacyHintsHideMode.Value, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            idx = (idx + delta + modes.Length) % modes.Length;
            GodhomePlugin.LegacyHintsHideMode.Value = modes[idx];
            GodhomePlugin.Instance?.Config.Save();
            Hub.GodhomeHubBuilder.Instance?.ApplyLegacyHintsVisibility();
        }

        private static string GetLocalizedLegacyHintsLabel()
        {
            string val = (GodhomePlugin.LegacyHintsHideMode?.Value ?? "Off").Trim();
            if (string.Equals(val, "GUI", StringComparison.OrdinalIgnoreCase)) return GodhomeLocale.T("PM_HINTS_GUI");
            if (string.Equals(val, "All", StringComparison.OrdinalIgnoreCase)) return GodhomeLocale.T("PM_HINTS_ALL");
            return GodhomeLocale.T("PM_HINTS_OFF");
        }

        private static void SetButtonLockedVisual(MenuButton btn, bool locked)
        {
            if (btn == null) return;
            btn.interactable = !locked;
            var cg = btn.GetComponent<CanvasGroup>() ?? btn.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = locked ? 0.48f : 1f;
            cg.blocksRaycasts = !locked;
            var horiz = btn.GetComponent<HorizontalMoveBridge>();
            if (horiz != null) horiz.enabled = !locked;
        }

        private static void RefreshSettingsScreen()
        {
            if (_settingsScreen == null) return;
            var mgr = GodhomeManager.Instance;
            bool inFight = mgr != null && mgr.IsInGodhomeFight;
            int maxMasks = mgr?.CurrentProgress?.CustomMaxHealth ?? 10;
            int needle = mgr?.CurrentProgress?.CustomNeedleUpgrade ?? 4;
            int toolDmg = mgr?.CurrentProgress?.CustomToolKitUpgrade ?? 4;
            int toolCap = mgr?.CurrentProgress?.CustomToolPouchUpgrade ?? 4;

            SetTitle(_settingsScreen, GodhomeLocale.T("PM_TITLE_SETTINGS"));
            string subLine = inFight
                ? GodhomeLocale.T("PM_OUT_OF_FIGHT_ONLY")
                : (!string.IsNullOrEmpty(_settingsFeedback) ? _settingsFeedback : Hk1Bridge.StatusMessage);
            SetSubtitle(_settingsScreen, $"{subLine}\n{GodhomeLocale.T("PM_SCROLL_HINT")}");

            SetSettingRow(_setMasksBtn, GodhomeLocale.T("OPT_MASKS_LBL"), $"{maxMasks} / 10", GodhomeLocale.T("OPT_MASKS_DESC"));
            SetSettingRow(_setNeedleBtn, GodhomeLocale.T("OPT_NEEDLE_LBL"), $"{needle} / 4", GodhomeLocale.T("OPT_NEEDLE_DESC"));
            SetSettingRow(_setToolDmgBtn, GodhomeLocale.T("OPT_TOOLDMG_LBL"), $"{toolDmg} / 4", GodhomeLocale.T("OPT_TOOLDMG_DESC"));
            SetSettingRow(_setToolCapBtn, GodhomeLocale.T("OPT_TOOLCAP_LBL"), $"{toolCap} / 4", GodhomeLocale.T("OPT_TOOLCAP_DESC"));
            SetSettingRow(_setUnlockAllBtn, GodhomeLocale.T("OPT_UNLOCK_LBL"), "", GodhomeLocale.T("OPT_UNLOCK_DESC"));
            SetSettingRow(_setImportSaveBtn, GodhomeLocale.T("OPT_IMPORT_LBL"), "", GodhomeLocale.T("OPT_IMPORT_DESC"), labelColor: GodhomeGold);
            SetSettingRow(_setReturnHubBtn, GodhomeLocale.T("OPT_RETURN_LBL"), "", GodhomeLocale.T("OPT_RETURN_DESC"));

            SetButtonLockedVisual(_setMasksBtn, inFight);
            SetButtonLockedVisual(_setNeedleBtn, inFight);
            SetButtonLockedVisual(_setToolDmgBtn, inFight);
            SetButtonLockedVisual(_setToolCapBtn, inFight);
            SetButtonLockedVisual(_setUnlockAllBtn, inFight);
            SetButtonLockedVisual(_setImportSaveBtn, inFight);
            SetButtonLockedVisual(_setReturnHubBtn, false);

            if (_settingsScreen.BackButton != null)
                SetButtonText(_settingsScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);

            LayoutAndWireScreen(_settingsScreen);
        }

        // ==================== 4B. IN-GAME ADVANCED SETTINGS (MIRRORS MAIN MENU OPTIONS) ====================

        private static MenuButton _advLangBtn;
        private static MenuButton _advMenuKeyBtn;
        private static MenuButton _advHubKeyBtn;
        private static MenuButton _advMusicBtn;
        private static MenuButton _advMenuMusicBtn;
        private static MenuButton _advFxBtn;
        private static MenuButton _advHideCurBtn;
        private static MenuButton _advHideHintsBtn;
        private static MenuButton _advHk1MapBtn;
        private static MenuButton _advHk1PickBtn;
        private static MenuButton _advAllowNormalBtn;

        private static void ApplyHk1MapToggleInGame(bool nextAllow)
        {
            GodhomePlugin.EnableHk1Godhome.Value = nextAllow;
            GodhomePlugin.Instance?.Config.Save();
            if (nextAllow)
            {
                Hk1Bridge.Initialize(forceRetry: true);
            }
            _settingsFeedback = Hk1Bridge.StatusMessage;

            var mgr = GodhomeManager.Instance;
            if (!nextAllow && Hk1Bridge.IsCurrentlyInHk1Scene() && mgr != null)
            {
                bool keepRest = mgr.State == GodhomeRunState.PantheonBenchRest;
                Hk1Bridge.ClearLastReturnSpot();
                ClosePauseAndExecute(() => mgr.ReturnToHub(PantheonBenchRest: keepRest, isPantheonFinal: false, skipTransitionFx: true));
                return;
            }
            if (nextAllow && Hk1Bridge.IsHk1GodhomeActive && mgr != null &&
                (mgr.State == GodhomeRunState.IdleInHub || mgr.State == GodhomeRunState.PantheonBenchRest) &&
                !Hk1Bridge.IsCurrentlyInHk1Scene())
            {
                bool keepRest = mgr.State == GodhomeRunState.PantheonBenchRest;
                Hk1Bridge.ClearLastReturnSpot();
                ClosePauseAndExecute(() => mgr.ReturnToHub(PantheonBenchRest: keepRest, isPantheonFinal: false, skipTransitionFx: true));
                return;
            }

            RefreshAdvancedScreen();
        }

        private static void BuildAdvancedButtons(NativeScreenHolder h)
        {
            _advLangBtn = AddSettingRow(h, "Btn_AdvLanguage", () => { StepLanguage(1); RefreshAdvancedScreen(); }, step => { StepLanguage(step); RefreshAdvancedScreen(); });
            _advMenuKeyBtn = AddSettingRow(h, "Btn_AdvMenuKey", () => BeginKeyCapture(1, h.Root), step => StepBindKey(1, step));
            _advHubKeyBtn = AddSettingRow(h, "Btn_AdvHubKey", () => BeginKeyCapture(2, h.Root), step => StepBindKey(2, step));
            _advMusicBtn = AddSettingRow(h, "Btn_AdvMusic", () => { StepMusicMode(1); RefreshAdvancedScreen(); }, step => { StepMusicMode(step); RefreshAdvancedScreen(); });
            _advMenuMusicBtn = AddSettingRow(h, "Btn_AdvMenuMusic", () => { StepMainMenuMusicMode(1); RefreshAdvancedScreen(); }, step => { StepMainMenuMusicMode(step); RefreshAdvancedScreen(); });

            _advFxBtn = AddSettingRow(h, "Btn_AdvFx", () =>
            {
                GodhomePlugin.EnableGodhomeTransitionFx.Value = !GodhomePlugin.EnableGodhomeTransitionFx.Value;
                GodhomePlugin.Instance?.Config.Save();
                if (!GodhomePlugin.EnableGodhomeTransitionFx.Value)
                    GodhomeTransitionFx.Instance?.ForceClear();
                RefreshAdvancedScreen();
            }, _ =>
            {
                GodhomePlugin.EnableGodhomeTransitionFx.Value = !GodhomePlugin.EnableGodhomeTransitionFx.Value;
                GodhomePlugin.Instance?.Config.Save();
                if (!GodhomePlugin.EnableGodhomeTransitionFx.Value)
                    GodhomeTransitionFx.Instance?.ForceClear();
                RefreshAdvancedScreen();
            });

            _advHideCurBtn = AddSettingRow(h, "Btn_AdvHideCur", () =>
            {
                GodhomePlugin.HideCurrencyHudInGodhome.Value = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
                GodhomePlugin.Instance?.Config.Save();
                if (PlayerData.instance != null)
                    PlayerData.instance.showGeoUI = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
                try
                {
                    if (GodhomePlugin.HideCurrencyHudInGodhome.Value)
                    {
                        CurrencyCounter.HideForced(CurrencyType.Money);
                        CurrencyCounter.HideForced(CurrencyType.Shard);
                    }
                    else
                    {
                        CurrencyCounter.Show(CurrencyType.Money, false);
                        CurrencyCounter.Show(CurrencyType.Shard, false);
                    }
                }
                catch { }
                GodhomeManager.Instance?.RefreshGodhomeHud(logDetails: false);
                RefreshAdvancedScreen();
            }, _ =>
            {
                GodhomePlugin.HideCurrencyHudInGodhome.Value = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
                GodhomePlugin.Instance?.Config.Save();
                if (PlayerData.instance != null)
                    PlayerData.instance.showGeoUI = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
                try
                {
                    if (GodhomePlugin.HideCurrencyHudInGodhome.Value)
                    {
                        CurrencyCounter.HideForced(CurrencyType.Money);
                        CurrencyCounter.HideForced(CurrencyType.Shard);
                    }
                    else
                    {
                        CurrencyCounter.Show(CurrencyType.Money, false);
                        CurrencyCounter.Show(CurrencyType.Shard, false);
                    }
                }
                catch { }
                GodhomeManager.Instance?.RefreshGodhomeHud(logDetails: false);
                RefreshAdvancedScreen();
            });

            _advHideHintsBtn = AddSettingRow(h, "Btn_AdvHideLegacyHints", () => { StepLegacyHintsMode(1); RefreshAdvancedScreen(); }, step => { StepLegacyHintsMode(step); RefreshAdvancedScreen(); });

            // HK1 Godhome map & folder picker work cleanly live in-game
            _advHk1MapBtn = AddSettingRow(h, "Btn_AdvHk1Map", () =>
            {
                ApplyHk1MapToggleInGame(!GodhomePlugin.EnableHk1Godhome.Value);
            }, _ =>
            {
                ApplyHk1MapToggleInGame(!GodhomePlugin.EnableHk1Godhome.Value);
            });

            _advHk1PickBtn = AddSettingRow(h, "Btn_AdvHk1PickFolder", () =>
            {
                string folder = NativeFileDialogs.PickFolder(GodhomeLocale.T("PM_PICK_HK1_TITLE"));
                if (!string.IsNullOrEmpty(folder))
                {
                    _settingsFeedback = Hk1Bridge.TestAndApplyCustomPath(folder);
                    if (Hk1Bridge.IsHk1GodhomeActive && GodhomePlugin.EnableHk1Godhome.Value &&
                        GodhomeManager.Instance is GodhomeManager mgr &&
                        (mgr.State == GodhomeRunState.IdleInHub || mgr.State == GodhomeRunState.PantheonBenchRest) &&
                        !Hk1Bridge.IsCurrentlyInHk1Scene())
                    {
                        bool keepRest = mgr.State == GodhomeRunState.PantheonBenchRest;
                        Hk1Bridge.ClearLastReturnSpot();
                        ClosePauseAndExecute(() => mgr.ReturnToHub(PantheonBenchRest: keepRest, isPantheonFinal: false, skipTransitionFx: true));
                        return;
                    }
                }
                EnsureUiInputAndMouseReady(UIManager.instance);
                RefreshAdvancedScreen();
            });

            // Main-Menu-only option (dimmed & locked while inside a save, matching Silksong's language lock!)
            _advAllowNormalBtn = AddSettingRow(h, "Btn_AdvAllowNormal", () => { });
        }

        private static void RefreshAdvancedScreen()
        {
            if (_advancedScreen == null) return;
            string on = GodhomeLocale.T("PM_ON");
            string off = GodhomeLocale.T("PM_OFF");

            string langName = GodhomeLocale.Current switch
            {
                GodhomeLanguage.Turkish => "Türkçe",
                GodhomeLanguage.SimplifiedChinese => "简体中文 (AI)",
                _ => "English"
            };

            string menuKeyVal = _capturingKeySlot == 1
                ? GodhomeLocale.T("PM_KEY_PRESS")
                : GodhomePlugin.ToggleMenuKey.Value.ToString();
            string hubKeyVal = _capturingKeySlot == 2
                ? GodhomeLocale.T("PM_KEY_PRESS")
                : GodhomePlugin.QuickReturnHubKey.Value.ToString();

            SetTitle(_advancedScreen, GodhomeLocale.T("PM_TITLE_ADVANCED"));
            string sub = !string.IsNullOrEmpty(_settingsFeedback) ? _settingsFeedback : GodhomeLocale.T("PM_ADV_SUB");
            SetSubtitle(_advancedScreen, $"{sub}\n{GodhomeLocale.T("PM_SCROLL_HINT")}");

            SetSettingRow(_advLangBtn, GodhomeLocale.T("OPT_LANG_LBL"), langName, GodhomeLocale.T("OPT_LANG_DESC"));
            SetSettingRow(_advMenuKeyBtn, GodhomeLocale.T("OPT_MENUKEY_LBL"), menuKeyVal, GodhomeLocale.T("OPT_MENUKEY_DESC"),
                valueColor: _capturingKeySlot == 1 ? GodhomeGold : VanillaWhite);
            SetSettingRow(_advHubKeyBtn, GodhomeLocale.T("OPT_HUBKEY_LBL"), hubKeyVal, GodhomeLocale.T("OPT_HUBKEY_DESC"),
                valueColor: _capturingKeySlot == 2 ? GodhomeGold : VanillaWhite);
            SetSettingRow(_advMusicBtn, GodhomeLocale.T("OPT_MUSIC_LBL"), Audio.GodhomeBossMusic.CurrentMode, GodhomeLocale.T("OPT_MUSIC_DESC"));
            SetSettingRow(_advMenuMusicBtn, GodhomeLocale.T("OPT_MENUMUSIC_LBL"), GetLocalizedMainMenuMusicLabel(), GodhomeLocale.T("OPT_MENUMUSIC_DESC"));
            SetSettingRow(_advFxBtn, GodhomeLocale.T("OPT_FX_LBL"), GodhomePlugin.EnableGodhomeTransitionFx.Value ? on : off, GodhomeLocale.T("OPT_FX_DESC"));
            SetSettingRow(_advHideCurBtn, GodhomeLocale.T("OPT_HIDECUR_LBL"), GodhomePlugin.HideCurrencyHudInGodhome.Value ? on : off, GodhomeLocale.T("OPT_HIDECUR_DESC"));
            SetSettingRow(_advHideHintsBtn, GodhomeLocale.T("OPT_HIDEHINTS_LBL"), GetLocalizedLegacyHintsLabel(), GodhomeLocale.T("OPT_HIDEHINTS_DESC"));
            SetSettingRow(_advHk1MapBtn, GodhomeLocale.T("OPT_HK1MAP_LBL"), GodhomePlugin.EnableHk1Godhome.Value ? on : off, GodhomeLocale.T("OPT_HK1MAP_DESC"));
            SetSettingRow(_advHk1PickBtn, GodhomeLocale.T("OPT_HK1PICK_LBL"), "", GodhomeLocale.T("OPT_HK1PICK_DESC"), labelColor: GodhomeGold);
            SetSettingRow(_advAllowNormalBtn, GodhomeLocale.T("OPT_ALLOWNORMAL_LBL"), GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value ? on : off, GodhomeLocale.T("OPT_ALLOWNORMAL_DESC"));

            SetButtonLockedVisual(_advHk1MapBtn, false);
            SetButtonLockedVisual(_advHk1PickBtn, false);
            SetButtonLockedVisual(_advAllowNormalBtn, true);

            if (_advancedScreen.BackButton != null)
                SetButtonText(_advancedScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);

            LayoutAndWireScreen(_advancedScreen);
        }

        // ==================== 5. DEVELOPER OPTIONS SCREEN ====================

        private static MenuButton _devGodBtn;
        private static MenuButton _devSilkBtn;
        private static MenuButton _devDmgBtn;
        private static MenuButton _devJumpPanthBtn;
        private static MenuButton _devJumpBossBtn;
        private static MenuButton _devJumpSkipBtn;
        private static MenuButton _devJumpStartBtn;
        private static MenuButton _devDisableBtn;

        private static readonly float[] DamageSteps = { 1.0f, 2.0f, 5.0f, 10.0f };

        private static void BuildDeveloperButtons(NativeScreenHolder h)
        {
            _devGodBtn = AddSettingRow(h, "Btn_DevGodMode", () =>
            {
                GodhomeManager.Instance?.ToggleGodMode();
                RefreshDeveloperScreen();
            }, _ =>
            {
                GodhomeManager.Instance?.ToggleGodMode();
                RefreshDeveloperScreen();
            });

            _devSilkBtn = AddSettingRow(h, "Btn_DevInfSilk", () =>
            {
                var mgr = GodhomeManager.Instance;
                if (mgr != null) mgr.DevInfiniteSilk = !mgr.DevInfiniteSilk;
                RefreshDeveloperScreen();
            }, _ =>
            {
                var mgr = GodhomeManager.Instance;
                if (mgr != null) mgr.DevInfiniteSilk = !mgr.DevInfiniteSilk;
                RefreshDeveloperScreen();
            });

            _devDmgBtn = AddSettingRow(h, "Btn_DevDmgMult", () => StepDevDamage(1), StepDevDamage);
            _devJumpPanthBtn = AddSettingRow(h, "Btn_DevJumpPanth", () => StepDevJumpPantheon(1), StepDevJumpPantheon);
            _devJumpBossBtn = AddSettingRow(h, "Btn_DevJumpBoss", () => StepDevJumpBoss(1), StepDevJumpBoss);
            _devJumpSkipBtn = AddSettingRow(h, "Btn_DevJumpSkip5", () => StepDevJumpBoss(5), step => StepDevJumpBoss(step * 5));

            _devJumpStartBtn = AddSettingRow(h, "Btn_DevJumpStart", () =>
            {
                var mgr = GodhomeManager.Instance;
                var all = PantheonCatalog.AllPantheons;
                if (mgr == null || !mgr.DeveloperModeEnabled || all == null || all.Count == 0) return;
                var p = all[Mathf.Clamp(_devJumpPantheonIdx, 0, all.Count - 1)];
                int idx = Mathf.Clamp(_devJumpBossIdx, 0, p.BossIds.Length - 1);
                ClosePauseAndExecute(() => mgr.StartPantheon(p, _selectedBindings, fromHk1WorldInteract: false, startBossIndex: idx));
            });

            _devDisableBtn = AddSettingRow(h, "Btn_DevDisable", () =>
            {
                GodhomeManager.Instance?.DisableDeveloperMode();
            });
        }

        private static void StepDevDamage(int delta)
        {
            var mgr = GodhomeManager.Instance;
            if (mgr == null) return;
            int idx = 0;
            for (int i = 0; i < DamageSteps.Length; i++)
            {
                if (Mathf.Approximately(mgr.DevDamageMultiplier, DamageSteps[i])) { idx = i; break; }
            }
            idx = (idx + delta + DamageSteps.Length) % DamageSteps.Length;
            mgr.DevDamageMultiplier = DamageSteps[idx];
            RefreshDeveloperScreen();
        }

        private static void StepDevJumpPantheon(int delta)
        {
            int count = PantheonCatalog.AllPantheons.Count;
            if (count <= 0) return;
            _devJumpPantheonIdx = (_devJumpPantheonIdx + delta + count) % count;
            _devJumpBossIdx = 0;
            RefreshDeveloperScreen();
        }

        private static void StepDevJumpBoss(int delta)
        {
            var all = PantheonCatalog.AllPantheons;
            if (all == null || all.Count == 0) return;
            var p = all[Mathf.Clamp(_devJumpPantheonIdx, 0, all.Count - 1)];
            int len = p.BossIds.Length;
            if (len <= 0) return;
            _devJumpBossIdx = ((_devJumpBossIdx + delta) % len + len) % len;
            RefreshDeveloperScreen();
        }

        private static void RefreshDeveloperScreen()
        {
            if (_devScreen == null) return;
            var mgr = GodhomeManager.Instance;
            string on = GodhomeLocale.T("PM_ON");
            string off = GodhomeLocale.T("PM_OFF");

            var all = PantheonCatalog.AllPantheons;
            var p = all[Mathf.Clamp(_devJumpPantheonIdx, 0, all.Count - 1)];
            _devJumpBossIdx = Mathf.Clamp(_devJumpBossIdx, 0, p.BossIds.Length - 1);
            string bossName = BossCatalog.GetById(p.BossIds[_devJumpBossIdx])?.DisplayName ?? p.BossIds[_devJumpBossIdx];

            SetTitle(_devScreen, GodhomeLocale.T("PM_TITLE_DEV"));
            SetSubtitle(_devScreen, $"{GodhomeLocale.T("DEV_JUMP_HEADER")}\n{GodhomeLocale.T("PM_SCROLL_HINT")}");

            bool godOn = mgr != null && mgr.IsGodModeEnabled;
            bool silkOn = mgr != null && mgr.DevInfiniteSilk;
            float dmg = mgr != null ? mgr.DevDamageMultiplier : 1f;

            SetSettingRow(_devGodBtn, GodhomeLocale.T("OPT_DEV_GOD_LBL"), godOn ? on : off, GodhomeLocale.T("OPT_DEV_GOD_DESC"),
                valueColor: godOn ? GodhomeGold : VanillaWhite);
            SetSettingRow(_devSilkBtn, GodhomeLocale.T("OPT_DEV_SILK_LBL"), silkOn ? on : off, GodhomeLocale.T("OPT_DEV_SILK_DESC"),
                valueColor: silkOn ? GodhomeGold : VanillaWhite);
            SetSettingRow(_devDmgBtn, GodhomeLocale.T("OPT_DEV_DMG_LBL"), $"{dmg:0.#}x", GodhomeLocale.T("OPT_DEV_DMG_DESC"));
            SetSettingRow(_devJumpPanthBtn, GodhomeLocale.T("OPT_DEV_JUMPP_LBL"), $"{p.RomanNumeral} ({p.BossIds.Length})", GodhomeLocale.T("OPT_DEV_JUMPP_DESC"));
            SetSettingRow(_devJumpBossBtn, GodhomeLocale.T("OPT_DEV_JUMPB_LBL"), $"#{_devJumpBossIdx + 1} {bossName}", GodhomeLocale.T("OPT_DEV_JUMPB_DESC"));
            SetSettingRow(_devJumpSkipBtn, GodhomeLocale.T("OPT_DEV_SKIP_LBL"), "", GodhomeLocale.T("OPT_DEV_SKIP_DESC"), labelColor: SoftDimText);
            SetSettingRow(_devJumpStartBtn, GodhomeLocale.T("OPT_DEV_START_LBL"), $"{p.RomanNumeral} #{_devJumpBossIdx + 1}", GodhomeLocale.T("OPT_DEV_START_DESC"), labelColor: GodhomeGold, valueColor: GodhomeGold);
            SetSettingRow(_devDisableBtn, GodhomeLocale.T("OPT_DEV_CLOSE_LBL"), "", GodhomeLocale.T("OPT_DEV_CLOSE_DESC"));

            if (_devScreen.BackButton != null)
                SetButtonText(_devScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);
        }

        // ==================== 6. MAIN MENU GLOBAL OPTIONS SCREEN (LARGE, SCROLLABLE, NON-TECHNICAL) ====================

        private static MenuButton _globLangBtn;
        private static MenuButton _globMenuKeyBtn;
        private static MenuButton _globHubKeyBtn;
        private static MenuButton _globHk1MapBtn;
        private static MenuButton _globHk1PickBtn;
        private static MenuButton _globMusicBtn;
        private static MenuButton _globMenuMusicBtn;
        private static MenuButton _globFxBtn;
        private static MenuButton _globHideCurBtn;
        private static MenuButton _globHideHintsBtn;
        private static MenuButton _globAllowNormalBtn;

        private static void EnsureKeyCaptureHost(GameObject host)
        {
            if (host == null) return;
            if (_keyCapture != null && _keyCapture.gameObject != host)
            {
                _keyCapture.OnCaptured = null;
                _keyCapture.OnCancelled = null;
                _keyCapture = null;
            }
            if (_keyCapture == null)
            {
                _keyCapture = host.GetComponent<KeyCaptureListener>() ?? host.AddComponent<KeyCaptureListener>();
            }
        }

        private static void BeginKeyCapture(int slot, GameObject host)
        {
            EnsureKeyCaptureHost(host);
            if (_keyCapture == null) return;
            _capturingKeySlot = slot;
            _keyCapture.OnCaptured = captured =>
            {
                _capturingKeySlot = 0;
                if (slot == 1) GodhomePlugin.ToggleMenuKey.Value = captured;
                else if (slot == 2) GodhomePlugin.QuickReturnHubKey.Value = captured;
                GodhomePlugin.Instance?.Config.Save();
                RefreshHolder(_activeScreen);
            };
            _keyCapture.OnCancelled = () =>
            {
                _capturingKeySlot = 0;
                RefreshHolder(_activeScreen);
            };
            RefreshHolder(_activeScreen);
        }

        private static void CancelKeyCapture()
        {
            _capturingKeySlot = 0;
            if (_keyCapture != null)
            {
                _keyCapture.OnCaptured = null;
                _keyCapture.OnCancelled = null;
            }
        }

        private static void StepBindKey(int slot, int delta)
        {
            CancelKeyCapture();
            KeyCode cur = slot == 1 ? GodhomePlugin.ToggleMenuKey.Value : GodhomePlugin.QuickReturnHubKey.Value;
            int idx = Array.IndexOf(BindableKeys, cur);
            if (idx < 0) idx = 0;
            idx = (idx + delta + BindableKeys.Length) % BindableKeys.Length;
            if (slot == 1) GodhomePlugin.ToggleMenuKey.Value = BindableKeys[idx];
            else GodhomePlugin.QuickReturnHubKey.Value = BindableKeys[idx];
            GodhomePlugin.Instance?.Config.Save();
            RefreshHolder(_activeScreen);
        }

        private static void BuildGlobalOptionsButtons(NativeScreenHolder h)
        {
            _globLangBtn = AddSettingRow(h, "Btn_GlobLanguage", () => { StepLanguage(1); RefreshGlobalOptionsScreen(); }, step => { StepLanguage(step); RefreshGlobalOptionsScreen(); });
            _globMenuKeyBtn = AddSettingRow(h, "Btn_GlobMenuKey", () => BeginKeyCapture(1, h.Root), step => StepBindKey(1, step));
            _globHubKeyBtn = AddSettingRow(h, "Btn_GlobHubKey", () => BeginKeyCapture(2, h.Root), step => StepBindKey(2, step));

            _globHk1MapBtn = AddSettingRow(h, "Btn_GlobHk1Map", () =>
            {
                GodhomePlugin.EnableHk1Godhome.Value = !GodhomePlugin.EnableHk1Godhome.Value;
                GodhomePlugin.Instance?.Config.Save();
                _settingsFeedback = Hk1Bridge.StatusMessage;
                RefreshGlobalOptionsScreen();
            }, _ =>
            {
                GodhomePlugin.EnableHk1Godhome.Value = !GodhomePlugin.EnableHk1Godhome.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            });

            _globHk1PickBtn = AddSettingRow(h, "Btn_GlobHk1PickFolder", () =>
            {
                string folder = NativeFileDialogs.PickFolder(GodhomeLocale.T("PM_PICK_HK1_TITLE"));
                if (!string.IsNullOrEmpty(folder))
                {
                    _settingsFeedback = Hk1Bridge.TestAndApplyCustomPath(folder);
                }
                EnsureUiInputAndMouseReady(UIManager.instance);
                RefreshGlobalOptionsScreen();
            });

            _globMusicBtn = AddSettingRow(h, "Btn_GlobMusic", () => { StepMusicMode(1); RefreshGlobalOptionsScreen(); }, step => { StepMusicMode(step); RefreshGlobalOptionsScreen(); });
            _globMenuMusicBtn = AddSettingRow(h, "Btn_GlobMenuMusic", () => { StepMainMenuMusicMode(1); RefreshGlobalOptionsScreen(); }, step => { StepMainMenuMusicMode(step); RefreshGlobalOptionsScreen(); });

            _globFxBtn = AddSettingRow(h, "Btn_GlobFx", () =>
            {
                GodhomePlugin.EnableGodhomeTransitionFx.Value = !GodhomePlugin.EnableGodhomeTransitionFx.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            }, _ =>
            {
                GodhomePlugin.EnableGodhomeTransitionFx.Value = !GodhomePlugin.EnableGodhomeTransitionFx.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            });

            _globHideCurBtn = AddSettingRow(h, "Btn_GlobHideCur", () =>
            {
                GodhomePlugin.HideCurrencyHudInGodhome.Value = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            }, _ =>
            {
                GodhomePlugin.HideCurrencyHudInGodhome.Value = !GodhomePlugin.HideCurrencyHudInGodhome.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            });

            _globHideHintsBtn = AddSettingRow(h, "Btn_GlobHideLegacyHints", () => { StepLegacyHintsMode(1); RefreshGlobalOptionsScreen(); }, step => { StepLegacyHintsMode(step); RefreshGlobalOptionsScreen(); });

            _globAllowNormalBtn = AddSettingRow(h, "Btn_GlobAllowNormal", () =>
            {
                GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value = !GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            }, _ =>
            {
                GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value = !GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value;
                GodhomePlugin.Instance?.Config.Save();
                RefreshGlobalOptionsScreen();
            });
        }

        private static void RefreshGlobalOptionsScreen()
        {
            if (_globalOptionsScreen == null) return;
            string on = GodhomeLocale.T("PM_ON");
            string off = GodhomeLocale.T("PM_OFF");
            string langName = GodhomeLocale.Current switch
            {
                GodhomeLanguage.Turkish => "Türkçe",
                GodhomeLanguage.SimplifiedChinese => "简体中文 (AI)",
                _ => "English"
            };

            SetTitle(_globalOptionsScreen, GodhomeLocale.T("PM_TITLE_GLOBAL"));
            string sub = !string.IsNullOrEmpty(_settingsFeedback) ? _settingsFeedback : GodhomeLocale.T("PM_GLOBAL_SUB");
            SetSubtitle(_globalOptionsScreen, sub);

            string menuKeyVal = _capturingKeySlot == 1
                ? GodhomeLocale.T("PM_KEY_PRESS")
                : GodhomePlugin.ToggleMenuKey.Value.ToString();
            string hubKeyVal = _capturingKeySlot == 2
                ? GodhomeLocale.T("PM_KEY_PRESS")
                : GodhomePlugin.QuickReturnHubKey.Value.ToString();

            bool allowNormal = GodhomePlugin.AllowGodhomeMenuInNormalSaves.Value;

            SetSettingRow(_globLangBtn, GodhomeLocale.T("OPT_LANG_LBL"), langName, GodhomeLocale.T("OPT_LANG_DESC"));
            SetSettingRow(_globMenuKeyBtn, GodhomeLocale.T("OPT_MENUKEY_LBL"), menuKeyVal, GodhomeLocale.T("OPT_MENUKEY_DESC"),
                valueColor: _capturingKeySlot == 1 ? GodhomeGold : VanillaWhite);
            SetSettingRow(_globHubKeyBtn, GodhomeLocale.T("OPT_HUBKEY_LBL"), hubKeyVal, GodhomeLocale.T("OPT_HUBKEY_DESC"),
                valueColor: _capturingKeySlot == 2 ? GodhomeGold : VanillaWhite);
            SetSettingRow(_globHk1MapBtn, GodhomeLocale.T("OPT_HK1MAP_LBL"), GodhomePlugin.EnableHk1Godhome.Value ? on : off, GodhomeLocale.T("OPT_HK1MAP_DESC"));
            SetSettingRow(_globHk1PickBtn, GodhomeLocale.T("OPT_HK1PICK_LBL"), "", GodhomeLocale.T("OPT_HK1PICK_DESC"));
            SetSettingRow(_globMusicBtn, GodhomeLocale.T("OPT_MUSIC_LBL"), Audio.GodhomeBossMusic.CurrentMode, GodhomeLocale.T("OPT_MUSIC_DESC"));
            SetSettingRow(_globMenuMusicBtn, GodhomeLocale.T("OPT_MENUMUSIC_LBL"), GetLocalizedMainMenuMusicLabel(), GodhomeLocale.T("OPT_MENUMUSIC_DESC"));
            SetSettingRow(_globFxBtn, GodhomeLocale.T("OPT_FX_LBL"), GodhomePlugin.EnableGodhomeTransitionFx.Value ? on : off, GodhomeLocale.T("OPT_FX_DESC"));
            SetSettingRow(_globHideCurBtn, GodhomeLocale.T("OPT_HIDECUR_LBL"), GodhomePlugin.HideCurrencyHudInGodhome.Value ? on : off, GodhomeLocale.T("OPT_HIDECUR_DESC"));
            SetSettingRow(_globHideHintsBtn, GodhomeLocale.T("OPT_HIDEHINTS_LBL"), GetLocalizedLegacyHintsLabel(), GodhomeLocale.T("OPT_HIDEHINTS_DESC"));
            SetSettingRow(_globAllowNormalBtn, GodhomeLocale.T("OPT_ALLOWNORMAL_LBL"), allowNormal ? on : off, GodhomeLocale.T("PM_ALLOW_NORMAL_WARN"), descColor: WarningAmber);

            if (_globalOptionsScreen.BackButton != null)
                SetButtonText(_globalOptionsScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);
            if (_mainMenuOptionsGodhomeRow != null)
                SetButtonText(_mainMenuOptionsGodhomeRow, GodhomeLocale.T("PM_GODHOME_SETTINGS"), VanillaWhite);

            LayoutAndWireScreen(_globalOptionsScreen);
        }

        private static void RefreshHolder(ActiveSubScreen target)
        {
            switch (target)
            {
                case ActiveSubScreen.Hub: RefreshHubScreen(); break;
                case ActiveSubScreen.Pantheons: RefreshPantheonsScreen(); break;
                case ActiveSubScreen.HallOfGods: RefreshHallOfGodsScreen(); break;
                case ActiveSubScreen.Settings: RefreshSettingsScreen(); break;
                case ActiveSubScreen.AdvancedSettings: RefreshAdvancedScreen(); break;
                case ActiveSubScreen.Developer: RefreshDeveloperScreen(); break;
                case ActiveSubScreen.MainMenuGlobalOptions: RefreshGlobalOptionsScreen(); break;
                case ActiveSubScreen.ChallengeRooms: RefreshChallengeRoomsScreen(); break;
                case ActiveSubScreen.ChallengeDetail: RefreshChallengeDetailScreen(); break;
                case ActiveSubScreen.ChallengeCreate: RefreshChallengeCreateScreen(); break;
            }
        }

        // ==================== CHALLENGE FORGE NATIVE SCREENS ====================

        public static void OpenChallengesFromWorld()
        {
            if (_isTransitioning || !GodhomeManager.IsGodhomeModeActive) return;
            var uim = UIManager.instance;
            if (uim == null) return;

            if (GodhomeUI.Instance != null && GodhomeUI.Instance.IsMenuOpen)
                GodhomeUI.Instance.SetMenuOpen(false);

            uim.StartCoroutine(OpenChallengesStandaloneCoroutine(uim));
        }

        private static IEnumerator OpenChallengesStandaloneCoroutine(UIManager uim)
        {
            var gm = GameManager.instance;
            if (gm != null && !gm.isPaused)
            {
                gm.StartCoroutine(gm.PauseGameToggleByMenu());
                float waited = 0f;
                while (waited < 0.8f && (!gm.isPaused || uim.pauseMenuScreen == null))
                {
                    yield return new WaitForSecondsRealtime(0.02f);
                    waited += 0.02f;
                }
            }
            yield return null;

            EnsureAllSubScreensBuilt(uim);
            if (_challengesScreen == null || _challengesScreen.Screen == null) yield break;

            _challengeOpenedStandalone = true;
            _challengeStatusBanner = "";
            RefreshChallengeRoomsScreen();
            yield return uim.StartCoroutine(TransitionCoroutine(uim, uim.pauseMenuScreen, _challengesScreen, ActiveSubScreen.ChallengeRooms));
        }

        private static void BuildChallengeRoomsButtons(NativeScreenHolder h)
        {
            var createBtn = AddButton(h, "Btn_ChalCreateNew", GodhomeLocale.T("CHAL_CREATE_NEW"), () =>
            {
                SwitchScreen(ActiveSubScreen.ChallengeCreate);
            }, textColor: GodhomeGold, pinnedTop: true);
            SetFocusDescription(createBtn, GodhomeLocale.T("CHAL_CREATE_NEW_DESC"));

            var importBtn = AddButton(h, "Btn_ChalImportJson", GodhomeLocale.T("CHAL_IMPORT_JSON"), () =>
            {
                string path = NativeFileDialogs.PickJsonFile(GodhomeLocale.T("CHAL_IMPORT_JSON"), Challenge.ChallengeRoomStorage.ChallengesDirectory);
                if (!string.IsNullOrEmpty(path))
                {
                    Challenge.ChallengeRoomStorage.TryImportFromFile(path, out _, out string msg);
                    _challengeStatusBanner = msg;
                    RefreshChallengeRoomsScreen();
                }
            }, textColor: VanillaWhite, pinnedTop: true);
            SetFocusDescription(importBtn, GodhomeLocale.T("CHAL_IMPORT_JSON_DESC"));
        }

        private static void RefreshChallengeRoomsScreen()
        {
            if (_challengesScreen == null) return;

            // Clean up old dynamic rows
            for (int i = _challengesScreen.DynamicButtons.Count - 1; i >= 0; i--)
            {
                var oldBtn = _challengesScreen.DynamicButtons[i];
                if (oldBtn == null) continue;
                _settingRows.Remove(oldBtn);
                _focusDescriptions.Remove(oldBtn.gameObject);
                UnityEngine.Object.Destroy(oldBtn.gameObject);
            }
            _challengesScreen.DynamicButtons.Clear();

            SetTitle(_challengesScreen, GodhomeLocale.T("PM_TITLE_CHALLENGES"));
            _cachedChallenges = Challenge.ChallengeRoomStorage.LoadAll();
            string sub = string.IsNullOrEmpty(_challengeStatusBanner)
                ? $"{_cachedChallenges.Count} Saved Challenge(s)   •   {GodhomeLocale.T("PM_SCROLL_HINT")}"
                : _challengeStatusBanner;
            SetSubtitle(_challengesScreen, sub);

            if (_challengesScreen.PinnedButtons.Count >= 2)
            {
                SetButtonText(_challengesScreen.PinnedButtons[0].gameObject, GodhomeLocale.T("CHAL_CREATE_NEW"), GodhomeGold);
                SetFocusDescription(_challengesScreen.PinnedButtons[0], GodhomeLocale.T("CHAL_CREATE_NEW_DESC"));
                SetButtonText(_challengesScreen.PinnedButtons[1].gameObject, GodhomeLocale.T("CHAL_IMPORT_JSON"), VanillaWhite);
                SetFocusDescription(_challengesScreen.PinnedButtons[1], GodhomeLocale.T("CHAL_IMPORT_JSON_DESC"));
            }

            if (_cachedChallenges.Count == 0)
            {
                var emptyBtn = AddButton(_challengesScreen, "Btn_ChalEmpty", "No custom challenges yet — select Create New above", () =>
                {
                    SwitchScreen(ActiveSubScreen.ChallengeCreate);
                }, textColor: SoftDimText);
                SetFocusDescription(emptyBtn, GodhomeLocale.T("CHAL_CREATE_NEW_DESC"));
            }
            else
            {
                for (int i = 0; i < _cachedChallenges.Count; i++)
                {
                    var chal = _cachedChallenges[i];
                    var arena = Challenge.ChallengeArenaCatalog.GetByIdOrScene(chal.ArenaId, chal.ArenaSceneName);
                    int waveCount = chal.Waves != null ? chal.Waves.Count : 0;
                    int enemyCount = 0;
                    if (chal.Waves != null)
                    {
                        for (int w = 0; w < chal.Waves.Count; w++)
                            enemyCount += chal.Waves[w]?.Spawns?.Count ?? 0;
                    }
                    var captured = chal;
                    var rowBtn = AddSettingRow(_challengesScreen, $"Btn_Chal_{i}", () =>
                    {
                        _selectedChallenge = captured;
                        _challengeDeleteArmed = false;
                        _challengeUseRecLoadout = captured.RecommendedLoadout != null && captured.RecommendedLoadout.Enabled;
                        SwitchScreen(ActiveSubScreen.ChallengeDetail);
                    });
                    string desc = chal.RecommendedLoadout?.Enabled == true
                        ? Challenge.ChallengeLoadoutHelper.FormatSummary(chal.RecommendedLoadout)
                        : $"{chal.Author}  •  {arena.DisplayName} ({chal.ArenaSceneName})";
                    SetSettingRow(rowBtn, chal.Name.Replace('\n', ' ').Replace('\r', ' '), $"{arena.DisplayName}  •  {waveCount}W / {enemyCount}E", desc, VanillaWhite, GodhomeGold);
                }
            }

            if (_challengesScreen.BackButton != null)
                SetButtonText(_challengesScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);

            LayoutAndWireScreen(_challengesScreen);
        }

        private static void BuildChallengeDetailButtons(NativeScreenHolder h)
        {
            _chalDiffBtn = AddSettingRow(h, "Btn_ChalDiff", () => StepChallengeDiff(1), StepChallengeDiff);
            _chalLoadoutBtn = AddSettingRow(h, "Btn_ChalLoadout", () =>
            {
                if (_selectedChallenge?.RecommendedLoadout != null && _selectedChallenge.RecommendedLoadout.Enabled)
                {
                    _challengeUseRecLoadout = !_challengeUseRecLoadout;
                    RefreshChallengeDetailScreen();
                }
            }, _ =>
            {
                if (_selectedChallenge?.RecommendedLoadout != null && _selectedChallenge.RecommendedLoadout.Enabled)
                {
                    _challengeUseRecLoadout = !_challengeUseRecLoadout;
                    RefreshChallengeDetailScreen();
                }
            });

            _chalBeginBtn = AddButton(h, "Btn_ChalBegin", GodhomeLocale.T("CHAL_BEGIN"), () =>
            {
                if (_selectedChallenge == null) return;
                var chal = _selectedChallenge.Clone();
                string issue = Challenge.ChallengeEnemySources.PlacementIssue(chal, 0, Challenge.ChallengeArenaEditor.UnsupportedBossText);
                if (issue != null)
                {
                    SetSubtitle(_challengeDetailScreen, issue);
                    return;
                }
                var diff = _challengePlayDiff;
                bool useLoadout = _challengeUseRecLoadout && chal.RecommendedLoadout != null && chal.RecommendedLoadout.Enabled;
                _challengeOpenedStandalone = false;
                ClosePauseAndExecute(() => Challenge.ChallengeRoomRunner.Instance?.StartChallenge(chal, diff, useLoadout, returnToEditorOnFinish: false));
            }, textColor: GodhomeGold);

            _chalEditBtn = AddButton(h, "Btn_ChalEdit", GodhomeLocale.T("CHAL_EDIT_ARENA"), () =>
            {
                if (_selectedChallenge == null) return;
                var chal = _selectedChallenge.Clone();
                string issue = Challenge.ChallengeEnemySources.PlacementIssue(chal, 0, Challenge.ChallengeArenaEditor.UnsupportedBossText);
                if (issue != null)
                {
                    SetSubtitle(_challengeDetailScreen, issue);
                    return;
                }
                _challengeOpenedStandalone = false;
                ClosePauseAndExecute(() => Challenge.ChallengeArenaEditor.Instance?.EnterEditor(chal));
            }, textColor: GodhomeGold);

            _chalExportBtn = AddButton(h, "Btn_ChalExport", GodhomeLocale.T("CHAL_EXPORT_JSON"), () =>
            {
                if (_selectedChallenge == null) return;
                string outPath = NativeFileDialogs.SaveJsonFile(GodhomeLocale.T("CHAL_EXPORT_JSON"), _selectedChallenge.Id + ".json", Challenge.ChallengeRoomStorage.ChallengesDirectory);
                if (!string.IsNullOrEmpty(outPath))
                {
                    Challenge.ChallengeRoomStorage.TryExportToFile(_selectedChallenge, outPath, out string msg);
                    SetSubtitle(_challengeDetailScreen, msg);
                }
            });
            if (_chalExportBtn != null) _chalExportBtn.buttonType = MenuButton.MenuButtonType.Activate;

            _chalDeleteBtn = AddButton(h, "Btn_ChalDelete", GodhomeLocale.T("CHAL_DELETE"), () =>
            {
                if (_selectedChallenge == null) return;
                if (!_challengeDeleteArmed)
                {
                    _challengeDeleteArmed = true;
                    RefreshChallengeDetailScreen();
                    if (EventSystem.current != null && _chalDeleteBtn != null && _chalDeleteBtn.gameObject.activeInHierarchy)
                    {
                        EventSystem.current.SetSelectedGameObject(_chalDeleteBtn.gameObject);
                        UpdateFocusDescriptionForObject(_chalDeleteBtn.gameObject);
                    }
                    return;
                }
                Challenge.ChallengeRoomStorage.Delete(_selectedChallenge.Id);
                _challengeStatusBanner = Challenge.ChallengeArenaEditor.GuideText("Deleted", "Silindi", "已删除") + " • " + _selectedChallenge.Name;
                _selectedChallenge = null;
                _challengeDeleteArmed = false;
                SwitchScreen(ActiveSubScreen.ChallengeRooms);
            });
            if (_chalDeleteBtn != null) _chalDeleteBtn.buttonType = MenuButton.MenuButtonType.Activate;
        }

        private static void StepChallengeDiff(int delta)
        {
            int next = (((int)_challengePlayDiff + delta) % 3 + 3) % 3;
            _challengePlayDiff = (BossDifficulty)next;
            RefreshChallengeDetailScreen();
        }

        private static void RefreshChallengeDetailScreen()
        {
            if (_challengeDetailScreen == null) return;
            var c = _selectedChallenge;
            if (c == null)
            {
                SwitchScreen(ActiveSubScreen.ChallengeRooms);
                return;
            }

            var arena = Challenge.ChallengeArenaCatalog.GetByIdOrScene(c.ArenaId, c.ArenaSceneName);
            int waveCount = c.Waves != null ? c.Waves.Count : 0;
            int enemyCount = 0;
            if (c.Waves != null)
            {
                for (int w = 0; w < c.Waves.Count; w++)
                    enemyCount += c.Waves[w]?.Spawns?.Count ?? 0;
            }

            SetTitle(_challengeDetailScreen, c.Name);
            if (_challengeDetailScreen.SubtitleTmp != null)
            {
                var sub = _challengeDetailScreen.SubtitleTmp;
                sub.textWrappingMode = TextWrappingModes.NoWrap;
                sub.enableAutoSizing = true;
                sub.fontSizeMin = 15f;
                sub.fontSizeMax = 25f;
                sub.overflowMode = TextOverflowModes.Ellipsis;
            }
            SetSubtitle(_challengeDetailScreen, $"{arena.DisplayName}   •   {waveCount}W / {enemyCount}E   •   {c.Author}");

            Color diffCol = _challengePlayDiff switch
            {
                BossDifficulty.Radiant => RadiantGold,
                BossDifficulty.Ascended => AscendedAmber,
                _ => VanillaWhite
            };
            SetSettingRow(_chalDiffBtn, GodhomeLocale.T("CHAL_DIFF_LBL"), _challengePlayDiff.ToString(), GodhomeLocale.T("OPT_DIFF_DESC"), VanillaWhite, diffCol);

            bool hasLoadout = c.RecommendedLoadout != null && c.RecommendedLoadout.Enabled;
            string lVal = hasLoadout ? (_challengeUseRecLoadout ? GodhomeLocale.T("PM_ON") : GodhomeLocale.T("PM_OFF")) : GodhomeLocale.T("CHAL_NONE");
            SetSettingRow(_chalLoadoutBtn, GodhomeLocale.T("CHAL_LOADOUT_LBL"), lVal, Challenge.ChallengeLoadoutHelper.FormatSummary(c.RecommendedLoadout), hasLoadout ? VanillaWhite : LockedText, hasLoadout && _challengeUseRecLoadout ? GodhomeGold : SoftDimText);

            SetButtonText(_chalBeginBtn.gameObject, GodhomeLocale.T("CHAL_BEGIN"), GodhomeGold);
            SetFocusDescription(_chalBeginBtn, GodhomeLocale.T("CHAL_BEGIN_DESC"));
            SetButtonText(_chalEditBtn.gameObject, GodhomeLocale.T("CHAL_EDIT_ARENA"), GodhomeGold);
            SetFocusDescription(_chalEditBtn, GodhomeLocale.T("CHAL_EDIT_ARENA_DESC"));
            SetButtonText(_chalExportBtn.gameObject, GodhomeLocale.T("CHAL_EXPORT_JSON"), VanillaWhite);
            SetFocusDescription(_chalExportBtn, GodhomeLocale.T("CHAL_EXPORT_JSON_DESC"));
            SetButtonText(_chalDeleteBtn.gameObject, _challengeDeleteArmed ? GodhomeLocale.T("CHAL_DELETE_CONFIRM") : GodhomeLocale.T("CHAL_DELETE"), _challengeDeleteArmed ? WarningAmber : VanillaWhite);
            SetFocusDescription(_chalDeleteBtn, GodhomeLocale.T("CHAL_DELETE_DESC"));

            if (_challengeDetailScreen.BackButton != null)
                SetButtonText(_challengeDetailScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);

            LayoutAndWireScreen(_challengeDetailScreen, _challengeDeleteArmed ? _chalDeleteBtn : null);
        }

        private static void BuildChallengeCreateButtons(NativeScreenHolder h)
        {
            for (int i = 0; i < Challenge.ChallengeArenaCatalog.AllArenas.Count; i++)
            {
                var arena = Challenge.ChallengeArenaCatalog.AllArenas[i];
                var captured = arena;
                var rowBtn = AddSettingRow(h, $"Btn_ChalArena_{arena.Id}", () =>
                {
                    var draft = new Challenge.CustomChallengeRoomData
                    {
                        Id = $"chal_{DateTime.UtcNow:yyyyMMdd_HHmmss}",
                        Name = captured.DisplayName + Challenge.ChallengeArenaEditor.GuideText(" Trial", " Sınavı", "试炼"),
                        Author = Challenge.ChallengeArenaEditor.GuideText("Player", "Oyuncu", "玩家"),
                        ArenaId = captured.Id,
                        ArenaSceneName = captured.SceneName,
                        Waves = new List<Challenge.ChallengeWaveData> { new Challenge.ChallengeWaveData() }
                    };
                    _challengeOpenedStandalone = false;
                    ClosePauseAndExecute(() => Challenge.ChallengeArenaEditor.Instance?.EnterEditor(draft));
                });
                SetSettingRow(rowBtn, arena.DisplayName, arena.SceneName, $"{arena.Subtitle}  ({arena.SceneName})", VanillaWhite, GodhomeGold);
            }
        }

        private static void RefreshChallengeCreateScreen()
        {
            if (_challengeCreateScreen == null) return;
            SetTitle(_challengeCreateScreen, GodhomeLocale.T("PM_TITLE_CHAL_CREATE"));
            SetSubtitle(_challengeCreateScreen, GodhomeLocale.T("CHAL_CREATE_NEW_DESC"));
            if (_challengeCreateScreen.BackButton != null)
                SetButtonText(_challengeCreateScreen.BackButton.gameObject, GodhomeLocale.T("PM_BTN_BACK"), VanillaWhite);
            LayoutAndWireScreen(_challengeCreateScreen);
        }

        // ==================== LAYOUT, NAVIGATION & HIERARCHY HELPERS ====================

        private static Transform FindCommonParent(List<Selectable> items, Transform fallback)
        {
            if (items == null || items.Count == 0) return fallback;
            if (items.Count == 1) return items[0].transform.parent ?? fallback;

            var chain = new List<Transform>();
            Transform t = items[0].transform.parent;
            while (t != null)
            {
                chain.Add(t);
                t = t.parent;
            }

            foreach (var candidate in chain)
            {
                bool allUnder = true;
                for (int i = 1; i < items.Count; i++)
                {
                    if (items[i] == null || !items[i].transform.IsChildOf(candidate))
                    {
                        allUnder = false;
                        break;
                    }
                }
                if (allUnder) return candidate;
            }
            return fallback;
        }

        private static Transform FindDirectChildOf(Transform descendant, Transform ancestor)
        {
            if (descendant == null || ancestor == null) return null;
            Transform cur = descendant;
            while (cur != null && cur.parent != ancestor)
            {
                cur = cur.parent;
            }
            return cur != null && cur.parent == ancestor ? cur : null;
        }

        private static void PositionInsertedRowIfManualLayout(Transform container, Transform afterRow, Transform insertedRow)
        {
            if (container == null || afterRow == null || insertedRow == null) return;
            var lg = container.GetComponent<LayoutGroup>();
            if (lg != null && lg.enabled)
            {
                if (container is RectTransform crt) LayoutRebuilder.ForceRebuildLayoutImmediate(crt);
                return;
            }

            if (!(afterRow is RectTransform afterRt) || !(insertedRow is RectTransform insRt)) return;

            var rows = new List<RectTransform>();
            for (int i = 0; i < container.childCount; i++)
            {
                var ch = container.GetChild(i);
                if (ch == null || ch == insertedRow || !ch.gameObject.activeSelf) continue;
                if (ch.GetComponentInChildren<Selectable>(true) == null) continue;
                if (ch is RectTransform r) rows.Add(r);
            }

            float stepY = -68f;
            if (rows.Count >= 2)
            {
                float dy = rows[1].anchoredPosition.y - rows[0].anchoredPosition.y;
                if (Mathf.Abs(dy) >= 24f && Mathf.Abs(dy) <= 160f) stepY = dy;
            }

            int afterIdx = rows.IndexOf(afterRt);
            insRt.anchorMin = afterRt.anchorMin;
            insRt.anchorMax = afterRt.anchorMax;
            insRt.pivot = afterRt.pivot;
            insRt.sizeDelta = afterRt.sizeDelta;
            insRt.anchoredPosition = afterRt.anchoredPosition + new Vector2(0f, stepY);

            if (afterIdx >= 0)
            {
                for (int i = afterIdx + 1; i < rows.Count; i++)
                {
                    rows[i].anchoredPosition += new Vector2(0f, stepY);
                }
            }
        }

        private static void LayoutAndWireScreen(NativeScreenHolder h, Selectable preferredFocus = null)
        {
            if (h == null) return;

            // 1. Pinned Top buttons (e.g. Hall of Gods Category & Difficulty)
            var activePinned = new List<MenuButton>();
            foreach (var btn in h.PinnedButtons)
            {
                if (btn != null && btn.gameObject.activeSelf) activePinned.Add(btn);
            }
            for (int i = 0; i < activePinned.Count; i++)
            {
                var btn = activePinned[i];
                if (btn.transform is RectTransform rt)
                {
                    rt.localScale = Vector3.one;
                    rt.anchorMin = new Vector2(0.5f, 1f);
                    rt.anchorMax = new Vector2(0.5f, 1f);
                    rt.pivot = new Vector2(0.5f, 1f);
                    rt.anchoredPosition = new Vector2(0f, -(2f + i * 62f));
                    rt.sizeDelta = new Vector2(1040f, 56f);
                }
                if (btn.transform.Find("SettingLabel") == null)
                    ApplyStandardButtonFont(btn, 30f);
            }

            // 2. Dynamic buttons (either ScrollRect top-down list OR centered static stack)
            var activeDynamic = new List<MenuButton>();
            foreach (var btn in h.DynamicButtons)
            {
                if (btn != null && btn.gameObject.activeSelf) activeDynamic.Add(btn);
            }

            int dynCount = activeDynamic.Count;
            if (h.UseScrollList && h.ScrollContent != null)
            {
                float step = h.RowHeight + h.RowSpacing;
                float topPad = 14f;
                float bottomPad = 24f;
                float yCursor = topPad;

                for (int i = 0; i < dynCount; i++)
                {
                    var btn = activeDynamic[i];
                    if (btn.transform is RectTransform rt)
                    {
                        rt.localScale = Vector3.one;
                        rt.anchorMin = new Vector2(0.5f, 1f);
                        rt.anchorMax = new Vector2(0.5f, 1f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.sizeDelta = new Vector2(h.RowWidth, h.RowHeight);
                        rt.anchoredPosition = new Vector2(0f, -(yCursor + h.RowHeight * 0.5f));
                    }
                    // Only scale stock single-label buttons (leave custom multi-label Hall/Binding/Setting rows intact!)
                    if (h.RowFontSize > 0f && btn.transform.Find("BossNameText") == null && btn.transform.Find("BindingLabel") == null && btn.transform.Find("SettingLabel") == null)
                    {
                        ApplyStandardButtonFont(btn, h.RowFontSize);
                    }
                    yCursor += step;
                }

                float totalH = Mathf.Max(yCursor + bottomPad, 120f);
                h.ScrollContent.sizeDelta = new Vector2(h.RowWidth + 40f, totalH);
            }
            else if (dynCount > 0)
            {
                float step = h.RowHeight + h.RowSpacing;
                float totalSpan = (dynCount - 1) * step;
                float topY = totalSpan * 0.5f;

                for (int i = 0; i < dynCount; i++)
                {
                    var btn = activeDynamic[i];
                    if (btn.transform is RectTransform rt)
                    {
                        rt.localScale = Vector3.one;
                        rt.anchorMin = new Vector2(0.5f, 0.5f);
                        rt.anchorMax = new Vector2(0.5f, 0.5f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.sizeDelta = new Vector2(h.RowWidth, h.RowHeight);
                        rt.anchoredPosition = new Vector2(0f, topY - i * step);
                    }
                    if (h.RowFontSize > 0f && btn.transform.Find("BindingLabel") == null)
                    {
                        ApplyStandardButtonFont(btn, h.RowFontSize);
                    }
                }
            }

            // 3. Explicit vertical navigation linking Pinned -> Dynamic -> Back (skipping dimmed/locked rows!)
            var active = new List<Selectable>(activePinned.Count + activeDynamic.Count + 1);
            foreach (var btn in activePinned)
            {
                if (btn.interactable) active.Add(btn);
            }
            foreach (var btn in activeDynamic)
            {
                if (btn.interactable) active.Add(btn);
            }
            if (h.BackButton != null && h.BackButton.gameObject.activeSelf && h.BackButton.interactable)
                active.Add(h.BackButton);

            for (int i = 0; i < active.Count; i++)
            {
                var nav = active[i].navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = active[(i - 1 + active.Count) % active.Count];
                nav.selectOnDown = active[(i + 1) % active.Count];
                nav.selectOnLeft = null;
                nav.selectOnRight = null;
                active[i].navigation = nav;
            }

            Selectable defaultSel = (preferredFocus != null && active.Contains(preferredFocus))
                ? preferredFocus
                : (active.Count > 0 ? active[0] : null);

            if (h.Screen != null)
            {
                try { MenuScreenDefaultHighlightField?.SetValue(h.Screen, defaultSel); } catch { }
            }

            if (h.ButtonList != null && MenuButtonListEntriesField != null && EntryType != null && EntrySelectableField != null)
            {
                try
                {
                    var arr = Array.CreateInstance(EntryType, active.Count);
                    for (int i = 0; i < active.Count; i++)
                    {
                        object entry = Activator.CreateInstance(EntryType);
                        EntrySelectableField.SetValue(entry, active[i]);
                        arr.SetValue(entry, i);
                    }
                    MenuButtonListEntriesField.SetValue(h.ButtonList, arr);
                    MenuButtonListLastSelectedField?.SetValue(h.ButtonList, defaultSel as MenuSelectable);
                    if (h.Root != null && h.Root.activeInHierarchy)
                        h.ButtonList.SetupActive();
                }
                catch { }
            }
        }

        private static void ApplyStandardButtonFont(MenuButton btn, float fontSize)
        {
            if (btn == null) return;
            foreach (var tmp in btn.GetComponentsInChildren<TMP_Text>(true))
            {
                if (tmp != null && tmp.gameObject.activeSelf)
                {
                    tmp.fontSize = fontSize;
                    tmp.textWrappingMode = TextWrappingModes.NoWrap;
                    tmp.overflowMode = TextOverflowModes.Overflow;
                }
            }
            foreach (var ut in btn.GetComponentsInChildren<Text>(true))
            {
                if (ut != null && ut.gameObject.activeSelf)
                {
                    ut.fontSize = Mathf.RoundToInt(fontSize);
                    ut.horizontalOverflow = HorizontalWrapMode.Overflow;
                    ut.verticalOverflow = VerticalWrapMode.Overflow;
                }
            }
        }

        private static Selectable FindFirstActiveButton(NativeScreenHolder h)
        {
            if (h == null) return null;
            foreach (var btn in h.PinnedButtons)
            {
                if (btn != null && btn.gameObject.activeSelf && btn.interactable)
                    return btn;
            }
            foreach (var btn in h.DynamicButtons)
            {
                if (btn != null && btn.gameObject.activeSelf && btn.interactable)
                    return btn;
            }
            if (h.BackButton != null && h.BackButton.gameObject.activeSelf && h.BackButton.interactable)
                return h.BackButton;
            return null;
        }

        private static void SelectFirstActiveButton(NativeScreenHolder h)
        {
            if (h == null || EventSystem.current == null) return;
            foreach (var btn in h.PinnedButtons)
            {
                if (btn != null && btn.gameObject.activeInHierarchy && btn.interactable)
                {
                    EventSystem.current.SetSelectedGameObject(btn.gameObject);
                    return;
                }
            }
            foreach (var btn in h.DynamicButtons)
            {
                if (btn != null && btn.gameObject.activeInHierarchy && btn.interactable)
                {
                    EventSystem.current.SetSelectedGameObject(btn.gameObject);
                    return;
                }
            }
            if (h.BackButton != null && h.BackButton.gameObject.activeInHierarchy && h.BackButton.interactable)
            {
                EventSystem.current.SetSelectedGameObject(h.BackButton.gameObject);
            }
        }

        private static void InsertIntoMenuButtonList(MenuButtonList mbl, Selectable afterTarget, Selectable toInsert)
        {
            if (mbl == null || toInsert == null || MenuButtonListEntriesField == null || EntryType == null || EntrySelectableField == null)
                return;
            try
            {
                var existing = MenuButtonListEntriesField.GetValue(mbl) as Array;
                if (existing == null) return;

                for (int i = 0; i < existing.Length; i++)
                {
                    if (EntrySelectableField.GetValue(existing.GetValue(i)) as Selectable == toInsert)
                        return;
                }

                int insertIdx = existing.Length;
                for (int i = 0; i < existing.Length; i++)
                {
                    if (EntrySelectableField.GetValue(existing.GetValue(i)) as Selectable == afterTarget)
                    {
                        insertIdx = i + 1;
                        break;
                    }
                }

                var nextArr = Array.CreateInstance(EntryType, existing.Length + 1);
                int dst = 0;
                for (int i = 0; i <= existing.Length; i++)
                {
                    if (i == insertIdx)
                    {
                        object newEntry = Activator.CreateInstance(EntryType);
                        EntrySelectableField.SetValue(newEntry, toInsert);
                        nextArr.SetValue(newEntry, dst++);
                    }
                    if (i < existing.Length)
                    {
                        nextArr.SetValue(existing.GetValue(i), dst++);
                    }
                }
                MenuButtonListEntriesField.SetValue(mbl, nextArr);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"InsertIntoMenuButtonList warning: {ex.Message}");
            }
        }

        private static void RemoveFromMenuButtonList(MenuButtonList mbl, Selectable toRemove)
        {
            if (mbl == null || toRemove == null || MenuButtonListEntriesField == null || EntryType == null || EntrySelectableField == null)
                return;
            try
            {
                var existing = MenuButtonListEntriesField.GetValue(mbl) as Array;
                if (existing == null) return;

                int keepCount = 0;
                for (int i = 0; i < existing.Length; i++)
                {
                    if (EntrySelectableField.GetValue(existing.GetValue(i)) as Selectable != toRemove)
                        keepCount++;
                }
                if (keepCount == existing.Length) return;

                var nextArr = Array.CreateInstance(EntryType, keepCount);
                int dst = 0;
                for (int i = 0; i < existing.Length; i++)
                {
                    object item = existing.GetValue(i);
                    if (EntrySelectableField.GetValue(item) as Selectable != toRemove)
                    {
                        nextArr.SetValue(item, dst++);
                    }
                }
                MenuButtonListEntriesField.SetValue(mbl, nextArr);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"RemoveFromMenuButtonList warning: {ex.Message}");
            }
        }

        private static Image EnsureRaycastableGraphic(GameObject go, bool makeChildrenNonRaycast)
        {
            if (go == null) return null;
            if (makeChildrenNonRaycast)
            {
                foreach (var childG in go.GetComponentsInChildren<Graphic>(true))
                {
                    if (childG != null && childG.gameObject != go)
                    {
                        childG.raycastTarget = false;
                    }
                }
            }

            var img = go.GetComponent<Image>();
            if (img == null)
            {
                var existing = go.GetComponent<Graphic>();
                if (existing == null)
                {
                    img = go.AddComponent<Image>();
                    img.color = new Color(0f, 0f, 0f, 0f);
                    img.raycastTarget = true;
                }
                else
                {
                    existing.raycastTarget = true;
                }
            }
            else
            {
                img.raycastTarget = true;
            }
            return img;
        }

        private static void EnsureHoverBridge(GameObject go, ScrollRect scroll, Image rowBg, Color normalBg, Color hoverBg)
        {
            if (go == null) return;
            var bridge = go.GetComponent<PointerHoverAndScrollBridge>() ?? go.AddComponent<PointerHoverAndScrollBridge>();
            bridge.ParentScroll = scroll;
            bridge.RowBgImage = rowBg;
            bridge.NormalBg = normalBg;
            bridge.HoverBg = hoverBg;
        }

        private static void RescueAndAnchorRowCursors(MenuButton btn, float edgeInset = 24f, float yOffset = 0f)
        {
            if (btn == null) return;

            static void DisableChildRaycasts(Transform root)
            {
                if (root == null) return;
                foreach (var g in root.GetComponentsInChildren<Graphic>(true))
                {
                    if (g != null) g.raycastTarget = false;
                }
            }

            if (btn.leftCursor != null)
            {
                var lc = btn.leftCursor.transform;
                if (lc.parent != btn.transform)
                    lc.SetParent(btn.transform, false);
                lc.gameObject.SetActive(true);
                SetLayerRecursive(lc.gameObject, UiLayer);
                DisableChildRaycasts(lc);
                if (lc is RectTransform lrt)
                {
                    lrt.anchorMin = new Vector2(0f, 0.5f);
                    lrt.anchorMax = new Vector2(0f, 0.5f);
                    lrt.pivot = new Vector2(0.5f, 0.5f);
                    lrt.anchoredPosition = new Vector2(edgeInset, yOffset);
                }
            }

            if (btn.rightCursor != null)
            {
                var rc = btn.rightCursor.transform;
                if (rc.parent != btn.transform)
                    rc.SetParent(btn.transform, false);
                rc.gameObject.SetActive(true);
                SetLayerRecursive(rc.gameObject, UiLayer);
                DisableChildRaycasts(rc);
                if (rc is RectTransform rrt)
                {
                    rrt.anchorMin = new Vector2(1f, 0.5f);
                    rrt.anchorMax = new Vector2(1f, 0.5f);
                    rrt.pivot = new Vector2(0.5f, 0.5f);
                    rrt.anchoredPosition = new Vector2(-edgeInset, yOffset);
                }
            }

            var flashAnim = MenuButtonFlashEffectField?.GetValue(btn) as Animator;
            foreach (var fx in new[] { btn.selectHighlight, flashAnim })
            {
                if (fx == null) continue;
                var fxt = fx.transform;
                if (fxt == btn.transform) continue;
                if (fxt.parent != btn.transform)
                {
                    fxt.SetParent(btn.transform, false);
                    fxt.gameObject.SetActive(true);
                    SetLayerRecursive(fxt.gameObject, UiLayer);
                    DisableChildRaycasts(fxt);
                    if (fxt is RectTransform frt)
                    {
                        frt.anchorMin = new Vector2(0.5f, 0.5f);
                        frt.anchorMax = new Vector2(0.5f, 0.5f);
                        frt.pivot = new Vector2(0.5f, 0.5f);
                        frt.anchoredPosition = Vector2.zero;
                    }
                }
            }
        }

        private static void DeactivateTemplateLabels(MenuButton btn)
        {
            if (btn == null) return;
            Transform lc = btn.leftCursor != null ? btn.leftCursor.transform : null;
            Transform rc = btn.rightCursor != null ? btn.rightCursor.transform : null;
            Transform sh = btn.selectHighlight != null ? btn.selectHighlight.transform : null;

            bool IsProtected(Transform t)
            {
                if (t == null || t == btn.transform) return true;
                if (lc != null && lc.IsChildOf(t)) return true;
                if (rc != null && rc.IsChildOf(t)) return true;
                if (sh != null && sh.IsChildOf(t)) return true;
                return false;
            }

            foreach (var t in btn.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t != null && !IsProtected(t.transform))
                    t.gameObject.SetActive(false);
            }
            foreach (var t in btn.GetComponentsInChildren<Text>(true))
            {
                if (t != null && !IsProtected(t.transform))
                    t.gameObject.SetActive(false);
            }
        }

        private static void SetTitle(NativeScreenHolder h, string text)
        {
            if (h.TitleTmp != null) h.TitleTmp.text = text;
            if (h.TitleUi != null) h.TitleUi.text = text;
        }

        private static void SetSubtitle(NativeScreenHolder h, string text)
        {
            if (h.SubtitleTmp != null) h.SubtitleTmp.text = text;
            if (h.SubtitleUi != null) h.SubtitleUi.text = text;
        }

        private static void SetButtonText(GameObject go, string text, Color color)
        {
            if (go == null) return;
            var tmps = go.GetComponentsInChildren<TMP_Text>(true);
            if (tmps != null && tmps.Length > 0)
            {
                tmps[0].text = text;
                tmps[0].color = color;
                return;
            }
            var uts = go.GetComponentsInChildren<Text>(true);
            if (uts != null && uts.Length > 0)
            {
                uts[0].text = text;
                uts[0].color = color;
            }
        }

        private static void StripLocalizationComponents(GameObject go)
        {
            if (go == null) return;
            foreach (var comp in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (comp == null) continue;
                string tn = comp.GetType().Name;
                if (tn.Contains("AutoLocalize") || tn.Contains("SetTextMeshProGameText") || tn.Contains("Localize"))
                {
                    comp.enabled = false;
                }
            }
        }

        private static void StripEventTriggers(GameObject go)
        {
            if (go == null) return;
            foreach (var et in go.GetComponentsInChildren<EventTrigger>(true))
            {
                if (et != null && et.triggers != null)
                {
                    et.triggers.Clear();
                }
            }
        }
    }
}
