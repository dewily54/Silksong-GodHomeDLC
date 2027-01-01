// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SilkSongGodHome.Data;
using SilkSongGodHome.Hk1;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Challenge
{
    public class JournalEnemyEntry
    {
        public string JournalId;
        public string DisplayName;
        public Sprite IconSprite;
        public EnemyJournalRecord Record;
        public bool IsBossLike;
    }

    public class HarvestedEnemyTemplate
    {
        public string JournalId;
        public string DisplayName;
        public string DonorScene;
        public string SourceObjectName;
        public GameObject PrefabClone;
        public GameObject EncounterRoot;
        internal Transform StagArena;
        public EnemyJournalRecord Record;
        public int BaseHp;
        public Vector3 OriginalWorldScale = Vector3.one;
        public bool FromBattleWave;
        public int QualityRank;
        public int AuthoredDefaultClipId = -1;
        public float AuthoredLocalZ;
    }

    internal sealed class SpawnAnchorCleanup : MonoBehaviour
    {
        public GameObject Anchor;
        private void OnDestroy()
        {
            if (Anchor != null)
            {
                try { Destroy(Anchor); } catch { }
            }
        }
    }

    /// <summary>
    /// Attached to wave enemies
    /// that stay inactive inside their BattleWave until BattleWave.WaveStarted triggers their custom arrival routine.
    /// </summary>
    public sealed class CustomWaveSpawnDriver : MonoBehaviour
    {
        public ChallengeEnemySpawn Spawn;
        public Vector3 TargetScale = Vector3.one;
        public ChallengeSpawnStyle Style;
        public Bounds ArenaBounds;
        public bool HasNativeBgFsm;
        public float NativeBgZ;
        public bool PreHideRootMr;
        public bool Launched;
        internal ChallengeDancerEncounter Encounter;
        internal GameObject StagLayout;
        internal float SafeUntil;
        private bool _retiring;

        internal void Retire()
        {
            if (_retiring) return;
            _retiring = true;
            foreach (var source in GetComponentsInChildren<AudioSource>(false))
                if (source.loop && source.isPlaying) source.Stop();
            Destroy(StagLayout != null ? StagLayout : gameObject, 5f);
        }
    }

    /// <summary>
    /// Handles delayed entrance states only. Leave subsequent combat and defensive
    /// states to the enemy's own AI.
    /// </summary>
    public sealed class ChallengeEnemyReadinessGuard : MonoBehaviour
    {
        public Vector3 TargetArenaPos;
        public bool IsVoid;
        public bool WaveActivated;
        public bool DeferUntilCustomSpawnDone;
        internal PlayMakerFSM ClapperLanding;

        private float _waveTimer;
        private float _hiddenTimer;
        private bool _appliedVoid;
        private bool _forcedUnhide;
        private int _posCorrections;
        private HealthManager _hm;
        private MeshRenderer _rootMr;
        private Collider2D _rootCol;

        private readonly HashSet<PlayMakerFSM> _alerted = new HashSet<PlayMakerFSM>();
        private readonly HashSet<PlayMakerFSM> _awakened = new HashSet<PlayMakerFSM>();
        internal bool CanTrackHero => WaveActivated && !DeferUntilCustomSpawnDone && gameObject.activeInHierarchy &&
            (_hm == null || (!_hm.isDead && _hm.hp > 0));

        public void NotifyWaveActivated()
        {
            WaveActivated = true;
            ChallengeAggro.Register(this);
            _waveTimer = 0f;
        }

        private void Update()
        {
            if (!WaveActivated || DeferUntilCustomSpawnDone)
                return;

            if (_hm == null)
                _hm = GetComponent<HealthManager>() ?? GetComponentInChildren<HealthManager>(true);
            if (_rootMr == null)
                _rootMr = GetComponent<MeshRenderer>();
            if (_rootCol == null)
                _rootCol = GetComponent<Collider2D>();

            if (_hm != null && (_hm.isDead || _hm.hp <= 0))
            {
                enabled = false;
                return;
            }

            _waveTimer += Time.deltaTime;
            if (_waveTimer >= 4f)
            {
                enabled = false;
                return;
            }

            // The custom drop has already reached the floor. The arena variant
            // normally waits above the ceiling and would start a second fall here.
            if (ClapperLanding != null)
            {
                string state = ClapperLanding.ActiveStateName;
                if (state == "Rest" || state == "Drop Antic" || state == "Notify" ||
                    state == "Drop In" || state == "Start Idle" || state == "On-plane Rest")
                {
                    var control = ClapperLanding;
                    ClapperLanding = null;
                    var ground = control.FsmVariables.FindFsmFloat("Ground Y");
                    if (ground != null) ground.Value = TargetArenaPos.y;
                    transform.position = TargetArenaPos;
                    var body = GetComponent<Rigidbody2D>();
                    if (body != null) body.linearVelocity = Vector2.zero;
                    if (_rootMr != null) _rootMr.enabled = true;
                    if (_rootCol != null) _rootCol.enabled = true;
                    control.Fsm.SetState("Enter Land");
                }
                else if (_waveTimer > 2f || state == "Enter Land" || state == "Idle")
                    ClapperLanding = null;
            }

            if (!_appliedVoid && _waveTimer >= 0.03f)
            {
                _appliedVoid = true;
                ChallengeEnemyVault.Instance?.ApplyVoidVfxIfEnabled(gameObject, TargetArenaPos, IsVoid);
            }

            bool anyInEntranceOrDormant = false;
            bool anyInDefendOrBlock = false;
            var fsms = GetComponentsInChildren<PlayMakerFSM>(false);
            for (int i = 0; i < fsms.Length; i++)
            {
                var fsm = fsms[i];
                if (fsm == null || !fsm.enabled || fsm.Fsm == null) continue;
                string st = fsm.ActiveStateName ?? "";
                if (ChallengeEnemyVault.IsEntranceInProgressState(st) || ChallengeEnemyVault.IsDormantStateName(st))
                    anyInEntranceOrDormant = true;
                if (st.IndexOf("Defend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    st.IndexOf("Block", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    st.IndexOf("Shield", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    st.IndexOf("Parry", StringComparison.OrdinalIgnoreCase) >= 0)
                    anyInDefendOrBlock = true;

                // In their original rooms, the crowd or a summoner supplies these
                // signals. Only send an event accepted by the current entry state.
                string signal = null;
                if (st == "Crowd Init") signal = "CROWD IDLE";
                else if (st == "Wait For Call") signal = "CALL BUZZER";
                else if (st == "Hidden" && ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "BATTLER"))
                    signal = "BATTLER";
                else if (ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "DO BATTLE START"))
                    signal = "DO BATTLE START";
                else if (ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "BATTLE START"))
                    signal = "BATTLE START";
                else if (_waveTimer >= 0.22f && ChallengeEnemyVault.IsDormantStateName(st) &&
                         (!ChallengeEnemyVault.IsEntranceInProgressState(st) || st.EndsWith(" Ready", StringComparison.Ordinal)))
                {
                    if (ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "WAKE")) signal = "WAKE";
                    else if (ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "APPEAR")) signal = "APPEAR";
                    else if (ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "TELE IN")) signal = "TELE IN";
                    else if (ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "AWAKE")) signal = "AWAKE";
                }

                // Some actors wait for a local event instead of querying an AlertRange.
                // Wake and alert can be separate states. Trigger each only once per FSM.
                if (signal == null && _waveTimer >= 0.1f && fsm.gameObject == gameObject && st != "Init")
                {
                    if (!_alerted.Contains(fsm) && ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "ALERT"))
                        signal = "ALERT";
                    else if (!_alerted.Contains(fsm) && ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "AGGRO"))
                        signal = "AGGRO";
                    else if (!_awakened.Contains(fsm) && ChallengeEnemyVault.ActiveStateListensForEvent(fsm, "WAKE"))
                        signal = "WAKE";
                }
                if (signal != null && ChallengeEnemyVault.ActiveStateListensForEvent(fsm, signal))
                {
                    if (signal == "WAKE") _awakened.Add(fsm);
                    if (signal == "ALERT" || signal == "AGGRO") _alerted.Add(fsm);
                    fsm.SendEvent(signal);
                }
            }

            // Stop overriding combat colliders once a visible actor has entered play.
            if (_waveTimer > 0.6f && !anyInEntranceOrDormant &&
                _rootMr != null && _rootMr.enabled && _rootCol != null && _rootCol.enabled &&
                _hm != null && _hm.enabled && Mathf.Abs(transform.position.z) <= 0.12f &&
                ClapperLanding == null && gameObject.layer == 11)
            {
                enabled = false;
                return;
            }

            if (_waveTimer < 0.9f && _posCorrections < 2 && Vector2.Distance(transform.position, TargetArenaPos) > 26f)
            {
                transform.position = new Vector3(TargetArenaPos.x, TargetArenaPos.y, transform.position.z);
                _posCorrections++;
            }

            // Once emergence has completed (or after 2.2s max), guarantee Hornet can hit this enemy whenever visible!
            if ((!anyInEntranceOrDormant && _waveTimer >= 0.28f) || _waveTimer >= 2.20f)
            {
                // Guarantee Hornet can hit this enemy continuously whenever visible in combat!
                bool bodyVisible = _rootMr == null || _rootMr.enabled;
                if (bodyVisible)
                {
                    if (ChallengeEnemyVault.IsNonHittableEnemyLayer(gameObject.layer))
                        gameObject.layer = 11; // GlobalEnums.PhysLayers.ENEMIES
                    if (_rootCol != null && !_rootCol.enabled)
                        _rootCol.enabled = true;
                    if (_hm != null && !_hm.enabled)
                        _hm.enabled = true;

                    // Deactivate any leftover scenery "Sleep Collider" child so it never steals or blocks nail hits
                    Transform sleepCol = transform.Find("Sleep Collider");
                    if (sleepCol != null && sleepCol.gameObject.activeSelf)
                        sleepCol.gameObject.SetActive(false);

                    // Clamp any stuck evasionByHitRemaining timer so HealthManager.Hit never ignores follow-up hits
                    if (_hm != null)
                    {
                        try
                        {
                            if (ChallengeEnemyVault.HmEvasionRemainingField?.GetValue(_hm) is float evRem && evRem > 0.35f)
                                ChallengeEnemyVault.HmEvasionRemainingField.SetValue(_hm, 0.10f);
                        }
                        catch { }
                    }
                }

                if (_waveTimer >= 1.50f && !anyInEntranceOrDormant && Mathf.Abs(transform.position.z) > 0.12f)
                {
                    var p = transform.position;
                    transform.position = new Vector3(p.x, p.y, 0f);
                }

                if (_waveTimer >= 2.20f && _hm != null && !anyInDefendOrBlock && bodyVisible)
                {
                    try
                    {
                        if (ChallengeEnemyVault.HmInvincibleField?.GetValue(_hm) is bool inv && inv)
                            ChallengeEnemyVault.HmInvincibleField.SetValue(_hm, false);
                    }
                    catch { }
                }
            }

            // Last-resort failsafe ONLY if an enemy remains hidden continuously for 3.4s
            if (_rootMr != null && !_rootMr.enabled)
            {
                _hiddenTimer += Time.deltaTime;
                if (!_forcedUnhide && _hiddenTimer >= 3.4f)
                {
                    _forcedUnhide = true;
                    _rootMr.enabled = true;
                    if (_rootCol != null) _rootCol.enabled = true;
                    if (_hm != null && !_hm.enabled) _hm.enabled = true;
                    if (ChallengeEnemyVault.IsNonHittableEnemyLayer(gameObject.layer))
                        gameObject.layer = 11;
                    var rb = GetComponent<Rigidbody2D>();
                    if (rb != null) rb.simulated = true;
                    var p = transform.position;
                    transform.position = new Vector3(
                        Vector2.Distance(p, TargetArenaPos) > 24f ? TargetArenaPos.x : p.x,
                        Vector2.Distance(p, TargetArenaPos) > 24f ? TargetArenaPos.y : p.y,
                        0f);
                    foreach (var fsm in fsms)
                        ChallengeEnemyVault.SendFirstMatchingEvent(fsm, "BATTLE START", "TELE IN", "APPEAR", "WAKE", "ENTER", "ALERT", "START");
                }
            }
            else
            {
                _hiddenTimer = 0f;
            }
        }
    }

    public partial class ChallengeEnemyVault : MonoBehaviour
    {
        public static ChallengeEnemyVault Instance { get; private set; }

        private static readonly FieldInfo EdeJournalRecordField =
            AccessTools.Field(typeof(EnemyDeathEffects), "journalRecord");
        private static readonly FieldInfo EdeDoNotSetHasKilledField =
            AccessTools.Field(typeof(EnemyDeathEffects), "doNotSetHasKilled");
        private static readonly FieldInfo HmBattleSceneField =
            AccessTools.Field(typeof(HealthManager), "battleScene");
        private static readonly FieldInfo HmInitHpField =
            AccessTools.Field(typeof(HealthManager), "initHp");
        private static readonly FieldInfo HmNotifiedBattleSceneField =
            AccessTools.Field(typeof(HealthManager), "notifiedBattleScene");
        private static readonly FieldInfo HmSmallGeoField =
            AccessTools.Field(typeof(HealthManager), "smallGeoDrops");
        private static readonly FieldInfo HmMediumGeoField =
            AccessTools.Field(typeof(HealthManager), "mediumGeoDrops");
        private static readonly FieldInfo HmLargeGeoField =
            AccessTools.Field(typeof(HealthManager), "largeGeoDrops");
        private static readonly FieldInfo HmLargeSmoothGeoField =
            AccessTools.Field(typeof(HealthManager), "largeSmoothGeoDrops");
        private static readonly FieldInfo HmShardDropsField =
            AccessTools.Field(typeof(HealthManager), "shellShardDrops");
        internal static readonly FieldInfo HmInvincibleField =
            AccessTools.Field(typeof(HealthManager), "invincible");
        internal static readonly FieldInfo HmInvincibleDirField =
            AccessTools.Field(typeof(HealthManager), "invincibleFromDirection");
        internal static readonly FieldInfo HmEvasionRemainingField =
            AccessTools.Field(typeof(HealthManager), "evasionByHitRemaining");

        // BlackThreadState (Void) reflection cache
        private static readonly FieldInfo BtsForceField = AccessTools.Field(typeof(BlackThreadState), "force");
        private static readonly FieldInfo BtsStartThreadedField = AccessTools.Field(typeof(BlackThreadState), "startThreaded");
        private static readonly FieldInfo BtsStartAlreadyField = AccessTools.Field(typeof(BlackThreadState), "startAlreadyBlackThreadedOnEnable");
        private static readonly FieldInfo BtsWillBeThreadedField = AccessTools.Field(typeof(BlackThreadState), "willBeThreaded");
        private static readonly FieldInfo BtsIsThreadedField = AccessTools.Field(typeof(BlackThreadState), "isThreaded");
        private static readonly FieldInfo BtsIsWorldField = AccessTools.Field(typeof(BlackThreadState), "isBlackThreadWorld");
        private static readonly MethodInfo BtsResetThreadedMethod = AccessTools.Method(typeof(BlackThreadState), "ResetThreaded");
        private static readonly MethodInfo BtsSetAmountMethod = AccessTools.Method(typeof(BlackThreadState), "SetBlackThreadAmount");
        private static readonly MethodInfo BtsUpdateFxMethod = AccessTools.Method(typeof(BlackThreadState), "UpdateBlackThreadEffects");
        private static readonly HashSet<string> ConditionalActivatorNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "ActivateIfPlayerdataTrue",
            "ActivateIfPlayerdataFalse",
            "DeactivateIfPlayerdataTrue",
            "DeactivateIfPlayerdataFalse",
            "DeactivateIfPlayerdataFalseDelayed",
            "DeactivateOnHeroRespawnPoint",
            "DropRecycle"
        };

        private GameObject _vaultRoot;
        private static Sprite _shadowPuffSprite;
        private static Sprite _pebbleSprite;
        private static AudioClip _bgLeapClip;
        private static AudioClip _ceilingDustClip;
        private static AudioClip _dropWhistleClip;
        private static AudioClip _landThudClip;
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");
        private readonly List<JournalEnemyEntry> _journalEntries = new List<JournalEnemyEntry>();
        private bool _journalBuilt;
        private readonly Dictionary<string, HarvestedEnemyTemplate> _templates =
            new Dictionary<string, HarvestedEnemyTemplate>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _harvestedScenes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AsyncOperationHandle<SceneInstance>> _donorHandles =
            new Dictionary<string, AsyncOperationHandle<SceneInstance>>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<JournalEnemyEntry> JournalEntries
        {
            get
            {
                EnsureJournalCatalog();
                return _journalEntries;
            }
        }

        public int HarvestedCount => _templates.Count;
        public bool IsSceneHarvested(string sceneName) =>
            !string.IsNullOrEmpty(sceneName) && _harvestedScenes.Contains(sceneName);
        public bool HasTemplate(string journalId) =>
            !string.IsNullOrEmpty(journalId) && !ChallengeEnemySources.Unsupported(journalId) && _templates.ContainsKey(journalId);
        public HarvestedEnemyTemplate GetTemplate(string journalId) =>
            (HasTemplate(journalId) && _templates.TryGetValue(journalId, out var t)) ? t : null;

        private void Awake()
        {
            Instance = this;
            _vaultRoot = new GameObject("Godhome_ChallengeEnemyVault");
            DontDestroyOnLoad(_vaultRoot);
            _vaultRoot.SetActive(false);
        }

        public void EnsureJournalCatalog()
        {
            if (_journalBuilt && _journalEntries.Count > 0) return;
            _journalEntries.Clear();

            try
            {
                var bossNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var b in BossCatalog.AllBosses)
                {
                    if (!string.IsNullOrEmpty(b.DisplayName))
                        bossNames.Add(b.DisplayName.Trim());
                }

                var records = EnemyJournalManager.GetAllEnemies();
                if (records != null && records.Count > 0)
                {
                    for (int i = 0; i < records.Count; i++)
                    {
                        var rec = records[i];
                        if (rec == null || string.IsNullOrEmpty(rec.name)) continue;

                        string display = rec.name;
                        try
                        {
                            string loc = rec.DisplayName.ToString();
                            if (!string.IsNullOrWhiteSpace(loc) && !loc.StartsWith("#!"))
                                display = loc.Trim();
                        }
                        catch { }

                        Sprite icon = null;
                        try { icon = rec.IconSprite != null ? rec.IconSprite : rec.EnemySprite; } catch { }

                        display = ChallengeEnemySources.DisplayName(rec.name, display);
                        bool clockwork = rec.name == "Clockwork Dancer";
                        bool isBossLike = clockwork || bossNames.Contains(display) || ChallengeEnemySources.Unsupported(rec.name)
                            || ChallengeDancerSpec.NeedsLayout(rec.name) || rec.name == "Song Knight";
                        if (isBossLike) ChallengeEnemySources.RegisterBoss(rec.name);
                        _journalEntries.Add(new JournalEnemyEntry
                        {
                            JournalId = clockwork ? ChallengeDancerSpec.Cogwork : rec.name,
                            DisplayName = display,
                            IconSprite = icon,
                            Record = rec,
                            IsBossLike = isBossLike
                        });
                    }

                    if (!_journalEntries.Exists(e => e.JournalId == ChallengeDancerSpec.Cogwork))
                        _journalEntries.Add(new JournalEnemyEntry
                        {
                            JournalId = ChallengeDancerSpec.Cogwork, DisplayName = "Cogwork Dancers", IsBossLike = true,
                            IconSprite = Hk1WorkshopStatues.GetUiPortraitForBoss(BossCatalog.GetById("cogwork_dancers"))
                        });
                    _journalEntries.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                    _journalBuilt = true;
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] EnsureJournalCatalog warning: {ex.Message}");
            }
        }

        public JournalEnemyEntry FindJournalEntry(string journalId)
        {
            EnsureJournalCatalog();
            if (string.IsNullOrEmpty(journalId)) return null;
            for (int i = 0; i < _journalEntries.Count; i++)
            {
                if (string.Equals(_journalEntries[i].JournalId, journalId, StringComparison.OrdinalIgnoreCase))
                    return _journalEntries[i];
            }
            return null;
        }

        public static void DrawSpriteInRect(Rect rect, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return;
            try
            {
                Texture2D tex = sprite.texture;
                Rect r = sprite.textureRect;
                Rect uv = new Rect(
                    r.x / tex.width,
                    r.y / tex.height,
                    r.width / tex.width,
                    r.height / tex.height);
                GUI.DrawTextureWithTexCoords(rect, tex, uv, true);
            }
            catch { }
        }

        /// <summary>
        /// Scans a loaded scene ONCE on Frame 0 (before PlayMakerFSM.Start() or ClearArenaForCustomUse
        /// mutates layers/colliders/renderers) and clones every HealthManager with a Hunter's Journal
        /// record into the persistent vault, preferring Wave 2+ authored mid-battle wave templates.
        /// </summary>
        public int HarvestSceneNow(Scene scene, string donorSceneName)
        {
            if (!scene.IsValid()) return 0;
            string sceneKey = !string.IsNullOrWhiteSpace(donorSceneName) ? donorSceneName : scene.name;
            if (!string.IsNullOrEmpty(sceneKey) && _harvestedScenes.Contains(sceneKey))
                return 0;

            EnsureJournalCatalog();
            int added = 0;

            try
            {
                var roots = scene.GetRootGameObjects();
                if (HarvestDancers(sceneKey, roots)) added++;
                for (int r = 0; r < roots.Length; r++)
                {
                    var root = roots[r];
                    if (root == null) continue;
                    var hms = root.GetComponentsInChildren<HealthManager>(true);
                    for (int i = 0; i < hms.Length; i++)
                    {
                        var hm = hms[i];
                        if (hm == null || hm.gameObject == null) continue;
                        if (hm.hp <= 0) continue;

                        var ede = hm.GetComponent<EnemyDeathEffects>();
                        if (ede == null) continue;

                        EnemyJournalRecord rec = EdeJournalRecordField?.GetValue(ede) as EnemyJournalRecord;
                        if (rec == null || string.IsNullOrEmpty(rec.name)) continue;

                        string jId = rec.name;
                        if (ChallengeDancerSpec.IsPair(jId) || ChallengeEnemySources.Unsupported(jId)) continue;
                        if (jId == "Song Knight" && (hm.hp >= 99999 || hm.name.Contains("BattleEncounter"))) continue;
                        int qualityRank = ComputeFrameZeroTemplateRank(hm, out BattleWave wave);
                        bool fromWave = wave != null;
                        if (_templates.TryGetValue(jId, out var existing) &&
                            existing.PrefabClone != null && existing.QualityRank >= qualityRank) continue;

                        string display = jId;
                        var jEntry = FindJournalEntry(jId);
                        if (jEntry != null)
                        {
                            display = jEntry.DisplayName;
                        }
                        else
                        {
                            try
                            {
                                string loc = rec.DisplayName.ToString();
                                if (!string.IsNullOrWhiteSpace(loc) && !loc.StartsWith("#!"))
                                    display = loc.Trim();
                            }
                            catch { }
                        }

                        display = ChallengeEnemySources.DisplayName(jId, display);
                        // Capture exact 1:1 native world scale & authored clip/Z BEFORE detaching into inactive vault root
                        Vector3 origWorldScale = hm.transform.lossyScale;
                        float authoredLocalZ = hm.transform.localPosition.z;
                        var srcAnim = hm.GetComponent<tk2dSpriteAnimator>() ?? hm.GetComponentInChildren<tk2dSpriteAnimator>(true);
                        int authoredClipId = srcAnim != null ? srcAnim.DefaultClipId : -1;

                        // Instantiate cleanly inside inactive vault root
                        GameObject clone = CloneTemplate(hm.gameObject, jId);
                        if (clone == null) continue;

                        var cloneHm = clone.GetComponent<HealthManager>();
                        int baseHp = Mathf.Max(1, hm.hp);
                        if (cloneHm != null)
                        {
                            try { HmBattleSceneField?.SetValue(cloneHm, null); } catch { }
                            try { HmSmallGeoField?.SetValue(cloneHm, 0); } catch { }
                            try { HmMediumGeoField?.SetValue(cloneHm, 0); } catch { }
                            try { HmLargeGeoField?.SetValue(cloneHm, 0); } catch { }
                            try { HmLargeSmoothGeoField?.SetValue(cloneHm, 0); } catch { }
                            try { HmShardDropsField?.SetValue(cloneHm, 0); } catch { }
                            try { HmInvincibleField?.SetValue(cloneHm, false); } catch { }
                            try { HmInvincibleDirField?.SetValue(cloneHm, 0); } catch { }
                            cloneHm.hp = baseHp;
                            try { HmInitHpField?.SetValue(cloneHm, baseHp); } catch { }
                            cloneHm.isDead = false;
                            cloneHm.ignorePersistence = true;
                        }

                        var cloneEde = clone.GetComponent<EnemyDeathEffects>();
                        if (cloneEde != null)
                        {
                            try { EdeDoNotSetHasKilledField?.SetValue(cloneEde, true); } catch { }
                        }

                        _templates[jId] = new HarvestedEnemyTemplate
                        {
                            JournalId = jId,
                            DisplayName = display,
                            DonorScene = sceneKey,
                            SourceObjectName = hm.gameObject.name,
                            PrefabClone = clone,
                            StagArena = ChallengeDancerSpec.IsStag(jId) || ChallengeDancerSpec.IsQueen(jId) ? hm.transform.parent : null,
                            Record = rec,
                            BaseHp = baseHp,
                            OriginalWorldScale = origWorldScale,
                            FromBattleWave = fromWave,
                            QualityRank = qualityRank,
                            AuthoredDefaultClipId = authoredClipId,
                            AuthoredLocalZ = authoredLocalZ
                        };
                        if (existing?.PrefabClone != null) Destroy(existing.PrefabClone);
                        added++;
                    }

                    // Also harvest EnemySpawner.enemyPrefab templates if not yet present
                    var spawners = root.GetComponentsInChildren<EnemySpawner>(true);
                    for (int si = 0; si < spawners.Length; si++)
                    {
                        var sp = spawners[si];
                        if (sp == null || sp.enemyPrefab == null) continue;
                        var spHm = sp.enemyPrefab.GetComponent<HealthManager>();
                        var spEde = sp.enemyPrefab.GetComponent<EnemyDeathEffects>();
                        if (spHm == null || spEde == null) continue;
                        EnemyJournalRecord spRec = EdeJournalRecordField?.GetValue(spEde) as EnemyJournalRecord;
                        if (spRec == null || string.IsNullOrEmpty(spRec.name)) continue;
                        if (_templates.ContainsKey(spRec.name) || ChallengeEnemySources.Unsupported(spRec.name) ||
                            ChallengeDancerSpec.NeedsLayout(spRec.name) || spRec.name == "Song Knight") continue;

                        GameObject spClone = CloneTemplate(sp.enemyPrefab, spRec.name);
                        if (spClone == null) continue;
                        int spHp = Mathf.Max(1, spHm.hp);
                        var spCloneHm = spClone.GetComponent<HealthManager>();
                        if (spCloneHm != null)
                        {
                            try { HmBattleSceneField?.SetValue(spCloneHm, null); } catch { }
                            try { spCloneHm.SetGeoSmall(0); spCloneHm.SetGeoMedium(0); spCloneHm.SetGeoLarge(0); spCloneHm.SetShellShards(0); } catch { }
                            spCloneHm.hp = spHp;
                            try { HmInitHpField?.SetValue(spCloneHm, spHp); } catch { }
                            spCloneHm.isDead = false;
                            spCloneHm.ignorePersistence = true;
                        }
                        var spEntry = FindJournalEntry(spRec.name);
                        _templates[spRec.name] = new HarvestedEnemyTemplate
                        {
                            JournalId = spRec.name,
                            DisplayName = spEntry != null ? spEntry.DisplayName : spRec.name,
                            DonorScene = donorSceneName ?? scene.name,
                            SourceObjectName = sp.enemyPrefab.name,
                            PrefabClone = spClone,
                            Record = spRec,
                            BaseHp = spHp,
                            OriginalWorldScale = sp.enemyPrefab.transform.localScale,
                            FromBattleWave = false,
                            QualityRank = 1
                        };
                        added++;
                    }
                }

                if (!string.IsNullOrEmpty(sceneKey))
                    _harvestedScenes.Add(sceneKey);

            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] HarvestSceneNow('{sceneKey}') warning: {ex.Message}");
            }

            return added;
        }

        internal static bool IsNonHittableEnemyLayer(int layer)
        {
            // DamageEnemies.OnTriggerEnter2D ignores layers 9, 20, 22, 26, 28, 31, and HERO_ATTACK doesn't collide with 0/8!
            return layer == 0 || layer == 8 || layer == 9 || layer == 20 || layer == 22 || layer == 26 || layer == 28 || layer == 31;
        }

        public static void StripConditionalDisablersFromHierarchy(GameObject root)
        {
            if (root == null) return;
            try
            {
                foreach (var pbi in root.GetComponentsInChildren<PersistentBoolItem>(true))
                    if (pbi != null) DestroyImmediate(pbi);
                foreach (var comp in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (comp != null && ConditionalActivatorNames.Contains(comp.GetType().Name))
                        DestroyImmediate(comp);
            }
            catch { }
        }

        private GameObject CloneTemplate(GameObject source, string id)
        {
            GameObject clone = null;
            try
            {
                clone = Instantiate(source, _vaultRoot.transform);
                clone.name = $"Template_{id}";
                clone.SetActive(false);
                SanitizeTemplateClone(clone);
                return clone;
            }
            catch (Exception ex)
            {
                if (clone != null) Destroy(clone);
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Skipped template '{id}': {ex.Message}");
                return null;
            }
        }

        private static void SanitizeTemplateClone(GameObject clone)
        {
            try
            {
                if (IsNonHittableEnemyLayer(clone.layer))
                    clone.layer = 11; // GlobalEnums.PhysLayers.ENEMIES
                var rootCol = clone.GetComponent<Collider2D>();
                if (rootCol != null) rootCol.enabled = true;
                var rootMr = clone.GetComponent<MeshRenderer>();
                if (rootMr != null) rootMr.enabled = true;

                foreach (var pbi in clone.GetComponentsInChildren<PersistentBoolItem>(true))
                {
                    if (pbi != null) DestroyImmediate(pbi);
                }
                foreach (var resp in clone.GetComponentsInChildren<RespawnEnemyInScene>(true))
                {
                    if (resp != null) DestroyImmediate(resp);
                }
                foreach (var comp in clone.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (comp != null && ConditionalActivatorNames.Contains(comp.GetType().Name))
                        DestroyImmediate(comp);
                }
                foreach (var bse in clone.GetComponentsInChildren<BattleSceneEnemy>(true))
                {
                    if (bse != null) bse.enabled = true;
                }
            }
            catch { }
        }

        // Only load an actual additive encounter. A suffix such as "_mid"
        // can instead identify a separate walkable room with its own terrain.
        public IEnumerator EnsureArenaSubScenesLoadedRoutine(string baseArenaSceneName, bool forEditor)
        {
            var arena = ChallengeArenaCatalog.GetByIdOrScene(null, baseArenaSceneName);
            if (arena == null || arena.BattleSceneName == arena.SceneName) yield break;
            string subName = arena.BattleSceneName;
            Scene existing = SceneManager.GetSceneByName(subName);
            if (existing.IsValid() && existing.isLoaded)
            {
                if (!forEditor) ClearBattleSceneSaveBools(existing);
                HarvestSceneNow(existing, subName);
                yield break;
            }

            AsyncOperationHandle<IList<UnityEngine.ResourceManagement.ResourceLocations.IResourceLocation>> locHandle;
            try
            {
                locHandle = Addressables.LoadResourceLocationsAsync("Scenes/" + subName, typeof(SceneInstance));
            }
            catch { yield break; }

            float deadline = Time.realtimeSinceStartup + 10f;
            while (locHandle.IsValid() && !locHandle.IsDone && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (!locHandle.IsValid()) yield break;
            bool exists = locHandle.IsDone && locHandle.Status == AsyncOperationStatus.Succeeded &&
                          locHandle.Result != null &&
                          locHandle.Result.Count > 0;
            try { Addressables.Release(locHandle); } catch { }
            if (!exists) yield break;

            AsyncOperationHandle<SceneInstance> loadHandle;
            try
            {
                loadHandle = Addressables.LoadSceneAsync("Scenes/" + subName, LoadSceneMode.Additive, true, 100);
                _arenaHandles.Add(loadHandle);
            }
            catch { yield break; }

            deadline = Time.realtimeSinceStartup + 18f;
            while (loadHandle.IsValid() && !loadHandle.IsDone && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (!loadHandle.IsValid()) yield break;
            if (!loadHandle.IsDone)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Timed out loading '{subName}'. Returning to hub.");
                if (forEditor) ChallengeArenaEditor.Instance?.NotifyAbortingToHub();
                else ChallengeRoomRunner.Instance?.NotifyAbortingToHub();
                Core.GodhomeManager.Instance?.ReturnToHub(false, false);
                yield break;
            }
            if (loadHandle.Status == AsyncOperationStatus.Succeeded && loadHandle.Result.Scene.IsValid())
            {
                Scene subScene = loadHandle.Result.Scene;
                if (!forEditor) ClearBattleSceneSaveBools(subScene);
                HarvestSceneNow(subScene, subName);
                if (forEditor) ClearArenaForCustomUse(subScene, lockGates: false);
            }
        }

        public static void ClearBattleSceneSaveBools(Scene scene)
        {
            if (!scene.IsValid()) return;
            try
            {
                var roots = scene.GetRootGameObjects();
                for (int i = 0; i < roots.Length; i++)
                {
                    if (roots[i] == null) continue;
                    foreach (var bs in roots[i].GetComponentsInChildren<BattleScene>(true))
                    {
                        if (bs == null) continue;
                        bs.setPDBoolOnEnd = "";
                        bs.setExtraPDBoolOnEnd = "";
                        bs.garbageCollectOnEnd = false;
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Loads a donor scene additively via Addressables, immediately deactivates all its root objects
        /// so it never renders/collides/plays audio, harvests its Journal enemies, and retains the handle.
        /// </summary>
        private IEnumerator HarvestDonorSceneRoutine(string sceneName)
        {
            if (_harvestedScenes.Contains(sceneName) || _donorHandles.ContainsKey(sceneName)) yield break;
            Scene existing = SceneManager.GetSceneByName(sceneName);
            if (existing.IsValid() && existing.isLoaded)
            {
                HarvestSceneNow(existing, sceneName);
                yield break;
            }

            var owner = SceneManager.GetActiveScene();
            if (!owner.IsValid() || !owner.isLoaded || IsDonor(owner)) yield break;
            _donorOwner = owner;
            int generation = _generation;
            _isolated.Add(sceneName);
            AsyncOperationHandle<SceneInstance> handle;
            try
            {
                handle = Addressables.LoadSceneAsync("Scenes/" + sceneName, LoadSceneMode.Additive, true, 100);
                _donorHandles[sceneName] = handle;
            }
            catch (Exception ex)
            {
                _isolated.Remove(sceneName);
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Cannot load {sceneName}: {ex.Message}");
                yield break;
            }

            float deadline = Time.realtimeSinceStartup + 15f;
            while (generation == _generation && handle.IsValid() && !handle.IsDone &&
                   Time.realtimeSinceStartup < deadline) yield return null;
            if (generation != _generation) yield break;
            if (!handle.IsValid() || !handle.IsDone || handle.Status != AsyncOperationStatus.Succeeded ||
                !handle.Result.Scene.IsValid() || !handle.Result.Scene.isLoaded)
            {
                _donorHandles.Remove(sceneName);
                if (!handle.IsValid() || handle.IsDone) _isolated.Remove(sceneName);
                QueueUnload(handle);
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Could not import from {sceneName}.");
                yield break;
            }
            IsolateDonor(handle.Result.Scene);
            RestoreArenaIfNeeded();
        }

        internal IEnumerator EnsureEnemyLoaded(string id, string preferred = null)
        {
            if (ChallengeEnemySources.Unsupported(id)) yield break;
            int generation = _generation;
            foreach (string scene in ChallengeEnemySources.Candidates(id, preferred))
            {
                if (generation != _generation || HasTemplate(id)) yield break;
                yield return HarvestDonorSceneRoutine(scene);
            }
        }

        internal IEnumerator EnsureRoomDonorsLoaded(CustomChallengeRoomData room, int start = 0, bool oneWave = false)
        {
            if (room?.Waves == null) yield break;
            var checkedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = start; i < room.Waves.Count; i++)
            {
                var wave = room.Waves[i];
                if (wave?.Spawns == null || wave.Spawns.Count == 0) continue;
                foreach (var s in wave.Spawns)
                {
                    if (s == null || HasTemplate(s.JournalId) || !checkedIds.Add(s.JournalId)) continue;
                    yield return EnsureEnemyLoaded(s.JournalId, s.DonorScene);
                }
                if (oneWave) yield break;
            }
        }

        // Long test catalogs may use a hundred additive scenes. Only evict
        // between fights, keeping the last two waves for trailing effects.
        internal IEnumerator TrimDonors(CustomChallengeRoomData room, int next)
        {
            if (_donorHandles.Count < 16) yield break;
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = Math.Max(0, next - 2); i <= Math.Min(room.Waves.Count - 1, next + 2); i++)
            {
                var wave = room.Waves[i];
                if (wave?.Spawns == null) continue;
                foreach (var spawn in wave.Spawns)
                {
                    if (spawn == null) continue;
                    keep.Add(spawn.DonorScene);
                    keep.Add(GetTemplate(spawn.JournalId)?.DonorScene);
                }
            }
            // A later Cogwork wave may already own a prepared controller.
            keep.Add(GetTemplate(ChallengeDancerSpec.Cogwork)?.DonorScene);
            var retiring = new HashSet<string>(_donorHandles.Keys, StringComparer.OrdinalIgnoreCase);
            retiring.ExceptWith(keep);
            var ids = new List<string>();
            foreach (var pair in _templates)
                if (retiring.Contains(pair.Value.DonorScene)) ids.Add(pair.Key);
            foreach (string key in ids)
            {
                var t = _templates[key];
                Destroy(t.EncounterRoot != null ? t.EncounterRoot : t.PrefabClone);
                _templates.Remove(key);
            }
            foreach (string name in retiring)
            {
                RetireScene(_donorHandles[name]);
                _donorHandles.Remove(name);
                _harvestedScenes.Remove(name);
            }
            if (retiring.Count > 0) yield return WaitForSceneCleanup();
        }

        public void ReleaseAllDonorScenes()
        {
            // Death, the hub transition and the editor reload can all request
            // cleanup. The outgoing arena owns these resources until unloaded.
            if (_closingArena.IsValid() && _closingArena.isLoaded) return;
            foreach (var kvp in _templates)
            {
                if (kvp.Value?.PrefabClone != null)
                {
                    try { Destroy(kvp.Value.EncounterRoot != null ? kvp.Value.EncounterRoot : kvp.Value.PrefabClone); } catch { }
                }
            }
            _templates.Clear();
            _harvestedScenes.Clear();

            _generation++;
            RestoreArenaIfNeeded();
            foreach (var handle in _donorHandles.Values) RetireScene(handle);
            _donorHandles.Clear();
            foreach (var handle in _arenaHandles) RetireScene(handle);
            _arenaHandles.Clear();
            if (!HasPendingUnloads) _isolated.Clear();
            ChallengeSceneSafety.RemoveDestroyedLoaders();
        }

        public IEnumerator SpawnEnemyWithEffectRoutine(
            ChallengeEnemySpawn spawn,
            Scene targetScene,
            BossDifficulty difficulty,
            Action<GameObject, HealthManager> onSpawned)
        {
            if (spawn == null || string.IsNullOrEmpty(spawn.JournalId))
            {
                onSpawned?.Invoke(null, null);
                yield break;
            }

            var template = GetTemplate(spawn.JournalId);
            if (template == null || template.PrefabClone == null)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Missing enemy template '{spawn.JournalId}' (donor='{spawn.DonorScene}').");
                onSpawned?.Invoke(null, null);
                yield break;
            }

            if (spawn.Delay > 0.01f)
                yield return new WaitForSeconds(spawn.Delay);

            if (ChallengeRoomRunner.Instance == null ||
                !ChallengeRoomRunner.Instance.IsPlaying ||
                !targetScene.IsValid() ||
                !targetScene.isLoaded)
            {
                onSpawned?.Invoke(null, null);
                yield break;
            }

            var style = ChallengeEnemySources.NativeBurrow(spawn.JournalId) ? ChallengeSpawnStyle.BackgroundEmerge : spawn.Style;
            float startY = style == ChallengeSpawnStyle.DropIn ? spawn.Y + 6.0f : spawn.Y;

            GameObject go = Instantiate(template.PrefabClone, new Vector3(spawn.X, startY, 0f), Quaternion.identity);
            go.name = $"ChallengeEnemy_{template.JournalId}";
            if (targetScene.IsValid())
            {
                try { SceneManager.MoveGameObjectToScene(go, targetScene); } catch { }
            }

            // Preserve exact 1:1 original world scale + facing direction
            float absX = Mathf.Abs(template.OriginalWorldScale.x);
            float absY = Mathf.Abs(template.OriginalWorldScale.y);
            float absZ = Mathf.Abs(template.OriginalWorldScale.z);
            if (absX < 0.01f) absX = 1f;
            if (absY < 0.01f) absY = 1f;
            if (absZ < 0.01f) absZ = 1f;
            Vector3 targetScale = new Vector3(spawn.FacingRight ? absX : -absX, absY, absZ);
            go.transform.localScale = targetScale;

            var hm = go.GetComponent<HealthManager>() ?? go.GetComponentInChildren<HealthManager>(true);
            if (hm != null)
            {
                float diffMult = difficulty switch
                {
                    BossDifficulty.Radiant => Mathf.Max(1f, GodhomePlugin.RadiantHpMultiplier?.Value ?? 1.60f),
                    BossDifficulty.Ascended => Mathf.Max(1f, GodhomePlugin.AscendedHpMultiplier?.Value ?? 1.45f),
                    _ => 1f
                };
                int finalHp = Mathf.Max(1, Mathf.RoundToInt(template.BaseHp * Mathf.Clamp(spawn.HpMultiplier, 0.25f, 10f) * diffMult));
                hm.hp = finalHp;
                try { HmInitHpField?.SetValue(hm, finalHp); } catch { }
                hm.isDead = false;
                hm.ignorePersistence = true;
                try { hm.SetGeoSmall(0); hm.SetGeoMedium(0); hm.SetGeoLarge(0); hm.SetShellShards(0); } catch { }
                try { hm.ClearItemDropsBattleScene(); } catch { }
                try { HmBattleSceneField?.SetValue(hm, null); } catch { }
                try { HmNotifiedBattleSceneField?.SetValue(hm, false); } catch { }
            }

            // Native BattleWave.ChildInfo setup
            try { go.GetComponent<EnemyDeathEffects>()?.SetupBattleScene(); } catch { }
            try
            {
                foreach (var sq in go.GetComponentsInChildren<SpecialQuestItemVariant>(true))
                    if (sq != null) sq.SetInactive();
            }
            catch { }

            ApplyVoidSettingBeforeActivate(go, spawn.IsVoid);

            bool completed = false;
            void SafeCallback(GameObject spawnedGo, HealthManager spawnedHm)
            {
                if (completed) return;
                completed = true;
                onSpawned?.Invoke(spawnedGo, spawnedHm);
            }

            if (style == ChallengeSpawnStyle.DropIn) SkipDuplicateEntrance(go, spawn.JournalId);
            if (style == ChallengeSpawnStyle.BackgroundEmerge)
                yield return SpawnBackgroundEmergeRoutine(go, hm, template, spawn, targetScale, SafeCallback);
            else
                yield return SpawnDropInRoutine(go, hm, spawn, targetScale, SafeCallback);

            if (!completed)
                SafeCallback(go, hm);
        }

        private static void EnsureSpawnVfxAndAudio()
        {
            if (_shadowPuffSprite == null)
            {
                const int size = 64;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                float half = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x - half) / half;
                        float dy = (y - half) / half;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(1f - r);
                        a = a * a * (0.78f + 0.22f * Mathf.Sin(dx * 5f + dy * 4f));
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(a)));
                    }
                }
                tex.Apply();
                DontDestroyOnLoad(tex);
                _shadowPuffSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 28f);
                DontDestroyOnLoad(_shadowPuffSprite);
            }

            const int sr = 44100;
            if (_bgLeapClip == null)
            {
                int len = Mathf.RoundToInt(sr * 0.44f);
                var data = new float[len];
                var rng = new System.Random(1011);
                float lp = 0f, ph = 0f;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)len;
                    float env = Mathf.Sin(t * Mathf.PI) * Mathf.Clamp01(t * 7f);
                    lp += ((float)(rng.NextDouble() * 2.0 - 1.0) - lp) * Mathf.Lerp(0.03f, 0.14f, t);
                    ph += (2f * Mathf.PI * Mathf.Lerp(90f, 190f, t)) / sr;
                    data[i] = Mathf.Clamp((lp * 0.65f + Mathf.Sin(ph) * 0.42f) * env * 0.85f, -1f, 1f);
                }
                _bgLeapClip = AudioClip.Create("ChallengeBgLeap", len, 1, sr, false);
                _bgLeapClip.SetData(data, 0);
                DontDestroyOnLoad(_bgLeapClip);
            }

            if (_pebbleSprite == null)
            {
                const int size = 16;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                float half = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x - half) / half;
                        float dy = (y - half) / half;
                        float r = Mathf.Sqrt(dx * dx * 1.15f + dy * dy * 0.90f);
                        float jag = 0.72f + 0.14f * Mathf.Sin(Mathf.Atan2(dy, dx) * 3f + 0.7f);
                        float a = r < jag ? 1f : Mathf.Clamp01((jag + 0.18f - r) / 0.18f);
                        float shade = Mathf.Lerp(0.95f, 0.62f, Mathf.Clamp01(r));
                        tex.SetPixel(x, y, new Color(0.88f * shade, 0.84f * shade, 0.76f * shade, a));
                    }
                }
                tex.Apply();
                DontDestroyOnLoad(tex);
                _pebbleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 56f);
                DontDestroyOnLoad(_pebbleSprite);
            }

            if (_dropWhistleClip == null)
            {
                int len = Mathf.RoundToInt(sr * 0.34f);
                var data = new float[len];
                var rng = new System.Random(2023);
                float lp = 0f, ph = 0f;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)len;
                    float env = Mathf.Sin(t * Mathf.PI);
                    lp += ((float)(rng.NextDouble() * 2.0 - 1.0) - lp) * Mathf.Lerp(0.32f, 0.08f, t);
                    ph += (2f * Mathf.PI * Mathf.Lerp(580f, 180f, t * t)) / sr;
                    data[i] = Mathf.Clamp((lp * 0.45f + Mathf.Sin(ph) * 0.40f) * env * 0.78f, -1f, 1f);
                }
                _dropWhistleClip = AudioClip.Create("ChallengeDropWhistle", len, 1, sr, false);
                _dropWhistleClip.SetData(data, 0);
                DontDestroyOnLoad(_dropWhistleClip);
            }

            if (_ceilingDustClip == null)
            {
                int len = Mathf.RoundToInt(sr * 0.56f);
                var data = new float[len];
                var rng = new System.Random(5109);
                float lp = 0f, ph = 0f;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)len;
                    float env = Mathf.Sin(t * Mathf.PI) * Mathf.Clamp01(t * 9f);
                    float grit = (float)(rng.NextDouble() * 2.0 - 1.0);
                    lp += (grit - lp) * 0.08f;
                    ph += (2f * Mathf.PI * Mathf.Lerp(85f, 65f, t)) / sr;
                    float patter = rng.NextDouble() > 0.996 ? (float)(rng.NextDouble() * 0.75 - 0.37) : 0f;
                    data[i] = Mathf.Clamp((lp * 0.60f + Mathf.Sin(ph) * 0.25f + patter) * env * 0.90f, -1f, 1f);
                }
                _ceilingDustClip = AudioClip.Create("ChallengeCeilingDust", len, 1, sr, false);
                _ceilingDustClip.SetData(data, 0);
                DontDestroyOnLoad(_ceilingDustClip);
            }

            if (_landThudClip == null)
            {
                int len = Mathf.RoundToInt(sr * 0.24f);
                var data = new float[len];
                var rng = new System.Random(3037);
                float ph = 0f, lp = 0f;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)len;
                    float env = Mathf.Exp(-t * 15f);
                    ph += (2f * Mathf.PI * Mathf.Lerp(120f, 40f, t)) / sr;
                    lp += ((float)(rng.NextDouble() * 2.0 - 1.0) - lp) * 0.16f;
                    data[i] = Mathf.Clamp((Mathf.Sin(ph) * 0.72f + lp * 0.35f) * env * 0.90f, -1f, 1f);
                }
                _landThudClip = AudioClip.Create("ChallengeLandThud", len, 1, sr, false);
                _landThudClip.SetData(data, 0);
                DontDestroyOnLoad(_landThudClip);
            }
        }

        public static void PlayArenaStartSting(AudioClip clip)
        {
            if (clip == null) return;
            var pos = HeroController.instance != null ? HeroController.instance.transform.position : Vector3.zero;
            PlaySpawnSfx(pos, clip, 0.72f, 1.0f);
        }

        private static void PlaySpawnSfx(Vector3 worldPos, AudioClip clip, float volume, float pitch)
        {
            if (clip == null) return;
            try
            {
                var go = new GameObject("ChallengeSpawnSfx");
                go.transform.position = worldPos;
                var src = go.AddComponent<AudioSource>();
                src.priority = 200; // Hit feedback takes precedence over entrance effects.
                src.spatialBlend = 0.25f;
                src.pitch = pitch;
                var sfxGroup = Hk1Bridge.GetSilksongSfxMixerGroup(acrossScenes: false);
                if (sfxGroup != null) src.outputAudioMixerGroup = sfxGroup;
                src.PlayOneShot(clip, volume);
                Destroy(go, clip.length + 0.15f);
            }
            catch { }
        }

        private static Action SuspendForEntrance(GameObject go)
        {
            // Never enable attack hitboxes or alternate controllers that the donor
            // left off. Restore physics before PlayMaker runs its initial state.
            var paused = new List<Behaviour>();
            void Pause<T>() where T : Behaviour
            {
                foreach (var component in go.GetComponentsInChildren<T>(true))
                {
                    if (component == null || !component.enabled) continue;
                    paused.Add(component);
                    component.enabled = false;
                }
            }
            Pause<PlayMakerFSM>();
            Pause<Collider2D>();
            Pause<DamageHero>();
            var bodies = new List<Rigidbody2D>();
            foreach (var body in go.GetComponentsInChildren<Rigidbody2D>(true))
            {
                if (body == null || !body.simulated) continue;
                bodies.Add(body);
                body.simulated = false;
            }
            return () =>
            {
                foreach (var body in bodies)
                    if (body != null) body.simulated = true;
                for (int i = paused.Count - 1; i >= 0; i--)
                    if (paused[i] != null) paused[i].enabled = true;
            };
        }

        private static void ApplyTint(Renderer[] allRenderers, MaterialPropertyBlock mpb, tk2dSprite[] tkSprites, Color[] origTk, SpriteRenderer[] srs, Color[] origSr, Color tint, float alphaMul)
        {
            float a = Mathf.Clamp01(alphaMul);
            Color mpbCol = new Color(tint.r, tint.g, tint.b, a);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                var r = allRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                mpb.SetColor(ColorPropId, mpbCol);
                r.SetPropertyBlock(mpb);
            }
            for (int i = 0; i < tkSprites.Length; i++)
            {
                if (tkSprites[i] == null) continue;
                Color baseC = origTk[i];
                tkSprites[i].color = new Color(baseC.r * tint.r, baseC.g * tint.g, baseC.b * tint.b, baseC.a * a);
            }
            for (int i = 0; i < srs.Length; i++)
            {
                if (srs[i] == null) continue;
                Color baseC = origSr[i];
                srs[i].color = new Color(baseC.r * tint.r, baseC.g * tint.g, baseC.b * tint.b, baseC.a * a);
            }
        }

        private static void ClearTint(Renderer[] allRenderers, tk2dSprite[] tkSprites, Color[] origTk, SpriteRenderer[] srs, Color[] origSr)
        {
            for (int i = 0; i < allRenderers.Length; i++)
                if (allRenderers[i] != null) allRenderers[i].SetPropertyBlock(null);
            for (int i = 0; i < tkSprites.Length; i++) if (tkSprites[i] != null) tkSprites[i].color = origTk[i];
            for (int i = 0; i < srs.Length; i++) if (srs[i] != null) srs[i].color = origSr[i];
        }

        private IEnumerator FadeAndDestroyObjRoutine(GameObject obj, SpriteRenderer[] srs, Vector3 endScale, float dur)
        {
            if (obj == null) yield break;
            Vector3 startScale = obj.transform.localScale;
            Color[] baseCols = new Color[srs.Length];
            for (int i = 0; i < srs.Length; i++) baseCols[i] = srs[i] != null ? srs[i].color : Color.white;
            float elapsed = 0f;
            while (elapsed < dur && obj != null)
            {
                float t = Mathf.Clamp01(elapsed / dur);
                obj.transform.localScale = Vector3.Lerp(startScale, endScale, t);
                for (int i = 0; i < srs.Length; i++)
                {
                    if (srs[i] == null) continue;
                    Color c = baseCols[i];
                    c.a = baseCols[i].a * (1f - t);
                    srs[i].color = c;
                }
                elapsed += Time.deltaTime;
                yield return null;
            }
            if (obj != null) Destroy(obj);
        }

        private void SpawnDustBurst(Vector3 pos, Color dustColor, bool dualHorizontal)
        {
            int count = dualHorizontal ? 2 : 1;
            for (int i = 0; i < count; i++)
            {
                float side = dualHorizontal ? (i == 0 ? -1f : 1f) : 0f;
                var go = new GameObject("ChallengeDustPuff");
                go.transform.position = new Vector3(pos.x + side * 0.55f, pos.y - 0.3f, -0.15f);
                go.transform.localScale = new Vector3(0.75f, 0.45f, 1f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = _shadowPuffSprite;
                sr.color = dustColor;
                sr.sortingOrder = 48;
                StartCoroutine(FadeAndDestroyObjRoutine(go, new[] { sr }, new Vector3(dualHorizontal ? 2.4f : 2.1f, dualHorizontal ? 0.9f : 1.1f, 1f), 0.36f));
            }
        }

        private static void SpawnSilksongSilkTelegraph(Vector3 pos, float destroyAfter)
        {
            try
            {
                GameObject prefab = GlobalSettings.Effects.SilkPossesionObjSingNoPuppet;
                if (prefab == null) prefab = GlobalSettings.Effects.SilkPossesionObjSing;
                if (prefab == null) return;
                var fx = Instantiate(prefab, pos, Quaternion.identity);
                if (fx != null) Destroy(fx, destroyAfter);
            }
            catch { }
        }

        private static void ApplyVoidSettingBeforeActivate(GameObject go, bool enableVoid, bool defer = false)
        {
            if (go == null) return;
            try
            {
                var states = go.GetComponentsInChildren<BlackThreadState>(true);
                for (int i = 0; i < states.Length; i++)
                {
                    var bts = states[i];
                    if (bts == null) continue;
                    if (!enableVoid)
                    {
                        try { BtsForceField?.SetValue(bts, false); } catch { }
                        try { BtsStartThreadedField?.SetValue(bts, false); } catch { }
                        try { BtsStartAlreadyField?.SetValue(bts, false); } catch { }
                        try { BtsWillBeThreadedField?.SetValue(bts, false); } catch { }
                        try { BtsIsThreadedField?.SetValue(bts, false); } catch { }
                        try { BtsIsWorldField?.SetValue(bts, false); } catch { }
                        try { BtsResetThreadedMethod?.Invoke(bts, null); } catch { }
                        try { BtsSetAmountMethod?.Invoke(bts, new object[] { 0f }); } catch { }
                        try { BtsUpdateFxMethod?.Invoke(bts, new object[] { true }); } catch { }
                        // Enemy FSMs still look up this component even in non-void mode.
                        bts.enabled = false;
                    }
                    else
                    {
                        // Do not start the native timer before the attack prefab exists.
                        BtsStartThreadedField?.SetValue(bts, false);
                        BtsStartAlreadyField?.SetValue(bts, false);
                        BtsWillBeThreadedField?.SetValue(bts, false);
                        BtsIsWorldField?.SetValue(bts, false);
                        BtsIsThreadedField?.SetValue(bts, false);
                        // A threaded save can also start Void from the native component.
                        // Bellbearer must finish the silhouette phase first.
                        if (defer) BtsForceField?.SetValue(bts, false);
                        bts.enabled = !defer;
                    }
                }
            }
            catch { }
        }

        private static int ComputeFrameZeroTemplateRank(HealthManager hm, out BattleWave wave)
        {
            wave = hm != null ? hm.GetComponentInParent<BattleWave>(true) : null;
            if (wave == null || hm == null) return 1;
            var bs = wave.GetComponentInParent<BattleScene>(true);
            int waveIdx = (bs != null && bs.waves != null) ? bs.waves.IndexOf(wave) : 0;
            bool hasBgClip = HasAuthoredWaveEntranceClip(hm.gameObject);
            if (waveIdx >= 1)
                return hasBgClip ? 5 : 4;
            return hasBgClip ? 3 : 2;
        }

        private static float SnapGroundSpawnYIfNeeded(GameObject go, float x, float y)
        {
            var rb = go != null ? go.GetComponent<Rigidbody2D>() : null;
            if (rb == null || rb.bodyType == RigidbodyType2D.Kinematic || rb.gravityScale <= 0.05f)
                return y;

            try
            {
                // Raycast downward from slightly above (x, y) to find the solid floor surface (Terrain layer 8)
                var hits = Physics2D.RaycastAll(new Vector2(x, y + 1.8f), Vector2.down, 4.2f, 1 << 8);
                if (hits == null || hits.Length == 0) return y;
                float bestGroundY = float.MinValue;
                bool found = false;
                for (int i = 0; i < hits.Length; i++)
                {
                    var h = hits[i];
                    if (h.collider == null || !h.collider.enabled || h.collider.isTrigger ||
                        h.fraction <= 0f || h.normal.y < 0.5f) continue;
                    if (h.point.y > bestGroundY)
                    {
                        bestGroundY = h.point.y;
                        found = true;
                    }
                }
                if (!found) return y;

                float halfH = 0.65f;
                var box = go.GetComponent<BoxCollider2D>();
                if (box != null)
                    halfH = Mathf.Max(0.35f, (box.size.y * 0.5f - box.offset.y) * Mathf.Abs(go.transform.localScale.y));

                float minSafeY = bestGroundY + halfH + 0.06f;
                if (y < minSafeY && y > bestGroundY - 2.2f)
                    return minSafeY;
            }
            catch { }
            return y;
        }

        private static PlayMakerFSM AlignClapperDrop(GameObject go, ChallengeEnemySpawn spawn, ref float y)
        {
            // This kinematic enemy's origin is near the top of its body. The wave
            // prefab has no root BoxCollider2D until its first animation plays.
            var feet = go.transform.Find("Pt WalkDust");
            if (feet == null) return null;

            var hits = Physics2D.RaycastAll(new Vector2(spawn.X, spawn.Y + 1f), Vector2.down, 14f, 1 << 8);
            foreach (var hit in hits)
            {
                if (hit.collider == null || hit.collider.isTrigger || hit.fraction <= 0f || hit.normal.y < 0.5f)
                    continue;
                float footOffset = -feet.localPosition.y * Mathf.Abs(go.transform.lossyScale.y);
                y = hit.point.y + footOffset + 0.02f;
                // Inactive clones aren't registered in PlayMaker's global FSM list.
                foreach (var control in go.GetComponents<PlayMakerFSM>())
                {
                    if (control.FsmName != "Control" || !HasAnyFsmState(new[] { control }, "Enter Land")) continue;
                    var ground = control.FsmVariables?.FindFsmFloat("Ground Y");
                    if (ground == null) continue;
                    ground.Value = y;
                    return control;
                }
                break;
            }
            return null;
        }

        /// <summary>
        /// Prepare an inactive root for the editor's wave. Only its spawn driver can
        /// activate it, after the wave starts and the per-enemy delay has elapsed.
        /// </summary>
        public GameObject PrepareEnemyInBattleWave(
            BattleWave battleWave,
            BattleScene masterBs,
            ChallengeEnemySpawn spawn,
            BossDifficulty difficulty,
            Bounds arenaBounds)
        {
            if (battleWave == null || masterBs == null || spawn == null || string.IsNullOrEmpty(spawn.JournalId) || ChallengeEnemySources.Unsupported(spawn.JournalId))
                return null;

            var template = GetTemplate(spawn.JournalId);
            if (template == null || template.PrefabClone == null)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Missing enemy template '{spawn.JournalId}' (donor='{spawn.DonorScene}').");
                return null;
            }

            if (ChallengeDancerSpec.IsPair(spawn.JournalId))
                return PrepareDancers(template, battleWave, spawn, difficulty, arenaBounds);

            var style = spawn.Style;
            float cleanY = spawn.Y;

            GameObject go = Instantiate(template.PrefabClone, battleWave.transform);
            go.name = $"ChallengeEnemy_{template.JournalId}";
            if (IsNonHittableEnemyLayer(go.layer))
                go.layer = 11;

            float absX = Mathf.Abs(template.OriginalWorldScale.x);
            float absY = Mathf.Abs(template.OriginalWorldScale.y);
            float absZ = Mathf.Abs(template.OriginalWorldScale.z);
            if (absX < 0.01f) absX = 1f;
            if (absY < 0.01f) absY = 1f;
            if (absZ < 0.01f) absZ = 1f;
            Vector3 targetScale = new Vector3(spawn.FacingRight ? absX : -absX, absY, absZ);
            go.transform.localScale = targetScale;

            var hm = go.GetComponent<HealthManager>() ?? go.GetComponentInChildren<HealthManager>(true);
            if (hm != null)
            {
                float diffMult = difficulty switch
                {
                    BossDifficulty.Radiant => Mathf.Max(1f, GodhomePlugin.RadiantHpMultiplier?.Value ?? 1.60f),
                    BossDifficulty.Ascended => Mathf.Max(1f, GodhomePlugin.AscendedHpMultiplier?.Value ?? 1.45f),
                    _ => 1f
                };
                int finalHp = Mathf.Max(1, Mathf.RoundToInt(template.BaseHp * Mathf.Clamp(spawn.HpMultiplier, 0.25f, 10f) * diffMult));
                hm.hp = finalHp;
                try { HmInitHpField?.SetValue(hm, finalHp); } catch { }
                hm.isDead = false;
                hm.ignorePersistence = true;
                try { HmInvincibleField?.SetValue(hm, false); } catch { }
                try { HmInvincibleDirField?.SetValue(hm, 0); } catch { }
                try { hm.SetGeoSmall(0); hm.SetGeoMedium(0); hm.SetGeoLarge(0); hm.SetShellShards(0); } catch { }
                try { hm.ClearItemDropsBattleScene(); } catch { }
                try { hm.SetBattleScene(masterBs.gameObject); } catch { }
                try { HmNotifiedBattleSceneField?.SetValue(hm, false); } catch { }
            }

            try { go.GetComponent<EnemyDeathEffects>()?.SetupBattleScene(); } catch { }
            try
            {
                foreach (var sq in go.GetComponentsInChildren<SpecialQuestItemVariant>(true))
                    if (sq != null) sq.SetInactive();
            }
            catch { }

            ApplyVoidSettingBeforeActivate(go, spawn.IsVoid, spawn.JournalId == ChallengeEnemySources.Bellbearer);

            PrepareArenaTraits(go, spawn);
            if (ChallengeDancerSpec.IsStag(spawn.JournalId))
                return PrepareStag(go, template.StagArena, spawn, arenaBounds);
            if (ChallengeDancerSpec.IsQueen(spawn.JournalId))
                return PrepareQueen(go, template.StagArena, spawn, arenaBounds);

            var guard = go.GetComponent<ChallengeEnemyReadinessGuard>() ?? go.AddComponent<ChallengeEnemyReadinessGuard>();
            cleanY = SnapGroundSpawnYIfNeeded(go, spawn.X, spawn.Y);
            if (style == ChallengeSpawnStyle.DropIn && template.JournalId == "Song Heavy Sentry")
                guard.ClapperLanding = AlignClapperDrop(go, spawn, ref cleanY);

            Vector3 arenaPos = new Vector3(spawn.X, cleanY, 0f);
            float nativeZ = 0;
            bool preHideRootMr = false;
            bool burrow = ChallengeEnemySources.NativeBurrow(spawn.JournalId);
            if (burrow) style = ChallengeSpawnStyle.BackgroundEmerge;
            bool hasNativeBg = burrow || (style == ChallengeSpawnStyle.BackgroundEmerge &&
                TryConfigureNativeBackgroundEmergence(go, template, out nativeZ, out preHideRootMr));

            guard.TargetArenaPos = arenaPos;
            guard.IsVoid = spawn.IsVoid;
            guard.WaveActivated = false;

            bool useNativeBg = style == ChallengeSpawnStyle.BackgroundEmerge && hasNativeBg;
            if (!useNativeBg)
            {
                NeutralizeWaveEntranceClipForDirectCombat(go);
                SkipDuplicateEntrance(go, spawn.JournalId);
            }

            Vector3 baseSpawnPos = useNativeBg ? new Vector3(spawn.X, cleanY, nativeZ) : arenaPos;
            RewriteEnemySpawnVars(go, baseSpawnPos, arenaBounds);
            go.transform.position = baseSpawnPos;
            go.transform.localScale = targetScale;

            guard.DeferUntilCustomSpawnDone = true;
            var driver = go.GetComponent<CustomWaveSpawnDriver>() ?? go.AddComponent<CustomWaveSpawnDriver>();
            driver.Spawn = spawn.Clone();
            driver.Spawn.Y = cleanY;
            driver.TargetScale = targetScale;
            driver.Style = style;
            driver.ArenaBounds = arenaBounds;
            driver.HasNativeBgFsm = useNativeBg;
            driver.NativeBgZ = nativeZ;
            driver.PreHideRootMr = preHideRootMr;
            driver.Launched = false;

            go.SetActive(false);
            return go;
        }

        public void LaunchCustomWaveDriver(CustomWaveSpawnDriver driver)
        {
            if (driver == null || driver.Launched) return;
            driver.Launched = true;
            StartCoroutine(RunCustomWaveDriverRoutine(driver));
        }

        private IEnumerator RunCustomWaveDriverRoutine(CustomWaveSpawnDriver driver)
        {
            if (driver == null || driver.gameObject == null) yield break;
            GameObject go = driver.gameObject;
            var hm = go.GetComponent<HealthManager>() ?? go.GetComponentInChildren<HealthManager>(true);
            var guard = go.GetComponent<ChallengeEnemyReadinessGuard>();

            if (driver.Spawn != null && driver.Spawn.Delay > 0.01f)
                yield return new WaitForSeconds(driver.Spawn.Delay);

            if (go == null || ChallengeRoomRunner.Instance == null || !ChallengeRoomRunner.Instance.IsPlaying)
                yield break;

            foreach (var ai in go.GetComponents<PlayMakerFSM>())
            {
                var startAlert = ai?.FsmVariables?.FindFsmBool("Start Alert");
                if (startAlert != null) startAlert.Value = true;
            }

            float factor = driver.Spawn.EntranceTime;
            driver.SafeUntil = Time.time + 0.46f * factor + 0.25f;
            if (driver.Encounter != null)
            {
                if (factor > 1)
                {
                    yield return new WaitForSeconds(0.46f * (factor - 1));
                    if (driver == null || driver.Encounter == null || ChallengeRoomRunner.Instance?.IsPlaying != true) yield break;
                }
                driver.Encounter.Begin();
                yield break;
            }
            if (driver.StagLayout != null)
            {
                var stag = go.GetComponent<ChallengeStagPlacement>();
                if (stag != null) stag.AvoidHero();
                driver.StagLayout.SetActive(true);
                if (factor > 1)
                {
                    yield return NativeLeadIn(driver, (factor - 1) * 0.46f);
                    if (go == null || ChallengeRoomRunner.Instance?.IsPlaying != true) yield break;
                }
                go.SetActive(true);
                ApplyVoidVfxIfEnabled(go, go.transform.position, driver.Spawn.IsVoid);
                yield break;
            }

            // BattleWave.Init only caches active BattleSceneEnemy components. A donor
            // captured while waiting for its wave can have disabled AI and alert ranges.
            foreach (var bse in go.GetComponentsInChildren<BattleSceneEnemy>(true))
                if (bse != null) bse.SetActive(true);

            if (driver.Style == ChallengeSpawnStyle.DropIn)
            {
                yield return SpawnDropInRoutine(go, hm, driver.Spawn, driver.TargetScale, null);
            }
            else if (driver.HasNativeBgFsm)
            {
                Vector3 initPos = new Vector3(driver.Spawn.X, driver.Spawn.Y, driver.NativeBgZ);
                go.transform.position = initPos;
                go.transform.localScale = driver.TargetScale;
                if (factor > 1)
                {
                    yield return NativeLeadIn(driver, (factor - 1) * 0.46f);
                    if (go == null || ChallengeRoomRunner.Instance?.IsPlaying != true) yield break;
                }
                else if (driver.PreHideRootMr)
                {
                    var rootMr = go.GetComponent<MeshRenderer>();
                    if (rootMr != null) rootMr.enabled = false;
                }
                go.SetActive(true);
                try { FSMUtility.SendEventToGameObject(go, "BATTLE START", false); } catch { }
            }
            else
            {
                yield return SpawnOverworldZSilhouetteRoutine(go, hm, driver.Spawn, driver.TargetScale);
            }

            if (go != null && guard != null)
            {
                driver.SafeUntil = Mathf.Max(driver.SafeUntil, Time.time + 0.25f);
                guard.DeferUntilCustomSpawnDone = false;
                guard.NotifyWaveActivated();
            }
        }

        private IEnumerator SpawnOverworldZSilhouetteRoutine(
            GameObject go,
            HealthManager hm,
            ChallengeEnemySpawn spawn,
            Vector3 targetScale)
        {
            EnsureSpawnVfxAndAudio();
            Vector3 endPos = new Vector3(spawn.X, spawn.Y, 0f);
            var rootRb = go.GetComponent<Rigidbody2D>();
            bool isFlyer = rootRb == null || rootRb.bodyType == RigidbodyType2D.Kinematic || rootRb.gravityScale <= 0.05f;

            var tkSprites = go.GetComponentsInChildren<tk2dSprite>(true);
            var srs = go.GetComponentsInChildren<SpriteRenderer>(true);
            var allR = go.GetComponentsInChildren<Renderer>(true);
            var origTk = new Color[tkSprites.Length]; for (int i = 0; i < tkSprites.Length; i++) origTk[i] = tkSprites[i] != null ? tkSprites[i].color : Color.white;
            var origSr = new Color[srs.Length]; for (int i = 0; i < srs.Length; i++) origSr[i] = srs[i] != null ? srs[i].color : Color.white;

            var resume = SuspendForEntrance(go);

            Vector3 startPos = isFlyer
                ? new Vector3(spawn.X, spawn.Y + 0.65f, 1.90f)
                : new Vector3(spawn.X, spawn.Y - 0.35f, 1.80f);
            Vector3 startScale = targetScale * 0.82f;
            Color bgShadowTint = new Color(0.18f, 0.17f, 0.22f, 1.0f);
            var mpb = new MaterialPropertyBlock();

            go.transform.position = startPos;
            go.transform.localScale = startScale;
            ApplyTint(allR, mpb, tkSprites, origTk, srs, origSr, bgShadowTint, 0.35f);
            go.SetActive(true);

            try
            {
                var anim = go.GetComponent<tk2dSpriteAnimator>() ?? go.GetComponentInChildren<tk2dSpriteAnimator>(true);
                int emergeClip = isFlyer
                    ? FindClipId(anim, "Fly", "Hover", "Idle")
                    : FindClipId(anim, "Ambush Jump", "Jump", "Leap", "Air", "Idle");
                if (emergeClip >= 0)
                {
                    var clip = anim.GetClipById(emergeClip);
                    if (clip != null) anim.PlayFromFrame(clip, 0);
                }
            }
            catch { }

            PlaySpawnSfx(endPos, _bgLeapClip, 0.46f, UnityEngine.Random.Range(0.95f, 1.06f));

            float emergeDur = 0.46f * spawn.EntranceTime;
            float elapsed = 0f;
            while (elapsed < emergeDur && go != null)
            {
                float t = Mathf.Clamp01(elapsed / emergeDur);
                float ease = 1f - Mathf.Pow(1f - t, 3f);
                Vector3 pos = Vector3.Lerp(startPos, endPos, ease);
                if (!isFlyer)
                    pos.y += Mathf.Sin(t * Mathf.PI) * 0.76f;
                go.transform.position = pos;
                go.transform.localScale = Vector3.Lerp(startScale, targetScale, ease);
                float fadeAlpha = Mathf.Clamp01(0.35f + t * 1.45f);
                ApplyTint(allR, mpb, tkSprites, origTk, srs, origSr, Color.Lerp(bgShadowTint, Color.white, ease), fadeAlpha);
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (go == null) yield break;

            go.transform.position = endPos;
            go.transform.localScale = targetScale;
            ClearTint(allR, tkSprites, origTk, srs, origSr);
            if (!isFlyer)
                SpawnDustBurst(endPos, new Color(0.88f, 0.86f, 0.80f, 0.55f), dualHorizontal: false);

            resume();
            if (IsNonHittableEnemyLayer(go.layer)) go.layer = 11;
            try
            {
                var chaser = PlayMakerFSM.FindFsmOnGameObject(go, "chaser");
                var startAlert = chaser?.FsmVariables?.FindFsmBool("Start Alert");
                if (startAlert != null) startAlert.Value = true;
                FSMUtility.SendEventToGameObject(go, "BATTLE START", false);
            }
            catch { }
        }

        private static bool HasAuthoredWaveEntranceClip(GameObject go)
        {
            if (go == null) return false;
            var anim = go.GetComponent<tk2dSpriteAnimator>() ?? go.GetComponentInChildren<tk2dSpriteAnimator>(true);
            string clipName = GetDefaultClipName(anim);
            if (string.IsNullOrEmpty(clipName)) return false;
            // NOTE: Exclude "Sleep 1"/"Sleep 2"/"Stage Sleep" — those are visible static scenery poses with a 1-hit Sleep Collider!
            return string.Equals(clipName, "Fly In", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "Flutter In", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "Fly In Instant", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "Preacher Pray", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "Ambush", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "Ambush Idle", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "BG", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "BG Idle", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clipName, "Hide", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetDefaultClipName(tk2dSpriteAnimator anim)
        {
            if (anim == null || anim.Library == null) return "";
            try
            {
                var clip = anim.DefaultClip ?? anim.GetClipById(anim.DefaultClipId);
                return clip != null && !string.IsNullOrEmpty(clip.name) ? clip.name : "";
            }
            catch { return ""; }
        }

        private static int FindClipId(tk2dSpriteAnimator anim, params string[] names)
        {
            if (anim == null || anim.Library == null || names == null) return -1;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.IsNullOrEmpty(names[i])) continue;
                try
                {
                    int id = anim.GetClipIdByName(names[i]);
                    if (id >= 0) return id;
                }
                catch { }
            }
            return -1;
        }

        private static bool HasAnyFsmState(PlayMakerFSM[] fsms, params string[] stateNames)
        {
            if (fsms == null || stateNames == null) return false;
            for (int f = 0; f < fsms.Length; f++)
            {
                var states = fsms[f]?.Fsm?.States;
                if (states == null) continue;
                for (int s = 0; s < states.Length; s++)
                {
                    string stName = states[s]?.Name;
                    if (string.IsNullOrEmpty(stName)) continue;
                    for (int n = 0; n < stateNames.Length; n++)
                    {
                        if (string.Equals(stName, stateNames[n], StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Configures Team Cherry's authentic PlayMaker + tk2dSpriteAnimator DefaultClipId & Z-depth
        /// background-emergence pipeline BEFORE activation:
        /// - First preserves the template's exact Unity-Editor-authored wave entrance clip & Z if harvested from Wave 2+!
        /// - Only synthesizes a native BG clip ("Preacher Pray" for ground / "Fly In" for flyers) when
        ///   a template came from a Wave-1 standing copy or overworld copy!
        /// </summary>
        private static bool TryConfigureNativeBackgroundEmergence(
            GameObject go,
            HarvestedEnemyTemplate template,
            out float nativeSpawnZ,
            out bool preHideRootRenderer)
        {
            nativeSpawnZ = 0f;
            preHideRootRenderer = false;
            if (go == null) return false;
            if (ChallengeEnemySources.NativeBurrow(template?.JournalId)) return true;

            var fsms = go.GetComponentsInChildren<PlayMakerFSM>(true);
            var anim = go.GetComponent<tk2dSpriteAnimator>() ?? go.GetComponentInChildren<tk2dSpriteAnimator>(true);

            // Clawmaiden's Battle Ready leads to Wake, not a background entrance.
            // Starting beyond Z=1 takes her off-plane and can teleport her away.
            // Wake also expects a visible body (no SetMeshRenderer until teleport).
            if (template?.JournalId == "Song Handmaiden")
            {
                int battle = FindClipId(anim, "Battle");
                if (battle >= 0) anim.DefaultClipId = battle;
                var body = go.GetComponent<MeshRenderer>();
                if (body != null) body.enabled = true;
                return battle >= 0;
            }

            // PRIORITY 1: Keep Team Cherry's exact authored Wave 2+ clip & Z depth untouched (excluding static Sleep scenery)!
            if (template != null && anim != null && template.AuthoredDefaultClipId >= 0)
            {
                anim.DefaultClipId = template.AuthoredDefaultClipId;
                string authoredName = GetDefaultClipName(anim);
                if (string.Equals(authoredName, "Fly In", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "Flutter In", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "Fly In Instant", StringComparison.OrdinalIgnoreCase))
                {
                    nativeSpawnZ = Mathf.Abs(template.AuthoredLocalZ) > 0.05f ? template.AuthoredLocalZ : 0f;
                    preHideRootRenderer = true;
                    return true;
                }
                if (string.Equals(authoredName, "Preacher Pray", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "Ambush", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "Ambush Idle", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "BG", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "BG Idle", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(authoredName, "Hide", StringComparison.OrdinalIgnoreCase))
                {
                    nativeSpawnZ = template.AuthoredLocalZ > 0.35f ? template.AuthoredLocalZ : 1.6f;
                    preHideRootRenderer = true;
                    return true;
                }
            }

            var rb = go.GetComponent<Rigidbody2D>();
            bool isFlyer = rb == null || rb.bodyType == RigidbodyType2D.Kinematic || rb.gravityScale <= 0.05f;

            // PRIORITY 2: Ground / Pilgrim Background Rise or Leap ("Preacher Pray" -> "Enter Leap" / "Fly Up")
            int preacherId = FindClipId(anim, "Preacher Pray");
            if (preacherId >= 0 && HasAnyFsmState(fsms, "Preacher Pray"))
            {
                anim.DefaultClipId = preacherId;
                nativeSpawnZ = 1.6f;
                preHideRootRenderer = true;
                return true;
            }

            // PRIORITY 3: Flying / Hovering Arena Wave Entrance ("Fly In") — ONLY on true flyers!
            int flyInId = FindClipId(anim, "Fly In");
            if (isFlyer && flyInId >= 0 && HasAnyFsmState(fsms, "Fly In Ready", "Fly In Pause", "Fly In"))
            {
                anim.DefaultClipId = flyInId;
                nativeSpawnZ = 0f;
                preHideRootRenderer = true;
                return true;
            }

            // Battle Ready alone does not imply an off-plane entrance.
            if (HasAnyFsmState(fsms, "Set BG", "BG Wait", "BG Idle"))
            {
                int bgClipId = FindClipId(anim, "BG Idle", "BG", "Hide");
                if (bgClipId >= 0)
                    anim.DefaultClipId = bgClipId;
                nativeSpawnZ = 1.6f;
                preHideRootRenderer = HasAnyFsmState(fsms, "Battle Ready", "BG Wait");
                return true;
            }

            return false;
        }

        /// <summary>
        /// When spawning via Drop In, ensure an enemy harvested from Wave 2+
        /// (whose defaultClipId was "Fly In" or "Preacher Pray") starts in a direct combat-ready clip
        /// instead of vanishing into a second background emergence after landing!
        /// </summary>
        private static void NeutralizeWaveEntranceClipForDirectCombat(GameObject go)
        {
            if (go == null) return;
            var anim = go.GetComponent<tk2dSpriteAnimator>() ?? go.GetComponentInChildren<tk2dSpriteAnimator>(true);
            if (anim == null || anim.Library == null) return;
            if (!HasAuthoredWaveEntranceClip(go)) return;

            int directClipId = FindClipId(anim, "Idle", "Hover", "Fly", "Stand", "Alert", "Walk", "Pray");
            if (directClipId >= 0)
                anim.DefaultClipId = directClipId;
        }

        // STYLE 0: Native Silksong Background Emergence (1:1 Team Cherry FSM emergence + clean Z-depth silhouette fallback)
        private IEnumerator SpawnBackgroundEmergeRoutine(
            GameObject go,
            HealthManager hm,
            HarvestedEnemyTemplate template,
            ChallengeEnemySpawn spawn,
            Vector3 targetScale,
            Action<GameObject, HealthManager> onSpawned)
        {
            EnsureSpawnVfxAndAudio();
            Vector3 endPos = new Vector3(spawn.X, spawn.Y, 0f);
            Bounds arenaBounds = GetArenaCameraBounds(go.scene, endPos);

            // BRANCH A: Enemy has Team Cherry's native PlayMaker background-emergence states
            // ("Fly In", "Preacher Pray" -> "Enter Leap", "Ambush Ready", "Set BG" / "Battle Ready")!
            if (TryConfigureNativeBackgroundEmergence(go, template, out float nativeSpawnZ, out bool preHideRootRenderer))
            {
                Vector3 initPos = new Vector3(spawn.X, spawn.Y, nativeSpawnZ);
                RewriteEnemySpawnVars(go, initPos, arenaBounds);
                go.transform.position = initPos;
                go.transform.localScale = targetScale;

                // Pre-hide root MeshRenderer during PlayMaker's 1-frame "Pause" state so the enemy
                // NEVER flashes visibly at (X, Y) for 1 frame before Init -> Fly In Pause / Preacher Pray runs!
                if (preHideRootRenderer)
                {
                    var rootMr = go.GetComponent<MeshRenderer>();
                    if (rootMr != null) rootMr.enabled = false;
                }

                try
                {
                    var bse = go.GetComponent<BattleSceneEnemy>();
                    if (bse != null)
                    {
                        bse.OnAwake();
                        bse.OnStart();
                        bse.SetActive(true);
                    }
                }
                catch { }

                go.SetActive(true);
                StartCoroutine(DriveNativeBattleStartHandshakeRoutine(go, endPos, spawn.IsVoid));
                onSpawned?.Invoke(go, hm);
                yield break;
            }

            // BRANCH B: Overworld / Wave-1 floor templates without native BG-emerge FSM states —
            // replicate Team Cherry's exact Z-depth dark-silhouette Fly In / Enter Leap onto Z = 0!
            NeutralizeWaveEntranceClipForDirectCombat(go);
            RewriteEnemySpawnVars(go, endPos, arenaBounds);

            var rootRb = go.GetComponent<Rigidbody2D>();
            bool isFlyer = rootRb == null || rootRb.bodyType == RigidbodyType2D.Kinematic || rootRb.gravityScale <= 0.05f;

            var tkSprites = go.GetComponentsInChildren<tk2dSprite>(true);
            var srs = go.GetComponentsInChildren<SpriteRenderer>(true);
            var allR = go.GetComponentsInChildren<Renderer>(true);
            var origTk = new Color[tkSprites.Length]; for (int i = 0; i < tkSprites.Length; i++) origTk[i] = tkSprites[i] != null ? tkSprites[i].color : Color.white;
            var origSr = new Color[srs.Length]; for (int i = 0; i < srs.Length; i++) origSr[i] = srs[i] != null ? srs[i].color : Color.white;

            // Suspend FSMs, Rigidbody2D, Colliders, and DamageHero during the 0.46s Z-depth emergence
            // so gravity and Init states never fight the emergence trajectory!
            var resume = SuspendForEntrance(go);

            Vector3 startPos = isFlyer
                ? new Vector3(spawn.X, spawn.Y + 0.65f, 1.90f)
                : new Vector3(spawn.X, spawn.Y - 0.35f, 1.80f);
            Vector3 startScale = targetScale * 0.82f;
            Color bgShadowTint = new Color(0.18f, 0.17f, 0.22f, 1.0f);
            var mpb = new MaterialPropertyBlock();

            go.transform.position = startPos;
            go.transform.localScale = startScale;
            // Pre-apply dark silhouette tint BEFORE SetActive(true) so Frame 0 never flashes bright white!
            ApplyTint(allR, mpb, tkSprites, origTk, srs, origSr, bgShadowTint, 0.35f);
            go.SetActive(true);

            // Play appropriate jump / fly clip during emergence if present
            try
            {
                var anim = go.GetComponent<tk2dSpriteAnimator>() ?? go.GetComponentInChildren<tk2dSpriteAnimator>(true);
                int emergeClip = isFlyer
                    ? FindClipId(anim, "Fly", "Hover", "Idle")
                    : FindClipId(anim, "Ambush Jump", "Jump", "Leap", "Air", "Idle");
                if (emergeClip >= 0)
                {
                    var clip = anim.GetClipById(emergeClip);
                    if (clip != null) anim.PlayFromFrame(clip, 0);
                }
            }
            catch { }

            PlaySpawnSfx(endPos, _bgLeapClip, 0.46f, UnityEngine.Random.Range(0.95f, 1.06f));

            float emergeDur = 0.46f * spawn.EntranceTime;
            float elapsed = 0f;
            while (elapsed < emergeDur && go != null)
            {
                float t = Mathf.Clamp01(elapsed / emergeDur);
                float ease = 1f - Mathf.Pow(1f - t, 3f);
                Vector3 pos = Vector3.Lerp(startPos, endPos, ease);
                if (!isFlyer)
                    pos.y += Mathf.Sin(t * Mathf.PI) * 0.76f;
                go.transform.position = pos;
                go.transform.localScale = Vector3.Lerp(startScale, targetScale, ease);
                float fadeAlpha = Mathf.Clamp01(0.35f + t * 1.45f);
                ApplyTint(allR, mpb, tkSprites, origTk, srs, origSr, Color.Lerp(bgShadowTint, Color.white, ease), fadeAlpha);
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (go == null) { onSpawned?.Invoke(null, null); yield break; }

            go.transform.position = endPos;
            go.transform.localScale = targetScale;
            ClearTint(allR, tkSprites, origTk, srs, origSr);
            if (!isFlyer)
                SpawnDustBurst(endPos, new Color(0.88f, 0.86f, 0.80f, 0.55f), dualHorizontal: false);

            resume();
            try
            {
                var chaser = PlayMakerFSM.FindFsmOnGameObject(go, "chaser");
                var startAlert = chaser?.FsmVariables?.FindFsmBool("Start Alert");
                if (startAlert != null) startAlert.Value = true;
            }
            catch { }
            ActivateEnemyAi(go, endPos, spawn.IsVoid);
            onSpawned?.Invoke(go, hm);
        }

        // STYLE 2: Drop In — clear ON-SCREEN ceiling dust, expanding landing shadow, 20 large pebbles & heavy impact
        private IEnumerator SpawnDropInRoutine(GameObject go, HealthManager hm, ChallengeEnemySpawn spawn, Vector3 targetScale, Action<GameObject, HealthManager> onSpawned)
        {
            EnsureSpawnVfxAndAudio();
            NeutralizeWaveEntranceClipForDirectCombat(go);
            var tkSprites = go.GetComponentsInChildren<tk2dSprite>(true);
            var srs = go.GetComponentsInChildren<SpriteRenderer>(true);
            var allR = go.GetComponentsInChildren<Renderer>(true);
            var origTk = new Color[tkSprites.Length]; for (int i = 0; i < tkSprites.Length; i++) origTk[i] = tkSprites[i] != null ? tkSprites[i].color : Color.white;
            var origSr = new Color[srs.Length]; for (int i = 0; i < srs.Length; i++) origSr[i] = srs[i] != null ? srs[i].color : Color.white;
            var resume = SuspendForEntrance(go);

            // Find real ceiling Y and clamp telegraph spawn height INSIDE the active camera viewport
            float realCeilingY = spawn.Y + 8.5f;
            try
            {
                var hit = Physics2D.Raycast(new Vector2(spawn.X, spawn.Y + 0.5f), Vector2.up, 14f, 1 << 8);
                if (hit.collider != null && !hit.collider.isTrigger)
                    realCeilingY = Mathf.Clamp(hit.point.y - 0.35f, spawn.Y + 4.0f, spawn.Y + 13.0f);
            }
            catch { }

            Camera cam = GameCameras.instance?.mainCamera ?? Camera.main;
            float camTopY = cam != null ? (cam.transform.position.y + cam.orthographicSize - 0.35f) : realCeilingY;
            float dustStartY = Mathf.Max(spawn.Y + 3.2f, Mathf.Min(realCeilingY, camTopY));

            float groundY = spawn.Y - 0.6f;
            try
            {
                var gHit = Physics2D.Raycast(new Vector2(spawn.X, spawn.Y + 1.0f), Vector2.down, 14f, 1 << 8);
                if (gHit.collider != null && !gHit.collider.isTrigger)
                    groundY = gHit.point.y;
            }
            catch { }

            // Phase 1: Expanding dark landing shadow + native silk lane telegraph + ON-SCREEN dust & 20 pebbles (0.72s)
            var shadowGo = new GameObject("ChallengeDropShadow");
            shadowGo.transform.position = new Vector3(spawn.X, groundY + 0.1f, -0.10f);
            shadowGo.transform.localScale = new Vector3(0.35f, 0.14f, 1f);
            var shadowSr = shadowGo.AddComponent<SpriteRenderer>();
            shadowSr.sprite = _shadowPuffSprite;
            shadowSr.color = new Color(0.05f, 0.05f, 0.08f, 0.65f);
            shadowSr.sortingOrder = 47;

            var ceilCloudGo = new GameObject("ChallengeCeilingDustCloud");
            ceilCloudGo.transform.position = new Vector3(spawn.X, dustStartY, -0.15f);
            ceilCloudGo.transform.localScale = new Vector3(0.9f, 0.45f, 1f);
            var ceilCloudSr = ceilCloudGo.AddComponent<SpriteRenderer>();
            ceilCloudSr.sprite = _shadowPuffSprite;
            ceilCloudSr.color = new Color(0.90f, 0.86f, 0.78f, 0.86f);
            ceilCloudSr.sortingOrder = 51;

            const int debrisCount = 20;
            var debrisGo = new GameObject[debrisCount];
            var debrisDelay = new float[debrisCount];
            var debrisVy = new float[debrisCount];
            var debrisSpin = new float[debrisCount];
            for (int i = 0; i < debrisCount; i++)
            {
                var dg = new GameObject($"CeilDebris_{i}");
                dg.transform.position = new Vector3(spawn.X + UnityEngine.Random.Range(-1.55f, 1.55f), dustStartY, -0.14f);
                float sc = UnityEngine.Random.Range(0.75f, 1.45f);
                dg.transform.localScale = new Vector3(sc, sc, 1f);
                var dsr = dg.AddComponent<SpriteRenderer>();
                bool isPebble = (i % 3) != 0;
                dsr.sprite = isPebble ? _pebbleSprite : _shadowPuffSprite;
                dsr.color = isPebble
                    ? new Color(0.92f, 0.88f, 0.78f, 0.96f)
                    : new Color(0.88f, 0.85f, 0.78f, 0.58f);
                dsr.sortingOrder = isPebble ? 52 : 50;
                debrisDelay[i] = UnityEngine.Random.Range(0f, 0.34f);
                debrisVy[i] = UnityEngine.Random.Range(1.2f, 3.0f);
                debrisSpin[i] = UnityEngine.Random.Range(-240f, 240f);
                dg.SetActive(false);
                debrisGo[i] = dg;
            }

            void UpdateDebris(float totalTime, float dt)
            {
                for (int i = 0; i < debrisCount; i++)
                {
                    var dg = debrisGo[i];
                    if (dg == null || totalTime < debrisDelay[i]) continue;
                    if (!dg.activeSelf) dg.SetActive(true);
                    debrisVy[i] += 26f * dt;
                    var p = dg.transform.position;
                    p.y -= debrisVy[i] * dt;
                    if (p.y < groundY - 0.1f) { dg.SetActive(false); continue; }
                    dg.transform.position = p;
                    dg.transform.Rotate(0f, 0f, debrisSpin[i] * dt);
                }
            }

            PlaySpawnSfx(new Vector3(spawn.X, dustStartY, 0f), _ceilingDustClip, 0.72f, UnityEngine.Random.Range(0.92f, 1.08f));

            float showerDur = 0.72f * spawn.EntranceTime;
            float totalElapsed = 0f;
            while (totalElapsed < showerDur)
            {
                float dt = Time.deltaTime;
                float t = Mathf.Clamp01(totalElapsed / showerDur);
                float smooth = Mathf.SmoothStep(0f, 1f, t);
                if (ceilCloudGo != null)
                {
                    float cs = Mathf.Lerp(0.9f, 3.2f, smooth);
                    ceilCloudGo.transform.localScale = new Vector3(cs, cs * 0.44f, 1f);
                }
                if (shadowGo != null)
                {
                    float ss = Mathf.Lerp(0.35f, 1.85f, smooth);
                    shadowGo.transform.localScale = new Vector3(ss, ss * 0.34f, 1f);
                }
                UpdateDebris(totalElapsed, dt);
                totalElapsed += dt;
                yield return null;
            }

            if (go == null)
            {
                if (ceilCloudGo != null) Destroy(ceilCloudGo);
                if (shadowGo != null) Destroy(shadowGo);
                for (int i = 0; i < debrisCount; i++) if (debrisGo[i] != null) Destroy(debrisGo[i]);
                onSpawned?.Invoke(null, null);
                yield break;
            }

            // Phase 2: Gravity-accelerated drop from just above the visible top edge (0.34s)
            float dropStartY = dustStartY + 1.4f;
            PlaySpawnSfx(new Vector3(spawn.X, dropStartY, 0f), _dropWhistleClip, 0.58f, UnityEngine.Random.Range(0.94f, 1.06f));
            // Stretching around the Clapper's high pivot pushes its feet through
            // the floor even when the final position is correct.
            bool clapper = spawn.JournalId == "Song Heavy Sentry";
            Vector3 fallScale = clapper ? targetScale : new Vector3(targetScale.x * 0.90f, targetScale.y * 1.12f, targetScale.z);
            go.transform.position = new Vector3(spawn.X, dropStartY, 0f);
            go.transform.localScale = fallScale;
            go.SetActive(true);

            float fallDur = 0.34f * spawn.EntranceTime;
            float elapsed = 0f;
            while (elapsed < fallDur && go != null)
            {
                float dt = Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / fallDur);
                float fall = t * t;
                go.transform.position = new Vector3(spawn.X, Mathf.Lerp(dropStartY, spawn.Y, fall), 0f);
                UpdateDebris(totalElapsed, dt);
                totalElapsed += dt;
                elapsed += dt;
                yield return null;
            }

            if (ceilCloudGo != null) StartCoroutine(FadeAndDestroyObjRoutine(ceilCloudGo, new[] { ceilCloudSr }, new Vector3(3.6f, 1.4f, 1f), 0.25f));
            if (shadowGo != null) StartCoroutine(FadeAndDestroyObjRoutine(shadowGo, new[] { shadowSr }, new Vector3(2.3f, 0.7f, 1f), 0.16f));
            for (int i = 0; i < debrisCount; i++) if (debrisGo[i] != null) Destroy(debrisGo[i]);

            if (go == null) { onSpawned?.Invoke(null, null); yield break; }

            // Phase 3: Heavy ground impact + native thunk FX + dual dust plumes + squash-and-stretch (0.11s)
            Vector3 endPos = new Vector3(spawn.X, spawn.Y, 0f);
            go.transform.position = endPos;
            PlaySpawnSfx(endPos, _landThudClip, 0.78f, UnityEngine.Random.Range(0.90f, 1.05f));
            SpawnDustBurst(endPos, new Color(0.90f, 0.88f, 0.82f, 0.82f), dualHorizontal: true);
            try
            {
                if (GlobalSettings.Effects.EnemyNailTerrainThunk != null)
                {
                    var thunk = Instantiate(GlobalSettings.Effects.EnemyNailTerrainThunk, new Vector3(spawn.X, groundY, -0.1f), Quaternion.identity);
                    if (thunk != null) Destroy(thunk, 1.5f);
                }
            }
            catch { }

            Vector3 squashScale = clapper ? targetScale : new Vector3(targetScale.x * 1.18f, targetScale.y * 0.84f, targetScale.z);
            float squashDur = 0.11f * spawn.EntranceTime;
            elapsed = 0f;
            while (elapsed < squashDur && go != null)
            {
                float t = Mathf.Clamp01(elapsed / squashDur);
                go.transform.localScale = Vector3.Lerp(squashScale, targetScale, Mathf.SmoothStep(0f, 1f, t));
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (go == null) { onSpawned?.Invoke(null, null); yield break; }

            go.transform.localScale = targetScale;
            ClearTint(allR, tkSprites, origTk, srs, origSr);
            resume();
            ActivateEnemyAi(go, endPos, spawn.IsVoid);
            onSpawned?.Invoke(go, hm);
        }

        private static void RemapWorldRangeIfOutside(HutongGames.PlayMaker.FsmVariables vars, string minKey, string maxKey, float targetCoord, float arenaMin, float arenaMax)
        {
            var fMin = vars.FindFsmFloat(minKey);
            var fMax = vars.FindFsmFloat(maxKey);
            if (fMin == null || fMax == null) return;
            if (fMax.Value <= fMin.Value + 4f) return;
            // Only remap absolute world-coordinate bounds (skip small local offsets like -3..+3)
            if (Mathf.Abs(fMin.Value) < 5f && Mathf.Abs(fMax.Value) < 5f) return;
            if (targetCoord < fMin.Value - 2f || targetCoord > fMax.Value + 2f)
            {
                fMin.Value = arenaMin;
                fMax.Value = arenaMax;
            }
        }

        private static void RewriteEnemySpawnVars(GameObject go, Vector3 spawnPos, Bounds? arenaBoundsOpt = null)
        {
            if (go == null) return;
            try
            {
                Bounds arenaBounds = arenaBoundsOpt ?? GetArenaCameraBounds(go.scene, new Vector3(spawnPos.x, spawnPos.y, 0f));
                float clampMinX = arenaBounds.min.x + 2.2f;
                float clampMaxX = Mathf.Max(clampMinX + 4f, arenaBounds.max.x - 2.2f);
                float clampMinY = arenaBounds.min.y + 1.4f;
                float clampMaxY = Mathf.Max(clampMinY + 3f, arenaBounds.max.y - 2.0f);

                var cleanup = go.GetComponent<SpawnAnchorCleanup>();
                GameObject spawnAnchor = cleanup != null ? cleanup.Anchor : null;
                GameObject GetOrCreateAnchor()
                {
                    if (spawnAnchor != null) return spawnAnchor;
                    spawnAnchor = new GameObject($"ChallengeSpawnAnchor_{go.name}");
                    spawnAnchor.transform.position = new Vector3(spawnPos.x, spawnPos.y, 0f);
                    if (go.scene.IsValid() && go.scene.isLoaded)
                    {
                        try { SceneManager.MoveGameObjectToScene(spawnAnchor, go.scene); } catch { }
                    }
                    if (cleanup == null) cleanup = go.AddComponent<SpawnAnchorCleanup>();
                    cleanup.Anchor = spawnAnchor;
                    return spawnAnchor;
                }

                string[] xKeys = { "Start X", "Home X", "Init X", "Origin X", "Spawn X" };
                string[] yKeys = { "Start Y", "Home Y", "Init Y", "Origin Y", "Spawn Y" };
                string[] vKeys = { "Start Pos", "Home Pos", "Origin", "Spawn Pos" };
                foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (fsm?.FsmVariables == null) continue;
                    var vars = fsm.FsmVariables;
                    // A placed juror is a standalone enemy, never a pooled Crawfather summon.
                    if (go.name.StartsWith("ChallengeEnemy_Crowman", StringComparison.Ordinal))
                    {
                        var summon = vars.FindFsmBool("z_Summon");
                        if (summon != null) summon.Value = false;
                    }
                    if (go.name == "ChallengeEnemy_Mitefly")
                    {
                        var battler = vars.FindFsmBool("Battler");
                        if (battler != null) battler.Value = true;
                    }
                    foreach (var k in xKeys)
                    {
                        var fv = vars.FindFsmFloat(k);
                        if (fv != null) fv.Value = spawnPos.x;
                    }
                    foreach (var k in yKeys)
                    {
                        var fv = vars.FindFsmFloat(k);
                        if (fv != null) fv.Value = spawnPos.y;
                    }
                    foreach (var k in vKeys)
                    {
                        var v3 = vars.FindFsmVector3(k);
                        if (v3 != null) v3.Value = spawnPos;
                        var v2 = vars.FindFsmVector2(k);
                        if (v2 != null) v2.Value = new Vector2(spawnPos.x, spawnPos.y);
                    }

                    var zTarget = vars.FindFsmFloat("Z Target");
                    if (zTarget != null) zTarget.Value = 0f;
                    if (spawnPos.z > 0.01f)
                    {
                        var zPos = vars.FindFsmFloat("Z Pos");
                        if (zPos != null) zPos.Value = spawnPos.z;
                    }

                    // Remap donor-room teleport / patrol X & Y bounds when spawning in a different arena
                    RemapWorldRangeIfOutside(vars, "X Min", "X Max", spawnPos.x, clampMinX, clampMaxX);
                    RemapWorldRangeIfOutside(vars, "Min X", "Max X", spawnPos.x, clampMinX, clampMaxX);
                    RemapWorldRangeIfOutside(vars, "Left X", "Right X", spawnPos.x, clampMinX, clampMaxX);
                    RemapWorldRangeIfOutside(vars, "Tele X Min", "Tele X Max", spawnPos.x, clampMinX, clampMaxX);
                    RemapWorldRangeIfOutside(vars, "Arena X Min", "Arena X Max", spawnPos.x, clampMinX, clampMaxX);
                    RemapWorldRangeIfOutside(vars, "Y Min", "Y Max", spawnPos.y, clampMinY, clampMaxY);
                    RemapWorldRangeIfOutside(vars, "Min Y", "Max Y", spawnPos.y, clampMinY, clampMaxY);
                    RemapWorldRangeIfOutside(vars, "Floor Y", "Roof Y", spawnPos.y, clampMinY, clampMaxY);
                    RemapWorldRangeIfOutside(vars, "Tele Y Min", "Tele Y Max", spawnPos.y, clampMinY, clampMaxY);

                    if (vars.GameObjectVariables != null)
                    {
                        foreach (var gv in vars.GameObjectVariables)
                        {
                            if (gv == null || string.IsNullOrEmpty(gv.Name)) continue;
                            if (string.Equals(gv.Name, "Hero", StringComparison.OrdinalIgnoreCase) && HeroController.instance != null)
                            {
                                gv.Value = HeroController.instance.gameObject;
                            }
                            else if (gv.Name == "Spear Appear Point")
                            {
                                // The spear detaches on Init. Its casting point must stay
                                // attached to this particular moving and turning maiden.
                                var point = go.transform.Find("Spear Appear Point");
                                if (point != null) gv.Value = point.gameObject;
                            }
                            else if (gv.Name.IndexOf("Spawn Pos", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     gv.Name.IndexOf("Appear Point", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     gv.Name.IndexOf("Start Point", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                // Rebind "Spawn Pos Alt" (Maestro / Choir Bellbearer) & spawn anchors to our exact spawn spot!
                                gv.Value = GetOrCreateAnchor();
                            }
                        }
                    }
                }
            }
            catch { }
        }

        internal static bool ActiveStateListensForEvent(PlayMakerFSM fsm, string eventName)
        {
            if (fsm == null || !fsm.enabled || fsm.Fsm == null || string.IsNullOrEmpty(eventName))
                return false;
            try
            {
                var trans = fsm.Fsm.ActiveState?.Transitions;
                if (trans != null)
                {
                    for (int i = 0; i < trans.Length; i++)
                    {
                        if (trans[i]?.EventName != null &&
                            string.Equals(trans[i].EventName, eventName, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal static bool IsEntranceInProgressState(string stateName)
        {
            if (string.IsNullOrEmpty(stateName)) return false;
            string[] words = { "Pause", "Init", "Fly In", "Fly Up", "Battle Wait", "Preacher", "Enter", "Ambush", "Ready", "BG", "Off Plane", "Tele", "Appear" };
            for (int i = 0; i < words.Length; i++)
            {
                if (stateName.IndexOf(words[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        internal void ApplyVoidVfxIfEnabled(GameObject go, Vector3 spawnPos, bool isVoid)
        {
            if (!isVoid || go == null || go.GetComponent<ChallengeVoid>() != null) return;
            go.AddComponent<ChallengeVoid>();
        }

        /// <summary>
        /// Drives Team Cherry's native "BATTLE START" handshake continuously across frames:
        /// Enemies like Maestro run Pause (1 frame) -> Init -> Fly In Pause (~0.5s) -> Fly In Ready (waits for "BATTLE START").
        /// Sending "BATTLE START" on the exact frame the FSM enters Fly In Ready / Preacher Pray / Ambush Ready / Battle Ready
        /// triggers 100% authentic native background emergence without ever cutting off or missing the transition!
        /// </summary>
        private IEnumerator DriveNativeBattleStartHandshakeRoutine(GameObject go, Vector3 endPos, bool isVoid)
        {
            float elapsed = 0f;
            float hiddenTime = 0f;
            bool appliedVoid = false;
            bool forcedUnhide = false;
            int posCorrections = 0;
            var hm = go != null ? (go.GetComponent<HealthManager>() ?? go.GetComponentInChildren<HealthManager>(true)) : null;
            var rootMr = go != null ? go.GetComponent<MeshRenderer>() : null;

            while (elapsed < 4.2f && go != null && go.activeInHierarchy)
            {
                if (hm != null && (hm.isDead || hm.hp <= 0)) yield break;

                if (!appliedVoid && elapsed >= 0.04f)
                {
                    appliedVoid = true;
                    ApplyVoidVfxIfEnabled(go, endPos, isVoid);
                }

                bool anyInEntranceOrDormant = false;
                var fsms = go.GetComponentsInChildren<PlayMakerFSM>(false);
                for (int i = 0; i < fsms.Length; i++)
                {
                    var fsm = fsms[i];
                    if (fsm == null || !fsm.enabled || fsm.Fsm == null) continue;
                    string st = fsm.ActiveStateName ?? "";
                    if (IsEntranceInProgressState(st) || IsDormantStateName(st))
                        anyInEntranceOrDormant = true;

                    // Exact native handshake: fire "BATTLE START" the moment the active state is waiting for it!
                    if (ActiveStateListensForEvent(fsm, "BATTLE START"))
                    {
                        try { fsm.SendEvent("BATTLE START"); } catch { }
                    }
                    else if (elapsed >= 0.10f && IsDormantStateName(st) && !IsEntranceInProgressState(st))
                    {
                        SendFirstMatchingEvent(fsm, "BATTLE START", "WAKE", "ENTER", "APPEAR", "ALERT", "START");
                    }
                }

                // Prevent donor-coordinate snap during initial emergence
                if (elapsed < 0.9f && posCorrections < 2 && Vector2.Distance(go.transform.position, endPos) > 26f)
                {
                    go.transform.position = new Vector3(endPos.x, endPos.y, go.transform.position.z);
                    posCorrections++;
                }

                // Once all FSMs have exited entrance/dormant states into active combat, ensure Z = 0 and renderer visible
                if (!anyInEntranceOrDormant && elapsed >= 0.35f)
                {
                    if (rootMr != null && !rootMr.enabled)
                        rootMr.enabled = true;
                    if (elapsed >= 1.6f && Mathf.Abs(go.transform.position.z) > 0.05f)
                    {
                        var p = go.transform.position;
                        go.transform.position = new Vector3(p.x, p.y, 0f);
                    }
                }

                // Last-resort failsafe ONLY if an enemy remains hidden continuously for 3.5s
                if (rootMr != null && !rootMr.enabled)
                {
                    hiddenTime += Time.deltaTime;
                    if (!forcedUnhide && hiddenTime >= 3.5f)
                    {
                        forcedUnhide = true;
                        rootMr.enabled = true;
                        foreach (var c in go.GetComponents<Collider2D>())
                            if (c != null) c.enabled = true;
                        if (hm != null && !hm.enabled) hm.enabled = true;
                        var rb = go.GetComponent<Rigidbody2D>();
                        if (rb != null) rb.simulated = true;
                        var p = go.transform.position;
                        go.transform.position = new Vector3(
                            Vector2.Distance(p, endPos) > 24f ? endPos.x : p.x,
                            Vector2.Distance(p, endPos) > 24f ? endPos.y : p.y,
                            0f);
                        foreach (var fsm in fsms)
                            SendFirstMatchingEvent(fsm, "BATTLE START", "TELE IN", "APPEAR", "WAKE", "ENTER", "ALERT", "START");
                    }
                }
                else
                {
                    hiddenTime = 0f;
                }

                elapsed += Time.deltaTime;
                yield return null;
            }
        }

        internal static bool SendFirstMatchingEvent(PlayMakerFSM fsm, params string[] events)
        {
            if (fsm == null || !fsm.enabled || fsm.Fsm == null || events == null) return false;
            try
            {
                var activeTrans = fsm.Fsm.ActiveState?.Transitions;
                var globalTrans = fsm.Fsm.GlobalTransitions;
                for (int i = 0; i < events.Length; i++)
                {
                    string ev = events[i];
                    if (string.IsNullOrEmpty(ev)) continue;
                    bool match = false;
                    if (activeTrans != null)
                    {
                        for (int t = 0; t < activeTrans.Length; t++)
                        {
                            if (activeTrans[t]?.EventName != null &&
                                string.Equals(activeTrans[t].EventName, ev, StringComparison.OrdinalIgnoreCase))
                            {
                                match = true;
                                break;
                            }
                        }
                    }
                    if (!match && globalTrans != null)
                    {
                        for (int t = 0; t < globalTrans.Length; t++)
                        {
                            if (globalTrans[t]?.EventName != null &&
                                string.Equals(globalTrans[t].EventName, ev, StringComparison.OrdinalIgnoreCase))
                            {
                                match = true;
                                break;
                            }
                        }
                    }
                    if (match)
                    {
                        fsm.SendEvent(ev);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal static bool IsDormantStateName(string stateName)
        {
            if (string.IsNullOrEmpty(stateName)) return false;
            string[] words = { "Ready", "Dormant", "Sleep", "Wait", "Inactive", "Init", "Hidden", "Off", "BG" };
            for (int i = 0; i < words.Length; i++)
            {
                if (stateName.IndexOf(words[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private void ActivateEnemyAi(GameObject go, Vector3 spawnPos, bool isVoid)
        {
            if (go == null) return;
            try
            {
                if (go.GetComponent<CustomWaveSpawnDriver>() == null)
                    RewriteEnemySpawnVars(go, spawnPos);
                var bse = go.GetComponent<BattleSceneEnemy>();
                if (bse != null)
                {
                    bse.OnAwake();
                    bse.OnStart();
                    bse.SetActive(true);
                }
                try { FSMUtility.SendEventToGameObject(go, "BATTLE START", false); } catch { }
                if (go.GetComponent<ChallengeEnemyReadinessGuard>() == null)
                    StartCoroutine(WakeAndStabilizeEnemyRoutine(go, spawnPos, isVoid));
            }
            catch { }
        }

        private IEnumerator WakeAndStabilizeEnemyRoutine(GameObject go, Vector3 spawnPos, bool isVoid)
        {
            // Give PlayMaker Start()/Init 2 clean frames before nudging any FSM
            yield return null;
            yield return null;
            if (go == null || !go.activeInHierarchy) yield break;

            try
            {
                foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (fsm == null || !fsm.enabled) continue;
                    if (IsDormantStateName(fsm.ActiveStateName))
                    {
                        SendFirstMatchingEvent(fsm, "BATTLE START", "WAKE", "TELE IN", "APPEAR", "ENTER", "ALERT", "START");
                    }
                }

                ApplyVoidVfxIfEnabled(go, spawnPos, isVoid);
            }
            catch { }

            // Monitor for 3.8s to fix donor teleports and permanently hidden bodies
            var hm = go.GetComponent<HealthManager>() ?? go.GetComponentInChildren<HealthManager>(true);
            var rootMr = go.GetComponent<MeshRenderer>();
            int posCorrections = 0;
            float elapsed = 0f;
            float hiddenTime = 0f;
            bool nudgedHidden = false;
            bool forcedUnhide = false;

            while (elapsed < 3.8f && go != null && go.activeInHierarchy)
            {
                if (hm != null && (hm.isDead || hm.hp <= 0)) yield break;

                if (elapsed < 0.7f && posCorrections < 2 && Vector2.Distance(go.transform.position, spawnPos) > 26f)
                {
                    go.transform.position = new Vector3(spawnPos.x, spawnPos.y, 0f);
                    posCorrections++;
                }

                bool bodyHidden = rootMr != null && !rootMr.enabled;
                if (bodyHidden)
                {
                    hiddenTime += Time.deltaTime;
                    if (!nudgedHidden && hiddenTime >= 1.8f)
                    {
                        nudgedHidden = true;
                        foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
                        {
                            if (fsm == null || !fsm.enabled) continue;
                            SendFirstMatchingEvent(fsm, "BATTLE START", "TELE IN", "APPEAR", "WAKE", "ENTER", "ALERT", "START");
                        }
                    }
                    else if (!forcedUnhide && hiddenTime >= 3.5f)
                    {
                        forcedUnhide = true;
                        if (rootMr != null) rootMr.enabled = true;
                        foreach (var c in go.GetComponents<Collider2D>())
                            if (c != null) c.enabled = true;
                        var rb = go.GetComponent<Rigidbody2D>();
                        if (rb != null) rb.simulated = true;
                        if (Vector2.Distance(go.transform.position, spawnPos) > 22f)
                            go.transform.position = new Vector3(spawnPos.x, spawnPos.y, 0f);

                        string[] stuckWords = { "Dormant", "Hidden", "Init", "Wait", "Sleep", "Tele Out", "Start" };
                        string[] combatWords = { "Tele In", "Appear", "Idle", "Hover", "Fly", "Chase", "Move", "Patrol" };
                        foreach (var fsm in go.GetComponentsInChildren<PlayMakerFSM>(true))
                        {
                            if (fsm == null || !fsm.enabled || fsm.Fsm?.States == null) continue;
                            string cur = fsm.ActiveStateName ?? "";
                            bool isStuck = false;
                            for (int i = 0; i < stuckWords.Length; i++)
                                if (cur.IndexOf(stuckWords[i], StringComparison.OrdinalIgnoreCase) >= 0) { isStuck = true; break; }
                            if (!isStuck) continue;

                            string targetState = null;
                            for (int cw = 0; cw < combatWords.Length && targetState == null; cw++)
                            {
                                for (int s = 0; s < fsm.Fsm.States.Length; s++)
                                {
                                    var st = fsm.Fsm.States[s];
                                    if (st?.Name != null && st.Name.IndexOf(combatWords[cw], StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        targetState = st.Name;
                                        break;
                                    }
                                }
                            }
                            if (targetState != null)
                            {
                                try { fsm.Fsm.SetState(targetState); } catch { }
                            }
                        }
                    }
                }
                else
                {
                    hiddenTime = 0f;
                }

                elapsed += Time.deltaTime;
                yield return null;
            }
        }

        // ==================== SHARED ARENA SANITIZATION HELPERS ====================

        public static void ClearAllLoadedArenaScenes(string baseArenaSceneName, bool lockGates)
        {
            if (string.IsNullOrEmpty(baseArenaSceneName)) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                if (!s.IsValid() || !s.isLoaded) continue;
                if (string.Equals(s.name, baseArenaSceneName, StringComparison.OrdinalIgnoreCase) ||
                    s.name.StartsWith(baseArenaSceneName + "_", StringComparison.OrdinalIgnoreCase))
                {
                    Instance?.HarvestSceneNow(s, s.name);
                    ClearArenaForCustomUse(s, lockGates);
                }
            }
        }

        public static void ClearArenaForCustomUse(Scene scene, bool lockGates)
        {
            if (!scene.IsValid()) return;
            try
            {
                var roots = scene.GetRootGameObjects();
                for (int r = 0; r < roots.Length; r++)
                {
                    var root = roots[r];
                    if (root == null) continue;

                    // Disable original BattleScene waves so vanilla encounter never fires.
                    // When lockGates == true, keep bs.gameObject, bs.gates, and bs.camLocks active so
                    // LockArenaGatesAndCameraNow() can slam the arena gates shut immediately!
                    foreach (var bs in root.GetComponentsInChildren<BattleScene>(true))
                    {
                        if (bs == null) continue;
                        if (bs.activeDuringBattle != null) bs.activeDuringBattle.SetActive(false);
                        if (bs.waves != null)
                        {
                            foreach (var w in bs.waves)
                            {
                                if (w != null) w.gameObject.SetActive(false);
                            }
                        }
                        bs.enabled = false;
                        if (lockGates)
                        {
                            foreach (var c in bs.GetComponents<Collider2D>())
                                if (c != null) c.enabled = false;
                            if (bs.gates != null) bs.gates.SetActive(true);
                            if (bs.camLocks != null) bs.camLocks.SetActive(true);
                        }
                        else
                        {
                            if (bs.camLocks != null) bs.camLocks.SetActive(false);
                            if (bs.gates != null) bs.gates.SetActive(false);
                            bs.gameObject.SetActive(false);
                        }
                    }

                    // Disable late EnemySpawners
                    foreach (var sp in root.GetComponentsInChildren<EnemySpawner>(true))
                    {
                        if (sp != null)
                        {
                            sp.enabled = false;
                            sp.gameObject.SetActive(false);
                        }
                    }

                    // Disable all original scene enemies (already harvested into vault!)
                    foreach (var hm in root.GetComponentsInChildren<HealthManager>(true))
                    {
                        if (hm == null || hm.gameObject == null) continue;
                        if (hm.gameObject.name.StartsWith("ChallengeEnemy_", StringComparison.Ordinal)) continue;
                        hm.gameObject.SetActive(false);
                    }

                    // Disable scripted boss/battle/encounter/ambush FSMs so vanilla encounters never trigger
                    foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(true))
                    {
                        if (fsm == null || fsm.gameObject == null) continue;
                        string gn = fsm.gameObject.name ?? "";
                        if (gn.StartsWith("ChallengeEnemy_", StringComparison.Ordinal)) continue;
                        if (fsm.GetComponent<HeroController>() != null || fsm.GetComponent<Camera>() != null) continue;
                        if (gn.IndexOf("Gate", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                        string fn = fsm.FsmName ?? "";
                        if (fn.IndexOf("Battle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            fn.IndexOf("Boss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            fn.IndexOf("Encounter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            fn.IndexOf("Ambush", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            fn.IndexOf("Gauntlet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            fn.IndexOf("Wave", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            fsm.enabled = false;
                        }
                    }

                    // In Editor mode (!lockGates), also neutralize scene hazards so flying is completely peaceful
                    if (!lockGates)
                    {
                        foreach (var dh in root.GetComponentsInChildren<DamageHero>(true))
                        {
                            if (dh == null || dh.gameObject == null) continue;
                            if (dh.gameObject.name.StartsWith("ChallengeEnemy_", StringComparison.Ordinal)) continue;
                            dh.enabled = false;
                        }
                        foreach (var hz in root.GetComponentsInChildren<HazardRespawnTrigger>(true))
                        {
                            if (hz != null) hz.enabled = false;
                        }
                    }

                    // Disable TransitionPoints during active challenge/editor so player doesn't accidentally leave room
                    foreach (var tp in root.GetComponentsInChildren<TransitionPoint>(true))
                    {
                        if (tp == null || tp.gameObject == null) continue;
                        var col = tp.GetComponent<Collider2D>();
                        if (col != null) col.enabled = false;
                    }
                }
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] ClearArenaForCustomUse warning: {ex.Message}");
            }
        }

        public static bool TriggerArenaIntroAnimationsNow(string baseArenaSceneName, string battleStartEvent)
        {
            bool triggered = false;
            try
            {
                if (!string.IsNullOrEmpty(battleStartEvent))
                {
                    EventRegister.SendEvent(battleStartEvent, null);
                    triggered = true;
                }

                if (string.IsNullOrEmpty(baseArenaSceneName)) return triggered;

                string[] keywords = { "Silk", "Thread", "Haunt", "Forum", "Choir", "Intro", "Curtain" };
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene s = SceneManager.GetSceneAt(i);
                    if (!s.IsValid() || !s.isLoaded) continue;
                    if (!string.Equals(s.name, baseArenaSceneName, StringComparison.OrdinalIgnoreCase) &&
                        !s.name.StartsWith(baseArenaSceneName + "_", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var roots = s.GetRootGameObjects();
                    for (int r = 0; r < roots.Length; r++)
                    {
                        if (roots[r] == null) continue;
                        foreach (var fsm in roots[r].GetComponentsInChildren<PlayMakerFSM>(true))
                        {
                            if (fsm == null || !fsm.enabled || fsm.gameObject == null) continue;
                            string gn = fsm.gameObject.name ?? "";
                            if (gn.StartsWith("ChallengeEnemy_", StringComparison.Ordinal)) continue;
                            if (gn.IndexOf("Gate", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (fsm.GetComponent<HeroController>() != null ||
                                fsm.GetComponent<Camera>() != null ||
                                fsm.GetComponent<TransitionPoint>() != null ||
                                fsm.GetComponent<CameraLockArea>() != null)
                                continue;

                            string fn = fsm.FsmName ?? "";
                            bool match = false;
                            for (int k = 0; k < keywords.Length; k++)
                            {
                                if (gn.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    fn.IndexOf(keywords[k], StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    match = true;
                                    break;
                                }
                            }
                            if (!match) continue;

                            foreach (var col in fsm.GetComponents<Collider2D>())
                            {
                                if (col != null && col.isTrigger) col.enabled = false;
                            }
                            try { fsm.SendEvent("ENTER"); } catch { }
                            try { fsm.SendEvent("START"); } catch { }
                            try { fsm.SendEvent("TRIGGER"); } catch { }
                            try { fsm.SendEvent("BATTLE START"); } catch { }
                            triggered = true;
                        }
                    }
                }
            }
            catch { }
            return triggered;
        }

        public static void LockArenaGatesAndCameraNow(string baseArenaSceneName)
        {
            if (string.IsNullOrEmpty(baseArenaSceneName)) return;
            try
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene s = SceneManager.GetSceneAt(i);
                    if (!s.IsValid() || !s.isLoaded) continue;
                    if (!string.Equals(s.name, baseArenaSceneName, StringComparison.OrdinalIgnoreCase) &&
                        !s.name.StartsWith(baseArenaSceneName + "_", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var roots = s.GetRootGameObjects();
                    for (int r = 0; r < roots.Length; r++)
                    {
                        if (roots[r] == null) continue;
                        foreach (var bs in roots[r].GetComponentsInChildren<BattleScene>(true))
                        {
                            if (bs == null) continue;
                            bs.gameObject.SetActive(true);
                            if (bs.gates != null)
                            {
                                bs.gates.SetActive(true);
                                foreach (var gfsm in bs.gates.GetComponentsInChildren<PlayMakerFSM>(true))
                                {
                                    if (gfsm == null) continue;
                                    try { gfsm.SendEvent("BG CLOSE"); } catch { }
                                    try { gfsm.SendEvent("CLOSE"); } catch { }
                                }
                            }
                            if (bs.camLocks != null) bs.camLocks.SetActive(true);
                        }
                    }
                }
                try { EventRegister.SendEvent("BG CLOSE", null); } catch { }
            }
            catch { }
        }

        public static Bounds GetArenaCameraBounds(Scene scene, Vector3 fallbackCenter, CustomChallengeRoomData room = null)
        {
            if (room != null && room.StageWidth >= 8 && room.StageWidth <= 120 &&
                Mathf.Abs(room.StageCenterX) < 2000 && Mathf.Abs(room.StageFloorY) < 2000 &&
                scene.IsValid() && scene.name == room.ArenaSceneName)
                return new Bounds(new Vector3(room.StageCenterX, room.StageFloorY + 8, 0),
                    new Vector3(room.StageWidth, 22, 10));
            // Editor isolation disables the native lock colliders, which then report
            // empty bounds. Some rooms have just one gate or a gate and a stopper.
            var preset = scene.IsValid() ? ChallengeArenaCatalog.GetByIdOrScene(null, scene.name) : null;
            if (preset != null && preset.DefaultWidth > 0)
                return new Bounds(new Vector3(preset.DefaultCenterX, preset.DefaultCenterY, 0),
                    new Vector3(preset.DefaultWidth, 22, 10));
            if (scene.IsValid())
            {
                try
                {
                    string baseName = scene.name;
                    var arena = ChallengeArenaCatalog.GetByIdOrScene(null, baseName);
                    var matchingScenes = new List<Scene>();
                    for (int i = 0; i < SceneManager.sceneCount; i++)
                    {
                        Scene s = SceneManager.GetSceneAt(i);
                        if (!s.IsValid() || !s.isLoaded) continue;
                        if (string.Equals(s.name, baseName, StringComparison.OrdinalIgnoreCase) ||
                            s.name.StartsWith(baseName + "_", StringComparison.OrdinalIgnoreCase))
                            matchingScenes.Add(s);
                    }

                    // Priority 1: Bounds from the arena's BattleScene (camLocks, gates span, or trigger collider)
                    for (int si = 0; si < matchingScenes.Count; si++)
                    {
                        var roots = matchingScenes[si].GetRootGameObjects();
                        for (int r = 0; r < roots.Length; r++)
                        {
                            if (roots[r] == null) continue;
                            foreach (var bs in roots[r].GetComponentsInChildren<BattleScene>(true))
                            {
                                if (bs == null || (arena != null && (bs.name != arena.BattleObjectName ||
                                    bs.gameObject.scene.name != arena.BattleSceneName))) continue;
                                if (bs.camLocks != null)
                                {
                                    var lockBoxes = bs.camLocks.GetComponentsInChildren<BoxCollider2D>(true);
                                    Bounds best = default;
                                    bool found = false;
                                    for (int bi = 0; bi < lockBoxes.Length; bi++)
                                    {
                                        var b = lockBoxes[bi];
                                        if (b == null) continue;
                                        if (!found || (b.bounds.size.x * b.bounds.size.y) > (best.size.x * best.size.y))
                                        {
                                            best = b.bounds;
                                            found = true;
                                        }
                                    }
                                    if (found && best.size.x >= 8f && best.size.y >= 6f)
                                        return best;
                                }
                                if (bs.gates != null && bs.gates.transform.childCount >= 2)
                                {
                                    Bounds gb = new Bounds(bs.gates.transform.GetChild(0).position, Vector3.zero);
                                    for (int ci = 1; ci < bs.gates.transform.childCount; ci++)
                                        gb.Encapsulate(bs.gates.transform.GetChild(ci).position);
                                    gb.Expand(new Vector3(0f, 18f, 10f));
                                    if (gb.size.x >= 8f)
                                        return gb;
                                }
                                var bsCol = bs.GetComponent<BoxCollider2D>();
                                if (bsCol != null && bsCol.bounds.size.x >= 8f)
                                    return bsCol.bounds;
                                var bsPoly = bs.GetComponent<PolygonCollider2D>();
                                if (bsPoly != null && bsPoly.bounds.size.x >= 8f)
                                    return bsPoly.bounds;
                            }
                        }
                    }

                    // Priority 2: Largest CameraLockArea across matching arena scenes
                    var locks = UnityEngine.Object.FindObjectsByType<CameraLockArea>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                    Bounds bestLock = new Bounds(fallbackCenter, new Vector3(36f, 20f, 10f));
                    bool foundLock = false;
                    for (int i = 0; i < locks.Length; i++)
                    {
                        var l = locks[i];
                        if (l == null || !matchingScenes.Contains(l.gameObject.scene)) continue;
                        var box = l.GetComponent<BoxCollider2D>();
                        if (box == null) continue;
                        Bounds b = box.bounds;
                        if (!foundLock || (b.size.x * b.size.y) > (bestLock.size.x * bestLock.size.y))
                        {
                            bestLock = b;
                            foundLock = true;
                        }
                    }
                    if (foundLock && bestLock.size.x >= 8f && bestLock.size.y >= 6f)
                        return bestLock;
                }
                catch { }
            }
            return new Bounds(fallbackCenter, new Vector3(44f, 26f, 10f));
        }
    }
}
