// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx;
using HarmonyLib;
using HutongGames.PlayMaker.Actions;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hk1;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Audio
{
    /// <summary>
    /// Godhome Boss Fight Music Manager:
    /// 1. Extracts & loads embedded 'godhome.mp3' (zero external files required!) into a reusable MusicCue.
    /// 2. Fixes Silksong's late CustomSceneManager music/snapshot overwrite bug (e.g., Lace 1 / Phantom losing music).
    /// 3. Plays the iconic Godhome battle theme for NPC/side bosses that lack a unique boss track
    ///    (Shakra, Garmond & Zaza, Pinstress, Craggler, Zango, Captain Blueblood 1, Huge Flea, etc.),
    ///    or for ALL non-unique bosses in 'AllNonUnique' mode.
    /// 4. Redirects 'Action Only' snapshots -> 'Normal' while the Godhome track is playing so it is never muted.
    /// 5. Carries the Godhome battle track seamlessly across consecutive Pantheon fights without restarting!
    /// </summary>
    public static class GodhomeBossMusic
    {
        private const string MusicResourceName = "SilkSongGodHome.Assets.godhome.mp3";

        // Bosses that have their own iconic dedicated Silksong boss theme (preserved in 'Godhome' & 'AllNonUnique' modes)
        private static readonly HashSet<string> BossesWithUniqueTheme = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bell_beast",
            "lace_1",
            "fourth_chorus",
            "widow",
            "phantom",
            "last_judge",
            "cogwork_dancers",
            "trobbio",
            "lace_2",
            "lace_tower",
            "grand_mother_silk",
            "clover_dancers",
            "nyleth",
            "crust_king_khann",
            "karmelita",
            "seth",
            "tormented_trobbio",
            "lost_lace",
            "captain_blueblood_final",
            "plasmalax",
            "plasmidia"
        };

        // Bosses that explicitly receive the Godhome Battle Theme in default 'Godhome' mode
        // (NPC duels / mini-bosses / side fights whose original cue is generic 'Enemy Battle Mid', 'Boss Strive', or silent)
        private static readonly HashSet<string> DefaultGodhomeThemeBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "garmond_zaza",
            "shakra",
            "pinstress",
            "craggler",
            "plasmified_zango",
            "captain_blueblood_bay",
            "huge_flea",
            "skull_tyrant_invasion",
            "cogwork_clapper",
            "moss_mother_duo",
            "savage_beastfly_2"
        };

        private static readonly HashSet<string> DefaultReplacedCueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Enemy Battle Mid",
            "Boss Strive"
        };

        private static readonly FieldInfo ChannelInfosField =
            AccessTools.Field(typeof(MusicCue), "channelInfos");
        private static readonly FieldInfo CueSnapshotField =
            AccessTools.Field(typeof(MusicCue), "snapshot");
        private static readonly FieldInfo CueEventNameField =
            AccessTools.Field(typeof(MusicCue), "originalMusicEventName");
        private static readonly FieldInfo InfoClipField =
            AccessTools.Field(typeof(MusicCue.MusicChannelInfo), "clip");
        private static readonly FieldInfo AmMusicMixerField =
            AccessTools.Field(typeof(AudioManager), "musicMixer");
        private static readonly FieldInfo AmMusicSourcesField =
            AccessTools.Field(typeof(AudioManager), "musicSources");
        private static readonly FieldInfo SliderMasterMixerField =
            AccessTools.Field(typeof(MenuAudioSlider), "masterMixer");

        private static bool _loadStarted;
        private static AudioClip _clip;
        private static MusicCue _swapCue;
        private static MusicCue _swappedFrom;
        private static bool _reapplying;

        private static int _fightSerial;
        private static int _trackedSerial = -1;
        private static MusicCue _fightCue;
        private static string _fightCueScene = "";
        private static AudioMixerSnapshot _fightSnapshot;
        private static string _fightSnapshotScene = "";
        private static bool _ensuredFallbackThisFight;
        private static bool _keepContinuingAcrossNext;
        private static bool _holdingFinalBossMusic;
        private static BattleScene _challengeBattle;
        private static MusicCue _arenaCue;
        private static MusicCue _challengeTarget;
        private static float _nextChallengeMusicCheck;
        private static bool _challengePlaybackConfirmed;

        public static bool IsReady => _clip != null;
        public static bool IsContinuingAcrossNext => _keepContinuingAcrossNext;
        public static bool IsHoldingFinalBossMusic => _holdingFinalBossMusic;

        public static void HoldFinalBossMusic(bool hold)
        {
            _holdingFinalBossMusic = hold;
            if (!hold) return;
            try
            {
                var am = GameManager.instance?.AudioManager;
                if (am != null && IsSwapCue(am.CurrentMusicCue))
                {
                    EnsureNormalSnapshotAndBalanceForSwap(am);
                }
            }
            catch { }
        }

        private static bool IsNormalOrPauseSnapshotName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return string.Equals(name, "Normal", StringComparison.OrdinalIgnoreCase) ||
                   name.IndexOf("Pause", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsGamePausedNow()
        {
            try
            {
                var gm = GameManager.instance;
                if (gm != null && gm.IsGamePaused()) return true;
                var ui = UIManager.instance;
                if (ui != null && ui.uiState == GlobalEnums.UIState.PAUSED) return true;
            }
            catch { }
            return false;
        }

        public static string CurrentMode
        {
            get
            {
                string raw = (GodhomePlugin.BossMusicMode?.Value ?? "Godhome").Trim();
                if (string.Equals(raw, "Original", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "Silksong", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "Vanilla", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(raw, "Off", StringComparison.OrdinalIgnoreCase))
                    return "Original";
                if (string.Equals(raw, "AllNonUnique", StringComparison.OrdinalIgnoreCase))
                    return "AllNonUnique";
                return "Godhome";
            }
        }

        public static bool IsSwapCue(MusicCue cue) => cue != null && _swapCue != null && ReferenceEquals(cue, _swapCue);

        public static void Initialize(MonoBehaviour host)
        {
            if (_loadStarted || host == null) return;
            _loadStarted = true;
            host.StartCoroutine(ExtractAndLoadMusicRoutine());
        }

        public static string StepBossMusicMode(int delta)
        {
            string[] modes = { "Godhome", "AllNonUnique", "Original" };
            int idx = Array.FindIndex(modes, m => string.Equals(m, CurrentMode, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            idx = ((idx + delta) % modes.Length + modes.Length) % modes.Length;
            string next = modes[idx];
            if (GodhomePlugin.BossMusicMode != null)
            {
                GodhomePlugin.BossMusicMode.Value = next;
                GodhomePlugin.Instance?.Config.Save();
            }
            ReapplyLive();
            return next;
        }

        public static string CycleBossMusicMode()
        {
            return StepBossMusicMode(1);
        }

        public static void OnFightStarting(BossEntry boss)
        {
            _holdingFinalBossMusic = false;
            _fightSerial++;
            _trackedSerial = _fightSerial;
            _fightCue = null;
            _fightCueScene = "";
            _fightSnapshot = null;
            _fightSnapshotScene = "";
            _ensuredFallbackThisFight = false;
        }

        private static bool IsSilencingSnapshotName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Silent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Sub Area", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("No Music", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Empty", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Off", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("None", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Quiet", StringComparison.OrdinalIgnoreCase) >= 0;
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

        private static bool ShouldProtectSwapCueInFight(GodhomeManager mgr)
        {
            if (mgr == null || mgr.ActivePantheon == null || CurrentMode == "Original")
                return false;
            if (mgr.State != GodhomeRunState.FightingBoss && mgr.State != GodhomeRunState.BossVictoryDelay)
                return false;
            int idx = mgr.CurrentPantheonBossIndex;
            var ids = mgr.ActivePantheon.BossIds;
            if (idx < 0 || ids == null || idx + 1 >= ids.Length)
                return false;
            if (mgr.ActivePantheon.BenchAfterIndices != null && mgr.ActivePantheon.BenchAfterIndices.Contains(idx))
                return false;
            return true;
        }

        private static bool ShouldContinueGodhomeThemeToNext(BossEntry nextBoss)
        {
            if (nextBoss == null || CurrentMode == "Original") return false;
            if (CurrentMode == "Godhome") return true;
            return !BossesWithUniqueTheme.Contains(nextBoss.Id);
        }

        private static void EnsureNormalSnapshotAndBalanceForSwap(AudioManager am)
        {
            if (am == null) return;
            _reapplying = true;
            try
            {
                var mixer = AmMusicMixerField?.GetValue(am) as AudioMixer;
                var normal = mixer != null ? mixer.FindSnapshot("Normal") : null;
                if (normal != null)
                    am.ApplyMusicSnapshot(normal, 0f, 0f);
                if (AmMusicSourcesField?.GetValue(am) is AudioSource[] sources)
                {
                    for (int i = 0; i < sources.Length; i++)
                    {
                        var src = sources[i];
                        if (src != null && src.isPlaying && _clip != null && src.clip != _clip)
                            src.Stop();
                    }
                }
                SyncSilksongMusicSliderAndBalance(am, isSwapTrack: true);
            }
            finally
            {
                _reapplying = false;
            }
        }

        public static void OnFightVictory(BossEntry defeatedBoss, BossEntry nextPantheonBoss, bool isBenchNext)
        {
            _keepContinuingAcrossNext = false;
            try
            {
                if (nextPantheonBoss == null || isBenchNext || CurrentMode == "Original")
                    return;

                var am = GameManager.instance?.AudioManager;
                if (am == null || !IsSwapCue(am.CurrentMusicCue))
                    return;

                // Always keep the Godhome track audible during the post-death animation wait
                // (even when transitioning to a unique-theme boss like Bell Beast / Cogwork Dancers).
                EnsureNormalSnapshotAndBalanceForSwap(am);

                if (ShouldContinueGodhomeThemeToNext(nextPantheonBoss))
                {
                    _keepContinuingAcrossNext = true;
                }
            }
            catch { }
        }

        public static void OnReturnedToHubOrMenu()
        {
            _keepContinuingAcrossNext = false;
            _fightCue = null;
            _fightCueScene = "";
            _fightSnapshot = null;
            _fightSnapshotScene = "";
            _ensuredFallbackThisFight = false;
        }

        // A challenge has no CurrentBoss. Arm playback at the first wave, after
        // the intro has faded the room music, and release it before EndBattle.
        public static void BeginChallengeMusic(BattleScene battle)
        {
            EndChallengeMusic();
            _challengeBattle = battle;
            _arenaCue = battle.musicCueStart;
            if (_arenaCue == null)
            {
                var current = GameManager.instance?.AudioManager?.CurrentMusicCue;
                if (!IsSwapCue(current)) _arenaCue = current;
            }
            _nextChallengeMusicCheck = 0f;
            CheckChallengeMusic();
        }

        public static void EndChallengeMusic()
        {
            _challengeBattle = null;
            _arenaCue = null;
            _challengeTarget = null;
            _challengePlaybackConfirmed = false;
        }

        private static bool ProtectChallengeTheme =>
            _challengeBattle != null && IsSwapCue(_challengeTarget) && CurrentMode == "Godhome" &&
            GameManager.instance != null && !GameManager.instance.IsInSceneTransition;

        private static bool IsChallengeCuePlaying(AudioManager am, MusicCue cue)
        {
            if (!(AmMusicSourcesField?.GetValue(am) is AudioSource[] sources) ||
                !(ChannelInfosField?.GetValue(cue) is MusicCue.MusicChannelInfo[] channels)) return false;
            foreach (var source in sources)
            {
                if (source == null || !source.isPlaying || source.clip == null) continue;
                foreach (var channel in channels)
                    if (channel != null && channel.Clip == source.clip) return true;
            }
            return false;
        }

        public static void CheckChallengeMusic()
        {
            if (_challengeBattle == null || Time.unscaledTime < _nextChallengeMusicCheck) return;
            _nextChallengeMusicCheck = Time.unscaledTime + 0.75f;
            try
            {
                var gm = GameManager.instance;
                if (gm == null || gm.IsInSceneTransition || AudioManager.BlockAudioChange || IsGamePausedNow()) return;
                var am = gm.AudioManager;
                if (am == null) return;
                bool swap = CurrentMode == "Godhome" && IsReady;
                MusicCue cue = swap
                    ? (IsSwapCue(_challengeTarget) ? _challengeTarget : GetOrCreateSwapCue(_arenaCue, am))
                    : _arenaCue?.ResolveAlternatives();
                if (cue == null || !HasAudibleChannel(cue))
                {
                    // An arena without a battle cue can use a scene music marker instead.
                    if (!swap && IsSwapCue(_challengeTarget))
                    {
                        _challengeTarget = null;
                        if (IsSwapCue(am.CurrentMusicCue)) am.StopAndClearMusic();
                    }
                    return;
                }

                bool changed = _challengeTarget != cue;
                bool selected = am.CurrentMusicCue == cue;
                bool playing = selected && IsChallengeCuePlaying(am, cue);
                if (!changed && playing)
                {
                    if (!_challengePlaybackConfirmed)
                    {
                        SyncSilksongMusicSliderAndBalance(am, swap);
                        GodhomePlugin.Log.LogInfo($"[Godhome Music] Challenge playback confirmed: {cue.name} ({CurrentMode}).");
                        _challengePlaybackConfirmed = true;
                    }
                    return;
                }

                _challengeTarget = cue;
                _challengePlaybackConfirmed = false;
                _reapplying = true;
                try
                {
                    // AudioManager records the cue before scheduling its channels.
                    // Allow one check interval, then clear a stalled same-cue request.
                    if (!selected || (!changed && !playing))
                    {
                        if (selected) am.StopAndClearMusic();
                        am.ApplyMusicCue(cue, 0f, 0f, applySnapshot: false);
                    }
                    var snapshot = swap ? cue.Snapshot : _challengeBattle.snapshotStart ?? cue.Snapshot;
                    if (snapshot != null) am.ApplyMusicSnapshot(snapshot, 0.15f, 0f);
                }
                finally
                {
                    _reapplying = false;
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Music] Custom Challenge music warning: {ex.Message}");
            }
        }

        public static void EnsureFallbackMusicIfSilent(BossEntry boss)
        {
            if (_ensuredFallbackThisFight || boss == null || !IsReady || CurrentMode == "Original")
                return;

            _ensuredFallbackThisFight = true;
            _keepContinuingAcrossNext = false;

            try
            {
                if (!ShouldBossUseGodhomeTheme(boss, null, isFallbackCheck: true))
                    return;

                var am = GameManager.instance?.AudioManager;
                if (am == null) return;
                if (IsSwapCue(am.CurrentMusicCue))
                {
                    if (IsAnyMusicSourcePlaying(am))
                    {
                        EnsureNormalSnapshotAndBalanceForSwap(am);
                        return;
                    }
                    _reapplying = true;
                    try { am.StopAndClearMusic(); }
                    finally { _reapplying = false; }
                }

                MusicCue cue = GetOrCreateSwapCue(am.CurrentMusicCue, am);
                if (cue == null) return;

                _reapplying = true;
                try
                {
                    am.ApplyMusicCue(cue, 0f, 0f, applySnapshot: false);
                    var mixer = AmMusicMixerField?.GetValue(am) as AudioMixer;
                    var normal = mixer != null ? mixer.FindSnapshot("Normal") : null;
                    if (normal != null)
                        am.ApplyMusicSnapshot(normal, 0.25f, 0f);
                    SyncSilksongMusicSliderAndBalance(am, isSwapTrack: true);
                }
                finally
                {
                    _reapplying = false;
                }
                GodhomePlugin.Log.LogInfo($"[Godhome Music] Started Godhome battle theme for '{boss.DisplayName}'.");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Music] Fallback start warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Ensures Silksong's Music Volume slider is ALWAYS applied to the mixer (fixes full-volume bug until
        /// the player touches the menu slider) and balances godhome.mp3's mastered loudness to match Silksong's OST!
        /// </summary>
        public static void SyncSilksongMusicSliderAndBalance(AudioManager am, bool isSwapTrack)
        {
            try
            {
                var gm = GameManager.instance;
                if (gm?.ui?.musicSlider != null)
                {
                    gm.ui.musicSlider.RefreshValueFromSettings();
                }

                if (am != null && AmMusicSourcesField?.GetValue(am) is AudioSource[] sources)
                {
                    float targetScale = isSwapTrack ? 0.65f : 1.0f;
                    for (int i = 0; i < sources.Length; i++)
                    {
                        if (sources[i] != null)
                            sources[i].volume = targetScale;
                    }
                }
            }
            catch { }
        }

        public static void RouteArenaAudioSources(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            try
            {
                var gm = GameManager.instance;
                var am = gm?.AudioManager;
                var mgr = GodhomeManager.Instance;
                bool overrideBossMusic = mgr != null && mgr.IsInGodhomeFight && mgr.CurrentBoss != null &&
                                         IsReady && ShouldBossUseGodhomeTheme(mgr.CurrentBoss, null, isFallbackCheck: true);
                AudioMixer amMusicMixer = am != null ? AmMusicMixerField?.GetValue(am) as AudioMixer : null;
                HashSet<AudioSource> amMusicSet = null;
                if (overrideBossMusic && am != null && AmMusicSourcesField?.GetValue(am) is AudioSource[] mSrcs)
                {
                    amMusicSet = new HashSet<AudioSource>();
                    for (int i = 0; i < mSrcs.Length; i++)
                        if (mSrcs[i] != null) amMusicSet.Add(mSrcs[i]);
                }

                var sfxGroup = Hk1Bridge.GetSilksongSfxMixerGroup(acrossScenes: false);
                AudioMixerGroup musicGroup = null;
                if (gm?.ui?.musicSlider != null)
                {
                    var mMixer = SliderMasterMixerField?.GetValue(gm.ui.musicSlider) as AudioMixer;
                    if (mMixer != null)
                    {
                        var groups = mMixer.FindMatchingGroups("Music");
                        if (groups != null && groups.Length > 0) musicGroup = groups[0];
                        else
                        {
                            groups = mMixer.FindMatchingGroups("Master");
                            if (groups != null && groups.Length > 0) musicGroup = groups[0];
                        }
                    }
                }

                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (var src in root.GetComponentsInChildren<AudioSource>(true))
                    {
                        if (src == null || src.outputAudioMixerGroup == null) continue;
                        var grp = src.outputAudioMixerGroup;

                        if (overrideBossMusic && amMusicMixer != null && grp.audioMixer == amMusicMixer &&
                            (amMusicSet == null || !amMusicSet.Contains(src)))
                        {
                            src.Stop();
                            continue;
                        }

                        if (grp.audioMixer != null && grp.audioMixer.name == "Master" &&
                            grp.name.IndexOf("Cinematic", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            if (grp.name.IndexOf("Music", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (musicGroup != null) src.outputAudioMixerGroup = musicGroup;
                            }
                            else if (sfxGroup != null)
                            {
                                src.outputAudioMixerGroup = sfxGroup;
                            }
                        }
                    }
                }

                // Always refresh music slider volume when entering a boss arena!
                gm?.ui?.musicSlider?.RefreshValueFromSettings();
            }
            catch { }
        }

        private static IEnumerator ExtractAndLoadMusicRoutine()
        {
            // Defer extraction slightly off startup so game boot is 100% instant!
            yield return new WaitForSecondsRealtime(0.75f);

            var extractTask = Task.Run(() =>
            {
                string cacheDir = Path.Combine(Paths.BepInExRootPath, "cache", "SilkSongGodHome");
                Directory.CreateDirectory(cacheDir);
                string path = Path.Combine(cacheDir, "godhome.mp3");

                using Stream res = typeof(GodhomeBossMusic).Assembly.GetManifestResourceStream(MusicResourceName);
                if (res == null) return null;

                bool needWrite = !File.Exists(path) || new FileInfo(path).Length != res.Length;
                if (needWrite)
                {
                    using var fs = File.Create(path);
                    res.CopyTo(fs);
                }
                return path;
            });

            while (!extractTask.IsCompleted)
                yield return null;

            if (extractTask.IsFaulted || string.IsNullOrEmpty(extractTask.Result) || !File.Exists(extractTask.Result))
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Music] Cache extract failed: {extractTask.Exception?.GetBaseException().Message}");
                yield break;
            }

            string cachePath = extractTask.Result;

            using var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(cachePath).AbsoluteUri, AudioType.MPEG);
            if (req.downloadHandler is DownloadHandlerAudioClip dh)
            {
                dh.streamAudio = false;
                dh.compressed = true;
            }

            yield return req.SendWebRequest();

            try
            {
                if (req.result == UnityWebRequest.Result.Success)
                {
                    AudioClip loaded = DownloadHandlerAudioClip.GetContent(req);
                    if (loaded != null && loaded.length > 0f)
                    {
                        loaded.name = "Godhome_Battle_Theme";
                        loaded.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        _clip = loaded;
                        GodhomePlugin.Log.LogInfo($"[Godhome Music] Loaded Godhome battle theme ({loaded.length:F1}s, {loaded.frequency}Hz).");
                        yield break;
                    }
                }
                GodhomePlugin.Log.LogWarning($"[Godhome Music] Could not decode godhome.mp3: {req.error ?? req.result.ToString()}");
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[Godhome Music] Load error: {ex.Message}");
            }
        }

        private static MusicCue GetOrCreateSwapCue(MusicCue original, AudioManager am = null)
        {
            if (_clip == null) return null;
            if (_swapCue == null)
            {
                _swapCue = ScriptableObject.CreateInstance<MusicCue>();
                _swapCue.name = "Godhome Battle";
                _swapCue.hideFlags = HideFlags.DontUnloadUnusedAsset;
                var main = new MusicCue.MusicChannelInfo();
                InfoClipField?.SetValue(main, _clip);
                ChannelInfosField?.SetValue(_swapCue, new[] { main });
                CueEventNameField?.SetValue(_swapCue, "Godhome");
            }
            var mixer = am != null ? AmMusicMixerField?.GetValue(am) as AudioMixer : null;
            var normal = mixer != null ? mixer.FindSnapshot("Normal") : null;
            CueSnapshotField?.SetValue(_swapCue, normal ?? original?.Snapshot);
            if (original != null)
            {
                _swappedFrom = original;
            }
            return _swapCue;
        }

        private static bool ShouldBossUseGodhomeTheme(BossEntry boss, MusicCue resolvedCue, bool isFallbackCheck)
        {
            if (boss == null || CurrentMode == "Original") return false;
            if (resolvedCue != null && IsSwapCue(resolvedCue)) return false;

            if (CurrentMode == "Godhome")
            {
                return isFallbackCheck || HasAudibleChannel(resolvedCue);
            }

            if (CurrentMode == "AllNonUnique")
            {
                if (BossesWithUniqueTheme.Contains(boss.Id)) return false;
                return isFallbackCheck || HasAudibleChannel(resolvedCue);
            }

            return false;
        }

        private static bool HasAudibleChannel(MusicCue cue)
        {
            if (cue == null) return false;
            var infos = ChannelInfosField?.GetValue(cue) as MusicCue.MusicChannelInfo[];
            return infos != null && infos.Any(i => i != null && i.IsEnabled);
        }

        private static bool IsCalledByCustomSceneManager()
        {
            try
            {
                var frames = new StackTrace(2, false).GetFrames();
                if (frames == null) return false;
                int limit = Math.Min(frames.Length, 10);
                for (int i = 0; i < limit; i++)
                {
                    Type t = frames[i].GetMethod()?.DeclaringType;
                    if (t != null && (t == typeof(CustomSceneManager) || t.DeclaringType == typeof(CustomSceneManager)))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static void ReapplyLive()
        {
            if (_challengeBattle != null)
            {
                _nextChallengeMusicCheck = 0f;
                CheckChallengeMusic();
                return;
            }
            try
            {
                var mgr = GodhomeManager.Instance;
                var am = GameManager.instance?.AudioManager;
                if (mgr == null || am == null || !mgr.IsInGodhomeFight || mgr.CurrentBoss == null) return;

                MusicCue cur = am.CurrentMusicCue;
                if (IsSwapCue(cur))
                {
                    if (_swappedFrom != null && !ShouldBossUseGodhomeTheme(mgr.CurrentBoss, _swappedFrom, false))
                    {
                        _keepContinuingAcrossNext = false;
                        _reapplying = true;
                        try
                        {
                            am.ApplyMusicCue(_swappedFrom, 0f, 0f, applySnapshot: false);
                            SyncSilksongMusicSliderAndBalance(am, isSwapTrack: false);
                        }
                        finally { _reapplying = false; }
                    }
                }
                else if (IsReady && ShouldBossUseGodhomeTheme(mgr.CurrentBoss, cur, isFallbackCheck: true))
                {
                    MusicCue swap = GetOrCreateSwapCue(cur, am);
                    if (swap != null)
                    {
                        _reapplying = true;
                        try
                        {
                            am.ApplyMusicCue(swap, 0f, 0f, applySnapshot: false);
                            var mixer = AmMusicMixerField?.GetValue(am) as AudioMixer;
                            var normal = mixer != null ? mixer.FindSnapshot("Normal") : null;
                            if (normal != null) am.ApplyMusicSnapshot(normal, 0.1f, 0f);
                            SyncSilksongMusicSliderAndBalance(am, isSwapTrack: true);
                        }
                        finally { _reapplying = false; }
                    }
                }
            }
            catch { }
        }

        // ==================== HARMONY HOOK IMPLEMENTATIONS ====================

        internal static bool BeforeApplyMusicCue(AudioManager am, ref MusicCue musicCue)
        {
            try
            {
                if (_reapplying || AudioManager.BlockAudioChange) return true;
                var mgr = GodhomeManager.Instance;
                if (mgr == null || !GodhomeManager.IsGodhomeModeActive) return true;

                var runner = Challenge.ChallengeRoomRunner.Instance;
                if (runner != null && runner.IsPlaying)
                {
                    if (_challengeBattle != null && _challengeBattle.musicCueStart == null &&
                        musicCue != null && !IsSwapCue(musicCue) && HasAudibleChannel(musicCue))
                        _arenaCue = musicCue;
                    if (CurrentMode != "Godhome" || !IsReady) return true;
                    if (ProtectChallengeTheme) return IsSwapCue(musicCue);
                    // A native BattleScene can request its cue just before WaveStarted.
                    if (runner.ActiveBattleScene != null && musicCue != null && musicCue == runner.ActiveBattleScene.musicCueStart)
                        musicCue = GetOrCreateSwapCue(musicCue, am) ?? musicCue;
                    return true;
                }

                if (_holdingFinalBossMusic && am != null && am.CurrentMusicCue != null)
                {
                    if (musicCue == null) return false;
                    MusicCue heldResolved = musicCue.ResolveAlternatives();
                    if (heldResolved == null || !HasAudibleChannel(heldResolved)) return false;
                    if (IsCalledByCustomSceneManager() || mgr.CurrentBoss == null) return false;
                }

                if (mgr.CurrentBoss == null) return true;

                bool inFightOrVictory = mgr.State == GodhomeRunState.TransitioningToBoss ||
                                        mgr.State == GodhomeRunState.FightingBoss ||
                                        mgr.State == GodhomeRunState.BossVictoryDelay;
                if (!inFightOrVictory) return true;

                bool won = mgr.State == GodhomeRunState.BossVictoryDelay;
                bool swapCurrentlyActive = IsSwapCue(am.CurrentMusicCue);
                bool protectSwap = swapCurrentlyActive && (_keepContinuingAcrossNext || ShouldProtectSwapCueInFight(mgr));
                bool holdFinal = _holdingFinalBossMusic && am.CurrentMusicCue != null;
                bool protectCurrent = protectSwap || holdFinal;

                if (musicCue == null)
                    return !protectCurrent;

                string scene = GameManager.instance?.GetSceneNameString() ?? "";
                bool inBossScene = string.Equals(scene, mgr.CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase);

                if (swapCurrentlyActive && _keepContinuingAcrossNext &&
                    (won || !inBossScene || IsCalledByCustomSceneManager()))
                {
                    return false;
                }

                if (!inBossScene) return true;

                MusicCue resolved = musicCue.ResolveAlternatives();
                bool fromScene = IsCalledByCustomSceneManager();

                if (protectCurrent && (resolved == null || !HasAudibleChannel(resolved)))
                    return false;

                // Fix Silksong boss music timing: block late CustomSceneManager ambient music
                // if the boss has ALREADY applied its own battle cue in this fight!
                if (!won && fromScene && _trackedSerial == _fightSerial &&
                    _fightCue != null && _fightCueScene == scene && am.CurrentMusicCue == _fightCue)
                {
                    return false;
                }

                if (resolved == null) return true;
                if (won && protectCurrent) return false;

                MusicCue applied = resolved;
                bool swapped = false;
                if (!won && IsReady && ShouldBossUseGodhomeTheme(mgr.CurrentBoss, resolved, isFallbackCheck: false))
                {
                    if (swapCurrentlyActive && IsAnyMusicSourcePlaying(am))
                    {
                        _keepContinuingAcrossNext = false;
                        EnsureNormalSnapshotAndBalanceForSwap(am);
                        if (!fromScene && !_reapplying)
                        {
                            _fightCue = _swapCue;
                            _fightCueScene = scene;
                        }
                        return false;
                    }

                    MusicCue swap = GetOrCreateSwapCue(resolved, am);
                    if (swap != null)
                    {
                        applied = swap;
                        musicCue = swap;
                        _keepContinuingAcrossNext = false;
                        swapped = true;
                    }
                }
                else if (!won && !fromScene && _keepContinuingAcrossNext && HasAudibleChannel(resolved))
                {
                    _keepContinuingAcrossNext = false;
                }
                SyncSilksongMusicSliderAndBalance(am, swapped || IsSwapCue(applied));

                if (!fromScene && !_reapplying)
                {
                    _fightCue = applied;
                    _fightCueScene = scene;
                }
            }
            catch { }
            return true;
        }

        internal static bool BeforeApplyMusicSnapshot(AudioManager am, AudioMixerSnapshot snapshot)
        {
            try
            {
                if (_reapplying || snapshot == null) return true;
                if (ProtectChallengeTheme && !IsGamePausedNow())
                    return IsNormalOrPauseSnapshotName(snapshot.name);
                var mgr = GodhomeManager.Instance;
                if (mgr == null || !GodhomeManager.IsGodhomeModeActive) return true;

                if (_holdingFinalBossMusic && am != null && am.CurrentMusicCue != null)
                {
                    if (IsSwapCue(am.CurrentMusicCue) && !IsGamePausedNow() && !IsNormalOrPauseSnapshotName(snapshot.name))
                        return false;
                    if (IsSilencingSnapshotName(snapshot.name))
                        return false;
                }

                if (mgr.CurrentBoss == null) return true;

                bool inFightOrVictory = mgr.State == GodhomeRunState.TransitioningToBoss ||
                                        mgr.State == GodhomeRunState.FightingBoss ||
                                        mgr.State == GodhomeRunState.BossVictoryDelay;
                if (!inFightOrVictory) return true;

                bool swapCurrentlyActive = IsSwapCue(am.CurrentMusicCue);
                bool protectSwap = swapCurrentlyActive && (_keepContinuingAcrossNext || ShouldProtectSwapCueInFight(mgr));

                string scene = GameManager.instance?.GetSceneNameString() ?? "";
                bool inBossScene = string.Equals(scene, mgr.CurrentBoss.SceneName, StringComparison.OrdinalIgnoreCase);

                if (swapCurrentlyActive && _keepContinuingAcrossNext && !inBossScene)
                {
                    return false;
                }

                if (swapCurrentlyActive && !IsGamePausedNow() && !IsNormalOrPauseSnapshotName(snapshot.name))
                {
                    EnsureNormalSnapshotAndBalanceForSwap(am);
                    return false;
                }

                if (_holdingFinalBossMusic && am.CurrentMusicCue != null && IsSilencingSnapshotName(snapshot.name))
                {
                    return false;
                }

                if (protectSwap &&
                    (IsSilencingSnapshotName(snapshot.name) || (_keepContinuingAcrossNext && IsCalledByCustomSceneManager())))
                {
                    return false;
                }

                if (!inBossScene)
                    return true;

                bool fromScene = IsCalledByCustomSceneManager();
                if (mgr.State != GodhomeRunState.BossVictoryDelay && fromScene &&
                    _trackedSerial == _fightSerial && _fightSnapshot != null && _fightSnapshotScene == scene)
                {
                    return false;
                }

                if (!fromScene)
                {
                    _fightSnapshot = snapshot;
                    _fightSnapshotScene = scene;
                }
            }
            catch { }
            return true;
        }

        internal static bool BeforeSnapshotTransitionTo(AudioMixerSnapshot snapshot, float timeToReach)
        {
            try
            {
                if (_reapplying || snapshot == null) return true;
                var mgr = GodhomeManager.Instance;
                if (mgr == null || !GodhomeManager.IsGodhomeModeActive || (!mgr.IsInGodhomeFight && !_holdingFinalBossMusic && !ProtectChallengeTheme)) return true;

                var am = GameManager.instance?.AudioManager;
                if (am == null) return true;
                var musicMixer = AmMusicMixerField?.GetValue(am) as AudioMixer;
                if (musicMixer == null || snapshot.audioMixer != musicMixer) return true;

                bool swapCurrentlyActive = IsSwapCue(am.CurrentMusicCue);
                if (swapCurrentlyActive && !IsGamePausedNow() && !IsNormalOrPauseSnapshotName(snapshot.name))
                {
                    var normal = musicMixer.FindSnapshot("Normal");
                    if (normal != null)
                    {
                        _reapplying = true;
                        try { normal.TransitionTo(timeToReach); }
                        finally { _reapplying = false; }
                    }
                    return false;
                }

                bool protectSwap = swapCurrentlyActive && (_keepContinuingAcrossNext || ShouldProtectSwapCueInFight(mgr));
                if ((protectSwap || _holdingFinalBossMusic) && IsSilencingSnapshotName(snapshot.name))
                {
                    return false;
                }
            }
            catch { }
            return true;
        }

        internal static bool BeforeStopAndClearMusic(AudioManager am)
        {
            try
            {
                if (_reapplying || am == null) return true;
                if (ProtectChallengeTheme && IsSwapCue(am.CurrentMusicCue)) return false;
                if (_holdingFinalBossMusic) return false;
                if (!IsSwapCue(am.CurrentMusicCue)) return true;
                var mgr = GodhomeManager.Instance;
                if (mgr == null || !GodhomeManager.IsGodhomeModeActive || !mgr.IsInGodhomeFight) return true;

                if (_keepContinuingAcrossNext || ShouldProtectSwapCueInFight(mgr))
                    return false;
            }
            catch { }
            return true;
        }

        internal static bool BeforeMixerTransitionToSnapshots(AudioMixer mixer, AudioMixerSnapshot[] snapshots, float[] weights, float timeToReach)
        {
            try
            {
                if (_reapplying || mixer == null || snapshots == null || weights == null) return true;
                var mgr = GodhomeManager.Instance;
                if (mgr == null || !GodhomeManager.IsGodhomeModeActive || (!mgr.IsInGodhomeFight && !_holdingFinalBossMusic && !ProtectChallengeTheme)) return true;

                var am = GameManager.instance?.AudioManager;
                if (am == null) return true;
                var musicMixer = AmMusicMixerField?.GetValue(am) as AudioMixer;
                if (musicMixer == null || mixer != musicMixer) return true;

                bool swapCurrentlyActive = IsSwapCue(am.CurrentMusicCue);
                bool protectSwap = swapCurrentlyActive && (_keepContinuingAcrossNext || ShouldProtectSwapCueInFight(mgr));
                int count = Math.Min(snapshots.Length, weights.Length);
                for (int i = 0; i < count; i++)
                {
                    if (weights[i] <= 0.01f || snapshots[i] == null) continue;
                    string snapName = snapshots[i].name;
                    if (swapCurrentlyActive && !IsGamePausedNow() && !IsNormalOrPauseSnapshotName(snapName))
                    {
                        var normal = musicMixer.FindSnapshot("Normal");
                        if (normal != null)
                        {
                            _reapplying = true;
                            try { normal.TransitionTo(timeToReach); }
                            finally { _reapplying = false; }
                        }
                        return false;
                    }
                    if ((protectSwap || _holdingFinalBossMusic) && IsSilencingSnapshotName(snapName))
                        return false;
                }
            }
            catch { }
            return true;
        }
    }

    [HarmonyPatch]
    public static class GodhomeBossMusicPatches
    {
        [HarmonyPatch(typeof(AudioManager), nameof(AudioManager.ApplyMusicCue))]
        [HarmonyPrefix]
        public static bool AudioManager_ApplyMusicCue_Prefix(AudioManager __instance, ref MusicCue musicCue)
        {
            return GodhomeBossMusic.BeforeApplyMusicCue(__instance, ref musicCue);
        }

        [HarmonyPatch(typeof(AudioManager), nameof(AudioManager.ApplyMusicSnapshot),
            new[] { typeof(AudioMixerSnapshot), typeof(float), typeof(float), typeof(bool) })]
        [HarmonyPrefix]
        public static bool AudioManager_ApplyMusicSnapshot_Prefix(AudioManager __instance, AudioMixerSnapshot snapshot)
        {
            return GodhomeBossMusic.BeforeApplyMusicSnapshot(__instance, snapshot);
        }

        [HarmonyPatch(typeof(AudioMixerSnapshot), nameof(AudioMixerSnapshot.TransitionTo))]
        [HarmonyPrefix]
        public static bool AudioMixerSnapshot_TransitionTo_Prefix(AudioMixerSnapshot __instance, float timeToReach)
        {
            return GodhomeBossMusic.BeforeSnapshotTransitionTo(__instance, timeToReach);
        }

        [HarmonyPatch(typeof(AudioManager), nameof(AudioManager.StopAndClearMusic))]
        [HarmonyPrefix]
        public static bool AudioManager_StopAndClearMusic_Prefix(AudioManager __instance)
        {
            return GodhomeBossMusic.BeforeStopAndClearMusic(__instance);
        }

        [HarmonyPatch(typeof(AudioMixer), nameof(AudioMixer.TransitionToSnapshots),
            new[] { typeof(AudioMixerSnapshot[]), typeof(float[]), typeof(float) })]
        [HarmonyPrefix]
        public static bool AudioMixer_TransitionToSnapshots_Prefix(AudioMixer __instance, AudioMixerSnapshot[] snapshots, float[] weights, float timeToReach)
        {
            return GodhomeBossMusic.BeforeMixerTransitionToSnapshots(__instance, snapshots, weights, timeToReach);
        }
    }
}
