// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine.Rendering;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SilkSongGodHome.Hk1;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SilkSongGodHome.UI
{
    /// <summary>
    /// Loads the transition bundle embedded in the DLL. Locally loaded Hollow Knight
    /// assets and a generated veil and bell remain available as fallbacks.
    /// - Routes transition audio cleanly through Silksong's SFX AudioMixer so volume sliders & pause-mute work.
    /// - Protects against stuck white covers or stuck PlayerData.disablePause via strict unscaled watchdogs.
    /// - Automatically falls back to a clean procedural white-gold dream veil if the bundle is unavailable.
    /// </summary>
    public class GodhomeTransitionFx : MonoBehaviour
    {
        public static GodhomeTransitionFx Instance { get; private set; }
        public bool IsTransitioningOut => _expectingTransitionIn || _fallbackCovering;
        public bool IsTransitionActive =>
            _expectingTransitionIn ||
            _activeCover != null ||
            _fallbackCovering ||
            (_fallbackCanvas != null && _fallbackCanvas.enabled);
        public bool IsOwnAudioSource(AudioSource src) => src != null && ReferenceEquals(src, _chimeSource);

        private const string PrefabName = "gg_battle_transitions";
        private const string MainFsmName = "Transitions";
        private const string EvIn = "GG TRANSITION IN";
        private const string EvOutInstant = "GG TRANSITION OUT INSTANT";
        private const string EvOut = "GG TRANSITION OUT";
        private const string EvFinal = "GG TRANSITION FINAL";
        private const string EvOutStatue = "GG TRANSITION OUT STATUE";
        private const string EvEnd = "GG TRANSITION END";
        private const string RoomChimeClipName = "gg_room_transition";
        private const string FinalChimeClipName = "gg_room_transition_2_bit_shorter";

        private static readonly string[] FinishedStates = { "Send Event", "Send Event Basic", "Disable" };

        private GameObject _prefab;
        private bool _checkedLocalPrefab;
        private bool _hasRealPrefab => _prefab != null && !_fallbackCovering;

        private GameObject _activeCover;
        private Scene _activeCoverScene;
        private bool _expectingTransitionIn;
        private EventRegister _outListen;
        private Action _outHandler;
        private readonly List<GameObject> _liveTransitions = new List<GameObject>();

        private AudioSource _chimeSource;
        private float _challengeChimeUntil;
        private readonly Dictionary<string, AudioClip> _chimeClips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);

        // Fallback procedural veil (used only if bundle is still loading or unsupported graphics API)
        private Canvas _fallbackCanvas;
        private Image _fallbackVeil;
        private Coroutine _fallbackRoutine;
        private bool _fallbackCovering;
        private float _fallbackCoverStart;

        private const float CoverWatchdogSeconds = 10f;
        private const float RevealWatchdogSeconds = 2.6f;
        private const float OutWaitDefaultSeconds = 2.4f;
        private const float OutRetireSeconds = 5.0f;

        private void Awake()
        {
            Instance = this;
            // ForceClear stops this component's transition coroutines, but should
            // never cancel the one-time load of the embedded asset bundle.
            GodhomePlugin.Instance.StartCoroutine(LoadTransitions());
            EnsureFallbackVisuals();
            HideFallbackImmediate();
        }

        private void Update()
        {
            if (_chimeSource != null && GameManager.instance != null)
            {
                // Never mute the outgoing transition chime while a transition is actively departing!
                _chimeSource.mute = !_expectingTransitionIn && Time.unscaledTime >= _challengeChimeUntil && GameManager.instance.IsGamePaused();
            }

            if (_fallbackCovering && Time.unscaledTime - _fallbackCoverStart > CoverWatchdogSeconds)
            {
                _expectingTransitionIn = false;
                HideFallbackImmediate();
            }
        }

        private IEnumerator LoadTransitions()
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer ||
                (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 &&
                 SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12))
                yield break;

            var read = Task.Run(GodhomeFiles.ReadTransitions);
            while (!read.IsCompleted) yield return null;
            if (read.IsFaulted || read.IsCanceled)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Cannot read {GodhomeFiles.Transitions}: {read.Exception?.GetBaseException().Message}");
                yield break;
            }
            AssetBundleCreateRequest bundleRequest;
            try { bundleRequest = AssetBundle.LoadFromMemoryAsync(read.Result); }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Bundle load failed: {ex.Message}");
                yield break;
            }
            yield return bundleRequest;
            var bundle = bundleRequest?.assetBundle;
            if (bundle == null)
            {
                GodhomePlugin.Log.LogWarning("[Godhome Transitions] Unity could not open the bundle. Using fallback.");
                yield break;
            }
            try
            {
                var audio = bundle.LoadAllAssetsAsync<AudioClip>();
                yield return audio;
                foreach (var asset in audio.allAssets)
                    if (asset is AudioClip clip && !string.IsNullOrEmpty(clip.name))
                        _chimeClips[clip.name] = clip;
                var prefab = bundle.LoadAssetAsync<GameObject>("assets/godhome/" + PrefabName + ".prefab");
                yield return prefab;
                UseTransitionPrefab(prefab.asset as GameObject);
            }
            finally
            {
                // The component keeps the loaded prefab and clips alive.
                bundle.Unload(false);
            }
        }

        private void FindLocalTransition()
        {
            if (_prefab != null || _checkedLocalPrefab || !Hk1Bridge.IsHk1GodhomeActive) return;
            _checkedLocalPrefab = true;
            try
            {
                // Only use an inactive asset from the player's loaded HK1 content.
                // A scene instance could contain live event listeners.
                var fsm = Resources.FindObjectsOfTypeAll<PlayMakerFSM>().FirstOrDefault(f =>
                    f != null && f.gameObject.name == PrefabName && !f.gameObject.scene.IsValid() &&
                    f.FsmName == MainFsmName);
                if (fsm != null) UseTransitionPrefab(fsm.gameObject);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Local transition unavailable: {ex.Message}");
            }
        }

        private void UseTransitionPrefab(GameObject go)
        {
            try
            {
                if (go == null || MainFsmOf(go) == null)
                {
                    GodhomePlugin.Log.LogWarning("[Godhome Transitions] Missing transition prefab or FSM.");
                    return;
                }
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var mat in r.sharedMaterials)
                    {
                        if (mat != null && (mat.shader == null || !mat.shader.isSupported))
                        {
                            GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Unsupported shader on material '{mat.name}'; using fallback.");
                            return;
                        }
                    }
                }

                _prefab = go;
                GodhomePlugin.Log.LogInfo("[Godhome Transitions] Authentic Hollow Knight 'gg_battle_transitions' white-flash & chimes ready!");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Prefab load error: {ex.Message}");
            }
        }

        // ==================== PUBLIC API ====================

        /// <summary>
        /// Immediately covers a newly loaded boss arena / rest sanctuary with the authentic white veil
        /// (GG TRANSITION OUT INSTANT) while the scene is still transitioning in.
        /// </summary>
        public void CoverScene(Scene scene)
        {
            if (GodhomePlugin.EnableGodhomeTransitionFx == null || !GodhomePlugin.EnableGodhomeTransitionFx.Value)
                return;
            if (!scene.IsValid() || !scene.isLoaded) return;
            if (!_hasRealPrefab)
            {
                EnsureFallbackVisuals();
                if (_fallbackRoutine != null) StopCoroutine(_fallbackRoutine);
                _expectingTransitionIn = true;
                _fallbackCovering = true;
                _fallbackCoverStart = Time.unscaledTime;
                _fallbackCanvas.enabled = true;
                _fallbackVeil.color = new Color(1f, 0.99f, 0.95f, 1f);
                return;
            }

            try
            {
                _expectingTransitionIn = true;
                DropActiveCover();
                GameObject go = SpawnTransitionObject(scene, "cover");
                _activeCover = go;
                _activeCoverScene = scene;
                StartCoroutine(CoverRoutine(go));
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Transitions] CoverScene warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Plays the authentic Hollow Knight Godhome white-flash & bell chime transition OUT,
        /// waits for GG TRANSITION END (or watchdog), and invokes onCovered to trigger the scene transition!
        /// </summary>
        public void PlayTransitionOut(bool isPantheonFinal, Action onCovered, bool isStatueReturn = false)
        {
            bool fired = false;
            void FireOnce()
            {
                if (fired) return;
                fired = true;
                try { onCovered?.Invoke(); }
                catch (Exception ex) { GodhomePlugin.Log.LogWarning($"Transition onCovered error: {ex.Message}"); }
            }

            if (GodhomePlugin.EnableGodhomeTransitionFx == null || !GodhomePlugin.EnableGodhomeTransitionFx.Value)
            {
                FireOnce();
                return;
            }

            FindLocalTransition();
            _expectingTransitionIn = true;

            if (_hasRealPrefab)
            {
                try
                {
                    DropActiveCover();
                    string ev = isPantheonFinal ? EvFinal : (isStatueReturn ? EvOutStatue : EvOut);
                    GameObject go = SpawnTransitionObject(SceneManager.GetActiveScene(), "out");
                    _activeCover = go;
                    StartCoroutine(OutRoutine(go, ev, FireOnce));
                    return;
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Real PlayTransitionOut failed, falling back: {ex.Message}");
                }
            }

            PlayOriginalChime(isPantheonFinal ? EvFinal : EvOut, null);
            // Fallback procedural white flash
            EnsureFallbackVisuals();
            if (_fallbackRoutine != null) StopCoroutine(_fallbackRoutine);
            _fallbackCovering = true;
            _fallbackCoverStart = Time.unscaledTime;
            if (_fallbackCanvas != null) _fallbackCanvas.enabled = true;
            _fallbackRoutine = StartCoroutine(FallbackOutRoutine(isPantheonFinal, FireOnce));
        }

        /// <summary>
        /// Reveals the newly entered boss arena or Sanctuary with the authentic GG TRANSITION IN animation
        /// ONLY when arriving from a Godhome boss/Pantheon transition (NEVER during normal room walking!).
        /// </summary>
        public void PlayTransitionIn()
        {
            if (GodhomePlugin.EnableGodhomeTransitionFx == null || !GodhomePlugin.EnableGodhomeTransitionFx.Value)
            {
                ForceClear();
                return;
            }

            // NEVER trigger Godhome white flash when walking normally between rooms (e.g. Song_Enclave <-> Library_02)!
            if (!_expectingTransitionIn && _activeCover == null && !_fallbackCovering)
            {
                CleanupAnyStrayWhiteCovers();
                return;
            }
            _expectingTransitionIn = false;

            if (_hasRealPrefab)
            {
                try
                {
                    Scene active = SceneManager.GetActiveScene();
                    // IMPORTANT: Do NOT send EvIn to the old "out" cover whose PlayMakerFSM already reached
                    // "Disable" (FinishedStates)! Sending EvIn to a finished "out" instance is ignored and
                    // causes IsFinished(go) to return true immediately, leaving the solid white quad stuck on
                    // screen until RevealWhiteStuckWatch abruptly destroys it 1.4s later!
                    // Instead, spawn a fresh "reveal" instance in the active scene while holding the old white
                    // cover for 1 frame so there is ZERO flicker and a 100% smooth white fade-out animation!
                    GameObject oldCover = _activeCover;
                    _activeCover = null;
                    GameObject revealGo = SpawnTransitionObject(active, "reveal");
                    StartCoroutine(SeamlessRevealFromCoverRoutine(revealGo, oldCover));
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome Transitions] PlayTransitionIn warning: {ex.Message}");
                    CleanupAnyStrayWhiteCovers();
                }
            }

            if (_fallbackCovering || (_fallbackCanvas != null && _fallbackCanvas.enabled))
            {
                if (_fallbackRoutine != null) StopCoroutine(_fallbackRoutine);
                _fallbackRoutine = StartCoroutine(FallbackInRoutine());
            }
        }

        public void ForceClear()
        {
            _expectingTransitionIn = false;
            StopAllCoroutines();
            DropOutListen();
            DropActiveCover();
            if (_chimeSource != null && Time.unscaledTime >= _challengeChimeUntil) _chimeSource.Stop();
            HideFallbackImmediate();
            ReleasePauseLock();
        }

        // ==================== AUTHENTIC PREFAB COROUTINES ====================

        private IEnumerator CoverRoutine(GameObject go)
        {
            yield return null;
            if (go == null || go != _activeCover) yield break;

            SendEventToTransition(go, EvOutInstant);

            float t = 0f;
            while (go != null && go == _activeCover && t < CoverWatchdogSeconds)
            {
                t += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                yield return null;
            }
            if (go != null && go == _activeCover)
            {
                GodhomePlugin.Log.LogWarning("[Godhome Transitions] Cover watchdog reached — removing cover.");
                DropActiveCover();
            }
        }

        private IEnumerator SeamlessRevealFromCoverRoutine(GameObject revealGo, GameObject oldCover)
        {
            // Wait 1 frame so revealGo's PlayMakerFSM initializes, then fire GG TRANSITION IN (starts at white alpha=1)
            // BEFORE retiring oldCover so there is never even a 1-frame bright gap!
            yield return null;
            if (revealGo != null)
            {
                SendEventToTransition(revealGo, EvIn);
                StartCoroutine(RevealWhiteStuckWatch(revealGo));
            }
            yield return null;
            if (oldCover != null)
            {
                RetireTransitionObject(oldCover);
            }
            CleanupAnyStrayWhiteCoversExcept(revealGo);

            if (revealGo == null)
            {
                ReleasePauseLock();
                yield break;
            }

            float t = 0f;
            while (revealGo != null && t < RevealWatchdogSeconds)
            {
                if (t >= 0.15f && IsFinished(revealGo))
                    break;
                t += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                yield return null;
            }

            if (revealGo != null)
            {
                RetireTransitionObject(revealGo);
            }
            ReleasePauseLock();
        }

        private void CleanupAnyStrayWhiteCoversExcept(GameObject keep)
        {
            for (int i = _liveTransitions.Count - 1; i >= 0; i--)
            {
                var obj = _liveTransitions[i];
                if (obj == null)
                {
                    _liveTransitions.RemoveAt(i);
                    continue;
                }
                if (obj != keep && obj != _activeCover)
                {
                    RetireTransitionObject(obj);
                    _liveTransitions.RemoveAt(i);
                }
            }
        }

        private IEnumerator RevealWhiteStuckWatch(GameObject go)
        {
            var pm = MainFsmOf(go);
            float inTime = 0.9f;
            var f = pm != null ? pm.FsmVariables?.FindFsmFloat("Transition In Time") : null;
            if (f != null && f.Value > 0.1f) inTime = f.Value;
            float limit = Mathf.Clamp(inTime + 0.55f, 1.0f, 1.9f);

            float t = 0f;
            while (go != null && t < limit)
            {
                if (GameManager.instance == null || !GameManager.instance.IsGamePaused())
                    t += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                yield return null;
            }
            if (go != null)
            {
                var enterObj = pm != null ? pm.FsmVariables?.FindFsmGameObject("TransitionIn")?.Value : null;
                if (enterObj != null && enterObj.activeInHierarchy)
                {
                    enterObj.SetActive(false);
                }
                RetireTransitionObject(go);
            }
            try
            {
                Color cur = ScreenFaderUtils.GetColour();
                if (cur.a > 0.05f)
                {
                    // Fade smoothly from current alpha to clear — NEVER call GameManager.FadeSceneIn()
                    // which snaps alpha back to 1.0 (solid black) and causes a black-screen flash!
                    ScreenFaderUtils.Fade(cur, Color.clear, 0.25f);
                }
            }
            catch { }
            ReleasePauseLock();
        }

        public void CleanupAnyStrayWhiteCovers()
        {
            for (int i = _liveTransitions.Count - 1; i >= 0; i--)
            {
                var obj = _liveTransitions[i];
                if (obj == null)
                {
                    _liveTransitions.RemoveAt(i);
                    continue;
                }
                if (obj != _activeCover)
                {
                    RetireTransitionObject(obj);
                    _liveTransitions.RemoveAt(i);
                }
            }
        }

        private IEnumerator OutRoutine(GameObject go, string ev, Action then)
        {
            bool ended = false;
            void OnEnd() => ended = true;

            DropOutListen();
            try
            {
                var listen = EventRegister.GetRegisterGuaranteed(gameObject, EvEnd);
                listen.ReceivedEvent += OnEnd;
                _outListen = listen;
                _outHandler = OnEnd;
            }
            catch { }

            yield return null;

            float t = 0f;
            float limit = OutWaitDefaultSeconds;
            if (go != null)
            {
                try
                {
                    SendEventToTransition(go, ev);
                    limit = ComputeOutDuration(go, ev);
                }
                catch (Exception ex)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome Transitions] Out send error: {ex.Message}");
                    PlayOriginalChime(ev, null);
                    limit = 0.25f;
                }

                while (!ended && go != null && t < limit)
                {
                    if (GameManager.instance == null || !GameManager.instance.IsGamePaused())
                        t += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                    yield return null;
                }
            }

            DropOutListen();
            ReleasePauseLock();

            while (GameManager.instance != null && GameManager.instance.IsGamePaused())
            {
                yield return null;
            }

            then();

            // Safety retire ONLY if PlayTransitionIn never claimed this cover (e.g. cancelled transition)
            yield return new WaitForSecondsRealtime(OutRetireSeconds);
            if (go != null && go == _activeCover)
            {
                _activeCover = null;
                RetireTransitionObject(go);
            }
        }

        private GameObject SpawnTransitionObject(Scene scene, string tag)
        {
            GameObject go = Object.Instantiate(_prefab);
            go.name = $"{PrefabName} (Godhome {tag})";
            _liveTransitions.Add(go);
            if (tag == "out")
            {
                // Persist the white cover across the scene unload so the new scene NEVER flashes bright
                // before PlayTransitionIn smoothly reveals it!
                Object.DontDestroyOnLoad(go);
            }
            else if (scene.IsValid() && scene.isLoaded && go.scene != scene)
            {
                SceneManager.MoveGameObjectToScene(go, scene);
            }

            // Route internal AudioSources (like gg_transition_out on battle_enter) to Silksong's SFX mixer!
            AudioMixerGroup sfxGroup = Hk1Bridge.GetSilksongSfxMixerGroup(acrossScenes: false);
            foreach (var src in go.GetComponentsInChildren<AudioSource>(true))
            {
                if (src == null) continue;
                if (sfxGroup != null)
                {
                    src.outputAudioMixerGroup = sfxGroup;
                }
                else
                {
                    src.mute = true;
                }
            }

            foreach (var anim in go.GetComponentsInChildren<Animator>(true))
            {
                if (anim != null) anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            return go;
        }

        private void SendEventToTransition(GameObject go, string ev)
        {
            if (go == null) return;

            // For OUT events, play the authentic HK1 bell chime cleanly on our persistent SFX AudioSource
            // so the chime rings smoothly ACROSS the scene load and respects Silksong's SFX volume slider!
            string stateName = ev == EvOut ? "Out"
                : ev == EvFinal ? "Final"
                : ev == EvOutStatue ? "Out Statue"
                : null;

            if (stateName != null)
            {
                var st = MainFsmOf(go)?.Fsm?.GetState(stateName);
                PlayAudioEvent cue = st?.Actions?.OfType<PlayAudioEvent>().FirstOrDefault();
                if (cue == null && stateName != "Out")
                {
                    cue = MainFsmOf(go)?.Fsm?.GetState("Out")?.Actions?.OfType<PlayAudioEvent>().FirstOrDefault();
                }
                PlayOriginalChime(ev, cue);
                if (cue != null) cue.Enabled = false;
                if (st?.Actions != null)
                {
                    foreach (var snapAction in st.Actions.OfType<TransitionToAudioSnapshot>())
                    {
                        if (snapAction != null) snapAction.Enabled = false;
                    }
                }
            }

            int hitReg = 0;
            foreach (var er in go.GetComponentsInChildren<EventRegister>(true))
            {
                if (er != null && er.SubscribedEvent == ev)
                {
                    er.ReceiveEvent();
                    hitReg++;
                }
            }
            if (hitReg == 0)
            {
                foreach (var pm in go.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (pm != null) pm.SendEvent(ev);
                }
            }
        }

        internal void PlayChallengeChime()
        {
            _challengeChimeUntil = Time.unscaledTime + 2f;
            PlayOriginalChime(EvOut, null);
        }

        private static AudioClip CreateBellSound(bool final)
        {
            const int rate = 24000;
            var samples = new float[rate];
            float phase = 2f * Mathf.PI * (final ? 1080f : 1320f) / rate;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                samples[i] = Mathf.Min(1f, t * 500f) * Mathf.Exp(-6f * t) *
                    (0.28f * Mathf.Sin(phase * i) + 0.12f * Mathf.Sin(2.71f * phase * i) * Mathf.Exp(-14f * t));
            }
            var clip = AudioClip.Create("Godhome Bell", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void PlayOriginalChime(string ev, PlayAudioEvent cue)
        {
            try
            {
                string clipName = ev == EvFinal ? FinalChimeClipName : RoomChimeClipName;
                if (!_chimeClips.TryGetValue(clipName, out AudioClip clip) || clip == null)
                {
                    clip = cue?.audioClip?.Value as AudioClip;
                    if (clip == null || !string.Equals(clip.name, clipName, StringComparison.OrdinalIgnoreCase))
                    {
                        clip = Resources.FindObjectsOfTypeAll<AudioClip>()
                            .FirstOrDefault(c => c != null && string.Equals(c.name, clipName, StringComparison.OrdinalIgnoreCase));
                        if (clip == null) clip = CreateBellSound(ev == EvFinal);
                    }
                    if (clip != null) _chimeClips[clipName] = clip;
                }
                if (clip == null)
                {
                    GodhomePlugin.Log.LogWarning($"[Godhome Transitions] PlayOriginalChime: clip '{clipName}' was null!");
                    return;
                }

                if (_chimeSource == null)
                {
                    _chimeSource = gameObject.AddComponent<AudioSource>();
                    _chimeSource.playOnAwake = false;
                    _chimeSource.spatialBlend = 0f;
                }
                _chimeSource.ignoreListenerPause = true;

                var mixerGroup = Hk1Bridge.GetSilksongSfxMixerGroup(acrossScenes: true);
                if (mixerGroup != null) _chimeSource.outputAudioMixerGroup = mixerGroup;

                // Always unpause the SFX mixer snapshot for outgoing transitions so the tink chime is ALWAYS audible!
                try { GameManager.instance?.actorSnapshotUnpaused?.TransitionTo(0f); } catch { }
                _chimeSource.mute = false;
                float pitch = (cue != null && cue.pitchMin != null && cue.pitchMax != null)
                    ? UnityEngine.Random.Range(cue.pitchMin.Value, cue.pitchMax.Value)
                    : 1f;
                float vol = (cue != null && cue.volume != null && cue.volume.Value > 0.05f) ? cue.volume.Value : 1f;
                _chimeSource.pitch = pitch;
                if (Time.unscaledTime < _challengeChimeUntil) _chimeSource.volume = 1f;
                _chimeSource.PlayOneShot(clip, vol);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Transitions] PlayOriginalChime warning: {ex.Message}");
            }
        }

        private static PlayMakerFSM MainFsmOf(GameObject go)
        {
            if (go == null) return null;
            foreach (var pm in go.GetComponents<PlayMakerFSM>())
            {
                if (pm != null && pm.FsmName == MainFsmName) return pm;
            }
            return null;
        }

        private static bool IsFinished(GameObject go)
        {
            var pm = MainFsmOf(go);
            return pm != null && Array.IndexOf(FinishedStates, pm.ActiveStateName) >= 0;
        }

        private static float ComputeOutDuration(GameObject go, string ev)
        {
            string varName = ev == EvFinal ? "TransitionEndTime" : "Transition Out Time";
            var pm = MainFsmOf(go);
            var f = pm != null ? pm.FsmVariables?.FindFsmFloat(varName) : null;
            return f != null ? Mathf.Clamp(f.Value + 0.65f, 1.0f, 5.5f) : OutWaitDefaultSeconds;
        }

        private void DropOutListen()
        {
            if (_outListen != null && _outHandler != null)
            {
                try { _outListen.ReceivedEvent -= _outHandler; } catch { }
            }
            _outListen = null;
            _outHandler = null;
        }

        private void DropActiveCover()
        {
            if (_activeCover != null)
            {
                RetireTransitionObject(_activeCover);
                _activeCover = null;
            }
        }

        private static void RetireTransitionObject(GameObject go)
        {
            if (go == null) return;
            ReleasePauseLock();
            try { Object.Destroy(go); } catch { }
        }

        private static void ReleasePauseLock()
        {
            try
            {
                if (PlayerData.instance != null && PlayerData.instance.disablePause)
                {
                    PlayerData.instance.disablePause = false;
                }
            }
            catch { }
        }

        // ==================== FALLBACK PROCEDURAL WHITE FLASH ====================

        private void EnsureFallbackVisuals()
        {
            if (_fallbackCanvas != null) return;

            var root = new GameObject("Godhome_TransitionFx_Fallback");
            root.transform.SetParent(transform, false);

            _fallbackCanvas = root.AddComponent<Canvas>();
            _fallbackCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _fallbackCanvas.sortingOrder = 32750;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var c = new Color(1f, 0.99f, 0.94f, 1f);
            tex.SetPixels(new[] { c, c, c, c });
            tex.Apply();
            var whiteSpr = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));

            var veilGo = new GameObject("Veil");
            veilGo.transform.SetParent(root.transform, false);
            var rt = veilGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            _fallbackVeil = veilGo.AddComponent<Image>();
            _fallbackVeil.sprite = whiteSpr;
            _fallbackVeil.color = new Color(1f, 0.99f, 0.95f, 0f);
            _fallbackVeil.raycastTarget = false;
        }

        private void HideFallbackImmediate()
        {
            _fallbackCovering = false;
            if (_fallbackVeil != null) _fallbackVeil.color = new Color(1f, 0.99f, 0.95f, 0f);
            if (_fallbackCanvas != null) _fallbackCanvas.enabled = false;
        }

        private IEnumerator FallbackOutRoutine(bool isFinal, Action onCovered)
        {
            float dur = isFinal ? 0.55f : 0.36f;
            float t = 0f;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / dur);
                if (_fallbackVeil != null) _fallbackVeil.color = new Color(1f, 0.99f, 0.95f, u * u);
                yield return null;
            }
            if (_fallbackVeil != null) _fallbackVeil.color = new Color(1f, 0.99f, 0.95f, 1f);
            onCovered?.Invoke();
        }

        private IEnumerator FallbackInRoutine()
        {
            float dur = 0.55f;
            float t = 0f;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float u = 1f - Mathf.Clamp01(t / dur);
                if (_fallbackVeil != null) _fallbackVeil.color = new Color(1f, 0.99f, 0.95f, u * u);
                yield return null;
            }
            HideFallbackImmediate();
        }
    }
}
