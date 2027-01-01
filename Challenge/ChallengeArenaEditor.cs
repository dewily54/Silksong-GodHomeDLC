// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using SilkSongGodHome.Core;
using SilkSongGodHome.Util;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Challenge
{
    [DefaultExecutionOrder(1000)]
    public partial class ChallengeArenaEditor : MonoBehaviour
    {
        public static ChallengeArenaEditor Instance { get; private set; }

        private static readonly FieldInfo HeroCol2dField = AccessTools.Field(typeof(HeroController), "col2d");
        private static readonly FieldInfo HeroRb2dField = AccessTools.Field(typeof(HeroController), "rb2d");

        public bool IsEditing { get; private set; }
        public CustomChallengeRoomData CurrentDraft { get; private set; }

        internal static bool WantsEditorCursor => Instance != null && Instance.isActiveAndEnabled &&
            Instance.IsEditing && Instance._editorReady && Instance.CurrentDraft != null &&
            (GameManager.instance == null || !GameManager.instance.IsGamePaused());

        internal static void ShowEditorCursor()
        {
            GodhomeCursorState.ForceMouseMode();
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
        }

        private bool _awaitingSceneLoad;
        private bool _editorReady;
        private int _activeWaveIdx;
        private Bounds _arenaBounds;
        private Vector3 _heroPos;
        private string _statusMessage = "";
        private float _statusExpire;

        // Defaults for new drops. Existing enemies have their own editable options.
        private ChallengeSpawnStyle _brushSpawnStyle;
        private bool _brushFacingRight = true;
        private bool _brushReinforcement;
        private float _brushDelay;
        private float _brushEntrance = 1f;
        private static string EntranceLabel => GuideText("Entry duration", "Giriş süresi", "入场时长");
        private float _brushHpMult = 1f;
        private bool _brushIsVoid;

        // Palette UI state
        private int _paletteTab = 1; // 0=Ready, 1=All Journal
        private string _searchFilter = "";
        private Vector2 _paletteScroll;
        private bool _importing;

        private void Awake()
        {
            Instance = this;
        }

        private void SetStatus(string msg, float duration = 3.5f)
        {
            _statusMessage = msg ?? "";
            _statusExpire = Time.unscaledTime + duration;
        }

        public void EnterEditor(CustomChallengeRoomData draft, bool fromTest = false)
        {
            if (draft == null) return;
            var arena = ChallengeArenaCatalog.GetByIdOrScene(draft.ArenaId, draft.ArenaSceneName);
            if (arena == null)
            {
                GodhomeManager.Instance?.ShowBanner(draft.Name, ChallengeArenaCatalog.Unavailable, "", BossYellow, 4f);
                return;
            }
            ClearEditorScene();
            _showGuide = !_guideShown;
            _guidePage = 0;
            _typing = false;
            _releaseEditFocus = true;
            if (CurrentDraft == null || CurrentDraft.Id != draft.Id)
            {
                _history.Clear();
                _activeWaveIdx = 0;
            }
            CurrentDraft = draft.Clone();
            CurrentDraft.EnsureDefaults();
            foreach (var wave in CurrentDraft.Waves)
            {
                if (wave?.Spawns == null) continue;
                foreach (var spawn in wave.Spawns)
                    if (spawn != null && (string.IsNullOrWhiteSpace(spawn.DisplayName) || spawn.DisplayName == spawn.JournalId))
                        spawn.DisplayName = ChallengeEnemyVault.Instance?.FindJournalEntry(spawn.JournalId)?.DisplayName
                            ?? ChallengeEnemySources.DisplayName(spawn.JournalId, spawn.DisplayName);
            }
            _activeWaveIdx = Mathf.Clamp(_activeWaveIdx, 0, CurrentDraft.Waves.Count - 1);

            ChallengeBrowserUI.Instance?.Close();
            Time.timeScale = 1f;

            IsEditing = true;
            _awaitingSceneLoad = true;
            _editorReady = false;

            CurrentDraft.ArenaId = arena.Id;
            CurrentDraft.ArenaSceneName = arena.SceneName;

            SetStatus(GuideText("Loading", "Yükleniyor", "加载中") + $" • {arena.DisplayName}…", 5f);
            GodhomeManager.Instance?.BeginCustomChallengeTransition(arena.SceneName, arena.EntryGate, skipTransitionFx: fromTest);
        }

        public void OnArenaSceneLoaded(Scene scene)
        {
            if (!IsEditing || CurrentDraft == null) return;
            bool isMain = string.Equals(scene.name, CurrentDraft.ArenaSceneName, StringComparison.OrdinalIgnoreCase);
            bool isSub = scene.name.StartsWith(CurrentDraft.ArenaSceneName + "_", StringComparison.OrdinalIgnoreCase);
            if (!isMain && !isSub) return;

            // Synchronously harvest & neutralize vanilla battles/enemies on Frame 0 before any Start() runs!
            if (scene.name == "Slab_16b") ChallengeRoomRunner.ActivateSlabEncounter(scene);
            ChallengeEnemyVault.Instance?.HarvestSceneNow(scene, scene.name);
            ChallengeEnemyVault.ClearArenaForCustomUse(scene, lockGates: false);

            if (isMain && _awaitingSceneLoad)
            {
                _awaitingSceneLoad = false;
                StartCoroutine(SetupEditorArenaRoutine(scene));
            }
        }

        private IEnumerator SetupEditorArenaRoutine(Scene scene)
        {
            yield return ChallengeSceneSafety.WaitForEntry(scene);
            if (!IsEditing || CurrentDraft == null) yield break;
            if (!ChallengeSceneSafety.Ready(scene))
            {
                GodhomePlugin.Log.LogWarning("[ChallengeForge] Editor entry did not complete.");
                CancelArenaSetup(scene);
                yield break;
            }
            var entry = HeroController.instance;
            _heroPos = ChallengeRoomRunner.ResolveHeroStart(ChallengeEnemyVault.GetArenaCameraBounds(scene, entry.transform.position, CurrentDraft),
                CurrentDraft.HeroStart, entry.transform.position);
            EnforceFreeFlyState(entry);

            var vault = ChallengeEnemyVault.Instance;
            if (vault != null)
            {
                yield return vault.EnsureArenaSubScenesLoadedRoutine(CurrentDraft.ArenaSceneName, forEditor: true);
                yield return vault.EnsureRoomDonorsLoaded(CurrentDraft, _activeWaveIdx, true);
            }
            if (!ChallengeSceneSafety.Ready(scene)) yield return ChallengeSceneSafety.WaitForEntry(scene);
            if (!IsEditing || CurrentDraft == null) yield break;
            if (!ChallengeSceneSafety.Ready(scene))
            {
                GodhomePlugin.Log.LogWarning("[ChallengeForge] Lost the arena during editor setup.");
                CancelArenaSetup(scene);
                yield break;
            }
            ChallengeEnemyVault.ClearAllLoadedArenaScenes(CurrentDraft.ArenaSceneName, lockGates: false);

            var hero = HeroController.instance;
            Vector3 startCenter = hero != null ? hero.transform.position : Vector3.zero;
            _arenaBounds = ChallengeEnemyVault.GetArenaCameraBounds(scene, startCenter, CurrentDraft);

            _heroPos = ChallengeRoomRunner.ResolveHeroStart(_arenaBounds, CurrentDraft.HeroStart, startCenter);
            _viewCenter = CurrentDraft.HeroStart == null ? _arenaBounds.center : _heroPos;
            _firstWave = _activeWaveIdx;
            if (hero != null)
            {
                EnforceFreeFlyState(hero);
                FaceStart(CurrentDraft.HeroStart);
            }
            ArenaEnhancements.UncoverArenaMasksAndLighting(scene, localOnly: true);
            ShowEditorCursor();
            _editorReady = true;
            ChallengeCurtain.Instance?.Reveal();
            _guideShown = true;
            SyncHeroVisibility();
            try
            {
                if (UIManager.instance != null && UIManager.instance.uiState == GlobalEnums.UIState.PAUSED)
                    UIManager.instance.SetState(GlobalEnums.UIState.PLAYING);
                GameManager.instance?.actorSnapshotUnpaused?.TransitionTo(0f);
            }
            catch { }
            UI.GodhomeTransitionFx.Instance?.PlayTransitionIn();
            GodhomeManager.EnsureScreenFadedIn(forceImmediateIfStuck: false);
            SetStatus(GuideText("Drag a creature from the right to place it. Click Hornet to set upgrades.", "Sağdan yaratık sürükle. Seviyeler için Hornet’e tıkla.", "从右侧拖放生物。点击大黄蜂设置等级。"), 4f);

            // Second sweep to neutralize any late-loading additive sub-scene (e.g. Hang_04_boss)
            yield return new WaitForSecondsRealtime(0.35f);
            if (IsEditing && CurrentDraft != null && scene == SceneManager.GetActiveScene())
            {
                ChallengeEnemyVault.ClearAllLoadedArenaScenes(CurrentDraft.ArenaSceneName, lockGates: false);
                ArenaEnhancements.UncoverArenaMasksAndLighting(scene, localOnly: true);
            }
        }

        private void EnforceFreeFlyState(HeroController hero)
        {
            if (hero == null) return;
            try
            {
                if (!hero.controlReqlinquished)
                    hero.RelinquishControl();
                hero.acceptingInput = false;

                if (hero.cState != null)
                {
                    hero.cState.jumping = false;
                    hero.cState.falling = false;
                    hero.cState.attacking = false;
                    hero.cState.dashing = false;
                }

                hero.CancelAttack();
                hero.CancelSuperDash();

                if (HeroCol2dField?.GetValue(hero) is Collider2D c && c != null)
                    c.isTrigger = true;
                var directCol = hero.GetComponent<BoxCollider2D>();
                if (directCol != null) directCol.isTrigger = true;

                var rb = (HeroRb2dField?.GetValue(hero) as Rigidbody2D) ?? hero.GetComponent<Rigidbody2D>();
                if (rb != null)
                {
                    if (rb.bodyType != RigidbodyType2D.Kinematic)
                        rb.bodyType = RigidbodyType2D.Kinematic;
                    rb.gravityScale = 0f;
                    rb.linearVelocity = Vector2.zero;
                }

                hero.transform.position = _heroPos;
                hero.EnableRenderer();
                CheatManager.Invincibility = CheatManager.InvincibilityStates.FullInvincible;

                var camCtrl = GameCameras.instance?.cameraController;
                if (camCtrl != null && camCtrl.mode != CameraController.CameraMode.FROZEN)
                {
                    camCtrl.SetMode(CameraController.CameraMode.FROZEN);
                }
            }
            catch { }
        }

        private static void ExitFreeFlyMode(HeroController hero)
        {
            if (hero == null) return;
            try
            {
                if (HeroCol2dField?.GetValue(hero) is Collider2D c && c != null)
                {
                    c.enabled = true;
                    c.isTrigger = false;
                }
                var directCol = hero.GetComponent<BoxCollider2D>();
                if (directCol != null)
                {
                    directCol.enabled = true;
                    directCol.isTrigger = false;
                }

                var rb = (HeroRb2dField?.GetValue(hero) as Rigidbody2D) ?? hero.GetComponent<Rigidbody2D>();
                if (rb != null)
                {
                    rb.bodyType = RigidbodyType2D.Dynamic;
                    rb.gravityScale = hero.DEFAULT_GRAVITY;
                    rb.linearVelocity = Vector2.zero;
                }

                var camCtrl = GameCameras.instance?.cameraController;
                if (camCtrl != null && camCtrl.mode == CameraController.CameraMode.FROZEN)
                {
                    camCtrl.SetMode(CameraController.CameraMode.FOLLOWING);
                    camCtrl.PositionToHeroInstant(false);
                }

                hero.StartAnimationControl();
                hero.RegainControl();
                hero.AcceptInput();
                CheatManager.Invincibility = CheatManager.InvincibilityStates.Off;
            }
            catch { }
        }

        private void FixedUpdate()
        {
            if (!IsEditing || !_editorReady || CurrentDraft == null) return;
            var hero = HeroController.instance;
            if (hero != null) EnforceFreeFlyState(hero);
        }

        private void LateUpdate()
        {
            if (!WantsEditorCursor) return;
            ShowEditorCursor();
            var hero = HeroController.instance;
            if (hero != null) EnforceFreeFlyState(hero);
            SyncHeroVisibility();
            UpdateEditorLens();
            if (_pendingPair != null) FrameArena();
            else if (_edit != null || _editingHero)
            {
                if (!_draggingSpawn) FocusSpawnCamera();
            }
            else UpdateArenaView();
        }

        private void Update()
        {
            if (!WantsEditorCursor || _editInputFrame == Time.frameCount) return;
            if (_typing || _showGuide || _pendingPair != null)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) TryHandleSpawnBack();
                return;
            }
            if (_edit != null || _editingHero)
            {
                UpdateSpawnEdit();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape)) TryHandleSpawnBack();
            if (_menuTarget != NoTarget && Input.GetKeyDown(KeyCode.Delete)) DeleteMenuTarget();
        }

        public void ExitEditor(bool returnToHub = true)
        {
            ClearEditorScene();
            StopAllCoroutines();
            IsEditing = false;
            _awaitingSceneLoad = false;
            _editorReady = false;
            _importing = false;
            _pendingPair = null;
            _typing = _showGuide = false;

            ExitFreeFlyMode(HeroController.instance);

            if (returnToHub)
            {
                _history.Clear();
                ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
                GodhomeManager.Instance?.ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: false);
            }
        }

        public void NotifyAbortingToHub()
        {
            if (!IsEditing && !_awaitingSceneLoad) return;
            ChallengeCurtain.Instance?.Reveal();
            ExitEditor(returnToHub: false);
            _history.Clear();
            ChallengeEnemyVault.Instance?.ReleaseAllDonorScenes();
        }

        private void CancelArenaSetup(Scene scene)
        {
            NotifyAbortingToHub();
            if (scene.isLoaded) GodhomeManager.Instance?.ReturnToHub(false, false);
        }

        private IEnumerator ImportEnemy(string id, ChallengeEnemySpawn placement)
        {
            var vault = ChallengeEnemyVault.Instance;
            if (_importing || vault == null) yield break;
            _importing = true;
            var wave = CurrentDraft.Waves[_activeWaveIdx];
            SetStatus(GuideText("Importing", "İçe aktarılıyor", "导入中") + $" • {id}…", 45f);
            try
            {
                yield return vault.EnsureEnemyLoaded(id);
                if (!IsEditing || !_editorReady || CurrentDraft == null) yield break;
                var template = vault.GetTemplate(id);
                if (template == null || template.PrefabClone == null)
                {
                    SetStatus($"{id} • " + GuideText("Could not place creature", "Yaratık yerleştirilemedi", "无法放置生物"), 4f);
                    yield break;
                }
                if (placement != null && CurrentDraft.Waves.Contains(wave))
                {
                    placement.DonorScene = template.DonorScene;
                    placement.SourceObjectName = template.SourceObjectName;
                    _history.Record(CurrentDraft, CurrentDraft.Waves.IndexOf(wave));
                    wave.Spawns.Add(placement);
                    WarnPlacement(placement.JournalId);
                }
                ClearArenaImages();
                SetStatus(template.DisplayName + " • " + GuideText("Ready", "Hazır", "就绪"), 1.5f);
            }
            finally { _importing = false; }
        }

        private void OnGUI()
        {
            if (!WantsEditorCursor) return;
            if (_releaseEditFocus)
            {
                GUIUtility.hotControl = 0;
                GUIUtility.keyboardControl = 0;
                _releaseEditFocus = false;
            }
            ChallengeSilksongTheme.EnsureStyles();

            if (_showGuide) { DrawGuide(); return; }
            var evt = Event.current;
            if (evt.type == EventType.ScrollWheel && evt.control && !_typing)
            {
                float next = ChallengeEditorProjection.Step(_appliedZoom, evt.delta.y);
                if (_pendingPair == null) _zoom = next;
                else _boundsZoom = next;
                evt.Use();
            }
            if (_pendingPair != null) { DrawPairSetup(); DrawZoom(); return; }
            if (Event.current.type == EventType.MouseDown)
            {
                GUIUtility.keyboardControl = 0;
                _typing = false;
            }
            if (_typing && Event.current.type == EventType.KeyDown &&
                (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter))
            {
                GUIUtility.keyboardControl = 0;
                _typing = false;
                _history.EndGroup();
                Event.current.Use();
            }
            Camera cam = GameCameras.instance?.mainCamera ?? Camera.main;
            if (_editingHero) DrawHeroOptions(cam);
            else if (_edit != null) DrawSpawnEdit(cam);
            else
            {
                if (!_typing) HandleHistoryShortcut();
                DrawArenaScene(cam);
            }
            DrawZoom();
            if (Time.unscaledTime < _riskUntil)
            {
                var notice = new Rect(12, Screen.height - 88, Mathf.Min(560, Canvas.width - 20), 36);
                GUI.Box(notice, "", ChallengeSilksongTheme.Panel);
                EntryLabel(notice, _riskMessage, ChallengeSilksongTheme.MarkerLabel, RiskRed);
            }
            _typing = GUI.GetNameOfFocusedControl()?.StartsWith("ForgeText.", StringComparison.Ordinal) == true;
        }

        private void DrawRightPalette()
        {
            float pw = PaletteWidth;
            Rect pr = new Rect(Screen.width - pw - 8f, 8f, pw, Screen.height - 16f);
            GUI.Box(pr, "", ChallengeSilksongTheme.Panel);
            GUI.DrawTexture(new Rect(pr.x + 18f, pr.y, pr.width - 36f, 1.5f), ChallengeSilksongTheme.TaperedGoldRuleTex);

            var vault = ChallengeEnemyVault.Instance;
            GUILayout.BeginArea(new Rect(pr.x + 12f, pr.y + 12f, pw - 24f, pr.height - 24f));
            GUILayout.Label(GuideText("Journal", "Günlük", "图鉴") + $" ({vault?.HarvestedCount ?? 0})", ChallengeSilksongTheme.SectionTitle, GUILayout.Width(pw - 107));
            ChallengeSilksongTheme.DrawTaperedDivider(4f, gold: false);
            GUILayout.Space(4f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(GuideText("Ready", "Hazır", "就绪"), _paletteTab == 0 ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill, GUILayout.Height(30f))) _paletteTab = 0;
            if (GUILayout.Button(GuideText("All Journal", "Tümü", "全部"), _paletteTab == 1 ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill, GUILayout.Height(30f))) _paletteTab = 1;
            if (GUILayout.Button(GuideText("Hierarchy", "Hiyerarşi", "层级"), _paletteTab == 2 ? ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill, GUILayout.Height(30f))) _paletteTab = 2;
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);
            if (_paletteTab == 2)
            {
                DrawHierarchy(vault);
                GUILayout.EndArea();
                return;
            }
            DrawDropSettings();
            GUI.SetNextControlName("ForgeText.search");
            _searchFilter = GUILayout.TextField(_searchFilter ?? "", ChallengeSilksongTheme.TextField, GUILayout.Height(28f));
            GUILayout.Space(6f);

            _paletteScroll = GUILayout.BeginScrollView(_paletteScroll);
            if (vault != null)
            {
                var list = vault.JournalEntries;
                string filter = (_searchFilter ?? "").Trim();
                for (int i = 0; i < list.Count; i++)
                {
                    var je = list[i];
                    bool ready = vault.HasTemplate(je.JournalId);
                    if (_paletteTab == 0 && !ready) continue;
                    if (!string.IsNullOrEmpty(filter) &&
                        je.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                        je.JournalId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    var row = GUILayoutUtility.GetRect(100f, 44f, GUILayout.ExpandWidth(true));
                    bool available = !je.IsBossLike && (ready || ChallengeEnemySources.Contains(je.JournalId));
                    var evt = Event.current;
                    if (available && !_importing && evt.type == EventType.MouseDown && evt.button == 0 && row.Contains(evt.mousePosition))
                        BeginPaletteDrag(je, vault.GetTemplate(je.JournalId));
                    GUI.Box(row, "", available && row.Contains(evt.mousePosition) ?
                        ChallengeSilksongTheme.PillActive : ChallengeSilksongTheme.Pill);
                    bool layout = ChallengeDancerSpec.NeedsLayout(je.JournalId);
                    bool boss = !available && (je.IsBossLike || ChallengeEnemySources.Unsupported(je.JournalId));
                    var tint = boss ? BossYellow : EntryColor(je.JournalId);
                    string note = boss ? UnsupportedBossText :
                        WarningText(je.JournalId) ?? (layout ? GuideText("Drag to set arena", "Arena için sürükle", "拖动设置场地") :
                        ready ? null : available ? GuideText("Click to load or drag to place", "Tıkla yükle, sürükle yerleştir", "点击加载或拖放") : GuideText("No source available", "Bu yaratık için kaynak yok", "暂无可用来源"));
                    EntryLabel(new Rect(row.x + 50, row.y + (note == null ? 11 : 3), row.width - 54, 22),
                        je.DisplayName, ChallengeSilksongTheme.LabelBold, tint);
                    if (note != null) EntryLabel(new Rect(row.x + 50, row.y + 23, row.width - 54, 20),
                        note, ChallengeSilksongTheme.Muted, tint);
                    ChallengeSilksongTheme.DrawPortraitBox(new Rect(row.x + 3, row.y + 3, 38, 38), je.IconSprite);
                    GUILayout.Space(3f);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            return s.Substring(0, max - 1) + "…";
        }
    }
}
