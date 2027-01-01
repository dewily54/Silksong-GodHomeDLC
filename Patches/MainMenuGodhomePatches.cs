// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SilkSongGodHome.UI;
using TeamCherry.NestedFadeGroup;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.Audio;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SilkSongGodHome.Patches
{
    /// <summary>
    /// Enhances Silksong's Main Menu with:
    /// 1. Native selectable "GODHOME" Menu Style (added to Extras -> Menu Styles, auto-applied ONCE
    ///    on first mod launch so players can freely change their menu theme afterward!)
    /// 2. Official-style multi-layered golden Godhome particles (volumetric sunbeams, floating dream
    ///    orbs, sparkling dust motes, and foreground golden embers)
    /// 3. Intense radiant golden glow & sparkles over the Main Menu Title logo ONLY while GODHOME theme is selected
    /// 4. Mini glowing yellow/golden Godhome Sun badge placed in the bottom-left beside DLC symbols
    /// </summary>
    [HarmonyPatch]
    public static class MainMenuGodhomePatches
    {
        private static int _godhomeStyleIndex = -1;
        private static Sprite _titleGlowSprite;
        private static Sprite _softOrbSprite;
        private static Sprite _brightStarOrbSprite;
        private static Sprite _beamSprite;

        private static MusicCue _godhomeMenuCue;
        private static MusicCue _godhomeMenuCueResolved;
        private static MusicCue _originalTitleCue;
        private static bool _loadingMenuCue;
        private static bool _applyingMenuCue;
        private static int _menuMusicSyncSerial;
        private static readonly FieldInfo AmMusicMixerField = AccessTools.Field(typeof(AudioManager), "musicMixer");
        private static readonly FieldInfo AmMusicSourcesField = AccessTools.Field(typeof(AudioManager), "musicSources");
        private static readonly FieldInfo CsmMusicCueField = AccessTools.Field(typeof(CustomSceneManager), "musicCue");

        private static bool IsGodhomeMenuCue(MusicCue cue)
        {
            if (cue == null || _godhomeMenuCue == null) return false;
            if (ReferenceEquals(cue, _godhomeMenuCue)) return true;
            if (_godhomeMenuCueResolved != null && ReferenceEquals(cue, _godhomeMenuCueResolved)) return true;
            try
            {
                var resolved = _godhomeMenuCue.ResolveAlternatives();
                if (resolved != null)
                {
                    _godhomeMenuCueResolved = resolved;
                    if (ReferenceEquals(cue, resolved)) return true;
                }
            }
            catch { }
            return !string.IsNullOrEmpty(_godhomeMenuCue.name) &&
                   string.Equals(cue.name, _godhomeMenuCue.name, StringComparison.OrdinalIgnoreCase);
        }

        private static MusicCue ResolveOriginalTitleCue()
        {
            if (_originalTitleCue != null && !IsGodhomeMenuCue(_originalTitleCue))
                return _originalTitleCue;

            try
            {
                var csm = UnityEngine.Object.FindFirstObjectByType<CustomSceneManager>();
                if (csm != null && CsmMusicCueField?.GetValue(csm) is MusicCue csmCue && csmCue != null && !IsGodhomeMenuCue(csmCue) && HasLoadedAudioClip(csmCue))
                {
                    _originalTitleCue = csmCue;
                    return csmCue;
                }
            }
            catch { }

            try
            {
                var cues = Resources.FindObjectsOfTypeAll<MusicCue>();
                foreach (var c in cues)
                {
                    if (c != null && !IsGodhomeMenuCue(c) &&
                        string.Equals(c.name, "Title", StringComparison.OrdinalIgnoreCase) &&
                        HasLoadedAudioClip(c))
                    {
                        _originalTitleCue = c;
                        return c;
                    }
                }
                foreach (var c in cues)
                {
                    if (c != null && !IsGodhomeMenuCue(c) &&
                        c.name != null && c.name.IndexOf("Title", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        HasLoadedAudioClip(c))
                    {
                        _originalTitleCue = c;
                        return c;
                    }
                }
            }
            catch { }

            return null;
        }

        public static string CurrentMainMenuMusicMode
        {
            get
            {
                string raw = (GodhomePlugin.MainMenuMusicMode?.Value ?? "Auto").Trim();
                if (string.Equals(raw, "Godhome", StringComparison.OrdinalIgnoreCase))
                    return "Godhome";
                if (string.Equals(raw, "Original", StringComparison.OrdinalIgnoreCase))
                    return "Original";
                return "Auto";
            }
        }

        public static bool ShouldUseGodhomeMainMenuMusic()
        {
            return CurrentMainMenuMusicMode switch
            {
                "Original" => false,
                "Godhome" => true,
                _ => IsGodhomeMenuStyleActive
            };
        }

        public static string StepMainMenuMusicMode(int delta)
        {
            string[] modes = { "Auto", "Godhome", "Original" };
            int idx = Array.FindIndex(modes, m => string.Equals(m, CurrentMainMenuMusicMode, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            idx = ((idx + delta) % modes.Length + modes.Length) % modes.Length;
            string next = modes[idx];
            if (GodhomePlugin.MainMenuMusicMode != null)
            {
                GodhomePlugin.MainMenuMusicMode.Value = next;
                GodhomePlugin.Instance?.Config.Save();
            }
            TriggerMenuMusicSync();
            return next;
        }

        private static string GetPreferredMenuCueName()
        {
            string preferred = GodhomePlugin.GodhomeMainMenuMusicCue?.Value?.Trim();
            if (string.IsNullOrEmpty(preferred)) return "CitadelHalls";
            if (CurrentMainMenuMusicMode == "Godhome" && string.Equals(preferred, "Title", StringComparison.OrdinalIgnoreCase))
                return "CitadelHalls";
            return preferred;
        }

        private static bool IsAnyMusicSourcePlaying(AudioManager am)
        {
            if (am == null) return false;
            if (AmMusicSourcesField?.GetValue(am) is AudioSource[] sources)
            {
                for (int i = 0; i < sources.Length; i++)
                {
                    var src = sources[i];
                    if (src != null && src.isPlaying && src.clip != null)
                        return true;
                }
            }
            return false;
        }

        private static void ApplyMenuCueClean(AudioManager am, MusicCue cue)
        {
            if (am == null || cue == null) return;
            _applyingMenuCue = true;
            try
            {
                MusicCue resolved = cue;
                try { resolved = cue.ResolveAlternatives() ?? cue; } catch { }
                if (ReferenceEquals(am.CurrentMusicCue, resolved) && !IsAnyMusicSourcePlaying(am))
                {
                    am.StopAndClearMusic();
                }
                am.ApplyMusicCue(cue, 0f, 0f, applySnapshot: true);
                var mixer = AmMusicMixerField?.GetValue(am) as AudioMixer;
                var normal = mixer != null ? mixer.FindSnapshot("Normal") : null;
                if (normal != null)
                {
                    am.ApplyMusicSnapshot(normal, 0.25f, 0f);
                }
                Audio.GodhomeBossMusic.SyncSilksongMusicSliderAndBalance(am, isSwapTrack: false);
            }
            finally
            {
                _applyingMenuCue = false;
            }
        }

        private static void PreloadMenuCueIfNeeded()
        {
            if (_godhomeMenuCue != null || _loadingMenuCue || CurrentMainMenuMusicMode == "Original")
                return;
            var host = GodhomePlugin.Instance;
            if (host == null) return;
            host.StartCoroutine(PreloadMenuCueRoutine());
        }

        private static IEnumerator PreloadMenuCueRoutine()
        {
            if (_godhomeMenuCue != null || _loadingMenuCue) yield break;
            _loadingMenuCue = true;
            try
            {
                yield return LoadOriginalSilksongMenuCueRoutine(GetPreferredMenuCueName());
            }
            finally
            {
                _loadingMenuCue = false;
            }
            TriggerMenuMusicSync();
        }

        public static bool IsGodhomeMenuStyleActive
        {
            get
            {
                var ms = MenuStyles.Instance;
                if (ms == null || _godhomeStyleIndex < 0) return false;
                return ms.CurrentStyle == _godhomeStyleIndex;
            }
        }

        /// <summary>
        /// Inject our custom "GODHOME" MenuStyle into MenuStyles.Styles before Start() loads the saved style.
        /// </summary>
        [HarmonyPatch(typeof(MenuStyles), "Awake")]
        [HarmonyPostfix]
        public static void MenuStyles_Awake_Postfix(MenuStyles __instance)
        {
            if (__instance == null || __instance.Styles == null) return;

            // ONLY inject our custom GODHOME theme into the actual Main Menu scene (Menu_Title)!
            // Menu_Credits also has a MenuStyles component; injecting a backdrop there blocks Credits from scrolling!
            if (!string.Equals(__instance.gameObject.scene.name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                for (int i = 0; i < __instance.Styles.Length; i++)
                {
                    if (__instance.Styles[i] != null &&
                        (string.Equals(__instance.Styles[i].DisplayName, "MENU_STYLE_GODHOME", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(__instance.Styles[i].DisplayName, "GODHOME", StringComparison.OrdinalIgnoreCase)))
                    {
                        _godhomeStyleIndex = i;
                        PreloadMenuCueIfNeeded();
                        return;
                    }
                }

                Sprite bgSprite = GodhomeArt.MenuBgGodhomeSprite;
                if (bgSprite == null)
                {
                    GodhomePlugin.Log.LogWarning("Godhome Main Menu background sprite could not be loaded.");
                    return;
                }

                // Anchor directly to the same layer, sortingLayerID, and Z-range as Silksong's LogoTitle / Style 0
                // so the Menu Camera ALWAYS renders it bright and unobstructed!
                Transform styleParent = __instance.transform;
                int targetLayer = 0;
                int sortingLayerId = 0;
                float bgZ = 5f;
                int baseOrder = -10;
                GameObject templateStyleObj = null;

                var titleSr = UIManager.instance != null ? UIManager.instance.gameTitle : null;
                if (titleSr != null)
                {
                    targetLayer = titleSr.gameObject.layer;
                    sortingLayerId = titleSr.sortingLayerID;
                    bgZ = titleSr.transform.position.z + 4.0f;
                    baseOrder = titleSr.sortingOrder - 25;
                }

                if (__instance.Styles.Length > 0 && __instance.Styles[0] != null && __instance.Styles[0].StyleObject != null)
                {
                    templateStyleObj = __instance.Styles[0].StyleObject;
                    if (templateStyleObj.transform.parent != null)
                        styleParent = templateStyleObj.transform.parent;

                    if (titleSr == null)
                    {
                        var sampleSr = templateStyleObj.GetComponentInChildren<SpriteRenderer>(true);
                        if (sampleSr != null)
                        {
                            targetLayer = sampleSr.gameObject.layer;
                            sortingLayerId = sampleSr.sortingLayerID;
                            bgZ = sampleSr.transform.position.z;
                            baseOrder = sampleSr.sortingOrder;
                        }
                    }
                }

                var godhomeRoot = new GameObject("MenuStyle_Godhome");
                godhomeRoot.transform.SetParent(styleParent, false);
                godhomeRoot.transform.localPosition = Vector3.zero;
                godhomeRoot.layer = targetLayer;
                godhomeRoot.SetActive(false);

                // Camera-centered anchor for background particles so they always align with the Menu Camera
                var bgParticlesAnchor = new GameObject("Godhome_Particles_Anchor");
                bgParticlesAnchor.transform.SetParent(godhomeRoot.transform, false);
                bgParticlesAnchor.layer = targetLayer;

                // Dedicated Foreground child with NestedFadeGroup (matches Silksong's native MenuStyle prefab structure:
                // stays active with godhomeRoot and smoothly fades out in submenus via MenuStyles.SetInSubMenu!)
                var godhomeFg = new GameObject("MenuStyle_Godhome_Foreground");
                godhomeFg.transform.SetParent(godhomeRoot.transform, false);
                godhomeFg.transform.localPosition = Vector3.zero;
                godhomeFg.layer = targetLayer;
                var fgFadeGroup = godhomeFg.AddComponent<NestedFadeGroup>();

                // Unlit Sprites/Default material guarantees full bright golden colors regardless of 2D scene lights!
                Shader unlitShader = Shader.Find("Sprites/Default");
                Material unlitMat = unlitShader != null ? new Material(unlitShader) : null;

                // 1. Full-viewport Godhome artwork backdrop — balanced uniform warm-gold brightness (no dark spot behind text!)
                var bgObj = new GameObject("Godhome_Menu_Backdrop");
                bgObj.transform.SetParent(godhomeRoot.transform, false);
                bgObj.layer = targetLayer;
                var bgSr = bgObj.AddComponent<SpriteRenderer>();
                bgSr.sprite = bgSprite;
                if (unlitMat != null) bgSr.material = unlitMat;
                bgSr.sortingLayerID = sortingLayerId;
                bgSr.sortingOrder = baseOrder;
                bgSr.color = new Color(0.74f, 0.69f, 0.60f, 1f);

                EnsureParticleSprites();

                var fitter = bgObj.AddComponent<GodhomeMenuBgFitter>();
                fitter.TargetZ = bgZ;
                fitter.TargetLayer = targetLayer;
                fitter.BgParticlesAnchor = bgParticlesAnchor.transform;
                fitter.FgParticlesAnchor = godhomeFg.transform;

                // 2. Super-bright, large Godhome menu particles (viewport-scaled via anchor):
                //    - Soft golden sunbeams
                //    - Non-falling floating/drifting luminous motes
                //    - Falling large radiant orbs that shrink & vanish in the lower screen
                //    - Falling radiant orbs that travel all the way past the bottom of the screen
                //    - Large glowing foreground bokeh falling softly (auto-fades in submenus)
                CreateMenuLightBeams(bgParticlesAnchor.transform, targetLayer, sortingLayerId, 0.35f, baseOrder + 4);
                CreateMenuFloatingDrifters(bgParticlesAnchor.transform, targetLayer, sortingLayerId, 0.05f, baseOrder + 6);
                CreateMenuFallingFadeOrbs(bgParticlesAnchor.transform, targetLayer, sortingLayerId, -0.15f, baseOrder + 8);
                CreateMenuFallingFullOrbs(bgParticlesAnchor.transform, targetLayer, sortingLayerId, -0.35f, baseOrder + 10);
                CreateMenuForegroundEmbers(godhomeFg.transform, targetLayer, sortingLayerId, 0.0f, baseOrder + 12);

                // 3. Do NOT copy Style 0's Title music AudioSources onto MenuStyle_Godhome!
                //    GODHOME plays Silksong's original sacred choral theme (CitadelHalls) cleanly via AudioManager.

                // Guaranteed non-null CameraColorCorrection!
                // MenuStyles.SwitchStyle dereferences newStyle.CameraColorCorrection.Saturation WITHOUT a null check;
                // leaving it null threw NullReferenceException at [0x00135] and froze BlackSolid opaque black!
                var godhomeCurves = new MenuStyles.MenuStyle.CameraCurves
                {
                    Saturation = 1.04f,
                    RedChannel = AnimationCurve.Linear(0f, 0f, 1f, 1f),
                    GreenChannel = AnimationCurve.Linear(0f, 0f, 1f, 1f),
                    BlueChannel = AnimationCurve.Linear(0f, 0f, 1f, 1f)
                };

                var templateStyle = __instance.Styles.Length > 0 ? __instance.Styles[0] : null;
                var godhomeStyle = new MenuStyles.MenuStyle
                {
                    Enabled = true,
                    DisplayName = "MENU_STYLE_GODHOME",
                    StyleObject = godhomeRoot,
                    Foreground = fgFadeGroup,
                    CameraColorCorrection = godhomeCurves,
                    AmbientColor = new Color(0.98f, 0.94f, 0.82f, 1f),
                    AmbientIntensity = 0.94f,
                    BlurPlaneVibranceOffset = templateStyle != null ? templateStyle.BlurPlaneVibranceOffset : 0f,
                    UnlockKey = ""
                };
                godhomeStyle.SetInitialAudioVolumes(godhomeRoot.GetComponentsInChildren<AudioSource>(true));

                var expanded = new MenuStyles.MenuStyle[__instance.Styles.Length + 1];
                Array.Copy(__instance.Styles, expanded, __instance.Styles.Length);
                _godhomeStyleIndex = __instance.Styles.Length;
                expanded[_godhomeStyleIndex] = godhomeStyle;
                __instance.Styles = expanded;

                GodhomePlugin.Log.LogInfo(
                    $"[Godhome] Registered 'GODHOME' Main Menu Style at index {_godhomeStyleIndex} (layer={targetLayer}, z={bgZ:F1}, order={baseOrder}).");
                PreloadMenuCueIfNeeded();
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogError($"Failed to register Godhome Main Menu Style: {ex}");
            }
        }

        /// <summary>
        /// On the VERY FIRST launch with the mod installed, switch the Main Menu background to "GODHOME".
        /// Afterward, respect whatever style the player chooses in Extras -> Menu Styles!
        /// Also attach the conditional golden title glow and bottom-left mini golden sun badge.
        /// </summary>
        [HarmonyPatch(typeof(MenuStyles), "Start")]
        [HarmonyPostfix]
        public static void MenuStyles_Start_Postfix(MenuStyles __instance)
        {
            if (__instance == null) return;
            if (!string.Equals(__instance.gameObject.scene.name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                if (!GodhomePlugin.HasAppliedDefaultMenuTheme.Value &&
                    _godhomeStyleIndex >= 0 &&
                    __instance.Styles != null &&
                    _godhomeStyleIndex < __instance.Styles.Length)
                {
                    __instance.SetStyle(_godhomeStyleIndex, fade: false, save: true);
                    GodhomePlugin.HasAppliedDefaultMenuTheme.Value = true;
                    GodhomePlugin.Instance?.Config.Save();
                    GodhomePlugin.Log.LogInfo("[Godhome] Applied 'GODHOME' Main Menu theme for first launch (changeable anytime in Extras -> Menu Styles).");
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"MenuStyles first-launch apply warning: {ex.Message}");
            }

            ApplyMainMenuTitleGlowAndDlcSun();
            TriggerMenuMusicSync();
        }

        [HarmonyPatch(typeof(MenuStyles), nameof(MenuStyles.SetStyle))]
        [HarmonyPostfix]
        public static void MenuStyles_SetStyle_Postfix(MenuStyles __instance)
        {
            if (__instance == null) return;
            if (!string.Equals(__instance.gameObject.scene.name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                return;
            TriggerMenuMusicSync();
        }

        [HarmonyPatch(typeof(MenuStyles), "LoadRecentMenuStyle")]
        [HarmonyPostfix]
        public static void MenuStyles_LoadRecentMenuStyle_Postfix(MenuStyles __instance)
        {
            if (__instance == null) return;
            if (!string.Equals(__instance.gameObject.scene.name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                return;
            ApplyMainMenuTitleGlowAndDlcSun();
            TriggerMenuMusicSync();
        }

        [HarmonyPatch(typeof(MenuStyles), "SwitchStyle")]
        [HarmonyPostfix]
        public static void MenuStyles_SwitchStyle_Postfix(MenuStyles __instance)
        {
            if (__instance == null) return;
            if (!string.Equals(__instance.gameObject.scene.name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                return;
            ApplyMainMenuTitleGlowAndDlcSun();
            TriggerMenuMusicSync();
        }

        [HarmonyPatch(typeof(AudioManager), nameof(AudioManager.ApplyMusicCue))]
        [HarmonyPrefix]
        public static bool AudioManager_ApplyMusicCue_MenuTitle_Prefix(AudioManager __instance, ref MusicCue musicCue)
        {
            try
            {
                if (_applyingMenuCue || AudioManager.BlockAudioChange) return true;
                if (!string.Equals(SceneManager.GetActiveScene().name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (musicCue != null && !IsGodhomeMenuCue(musicCue) && HasLoadedAudioClip(musicCue))
                {
                    _originalTitleCue = musicCue;
                }

                if (!ShouldUseGodhomeMainMenuMusic())
                    return true;

                if (CurrentMainMenuMusicMode == "Auto" &&
                    string.Equals(GetPreferredMenuCueName(), "Title", StringComparison.OrdinalIgnoreCase))
                    return true;

                if (_godhomeMenuCue != null)
                {
                    if (IsGodhomeMenuCue(__instance.CurrentMusicCue) && IsAnyMusicSourcePlaying(__instance))
                    {
                        return false;
                    }
                    musicCue = _godhomeMenuCue;
                    TriggerMenuMusicSync();
                    return true;
                }

                // Godhome menu cue is still loading on boot — block original Title music from playing briefly
                TriggerMenuMusicSync();
                return false;
            }
            catch
            {
                return true;
            }
        }

        [HarmonyPatch(typeof(UIManager), nameof(UIManager.UIGoToMainMenu))]
        [HarmonyPostfix]
        public static void UIManager_UIGoToMainMenu_Postfix()
        {
            Core.GodhomeManager.Instance?.ResetSessionState();
            ApplyMainMenuTitleGlowAndDlcSun();
            TriggerMenuMusicSync();
        }

        private static void TriggerMenuMusicSync()
        {
            try
            {
                var host = GodhomePlugin.Instance;
                if (host != null)
                {
                    host.StartCoroutine(SyncGodhomeMenuMusicRoutine());
                }
            }
            catch { }
        }

        private static IEnumerator SyncGodhomeMenuMusicRoutine()
        {
            int serial = ++_menuMusicSyncSerial;

            // Wait briefly only until AudioManager is ready
            float waited = 0f;
            while (waited < 1.5f)
            {
                if (serial != _menuMusicSyncSerial) yield break;
                if (GameManager.instance?.AudioManager != null)
                    break;
                yield return new WaitForSecondsRealtime(0.05f);
                waited += 0.05f;
            }

            if (serial != _menuMusicSyncSerial) yield break;
            if (!string.Equals(SceneManager.GetActiveScene().name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                yield break;

            var am = GameManager.instance?.AudioManager;
            if (am == null) yield break;

            if (am.CurrentMusicCue != null && !IsGodhomeMenuCue(am.CurrentMusicCue) && HasLoadedAudioClip(am.CurrentMusicCue))
            {
                _originalTitleCue = am.CurrentMusicCue;
            }

            if (!ShouldUseGodhomeMainMenuMusic())
            {
                MusicCue restore = ResolveOriginalTitleCue();
                if (restore != null)
                {
                    MusicCue resolvedRestore = restore;
                    try { resolvedRestore = restore.ResolveAlternatives() ?? restore; } catch { }
                    if (!ReferenceEquals(am.CurrentMusicCue, resolvedRestore) || !IsAnyMusicSourcePlaying(am))
                    {
                        ApplyMenuCueClean(am, restore);
                        GodhomePlugin.Log.LogInfo($"[Godhome Menu] Restored original Silksong Title theme '{restore.name}' (Mode={CurrentMainMenuMusicMode}).");
                    }
                }
                yield break;
            }

            string preferred = GetPreferredMenuCueName();
            if (CurrentMainMenuMusicMode == "Auto" && string.Equals(preferred, "Title", StringComparison.OrdinalIgnoreCase))
                yield break;

            if (_godhomeMenuCue == null && !_loadingMenuCue)
            {
                _loadingMenuCue = true;
                try
                {
                    yield return LoadOriginalSilksongMenuCueRoutine(preferred);
                }
                finally
                {
                    _loadingMenuCue = false;
                }
            }
            else if (_loadingMenuCue)
            {
                float lw = 0f;
                while (_loadingMenuCue && lw < 4f)
                {
                    if (serial != _menuMusicSyncSerial) yield break;
                    yield return new WaitForSecondsRealtime(0.1f);
                    lw += 0.1f;
                }
            }

            if (serial != _menuMusicSyncSerial) yield break;
            if (!string.Equals(SceneManager.GetActiveScene().name, "Menu_Title", StringComparison.OrdinalIgnoreCase))
                yield break;
            if (!ShouldUseGodhomeMainMenuMusic() || _godhomeMenuCue == null)
                yield break;

            try { _godhomeMenuCueResolved = _godhomeMenuCue.ResolveAlternatives() ?? _godhomeMenuCue; } catch { _godhomeMenuCueResolved = _godhomeMenuCue; }

            am = GameManager.instance?.AudioManager;
            if (am == null) yield break;

            if (am.CurrentMusicCue != null && !IsGodhomeMenuCue(am.CurrentMusicCue) && HasLoadedAudioClip(am.CurrentMusicCue))
            {
                _originalTitleCue = am.CurrentMusicCue;
            }

            if (!IsGodhomeMenuCue(am.CurrentMusicCue) || !IsAnyMusicSourcePlaying(am))
            {
                ApplyMenuCueClean(am, _godhomeMenuCue);
                GodhomePlugin.Log.LogInfo($"[Godhome Menu] Playing original Silksong sacred choral theme '{_godhomeMenuCue.name}' on Main Menu (Mode={CurrentMainMenuMusicMode}).");
            }
        }

        private static readonly FieldInfo MenuCueChannelInfosField =
            AccessTools.Field(typeof(MusicCue), "channelInfos");
        private static readonly FieldInfo MenuChannelClipField =
            AccessTools.Field(typeof(MusicCue.MusicChannelInfo), "clip");

        private static bool HasLoadedAudioClip(MusicCue cue)
        {
            if (cue == null) return false;
            if (MenuCueChannelInfosField?.GetValue(cue) is MusicCue.MusicChannelInfo[] infos)
            {
                foreach (var info in infos)
                {
                    if (info != null && MenuChannelClipField?.GetValue(info) is AudioClip c && c != null)
                        return true;
                }
            }
            return false;
        }

        private static IResourceLocation FindBundleLocation(string group)
        {
            foreach (IResourceLocator locator in Addressables.ResourceLocators)
            {
                if (locator == null) continue;
                foreach (object keyObj in locator.Keys)
                {
                    if (keyObj is not string k) continue;
                    if (k.IndexOf(group, StringComparison.OrdinalIgnoreCase) < 0 ||
                        !k.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (locator.Locate(k, typeof(IAssetBundleResource), out IList<IResourceLocation> locs) && locs != null)
                    {
                        foreach (var loc in locs)
                        {
                            if (loc != null && typeof(IAssetBundleResource).IsAssignableFrom(loc.ResourceType))
                                return loc;
                        }
                    }
                }
            }
            return null;
        }

        private static IEnumerator LoadOriginalSilksongMenuCueRoutine(string preferredName)
        {
            string[] cueNames = new[] { preferredName, "CitadelHalls", "Enclave", "Cradle", "Shrine", "Citadel Main" };

            // 1. Check if already loaded in memory with a valid AudioClip
            try
            {
                var loadedCues = Resources.FindObjectsOfTypeAll<MusicCue>();
                foreach (string target in cueNames)
                {
                    if (string.IsNullOrWhiteSpace(target)) continue;
                    foreach (var c in loadedCues)
                    {
                        if (c != null && string.Equals(c.name, target, StringComparison.OrdinalIgnoreCase) && HasLoadedAudioClip(c))
                        {
                            _godhomeMenuCue = c;
                            GodhomePlugin.Log.LogInfo($"[Godhome Menu] Found already-loaded audible MusicCue '{c.name}'.");
                            yield break;
                        }
                    }
                }
            }
            catch { }

            // 2. CRITICAL: Load Silksong's STATIC AudioClip bundle FIRST (audiocuesstatic_assets_areasong = 10.4 MB)
            //    BEFORE loading the dynamic MusicCue bundle (audiocuesdynamic_assets_areasong = 10 KB),
            //    otherwise MusicCue's AudioClip references resolve as NULL and stay silent!
            AssetBundle staticBundle = null;
            IResourceLocation staticLoc = null;
            try { staticLoc = FindBundleLocation("audiocuesstatic_assets_areasong"); } catch { }
            if (staticLoc != null)
            {
                AsyncOperationHandle<IAssetBundleResource> staticHandle = default;
                bool sOk = false;
                try { staticHandle = Addressables.LoadAssetAsync<IAssetBundleResource>(staticLoc); sOk = true; } catch { }
                if (sOk)
                {
                    yield return staticHandle;
                    if (staticHandle.Status == AsyncOperationStatus.Succeeded && staticHandle.Result != null)
                    {
                        staticBundle = staticHandle.Result.GetAssetBundle();
                    }
                }
            }

            IResourceLocation dynLoc = null;
            try { dynLoc = FindBundleLocation("audiocuesdynamic_assets_areasong"); } catch { }
            if (dynLoc != null)
            {
                AsyncOperationHandle<IAssetBundleResource> dynHandle = default;
                bool dOk = false;
                try { dynHandle = Addressables.LoadAssetAsync<IAssetBundleResource>(dynLoc); dOk = true; } catch { }
                if (dOk)
                {
                    yield return dynHandle;
                    if (dynHandle.Status == AsyncOperationStatus.Succeeded && dynHandle.Result != null)
                    {
                        var ab = dynHandle.Result.GetAssetBundle();
                        if (ab != null)
                        {
                            var allCues = ab.LoadAllAssets<MusicCue>();
                            foreach (string target in cueNames)
                            {
                                if (string.IsNullOrWhiteSpace(target)) continue;
                                foreach (var c in allCues)
                                {
                                    if (c != null && string.Equals(c.name, target, StringComparison.OrdinalIgnoreCase) && HasLoadedAudioClip(c))
                                    {
                                        _godhomeMenuCue = c;
                                        GodhomePlugin.Log.LogInfo($"[Godhome Menu] Loaded audible Silksong MusicCue '{c.name}' (static+dynamic bundles)!");
                                        yield break;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // 3. Direct AudioClip fallback from audiocuesstatic_assets_areasong (guaranteed audible!)
            if (staticBundle != null)
            {
                try
                {
                    var clips = staticBundle.LoadAllAssets<AudioClip>();
                    AudioClip picked = null;
                    string[] clipKeywords = { preferredName, "Choral", "CitadelHalls", "Citadel", "Enclave", "Song", "Halls" };
                    foreach (var kw in clipKeywords)
                    {
                        if (string.IsNullOrWhiteSpace(kw)) continue;
                        foreach (var cl in clips)
                        {
                            if (cl != null && cl.name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                picked = cl;
                                break;
                            }
                        }
                        if (picked != null) break;
                    }
                    if (picked == null && clips != null && clips.Length > 0)
                        picked = clips[0];

                    if (picked != null)
                    {
                        var cue = ScriptableObject.CreateInstance<MusicCue>();
                        cue.name = "GodhomeMenu_" + picked.name;
                        cue.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        var ch = new MusicCue.MusicChannelInfo();
                        MenuChannelClipField?.SetValue(ch, picked);
                        MenuCueChannelInfosField?.SetValue(cue, new[] { ch });
                        _godhomeMenuCue = cue;
                        GodhomePlugin.Log.LogInfo($"[Godhome Menu] Built audible MusicCue from Silksong clip '{picked.name}' ({picked.length:F1}s)!");
                    }
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome Menu] Static clip fallback error: {ex.Message}");
                }
            }
        }

        private static readonly FieldInfo MenuStyleSettingStylesField =
            AccessTools.Field(typeof(MenuStyleSetting), "styles");
        private static readonly FieldInfo MenuStyleSettingIndexListField =
            AccessTools.Field(typeof(MenuStyleSetting), "indexList");
        private static readonly MethodInfo MenuStyleSettingUpdateStyleMethod =
            AccessTools.Method(typeof(MenuStyleSetting), "UpdateStyle");
        private static readonly MethodInfo MenuOptionMoveOptionMethod =
            AccessTools.Method(typeof(MenuOptionHorizontal), "MoveOption", new[] { typeof(UnityEngine.EventSystems.MoveDirection) });
        private static readonly MethodInfo MenuOptionUpdateTextMethod =
            AccessTools.Method(typeof(MenuOptionHorizontal), "UpdateText");

        private static string GetGodhomeStyleLocalizedName()
        {
            return Data.GodhomeLocale.Current == Data.GodhomeLanguage.SimplifiedChinese ? "神居" : "Godhome";
        }

        /// <summary>
        /// Provide a native localized Title Case display name for "MENU_STYLE_GODHOME" directly through
        /// Silksong's Language.Get BEFORE FixVerticalAlign.AlignText() runs, so "Godhome" renders with the
        /// exact same font, casing, alignment, and spacing as vanilla Menu Styles!
        /// </summary>
        [HarmonyPatch(typeof(TeamCherry.Localization.Language), nameof(TeamCherry.Localization.Language.Get), new[] { typeof(string), typeof(string) })]
        [HarmonyPostfix]
        public static void Language_Get_MenuStyleGodhome_Postfix(string key, ref string __result)
        {
            if (string.Equals(key, "MENU_STYLE_GODHOME", StringComparison.OrdinalIgnoreCase))
            {
                __result = GetGodhomeStyleLocalizedName();
            }
        }

        /// <summary>
        /// Fallback text guard + proper FixVerticalAlign re-alignment for "Godhome" in MenuOptionHorizontal.
        /// </summary>
        [HarmonyPatch(typeof(MenuOptionHorizontal), "UpdateText")]
        [HarmonyPostfix]
        public static void MenuOptionHorizontal_UpdateText_Postfix(MenuOptionHorizontal __instance)
        {
            if (__instance == null || __instance.optionList == null || __instance.optionText == null) return;
            int idx = __instance.selectedOptionIndex;
            if (idx >= 0 && idx < __instance.optionList.Length &&
                (string.Equals(__instance.optionList[idx], "MENU_STYLE_GODHOME", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(__instance.optionList[idx], "GODHOME", StringComparison.OrdinalIgnoreCase)))
            {
                string desired = GetGodhomeStyleLocalizedName();
                if (__instance.optionText.text != desired)
                {
                    __instance.optionText.text = desired;
                    try { __instance.optionText.GetComponent<FixVerticalAlign>()?.AlignText(); } catch { }
                }
            }
        }

        /// <summary>
        /// Ensure MenuStyleSetting ALWAYS includes our Godhome style cleanly in indexList/optionList
        /// and syncs selectedOptionIndex to MenuStyles.CurrentStyle (fixing any wrap/desync when opening Extras).
        /// </summary>
        [HarmonyPatch(typeof(MenuStyleSetting), "OnEnable")]
        [HarmonyPostfix]
        public static void MenuStyleSetting_OnEnable_Postfix(MenuStyleSetting __instance)
        {
            if (__instance == null) return;
            try
            {
                var ms = MenuStyles.Instance;
                if (ms == null || ms.Styles == null || _godhomeStyleIndex < 0 || _godhomeStyleIndex >= ms.Styles.Length)
                    return;

                var indexList = MenuStyleSettingIndexListField?.GetValue(__instance) as List<int>;
                if (indexList == null) return;

                if (!indexList.Contains(_godhomeStyleIndex) && ms.Styles[_godhomeStyleIndex] != null && ms.Styles[_godhomeStyleIndex].IsAvailable)
                {
                    indexList.Add(_godhomeStyleIndex);
                    var opts = new List<string>(__instance.optionList ?? Array.Empty<string>())
                    {
                        ms.Styles[_godhomeStyleIndex].DisplayName
                    };
                    __instance.optionList = opts.ToArray();
                }

                int curIdx = indexList.IndexOf(ms.CurrentStyle);
                if (curIdx >= 0 && __instance.selectedOptionIndex != curIdx)
                {
                    __instance.selectedOptionIndex = curIdx;
                }
                MenuOptionUpdateTextMethod?.Invoke(__instance, null);
            }
            catch { }
        }

        /// <summary>
        /// Make mouse clicks on MenuStyleSetting symmetrical: clicking the left half (or left arrow)
        /// ALWAYS cycles Left, and clicking the right half (or right arrow) ALWAYS cycles Right!
        /// Vanilla PointerClickCheckArrows defaulted every click outside the tiny leftCursor to Right,
        /// making left/right mouse switching skip past Godhome until cycling all the way around.
        /// </summary>
        [HarmonyPatch(typeof(MenuStyleSetting), nameof(MenuStyleSetting.OnPointerClick))]
        [HarmonyPrefix]
        public static bool MenuStyleSetting_OnPointerClick_Prefix(MenuStyleSetting __instance, UnityEngine.EventSystems.PointerEventData eventData)
        {
            if (__instance == null || !__instance.interactable || eventData == null) return true;
            try
            {
                var rt = __instance.transform as RectTransform;
                if (rt != null &&
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, eventData.position, eventData.pressEventCamera, out Vector2 localPt))
                {
                    var dir = localPt.x < 0f
                        ? UnityEngine.EventSystems.MoveDirection.Left
                        : UnityEngine.EventSystems.MoveDirection.Right;
                    MenuOptionMoveOptionMethod?.Invoke(__instance, new object[] { dir });
                    MenuStyleSettingUpdateStyleMethod?.Invoke(__instance, null);
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static void ApplyMainMenuTitleGlowAndDlcSun()
        {
            try
            {
                var ui = UIManager.instance;
                if (ui == null) return;

                if (ui.gameTitle != null)
                {
                    EnsureTitleGoldenGlow(ui.gameTitle);
                }

                if (ui.mainMenuScreen != null)
                {
                    EnsureBottomLeftDlcSunIcon(ui.mainMenuScreen.transform);
                }

                EnsureGodhomeMenuTextScrims(ui);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"ApplyMainMenuTitleGlowAndDlcSun warning: {ex.Message}");
            }
        }

        private static Sprite _softScrimSprite;

        private static Sprite GetSoftScrimSprite()
        {
            if (_softScrimSprite != null) return _softScrimSprite;
            int w = 128, h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            const float feather = 0.14f;
            for (int y = 0; y < h; y++)
            {
                float fy = y / (float)(h - 1);
                float dy = Mathf.Min(fy, 1f - fy);
                float ay = Mathf.Clamp01(dy / feather);
                ay = ay * ay * (3f - 2f * ay);
                for (int x = 0; x < w; x++)
                {
                    float fx = x / (float)(w - 1);
                    float dx = Mathf.Min(fx, 1f - fx);
                    float ax = Mathf.Clamp01(dx / feather);
                    ax = ax * ax * (3f - 2f * ax);
                    tex.SetPixel(x, y, new Color(0.02f, 0.015f, 0.01f, ax * ay));
                }
            }
            tex.Apply();
            UnityEngine.Object.DontDestroyOnLoad(tex);
            _softScrimSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
            UnityEngine.Object.DontDestroyOnLoad(_softScrimSprite);
            return _softScrimSprite;
        }

        /// <summary>
        /// Adds a subtle, soft-feathered RECTANGULAR dark readability backing ONLY on the New Save Play Mode screen
        /// (Normal / Steel Soul / Godhome) while the bright GODHOME theme is active.
        /// (Main Menu "Start Game" screen and Save Profile slots remain completely clear!)
        /// </summary>
        private static void EnsureGodhomeMenuTextScrims(UIManager ui)
        {
            if (ui == null) return;
            try
            {
                // Play Mode selection screen (Normal / Steel Soul / Godhome) — tall 2x rectangular scrim
                if (ui.playModeMenuScreen != null)
                {
                    AttachSoftScrim(ui.playModeMenuScreen.transform, "GodhomePlayModeTextScrim",
                        new Vector2(0f, -15f), new Vector2(1080f, 1320f), 0.36f);
                }
            }
            catch { }
        }

        internal static void AttachSoftScrim(Transform parent, string objName, Vector2 pos, Vector2 size, float alpha)
        {
            if (parent == null || parent.Find(objName) != null) return;
            var go = new GameObject(objName, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.transform.SetAsFirstSibling(); // strictly behind all buttons and text!
            go.layer = parent.gameObject.layer;

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.sprite = GetSoftScrimSprite();
            img.color = new Color(0f, 0f, 0f, alpha);
            img.raycastTarget = false;

            var ctrl = go.AddComponent<GodhomeMenuScrimController>();
            ctrl.ScrimImage = img;
            ctrl.TargetAlpha = alpha;
        }

        private sealed class GodhomeMenuScrimController : MonoBehaviour
        {
            public Image ScrimImage;
            public float TargetAlpha = 0.34f;

            private void LateUpdate()
            {
                if (ScrimImage == null) return;
                bool active = IsGodhomeMenuStyleActive;
                if (ScrimImage.enabled != active)
                    ScrimImage.enabled = active;
                if (active)
                    ScrimImage.color = new Color(0f, 0f, 0f, TargetAlpha);
            }
        }

        private static void EnsureTitleGoldenGlow(SpriteRenderer titleSr)
        {
            if (titleSr == null) return;

            Transform existing = titleSr.transform.Find("GodhomeTitleGlowController");
            if (existing != null) return;

            EnsureTitleGlowSprite();
            EnsureParticleSprites();

            Shader unlitShader = Shader.Find("Sprites/Default");
            Material unlitMat = unlitShader != null ? new Material(unlitShader) : null;

            Bounds b = titleSr.sprite != null ? titleSr.sprite.bounds : new Bounds(Vector3.zero, new Vector3(10f, 3.5f, 1f));
            float baseW = Mathf.Max(5.5f, b.size.x);
            float baseH = Mathf.Max(2.4f, b.size.y);

            var ctrlObj = new GameObject("GodhomeTitleGlowController");
            ctrlObj.transform.SetParent(titleSr.transform, false);
            ctrlObj.layer = titleSr.gameObject.layer;

            // 1. Intense broad radiant golden-amber halo behind the title logo
            var backHaloObj = new GameObject("GodhomeTitleBackHalo");
            backHaloObj.transform.SetParent(ctrlObj.transform, false);
            backHaloObj.layer = titleSr.gameObject.layer;
            backHaloObj.transform.localPosition = new Vector3(0f, 0.05f, 0.05f);
            backHaloObj.transform.localScale = new Vector3(baseW * 1.48f, baseH * 1.65f, 1f);

            var backHaloSr = backHaloObj.AddComponent<SpriteRenderer>();
            backHaloSr.sprite = _titleGlowSprite;
            if (unlitMat != null) backHaloSr.material = unlitMat;
            backHaloSr.sortingLayerID = titleSr.sortingLayerID;
            backHaloSr.sortingOrder = titleSr.sortingOrder - 1;
            backHaloSr.color = new Color(1.0f, 0.84f, 0.22f, 0.78f);
            backHaloSr.enabled = false;

            // 2. Bright luminous pale-gold shimmer wash across the front of the title letters
            var frontSheenObj = new GameObject("GodhomeTitleFrontSheen");
            frontSheenObj.transform.SetParent(ctrlObj.transform, false);
            frontSheenObj.layer = titleSr.gameObject.layer;
            frontSheenObj.transform.localPosition = new Vector3(0f, 0.04f, -0.05f);
            frontSheenObj.transform.localScale = new Vector3(baseW * 1.18f, baseH * 1.25f, 1f);

            var frontSheenSr = frontSheenObj.AddComponent<SpriteRenderer>();
            frontSheenSr.sprite = _titleGlowSprite;
            if (unlitMat != null) frontSheenSr.material = unlitMat;
            frontSheenSr.sortingLayerID = titleSr.sortingLayerID;
            frontSheenSr.sortingOrder = titleSr.sortingOrder + 2;
            frontSheenSr.color = new Color(1.0f, 0.94f, 0.55f, 0.48f);
            frontSheenSr.enabled = false;

            // 3. Vivid golden sparkles rising across the title logo
            var sparkObj = new GameObject("GodhomeTitleSparkles");
            sparkObj.transform.SetParent(ctrlObj.transform, false);
            sparkObj.layer = titleSr.gameObject.layer;
            sparkObj.transform.localPosition = new Vector3(0f, 0f, -0.08f);

            var ps = sparkObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.98f, 0.72f, 0.95f),
                new Color(1.0f, 0.82f, 0.24f, 0.65f));
            main.maxParticles = 90;
            main.gravityModifier = -0.05f;

            var emission = ps.emission;
            emission.rateOverTime = 26f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(baseW * 0.90f, baseH * 0.65f, 0.1f);

            var colLifetime = ps.colorOverLifetime;
            colLifetime.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.96f, 0.65f), 0f), new GradientColorKey(new Color(1f, 0.82f, 0.26f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.85f, 0.7f), new GradientAlphaKey(0f, 1f) });
            colLifetime.color = grad;

            var psr = sparkObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                var mat = new Material(Shader.Find("Sprites/Default"));
                mat.mainTexture = _softOrbSprite.texture;
                mat.color = new Color(1.0f, 0.94f, 0.52f, 1.0f);
                psr.material = mat;
                psr.sortingLayerID = titleSr.sortingLayerID;
                psr.sortingOrder = titleSr.sortingOrder + 3;
            }

            // CRITICAL: AddComponent<ParticleSystem>() auto-plays in Awake() BEFORE playOnAwake=false!
            // Stop, clear, and deactivate immediately so NO yellow sparkles EVER appear when another Menu Style is selected!
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            sparkObj.SetActive(false);

            // Controller enables all golden title effects ONLY when GODHOME Menu Style is selected!
            var shimmer = ctrlObj.AddComponent<GodhomeTitleShimmer>();
            shimmer.TitleRenderer = titleSr;
            shimmer.BackHalo = backHaloSr;
            shimmer.FrontSheen = frontSheenSr;
            shimmer.Sparkles = ps;
        }

        private static void EnsureBottomLeftDlcSunIcon(Transform mainMenuRoot)
        {
            if (mainMenuRoot == null) return;
            Sprite sunSprite = GodhomeArt.GodhomeDlcSunSprite;
            if (sunSprite == null) return;

            Transform searchRoot = mainMenuRoot;
            var canvas = mainMenuRoot.GetComponentInParent<Canvas>();
            if (canvas != null) searchRoot = canvas.transform;

            foreach (var t in searchRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name == "GodhomeDlcSunIcon")
                {
                    t.gameObject.SetActive(true);
                    return;
                }
            }

            Transform packLogo = null;
            foreach (var t in searchRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                if (t.name.IndexOf("ContentPackLogo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.name.IndexOf("PackIcon", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    packLogo = t;
                    break;
                }
            }

            var sunObj = new GameObject("GodhomeDlcSunIcon", typeof(RectTransform), typeof(Image));
            var sunImg = sunObj.GetComponent<Image>();
            sunImg.sprite = sunSprite;
            sunImg.color = Color.white;
            sunImg.preserveAspect = true;
            sunImg.raycastTarget = false;

            var rt = sunObj.GetComponent<RectTransform>();

            if (packLogo != null && packLogo.parent != null)
            {
                var hLayout = packLogo.parent.GetComponent<HorizontalLayoutGroup>();
                if (hLayout != null)
                {
                    sunObj.transform.SetParent(packLogo.parent, false);
                    var refRt = packLogo.GetComponent<RectTransform>();
                    float size = refRt != null ? Mathf.Clamp(refRt.sizeDelta.y, 30f, 56f) : 42f;
                    rt.sizeDelta = new Vector2(size, size);
                    var le = sunObj.AddComponent<LayoutElement>();
                    le.preferredWidth = size;
                    le.preferredHeight = size;
                }
                else
                {
                    sunObj.transform.SetParent(packLogo.parent, false);
                    var refRt = packLogo.GetComponent<RectTransform>();
                    if (refRt != null)
                    {
                        rt.anchorMin = refRt.anchorMin;
                        rt.anchorMax = refRt.anchorMax;
                        rt.pivot = refRt.pivot;
                        float sz = Mathf.Clamp(Mathf.Min(refRt.rect.width, refRt.rect.height), 32f, 54f);
                        if (sz < 20f) sz = 42f;
                        rt.sizeDelta = new Vector2(sz, sz);
                        float offsetX = (refRt.rect.width > 10f ? refRt.rect.width : 48f) * 0.5f + sz * 0.5f + 10f;
                        rt.anchoredPosition = refRt.anchoredPosition + new Vector2(offsetX, 0f);
                    }
                    else
                    {
                        PlaceDefaultBottomLeft(sunObj, mainMenuRoot, rt);
                    }
                }
            }
            else
            {
                PlaceDefaultBottomLeft(sunObj, mainMenuRoot, rt);
            }

            var pulse = sunObj.AddComponent<GodhomeSunPulse>();
            pulse.SunImage = sunImg;

            GodhomePlugin.Log.LogInfo($"[Godhome] Added mini golden Sun DLC emblem beside bottom-left DLC icons (anchored to '{sunObj.transform.parent?.name}').");
        }

        private static void PlaceDefaultBottomLeft(GameObject sunObj, Transform parent, RectTransform rt)
        {
            sunObj.transform.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(42f, 42f);
            rt.anchoredPosition = new Vector2(118f, 64f);
        }

        // ==================== BRIGHT FALLING & FLOATING GODHOME MENU PARTICLES ====================

        private static Material CreateBrightParticleMaterial(Texture2D tex, Color additiveTint, Color fallbackTint)
        {
            Shader s = Shader.Find("Legacy Shaders/Particles/Additive");
            if (s == null || !s.isSupported) s = Shader.Find("Mobile/Particles/Additive");
            bool isAdditive = (s != null && s.isSupported);
            if (!isAdditive) s = Shader.Find("Sprites/Default");

            var mat = new Material(s);
            mat.mainTexture = tex;
            if (isAdditive)
            {
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", additiveTint);
                else mat.color = additiveTint;
            }
            else
            {
                mat.color = fallbackTint;
            }
            return mat;
        }

        private static void CreateMenuLightBeams(Transform parent, int layer, int sortingLayerId, float localZ, int order)
        {
            var psObj = new GameObject("GodhomeMenu_LightBeams");
            psObj.transform.SetParent(parent, false);
            psObj.layer = layer;
            psObj.transform.localPosition = new Vector3(0f, 5.2f, localZ);
            psObj.transform.localRotation = Quaternion.Euler(0f, 0f, -15f);

            var ps = psObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6.0f, 10.0f);
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(2.0f, 4.0f);
            main.startSizeY = new ParticleSystem.MinMaxCurve(13.0f, 20.0f);
            main.startSizeZ = 1f;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.99f, 0.86f, 0.09f),
                new Color(1.0f, 0.96f, 0.74f, 0.05f));
            main.maxParticles = 8;

            var emission = ps.emission;
            emission.rateOverTime = 1.0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(28f, 2f, 0.1f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.14f, 0.14f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.99f, 0.88f), 0f), new GradientColorKey(new Color(1f, 0.96f, 0.78f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.4f), new GradientAlphaKey(0.8f, 0.65f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var psr = psObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.material = CreateBrightParticleMaterial(
                    _beamSprite.texture,
                    new Color(0.55f, 0.54f, 0.46f, 0.85f),
                    Color.white);
                psr.sortingLayerID = sortingLayerId;
                psr.sortingOrder = order;
            }
        }

        /// <summary>
        /// Layer 1: Non-falling luminous pale white-yellow motes floating evenly across the entire screen.
        /// </summary>
        private static void CreateMenuFloatingDrifters(Transform parent, int layer, int sortingLayerId, float localZ, int order)
        {
            var psObj = new GameObject("GodhomeMenu_FloatingDrifters");
            psObj.transform.SetParent(parent, false);
            psObj.layer = layer;
            psObj.transform.localPosition = new Vector3(0f, -0.5f, localZ);

            var ps = psObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 9.5f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.80f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 1.0f, 0.94f, 0.92f),
                new Color(1.0f, 0.97f, 0.78f, 0.78f));
            main.maxParticles = 30;

            var emission = ps.emission;
            emission.rateOverTime = 3.8f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(30f, 16f, 0.1f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.34f, 0.34f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.16f, 0.22f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.50f;
            noise.frequency = 0.30f;

            var sizeCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.35f),
                new Keyframe(0.25f, 1.0f),
                new Keyframe(0.70f, 0.92f),
                new Keyframe(1.0f, 0.20f));
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 1f, 0.95f), 0f), new GradientColorKey(new Color(1f, 0.98f, 0.82f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.20f), new GradientAlphaKey(0.95f, 0.72f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var psr = psObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.material = CreateBrightParticleMaterial(
                    _brightStarOrbSprite.texture,
                    new Color(0.86f, 0.85f, 0.76f, 1.0f),
                    Color.white);
                psr.sortingLayerID = sortingLayerId;
                psr.sortingOrder = order;
            }
        }

        /// <summary>
        /// Layer 2: Large, bright pale white-yellow orbs spread evenly across the upper/mid viewport
        /// that fall downward and smoothly shrink & vanish in the lower half of the screen.
        /// </summary>
        private static void CreateMenuFallingFadeOrbs(Transform parent, int layer, int sortingLayerId, float localZ, int order)
        {
            var psObj = new GameObject("GodhomeMenu_FallingFadeOrbs");
            psObj.transform.SetParent(parent, false);
            psObj.layer = layer;
            // Broad vertical spawn band (upper 65% of viewport) prevents clumping at the top edge!
            psObj.transform.localPosition = new Vector3(0f, 3.2f, localZ);

            var ps = psObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.2f, 6.8f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.50f, 1.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 1.0f, 0.95f, 0.98f),
                new Color(1.0f, 0.97f, 0.80f, 0.86f));
            main.maxParticles = 32;

            var emission = ps.emission;
            emission.rateOverTime = 4.4f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(31f, 11.0f, 0.1f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.38f, 0.38f);
            vel.y = new ParticleSystem.MinMaxCurve(-2.5f, -1.35f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.55f;
            noise.frequency = 0.34f;

            // Fade/grow in softly, glide bright & large, then shrink smoothly down to 0 in lower screen!
            var shrinkCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.35f),
                new Keyframe(0.18f, 1.05f),
                new Keyframe(0.55f, 0.95f),
                new Keyframe(0.84f, 0.35f),
                new Keyframe(1.0f, 0.0f));
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, shrinkCurve);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 1f, 0.96f), 0f), new GradientColorKey(new Color(1f, 0.98f, 0.84f), 0.65f), new GradientColorKey(new Color(1f, 0.96f, 0.76f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.16f), new GradientAlphaKey(0.95f, 0.60f), new GradientAlphaKey(0.42f, 0.85f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var psr = psObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.material = CreateBrightParticleMaterial(
                    _brightStarOrbSprite.texture,
                    new Color(0.88f, 0.87f, 0.78f, 1.0f),
                    Color.white);
                psr.sortingLayerID = sortingLayerId;
                psr.sortingOrder = order;
            }
        }

        /// <summary>
        /// Layer 3: Large, bright pale white-yellow orbs falling smoothly all the way past the bottom edge
        /// of the screen, distributed homogeneously instead of bunching at the top.
        /// </summary>
        private static void CreateMenuFallingFullOrbs(Transform parent, int layer, int sortingLayerId, float localZ, int order)
        {
            var psObj = new GameObject("GodhomeMenu_FallingFullOrbs");
            psObj.transform.SetParent(parent, false);
            psObj.layer = layer;
            psObj.transform.localPosition = new Vector3(0f, 6.2f, localZ);

            var ps = psObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6.2f, 9.5f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.40f, 0.98f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 1.0f, 0.95f, 0.96f),
                new Color(1.0f, 0.97f, 0.80f, 0.84f));
            main.maxParticles = 38;

            var emission = ps.emission;
            emission.rateOverTime = 4.2f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(31f, 7.0f, 0.1f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.42f, 0.42f);
            vel.y = new ParticleSystem.MinMaxCurve(-3.4f, -2.1f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.62f;
            noise.frequency = 0.28f;

            // Keep full luminous size all the way past the bottom of the screen!
            var pulseCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.75f),
                new Keyframe(0.18f, 1.05f),
                new Keyframe(0.75f, 0.96f),
                new Keyframe(1.0f, 0.85f));
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, pulseCurve);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 1f, 0.96f), 0f), new GradientColorKey(new Color(1f, 0.97f, 0.82f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(1f, 0.88f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var psr = psObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.material = CreateBrightParticleMaterial(
                    _brightStarOrbSprite.texture,
                    new Color(0.88f, 0.87f, 0.78f, 1.0f),
                    Color.white);
                psr.sortingLayerID = sortingLayerId;
                psr.sortingOrder = order;
            }
        }

        /// <summary>
        /// Layer 4: Sparse, large luminous pale white-yellow bokeh glints falling softly across the foreground
        /// (attached to Foreground NestedFadeGroup so they fade out smoothly in submenus).
        /// </summary>
        private static void CreateMenuForegroundEmbers(Transform parent, int layer, int sortingLayerId, float localZ, int order)
        {
            var psObj = new GameObject("GodhomeMenu_ForegroundEmbers");
            psObj.transform.SetParent(parent, false);
            psObj.layer = layer;
            psObj.transform.localPosition = new Vector3(0f, 3.8f, localZ);

            var ps = psObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 8.8f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.95f, 1.95f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.99f, 0.90f, 0.42f),
                new Color(1.0f, 0.96f, 0.78f, 0.28f));
            main.maxParticles = 12;

            var emission = ps.emission;
            emission.rateOverTime = 1.4f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(31f, 10.0f, 0.1f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.48f, 0.48f);
            vel.y = new ParticleSystem.MinMaxCurve(-2.6f, -1.4f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.75f;
            noise.frequency = 0.24f;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.99f, 0.92f), 0f), new GradientColorKey(new Color(1f, 0.97f, 0.80f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.20f), new GradientAlphaKey(0.85f, 0.78f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var psr = psObj.GetComponent<ParticleSystemRenderer>();
            if (psr != null)
            {
                psr.material = CreateBrightParticleMaterial(
                    _softOrbSprite.texture,
                    new Color(0.80f, 0.79f, 0.70f, 0.82f),
                    Color.white);
                psr.sortingLayerID = sortingLayerId;
                psr.sortingOrder = order;
            }
        }

        private static void EnsureParticleSprites()
        {
            if (_softOrbSprite == null)
            {
                int s = 64;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                for (int y = 0; y < s; y++)
                {
                    float ny = (y - s * 0.5f) / (s * 0.5f);
                    for (int x = 0; x < s; x++)
                    {
                        float nx = (x - s * 0.5f) / (s * 0.5f);
                        float d = Mathf.Sqrt(nx * nx + ny * ny);
                        float a = Mathf.Clamp01(1f - d);
                        a = a * a;
                        tex.SetPixel(x, y, new Color(1f, 0.97f, 0.80f, a));
                    }
                }
                tex.Apply();
                UnityEngine.Object.DontDestroyOnLoad(tex);
                _softOrbSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 64f);
                UnityEngine.Object.DontDestroyOnLoad(_softOrbSprite);
            }

            if (_brightStarOrbSprite == null)
            {
                int s = 96;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                for (int y = 0; y < s; y++)
                {
                    float ny = (y - s * 0.5f) / (s * 0.5f);
                    for (int x = 0; x < s; x++)
                    {
                        float nx = (x - s * 0.5f) / (s * 0.5f);
                        float d = Mathf.Sqrt(nx * nx + ny * ny);
                        float falloff = Mathf.Clamp01(1f - d);
                        // Pure luminous white-cream core + pale white-yellow aura (never orange/red!)
                        float core = Mathf.Clamp01(1f - d / 0.38f);
                        core = core * core;
                        float halo = Mathf.Pow(falloff, 2.0f);
                        float alpha = Mathf.Clamp01(core * 0.96f + halo * 0.84f);
                        float r = 1.0f;
                        float gCol = Mathf.Lerp(0.97f, 1.0f, core);
                        float bCol = Mathf.Lerp(0.76f, 0.98f, core);
                        tex.SetPixel(x, y, new Color(r, gCol, bCol, alpha));
                    }
                }
                tex.Apply();
                UnityEngine.Object.DontDestroyOnLoad(tex);
                _brightStarOrbSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 64f);
                UnityEngine.Object.DontDestroyOnLoad(_brightStarOrbSprite);
            }

            if (_beamSprite == null)
            {
                int w = 64, h = 128;
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                for (int y = 0; y < h; y++)
                {
                    float vy = y / (float)(h - 1);
                    float yFade = Mathf.Sin(vy * Mathf.PI);
                    for (int x = 0; x < w; x++)
                    {
                        float nx = Mathf.Abs((x - w * 0.5f) / (w * 0.5f));
                        float xFade = Mathf.Clamp01(1f - nx);
                        xFade = xFade * xFade;
                        tex.SetPixel(x, y, new Color(1f, 0.95f, 0.68f, xFade * yFade));
                    }
                }
                tex.Apply();
                UnityEngine.Object.DontDestroyOnLoad(tex);
                _beamSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 64f);
                UnityEngine.Object.DontDestroyOnLoad(_beamSprite);
            }
        }

        private static void EnsureTitleGlowSprite()
        {
            if (_titleGlowSprite != null) return;
            int w = 128, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < h; y++)
            {
                float ny = (y - h * 0.5f) / (h * 0.5f);
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - w * 0.5f) / (w * 0.5f);
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float falloff = Mathf.Clamp01(1f - dist);
                    float alpha = Mathf.Pow(falloff, 1.5f);
                    float core = falloff * falloff;
                    tex.SetPixel(x, y, new Color(1.0f, 0.85f + 0.14f * core, 0.22f + 0.55f * core, alpha));
                }
            }
            tex.Apply();
            UnityEngine.Object.DontDestroyOnLoad(tex);
            _titleGlowSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
            UnityEngine.Object.DontDestroyOnLoad(_titleGlowSprite);
        }

        private static Camera FindBestCameraForLayer(int layer)
        {
            int mask = 1 << layer;
            Camera main = Camera.main;
            if (main != null && main.isActiveAndEnabled && (main.cullingMask & mask) != 0)
                return main;

            Camera fallback = null;
            foreach (var c in Camera.allCameras)
            {
                if (c == null || !c.isActiveAndEnabled) continue;
                if ((c.cullingMask & mask) != 0)
                    return c;
                if (fallback == null) fallback = c;
            }
            return main != null ? main : fallback;
        }

        /// <summary>
        /// Automatically fits the Godhome Main Menu artwork to fill the exact Menu Camera cleanly
        /// at any resolution or aspect ratio, with a gentle breathing/parallax drift.
        /// </summary>
        private class GodhomeMenuBgFitter : MonoBehaviour
        {
            public float TargetZ = 5f;
            public int TargetLayer = 0;
            public Transform BgParticlesAnchor;
            public Transform FgParticlesAnchor;
            private SpriteRenderer _sr;
            private bool _loggedOnce;

            private void Awake()
            {
                _sr = GetComponent<SpriteRenderer>();
            }

            private void LateUpdate()
            {
                if (_sr == null || _sr.sprite == null) return;
                var cam = FindBestCameraForLayer(TargetLayer);
                if (cam == null) return;

                // Guarantee Z is strictly inside the camera's near..far clip range!
                float minZ = cam.transform.position.z + cam.nearClipPlane + 2.5f;
                float maxZ = cam.transform.position.z + cam.farClipPlane - 2.0f;
                float clampedZ = Mathf.Clamp(TargetZ, minZ, maxZ);

                float dist = Mathf.Abs(clampedZ - cam.transform.position.z);
                float worldHeight;
                if (cam.orthographic)
                {
                    worldHeight = cam.orthographicSize * 2f;
                }
                else
                {
                    if (dist < 1f) dist = 10f;
                    worldHeight = 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                }
                float worldWidth = worldHeight * cam.aspect;

                Vector2 spriteSize = _sr.sprite.bounds.size;
                if (spriteSize.x <= 0.01f || spriteSize.y <= 0.01f) return;

                float scale = Mathf.Max(worldWidth / spriteSize.x, worldHeight / spriteSize.y) * 1.06f;
                float breathe = 1f + Mathf.Sin(Time.unscaledTime * 0.45f) * 0.008f;
                transform.localScale = new Vector3(scale * breathe, scale * breathe, 1f);

                float driftX = Mathf.Sin(Time.unscaledTime * 0.26f) * 0.16f;
                float driftY = Mathf.Cos(Time.unscaledTime * 0.21f) * 0.09f;
                transform.position = new Vector3(cam.transform.position.x + driftX, cam.transform.position.y + driftY, clampedZ);

                // Scale & center all particle anchors proportionally to exact viewport height (16 local units = screen height!)
                float unitScale = Mathf.Max(0.25f, worldHeight / 16f);
                if (BgParticlesAnchor != null)
                {
                    BgParticlesAnchor.position = new Vector3(cam.transform.position.x, cam.transform.position.y, clampedZ - 0.9f);
                    BgParticlesAnchor.localScale = new Vector3(unitScale, unitScale, 1f);
                }
                if (FgParticlesAnchor != null)
                {
                    FgParticlesAnchor.position = new Vector3(cam.transform.position.x, cam.transform.position.y, clampedZ - 1.5f);
                    FgParticlesAnchor.localScale = new Vector3(unitScale, unitScale, 1f);
                }

                if (!_loggedOnce)
                {
                    _loggedOnce = true;
                    GodhomePlugin.Log.LogInfo(
                        $"[Godhome Menu Bg] Fitted on cam='{cam.name}' (ortho={cam.orthographic}, z={clampedZ:F1}, worldH={worldHeight:F1}, unitScale={unitScale:F2}, layer={TargetLayer})");
                }
            }
        }

        /// <summary>
        /// Drives the intense golden title halo, sheen, and sparkles ONLY while GODHOME Menu Style is selected
        /// AND the title logo itself is actually visible (never forces title alpha = 1 or pops up in Extras/fades!).
        /// </summary>
        private class GodhomeTitleShimmer : MonoBehaviour
        {
            public SpriteRenderer TitleRenderer;
            public SpriteRenderer BackHalo;
            public SpriteRenderer FrontSheen;
            public ParticleSystem Sparkles;

            private bool _wasEffectVisible;
            private bool _wasTinted;

            private void Update()
            {
                bool styleActive = IsGodhomeMenuStyleActive;

                // Read actual visibility of the Silksong logo AND MenuStyles fade curtain so we NEVER pop in front of Extras/BlackSolid!
                float titleAlpha = (TitleRenderer != null && TitleRenderer.enabled && TitleRenderer.gameObject.activeInHierarchy)
                    ? Mathf.Clamp01(TitleRenderer.color.a)
                    : 0f;

                float blackSolidAlpha = 0f;
                var ms = MenuStyles.Instance;
                if (ms != null && ms.BlackSolid != null && ms.BlackSolid.enabled && ms.BlackSolid.gameObject.activeInHierarchy)
                {
                    blackSolidAlpha = Mathf.Clamp01(ms.BlackSolid.color.a);
                }

                float visibility = styleActive ? (titleAlpha * (1f - blackSolidAlpha)) : 0f;
                bool effectVisible = visibility > 0.03f;

                if (!effectVisible)
                {
                    _wasEffectVisible = false;
                    if (BackHalo != null && BackHalo.enabled) BackHalo.enabled = false;
                    if (FrontSheen != null && FrontSheen.enabled) FrontSheen.enabled = false;
                    if (Sparkles != null)
                    {
                        if (Sparkles.isPlaying || Sparkles.particleCount > 0)
                            Sparkles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        if (Sparkles.gameObject.activeSelf)
                            Sparkles.gameObject.SetActive(false);
                    }

                    // Restore pure white RGB WITHOUT EVER touching TitleRenderer.color.a!
                    if (_wasTinted && TitleRenderer != null)
                    {
                        _wasTinted = false;
                        TitleRenderer.color = new Color(1f, 1f, 1f, TitleRenderer.color.a);
                    }
                    return;
                }

                if (!_wasEffectVisible)
                {
                    _wasEffectVisible = true;
                    if (Sparkles != null)
                    {
                        if (!Sparkles.gameObject.activeSelf) Sparkles.gameObject.SetActive(true);
                        if (!Sparkles.isPlaying) Sparkles.Play();
                    }
                }

                float t = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 1.8f);
                if (BackHalo != null)
                {
                    BackHalo.enabled = true;
                    BackHalo.color = new Color(1.0f, 0.84f + 0.08f * t, 0.20f + 0.14f * t, (0.68f + 0.22f * t) * visibility);
                }
                if (FrontSheen != null)
                {
                    FrontSheen.enabled = true;
                    FrontSheen.color = new Color(1.0f, 0.94f + 0.05f * t, 0.52f + 0.22f * t, (0.36f + 0.20f * t) * visibility);
                }
                if (TitleRenderer != null)
                {
                    _wasTinted = true;
                    TitleRenderer.color = new Color(1.0f, 0.96f, 0.80f + 0.08f * t, TitleRenderer.color.a);
                }
            }
        }

        private class GodhomeSunPulse : MonoBehaviour
        {
            public Image SunImage;

            private void Update()
            {
                if (SunImage == null) return;
                float t = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.1f);
                SunImage.color = new Color(1.0f, 0.94f + 0.06f * t, 0.72f + 0.20f * t, 0.88f + 0.12f * t);
                transform.localRotation = Quaternion.Euler(0f, 0f, Time.unscaledTime * 8f);
            }
        }
    }
}
