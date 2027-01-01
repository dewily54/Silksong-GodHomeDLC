// SPDX-License-Identifier: MPL-2.0
using System;
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private ChallengeSpawnEdit _edit;
        private GameObject _preview;
        private Renderer _previewRenderer;
        private Renderer _hiddenCursor;
        private bool _draggingSpawn;
        private Vector2 _dragOffset;
        private bool _choosingCreature;
        private string _replacementFilter = "";
        private Vector2 _replacementScroll;
        private int _editInputFrame = -1;
        private bool _releaseEditFocus;

        private const float PanelWidth = 396f;
        private const float PanelHeight = 462f;
        private static float EditScale => Mathf.Min(1f, (Screen.height - 16f) / PanelHeight, Screen.width / 824f);
        private static Vector2 PanelOrigin => new Vector2(
            (Screen.width - PanelWidth * EditScale) * 0.5f, (Screen.height - PanelHeight * EditScale) * 0.5f);

        private void BeginSpawnEdit(int index)
        {
            ClearArenaImages();
            _edit = new ChallengeSpawnEdit(CurrentDraft.Waves[_activeWaveIdx], index);
            SyncHeroVisibility();
            GUIUtility.keyboardControl = 0;
            _statusMessage = "";
            BuildSpawnPreview();
            GUIUtility.ExitGUI();
        }

        // Both InputHandler and the editor can receive the same Esc press.
        // Consume it once, regardless of which Update runs first.
        internal static bool TryHandleSpawnBack()
        {
            if (ChallengeBrowserUI.EditingRoomInfo) return true;
            if (!WantsEditorCursor) return false;
            var editor = Instance;
            if (editor._editInputFrame == Time.frameCount) return true;
            if (editor._typing || editor._showGuide || editor._pendingPair != null)
            {
                if (!Input.GetKeyDown(KeyCode.Escape)) return true;
                editor._typing = editor._showGuide = false;
                editor._swipe = null;
                editor._pendingPair = null;
                editor._history.EndGroup();
                editor._releaseEditFocus = true;
                editor._editInputFrame = Time.frameCount;
                return true;
            }
            if (editor._edit == null && !editor._editingHero)
            {
                if (editor._gesture == Gesture.None && editor._menuTarget == NoTarget) return false;
                editor.CancelGesture();
                editor._menuTarget = NoTarget;
                editor._editInputFrame = Time.frameCount;
                editor._releaseEditFocus = true;
                return true;
            }
            if (editor._choosingCreature)
            {
                editor._choosingCreature = false;
                editor._draggingSpawn = false;
                editor._editInputFrame = Time.frameCount;
                editor._releaseEditFocus = true;
            }
            else editor.FinishSpawnEdit(false);
            return true;
        }

        private static string SavedEditHint => GuideText("Updated. Save JSON to keep changes.",
            "Güncellendi. Kalıcı olması için Save JSON’a bas.", "已更新。点击 Save JSON 保存。");

        private void FinishSpawnEdit(bool apply)
        {
            if (apply) Remember();
            if (_editingHero)
            {
                if (apply)
                {
                    CurrentDraft.HeroStart = _customStart ? _draftStart.Clone() : null;
                    CurrentDraft.RecommendedLoadout = _draftLevels.Clone();
                }
                _editingHero = false;
                SetHeroStart(CurrentDraft.HeroStart?.Clone());
                if (apply) SetStatus("Hornet • " + SavedEditHint);
            }
            else if (apply && _edit.Apply())
                SetStatus(_edit.Spawn.DisplayName + " • " + SavedEditHint);
            if (!apply) SetStatus(GuideText("Edit cancelled.", "Düzenleme iptal edildi.", "已取消编辑。"), 1.4f);
            ClearSpawnEdit();
            SyncHeroVisibility();
            _editInputFrame = Time.frameCount;
            _releaseEditFocus = true;
            ShowEditorCursor();
        }

        private void ClearSpawnEdit()
        {
            _edit = null;
            _editingHero = false;
            _draggingSpawn = _choosingCreature = false;
            _replacementScroll = Vector2.zero;
            _replacementFilter = "";
            RemoveSpawnPreview();
        }

        private void RemoveSpawnPreview()
        {
            if (_preview != null)
            {
                _preview.SetActive(false);
                Destroy(_preview);
            }
            _previewRenderer = null;
            _preview = null;
        }

        private void OnDisable() => ClearEditorScene();

        private void BuildSpawnPreview()
        {
            RemoveSpawnPreview();
            _previewRenderer = CreateArenaImage(_edit.Spawn);
            _preview = _previewRenderer != null ? _previewRenderer.gameObject : null;
        }

        private void PositionPreview()
        {
            if (_preview != null) PlaceImage(_previewRenderer, _edit.Spawn);
        }

        private void SetEditPosition(float x, float y)
        {
            var s = _edit.Spawn;
            s.X = Mathf.Clamp(x, _arenaBounds.min.x - 6f, _arenaBounds.max.x + 6f);
            s.Y = Mathf.Clamp(y, _arenaBounds.min.y - 4f, _arenaBounds.max.y + 6f);
            PositionPreview();
        }

        private void UpdateSpawnEdit()
        {
            var ia = InputHandler.Instance?.inputActions;
            if (Input.GetKeyDown(KeyCode.Escape) || ia?.Pause.WasPressed == true)
            {
                TryHandleSpawnBack();
                return;
            }
            if (!_choosingCreature && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
            {
                FinishSpawnEdit(true);
                return;
            }
            if (_editingHero) return;
            if (_draggingSpawn && !Input.GetMouseButton(0)) _draggingSpawn = false;
            if (_choosingCreature || _draggingSpawn) return;
            if (ia == null) return;
            Vector2 dir = ia.MoveVector.Value;
            if (ia.Left.IsPressed || ia.Right.IsPressed)
                dir.x = (ia.Right.IsPressed ? 1 : 0) - (ia.Left.IsPressed ? 1 : 0);
            if (ia.Down.IsPressed || ia.Up.IsPressed)
                dir.y = (ia.Up.IsPressed ? 1 : 0) - (ia.Down.IsPressed ? 1 : 0);
            if (dir.sqrMagnitude < 0.04f) return;
            dir = Vector2.ClampMagnitude(dir, 1f) * (ia.Dash.IsPressed ? 14f : 4f) * Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            SetEditPosition(_edit.Spawn.X + dir.x, _edit.Spawn.Y + dir.y);
        }

        private void FocusSpawnCamera()
        {
            var cam = GameCameras.instance?.mainCamera ?? Camera.main;
            if (cam == null) return;
            var point = _editingHero ? _heroPos : new Vector3(_edit.Spawn.X, _edit.Spawn.Y, 0f);
            var target = cam.ScreenToWorldPoint(new Vector3(PanelOrigin.x * 0.55f,
                Screen.height * 0.5f, cam.WorldToScreenPoint(point).z));
            var shift = (point - target) * (_zoomChanged ? 1f : 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
            shift.z = 0f;
            var next = cam.transform.position + shift;
            var ctrl = GameCameras.instance?.cameraController;
            if (ctrl != null && ctrl.transform != cam.transform) ctrl.transform.position += shift;
            cam.transform.position = next;
        }

        private static void DrawSelectionFrame(Rect r)
        {
            var old = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2f), Theme.SolidWhiteTex);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, r.width, 2f), Theme.SolidWhiteTex);
            GUI.DrawTexture(new Rect(r.x, r.y, 2f, r.height), Theme.SolidWhiteTex);
            GUI.DrawTexture(new Rect(r.xMax - 2f, r.y, 2f, r.height), Theme.SolidWhiteTex);
            GUI.color = old;
        }

        private void DrawSelectedSpawn(Camera cam)
        {
            var s = _edit.Spawn;
            var point = cam.WorldToScreenPoint(new Vector3(s.X, s.Y, 0f));
            if (point.z <= 0f) return;
            var center = new Vector2(point.x, Screen.height - point.y);
            var frame = ImageRect(cam, _previewRenderer, s.X, s.Y);
            DrawEnemyFrame(frame, _previewRenderer, s);
            GUI.Label(new Rect(frame.center.x - 106f, frame.yMax + 6f, 212f, 24f),
                $"#{_edit.Index + 1}   {s.X:0.00} , {s.Y:0.00}", Theme.MarkerLabel);

            // Freeze tracking during a drag so the pointer stays on the same world point.
            var e = Event.current;
            if (e.button != 0) return;
            if (e.type == EventType.MouseDown && e.mousePosition.x < PanelOrigin.x && frame.Contains(e.mousePosition))
            {
                _draggingSpawn = true;
                _dragOffset = center - e.mousePosition;
                e.Use();
            }
            else if (_draggingSpawn && e.type == EventType.MouseDrag)
            {
                var dest = e.mousePosition + _dragOffset;
                var world = cam.ScreenToWorldPoint(new Vector3(dest.x, Screen.height - dest.y, point.z));
                SetEditPosition(world.x, world.y);
                e.Use();
            }
            else if (_draggingSpawn && e.type == EventType.MouseUp)
            {
                _draggingSpawn = false;
                e.Use();
            }
        }

        private static bool EditButton(float x, float y, float w, string text, bool active = false) =>
            GUI.Button(new Rect(x, y, w, 30f), text, active ? Theme.PillActive : Theme.Pill);

        private static int StepRow(float y, string label, string value)
        {
            GUI.Label(new Rect(22f, y + 5f, 122f, 24f), label, Theme.LabelBold);
            GUI.Label(new Rect(191f, y, 134f, 30f), value, Theme.MarkerLabel);
            if (EditButton(148f, y, 40f, "−")) return -1;
            if (EditButton(328f, y, 46f, "+")) return 1;
            return 0;
        }

        private void DrawSpawnEdit(Camera cam)
        {
            if (cam != null) DrawSelectedSpawn(cam);
            var saved = GUI.matrix;
            var origin = PanelOrigin;
            GUIUtility.ScaleAroundPivot(Vector2.one * EditScale, origin);
            GUI.BeginGroup(new Rect(origin.x, origin.y, PanelWidth, PanelHeight));
            GUI.Box(new Rect(0, 0, PanelWidth, PanelHeight), "", Theme.Panel);
            GUI.DrawTexture(new Rect(18f, 0, 360f, 2f), Theme.TaperedGoldRuleTex);
            var s = _edit.Spawn;
            GUI.Label(new Rect(22f, 14f, 350f, 20f), string.Format(GuideText("WAVE {0}   /   ENEMY {1}", "DALGA {0}   /   YARATIK {1}", "第 {0} 波   /   敌人 {1}"), _activeWaveIdx + 1, _edit.Index + 1), Theme.SectionTitle);
            GUI.Label(new Rect(22f, 42f, 235f, 27f), Truncate(s.DisplayName, 27), Theme.Header);
            if (EditButton(266f, 37f, 108f, _choosingCreature ? GuideText("Back (Esc)", "Geri (Esc)", "返回 (Esc)") : GuideText("Replace", "Değiştir", "替换")))
            {
                _choosingCreature = !_choosingCreature;
                GUIUtility.keyboardControl = 0;
            }
            GUI.DrawTexture(new Rect(16f, 76f, 364f, 1f), Theme.TaperedRuleTex);

            bool cancel = false, apply = false;
            if (_choosingCreature)
                DrawReplacementList();
            else
            {
                int dx = StepRow(86, GuideText("Position X", "X konumu", "X 坐标"), s.X.ToString("0.00"));
                int dy = StepRow(122, GuideText("Position Y", "Y konumu", "Y 坐标"), s.Y.ToString("0.00"));
                if (dx != 0 || dy != 0)
                    SetEditPosition(s.X + dx * s.PositionStep, s.Y + dy * s.PositionStep);
                if (EditButton(22, 158, 168, GuideText("Step", "Adım", "步长") + $"   {s.PositionStep:0.##}"))
                    s.PositionStep = s.PositionStep == 0.5f ? 1f : s.PositionStep == 1f ? 0.1f : 0.5f;
                bool layout = !ChallengeEnemySources.Unsupported(s.JournalId) && ChallengeDancerSpec.NeedsLayout(s.JournalId);
                if (layout)
                {
                    if (EditButton(198, 158, 176, GuideText("Arena bounds", "Arena sınırları", "场地边界")))
                        _pendingPair = s.Clone();
                }
                else if (EditButton(198, 158, 176, s.FacingRight ? GuideText("Face right →", "Sağa bak →", "面向右 →") : GuideText("← Face left", "← Sola bak", "← 面向左")))
                {
                    s.FacingRight = !s.FacingRight;
                    PositionPreview();
                }
                GUI.DrawTexture(new Rect(16f, 198f, 364f, 1f), Theme.TaperedRuleTex);
                int delay = StepRow(209, GuideText("Spawn delay", "Gecikme", "生成延迟"), $"{s.Delay:0.##} s");
                if (delay != 0) s.Delay = Mathf.Max(0f, s.Delay + delay * 0.25f);
                int hp = StepRow(245, GuideText("Health", "Can", "生命"), $"{s.HpMultiplier:0.##}×");
                if (hp != 0) s.HpMultiplier = Mathf.Clamp(s.HpMultiplier + hp * 0.25f, 0.25f, 10f);
                if (layout || ChallengeEnemySources.NativeBurrow(s.JournalId)) GUI.Label(new Rect(22, 286, 168, 24), GuideText("Native entrance", "Özgün giriş", "原生入场"), Theme.LabelBold);
                else if (EditButton(22, 282, 168, s.Style == ChallengeSpawnStyle.DropIn ? GuideText("Drop In", "Tepeden", "从上落下") : GuideText("BG Emerge", "Arkadan", "从背景")))
                    s.SpawnStyle = (int)(s.Style == ChallengeSpawnStyle.DropIn
                        ? ChallengeSpawnStyle.BackgroundEmerge : ChallengeSpawnStyle.DropIn);
                if (EditButton(198, 282, 176, s.IsVoid ? GuideText("Void on", "Hiçlik açık", "虚空开") : GuideText("Void off", "Hiçlik kapalı", "虚空关"), s.IsVoid)) s.IsVoid = !s.IsVoid;
                if (EditButton(22, 319, 168, GuideText("At start", "Başta", "开场"), !s.Reinforcement)) s.Reinforcement = false;
                if (EditButton(198, 319, 176, GuideText("Reserve", "Takviye", "增援"), s.Reinforcement)) s.Reinforcement = true;
                int timing = StepRow(358, EntranceLabel, $"{s.EntranceTime:0.#}×");
                if (timing != 0) s.EntranceTime = Mathf.Clamp(s.EntranceTime + timing * 0.5f, 1f, 4f);
                GUI.DrawTexture(new Rect(16f, 402f, 364f, 1f), Theme.TaperedRuleTex);
                cancel = EditButton(22, 415, 168, GuideText("Cancel (Esc)", "İptal (Esc)", "取消 (Esc)"));
                apply = EditButton(198, 415, 176, GuideText("Apply (Enter)", "Uygula (Enter)", "应用 (Enter)"), true);
            }
            GUI.EndGroup();
            GUI.matrix = saved;
            if (!apply && !cancel) return;
            FinishSpawnEdit(apply);
            GUIUtility.ExitGUI();
        }

        private void DrawReplacementList()
        {
            var vault = ChallengeEnemyVault.Instance;
            if (vault == null) return;
            GUI.Label(new Rect(22, 86, 352, 22), GuideText("Search ready creatures", "Hazır yaratıklarda ara", "搜索已加载的生物"), Theme.LabelBold);
            GUI.SetNextControlName("ForgeText.replace");
            string filter = GUI.TextField(new Rect(22, 108, 352, 30), _replacementFilter, Theme.TextField);
            if (filter != _replacementFilter) _replacementScroll = Vector2.zero;
            _replacementFilter = filter;
            bool Matches(JournalEnemyEntry e) => !e.IsBossLike && vault.HasTemplate(e.JournalId) &&
                (e.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 e.JournalId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
            int count = 0;
            foreach (var entry in vault.JournalEntries) if (Matches(entry)) count++;
            _replacementScroll = GUI.BeginScrollView(new Rect(22, 150, 352, 292), _replacementScroll,
                new Rect(0, 0, 328, Mathf.Max(292, count * 42)));
            if (count == 0) GUI.Label(new Rect(0, 12, 326, 50), GuideText("No matches. Import creatures from All Journal.", "Eşleşme yok. Tümü sekmesinden içe aktar.", "无匹配。请从全部图鉴中导入。"), Theme.Muted);
            int y = 0;
            foreach (var entry in vault.JournalEntries)
            {
                if (!Matches(entry)) continue;
                Theme.DrawPortraitBox(new Rect(0, y, 36, 36), entry.IconSprite);
                if (EditButton(44, y + 3, 280, entry.DisplayName, entry.JournalId == _edit.Spawn.JournalId))
                {
                    var template = vault.GetTemplate(entry.JournalId);
                    bool changed = entry.JournalId != _edit.Spawn.JournalId;
                    WarnPlacement(entry.JournalId);
                    _edit.ReplaceCreature(entry.JournalId, entry.DisplayName, template.DonorScene, template.SourceObjectName);
                    if (changed)
                    {
                        _edit.Spawn.FullPattern = ChallengeDancerSpec.IsPair(entry.JournalId);
                        _edit.Spawn.ArenaLeft = _edit.Spawn.ArenaRight = 0;
                        _edit.Spawn.FormationWidth = 19;
                        if (ChallengeDancerSpec.NeedsLayout(entry.JournalId)) _pendingPair = _edit.Spawn.Clone();
                    }
                    _choosingCreature = false;
                    GUIUtility.keyboardControl = 0;
                    BuildSpawnPreview();
                }
                y += 42;
            }
            GUI.EndScrollView();
        }
    }
}
