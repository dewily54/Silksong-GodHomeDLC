// SPDX-License-Identifier: MPL-2.0
using System.IO;
using SilkSongGodHome.Data;
using SilkSongGodHome.Util;
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private int _firstWave;
        private int _waveDrag = -1;
        private float _waveScrollAt;

        private void WaveTabs(float w, int visible, int count)
        {
            var e = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            int last = Mathf.Min(count, _firstWave + visible) - 1;
            int hover = Mathf.Clamp(_firstWave + Mathf.FloorToInt((e.mousePosition.x - 56) / 73), _firstWave, last);
            bool over = e.mousePosition.y >= 43 && e.mousePosition.y <= 91;
            if (GUIUtility.hotControl != control) _waveDrag = -1;
            for (int i = _firstWave; i <= last; i++)
            {
                var rect = new Rect(56 + (i - _firstWave) * 73, 52, 70, 30);
                GUI.Box(rect, $"W{i + 1} ({CurrentDraft.Waves[i].Spawns.Count})",
                    i == _activeWaveIdx || i == _waveDrag ? Theme.PillActive : Theme.Pill);
                if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition) && GUIUtility.hotControl == 0)
                {
                    GUIUtility.hotControl = control;
                    _waveDrag = i;
                    _waveScrollAt = Time.unscaledTime + 0.35f;
                    e.Use();
                }
            }
            if (_waveDrag < 0) return;
            if (over)
            {
                GUI.DrawTexture(new Rect(56 + (hover - _firstWave) * 73, 81, 70, 3), Theme.TaperedGoldRuleTex);
                if (e.type == EventType.Repaint && Time.unscaledTime >= _waveScrollAt)
                {
                    int dir = e.mousePosition.x < 56 ? -1 : e.mousePosition.x > w - 214 ? 1 : 0;
                    _firstWave = Mathf.Clamp(_firstWave + dir, 0, Mathf.Max(0, count - visible));
                    _waveScrollAt = Time.unscaledTime + 0.28f;
                }
            }
            if (e.type == EventType.MouseDrag) e.Use();
            if (e.rawType != EventType.MouseUp && e.type != EventType.Ignore) return;
            if (over && e.rawType == EventType.MouseUp)
            {
                if (hover != _waveDrag)
                {
                    Remember();
                    CurrentDraft.MoveWave(_waveDrag, hover);
                }
                SelectWave(hover);
            }
            GUIUtility.hotControl = 0;
            _waveDrag = -1;
            if (e.type != EventType.Ignore) e.Use();
        }

        private System.Collections.IEnumerator LoadWaveImages(int index)
        {
            var vault = ChallengeEnemyVault.Instance;
            if (vault == null) yield break;
            _importing = true;
            try
            {
                while (IsEditing && CurrentDraft != null)
                {
                    var draft = CurrentDraft;
                    yield return vault.EnsureRoomDonorsLoaded(draft, index, true);
                    if (!IsEditing || CurrentDraft == null) yield break;
                    ClearArenaImages();
                    if (index == _activeWaveIdx && draft == CurrentDraft) yield break;
                    index = _activeWaveIdx;
                }
            }
            finally { _importing = false; }
        }

        private void SelectWave(int index)
        {
            ClearArenaImages();
            _menuTarget = NoTarget;
            _activeWaveIdx = Mathf.Clamp(index, 0, CurrentDraft.Waves.Count - 1);
            SyncHeroVisibility();
            if (!_importing && Spawns.Count > 0) StartCoroutine(LoadWaveImages(_activeWaveIdx));
        }

        private void DrawTopToolbar()
        {
            float w = Canvas.width;
            GUI.Box(new Rect(8, 8, w - 8, 100), "", Theme.Panel);
            GUI.DrawTexture(new Rect(20, 8, w - 32, 2), Theme.TaperedGoldRuleTex);
            float left = 18;
            float actions = Mathf.Min(466, w * 0.57f);
            float nameWidth = (w - actions - 52) * 0.6f;
            float authorWidth = w - actions - 52 - nameWidth;
            GUI.SetNextControlName("ForgeText.name");
            string name = GUI.TextField(new Rect(left, 16, nameWidth, 30), CurrentDraft.Name ?? "", Theme.TextField);
            GUI.SetNextControlName("ForgeText.author");
            string author = GUI.TextField(new Rect(left + nameWidth + 6, 16, authorWidth, 30), CurrentDraft.Author ?? "", Theme.TextField);
            if (name != CurrentDraft.Name) { Remember("name"); CurrentDraft.Name = name; }
            if (author != CurrentDraft.Author) { Remember("author"); CurrentDraft.Author = author; }
            float b = actions / 5;
            left = w - actions - 12;
            if (_activeWaveIdx == 0 && EditButton(left, 16, b - 3, "Hornet", CurrentDraft.RecommendedLoadout.Enabled))
                BeginHeroOptions();
            GUI.enabled = !_importing;
            var click = Event.current;
            bool selected = click.type == EventType.MouseDown && click.button == 1 && !_importing &&
                new Rect(left + b, 16, b - 3, 30).Contains(click.mousePosition);
            if (selected) click.Use();
            if (EditButton(left + b, 16, b - 3, "Test Play", true) || selected)
            {
                int start = selected ? _activeWaveIdx : 0;
                string issue = ChallengeEnemySources.PlacementIssue(CurrentDraft, start, UnsupportedBossText);
                if (selected && Spawns.Count == 0) issue = GuideText("Empty wave", "Boş dalga", "空波次");
                if (issue != null)
                {
                    SetStatus(issue, 5f);
                    GUI.enabled = true;
                    GUIUtility.ExitGUI();
                }
                ChallengeRoomStorage.Save(CurrentDraft);
                var copy = CurrentDraft.Clone();
                ExitEditor(returnToHub: false);
                ChallengeRoomRunner.Instance?.StartChallenge(copy, BossDifficulty.Attuned, copy.RecommendedLoadout.Enabled, returnToEditorOnFinish: true, startWave: start);
                GUIUtility.ExitGUI();
            }
            if (new Rect(left + b, 16, b - 3, 30).Contains(click.mousePosition))
                SetStatus(GuideText("Right-click to start at", "Sağ tıkla bu dalgadan başlat", "右键从此波开始") + $" W{_activeWaveIdx + 1}", 0.3f);
            if (EditButton(left + b * 2, 16, b - 3, "Save JSON", true))
                SetStatus(GuideText("Saved ", "Kaydedildi • ", "已保存 ") + Path.GetFileName(ChallengeRoomStorage.Save(CurrentDraft)));
            if (EditButton(left + b * 3, 16, b - 3, GuideText("Export", "Dışa aktar", "导出")))
            {
                string path = NativeFileDialogs.SaveJsonFile(GuideText("Export Challenge Room JSON", "Oda JSON’unu dışa aktar", "导出挑战房间 JSON"), CurrentDraft.Id + ".json", ChallengeRoomStorage.ChallengesDirectory);
                if (!string.IsNullOrEmpty(path))
                {
                    ChallengeRoomStorage.TryExportToFile(CurrentDraft, path, out string message);
                    SetStatus(message);
                }
            }
            GUI.enabled = true;
            if (EditButton(left + b * 4, 16, b - 3, GuideText("Exit", "Çık", "退出")))
            {
                ExitEditor();
                GUIUtility.ExitGUI();
            }

            int count = CurrentDraft.Waves.Count;
            int visible = Mathf.Max(1, Mathf.FloorToInt((w - 274) / 73f));
            _firstWave = Mathf.Clamp(_firstWave, 0, Mathf.Max(0, count - visible));
            if (EditButton(18, 52, 34, "‹")) _firstWave = Mathf.Max(0, _firstWave - 1);
            WaveTabs(w, visible, count);
            if (EditButton(w - 211, 52, 34, "›")) _firstWave = Mathf.Min(Mathf.Max(0, count - visible), _firstWave + 1);
            if (EditButton(w - 173, 52, 78, GuideText("+ Wave", "+ Dalga", "+ 波")))
            {
                Remember();
                SelectWave(CurrentDraft.InsertAfter(_activeWaveIdx));
                _firstWave = Mathf.Clamp(_firstWave, Mathf.Max(0, _activeWaveIdx + 1 - visible), _activeWaveIdx);
            }
            if (count > 1 && EditButton(w - 91, 52, 78, GuideText("− Wave", "− Dalga", "− 波")))
            {
                Remember();
                CurrentDraft.Waves.RemoveAt(_activeWaveIdx);
                SelectWave(_activeWaveIdx);
            }
            if (GUI.Button(new Rect(w - 99, 85, 86, 21), GuideText("?  Help", "?  Yardım", "?  帮助"), Theme.Pill))
            {
                _showGuide = true;
                _guidePage = 0;
                _typing = false;
                _menuTarget = NoTarget;
                GUIUtility.ExitGUI();
            }
            GUI.Label(new Rect(20, 85, w - 126, 22),
                GuideText("Left drag to move  •  Click to edit  •  Right drag to pan  •  Right click for actions  •  Ctrl+Z undo  •  Ctrl+Y redo", "Sol sürükle taşı  •  Tıkla düzenle  •  Sağ sürükle kamera  •  Sağ tık menü  •  Ctrl+Z geri al  •  Ctrl+Y yinele", "左拖移动  •  点击编辑  •  右拖移动镜头  •  右键菜单  •  Ctrl+Z 撤销  •  Ctrl+Y 重做"), Theme.Muted);
        }

        private void DrawDropSettings()
        {
            GUILayout.Label(GuideText("NEW CREATURES", "YENİ YARATIKLAR", "新生物"), Theme.SectionTitle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_brushSpawnStyle == ChallengeSpawnStyle.DropIn ? GuideText("Drop In", "Tepeden", "从上落下") : GuideText("BG Emerge", "Arkadan", "从背景"), Theme.Pill, GUILayout.Height(27)))
                _brushSpawnStyle = _brushSpawnStyle == ChallengeSpawnStyle.DropIn ? ChallengeSpawnStyle.BackgroundEmerge : ChallengeSpawnStyle.DropIn;
            if (GUILayout.Button(_brushFacingRight ? GuideText("Right →", "Sağ →", "右 →") : GuideText("← Left", "← Sol", "← 左"), Theme.Pill, GUILayout.Height(27)))
                _brushFacingRight = !_brushFacingRight;
            if (GUILayout.Button(_brushReinforcement ? GuideText("Reserve", "Takviye", "增援") : GuideText("At start", "Başta", "开场"), _brushReinforcement ? Theme.PillActive : Theme.Pill, GUILayout.Height(27)))
                _brushReinforcement = !_brushReinforcement;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(GuideText("Delay", "Bekle", "延迟") + $" {_brushDelay:0.#}s", Theme.Pill, GUILayout.Height(27))) _brushDelay = _brushDelay >= 3 ? 0 : _brushDelay + 0.5f;
            if (GUILayout.Button($"HP {_brushHpMult:0.#}×", Theme.Pill, GUILayout.Height(27))) _brushHpMult = _brushHpMult >= 3 ? 1 : _brushHpMult + 0.5f;
            if (GUILayout.Button(_brushIsVoid ? GuideText("Void on", "Hiçlik açık", "虚空开") : GuideText("Void off", "Hiçlik kapalı", "虚空关"), _brushIsVoid ? Theme.PillActive : Theme.Pill, GUILayout.Height(27))) _brushIsVoid = !_brushIsVoid;
            GUILayout.EndHorizontal();
            if (GUILayout.Button($"{EntranceLabel}   {_brushEntrance:0.#}×", Theme.Pill, GUILayout.Height(27)))
                _brushEntrance = _brushEntrance >= 4 ? 1 : _brushEntrance + 0.5f;
            int reserves = 0;
            foreach (var s in Spawns) if (s.Reinforcement) reserves++;
            int starters = Spawns.Count - reserves;
            GUILayout.Label(starters == 0 && reserves > 0 ? GuideText("All reserves enter at the start.", "Tüm takviyeler başta girer.", "所有增援在开场时出现。")
                : string.Format(GuideText("{0} at start • {1} reserves", "{0} başta • {1} takviye", "开场 {0} • 增援 {1}"), starters, reserves) + (reserves > 0 ? string.Format(GuideText(" after {0} kills", " ({0} ölümde)", "（击杀 {0} 后）"), (starters + 1) / 2) : ""), Theme.Muted);
            GUILayout.Space(4);
        }
    }
}
