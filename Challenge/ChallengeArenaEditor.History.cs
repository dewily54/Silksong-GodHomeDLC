// SPDX-License-Identifier: MPL-2.0
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private readonly ChallengeEditHistory _history = new ChallengeEditHistory();

        private void Remember(string group = null) => _history.Record(CurrentDraft, _activeWaveIdx, group);

        private void HandleHistoryShortcut()
        {
            var e = Event.current;
            if (e.type == EventType.MouseDown) _history.EndGroup();
            if (e.type != EventType.KeyDown || !e.control || (e.keyCode != KeyCode.Z && e.keyCode != KeyCode.Y)) return;
            bool redo = e.keyCode == KeyCode.Y || e.shift;
            e.Use();
            if (_importing) { SetStatus(GuideText("Wait for the current import.", "İçe aktarmanın bitmesini bekle.", "请等待导入完成。")); return; }
            bool dragging = _gesture != Gesture.None || _waveDrag >= 0;
            _waveDrag = -1;
            CancelGesture();
            _menuTarget = NoTarget;
            GUIUtility.hotControl = 0;
            GUIUtility.keyboardControl = 0;
            if (dragging) return;
            var room = _history.Step(CurrentDraft, _activeWaveIdx, redo);
            if (room == null) { SetStatus(redo ? GuideText("Nothing to redo", "Yinelenecek işlem yok", "无法重做") : GuideText("Nothing to undo", "Geri alınacak işlem yok", "无法撤销"), 1f); return; }
            CurrentDraft = room;
            SelectWave(_history.Wave);
            _firstWave = _activeWaveIdx;
            SetHeroStart(room.HeroStart?.Clone());
            SetStatus(redo ? GuideText("Redo", "Yinele", "重做") : GuideText("Undo", "Geri al", "撤销"), 1.1f);
            GUIUtility.ExitGUI();
        }

        private void SyncHeroVisibility()
        {
            bool hide = _activeWaveIdx != 0 || _edit != null;
            if (hide && _hiddenCursor == null)
            {
                var cursor = HeroController.instance?.GetComponent<Renderer>();
                if (cursor != null && !cursor.forceRenderingOff)
                {
                    _hiddenCursor = cursor;
                    cursor.forceRenderingOff = true;
                }
            }
            else if (!hide) RestoreHeroVisibility();
        }

        private void RestoreHeroVisibility()
        {
            if (_hiddenCursor != null) _hiddenCursor.forceRenderingOff = false;
            _hiddenCursor = null;
        }
    }
}
