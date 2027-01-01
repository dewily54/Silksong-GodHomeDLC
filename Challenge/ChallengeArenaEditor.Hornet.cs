// SPDX-License-Identifier: MPL-2.0
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private bool _editingHero, _customStart;
        private ChallengeHeroStart _draftStart;
        private ChallengeLoadoutData _draftLevels;

        private static void FaceStart(ChallengeHeroStart start)
        {
            var hero = HeroController.instance;
            if (hero == null) return;
            if (start == null || start.FacingRight) hero.FaceRight();
            else hero.FaceLeft();
        }

        private void SetHeroStart(ChallengeHeroStart start)
        {
            _heroPos = ChallengeRoomRunner.ResolveHeroStart(_arenaBounds, start, _heroPos);
            if (start != null)
            {
                start.X = _heroPos.x;
                start.Y = _heroPos.y;
            }
            FaceStart(start);
        }

        private void BeginHeroOptions()
        {
            ClearArenaImages();
            _customStart = CurrentDraft.HeroStart != null;
            _draftStart = CurrentDraft.HeroStart?.Clone() ?? new ChallengeHeroStart { X = _heroPos.x, Y = _heroPos.y };
            _draftLevels = CurrentDraft.RecommendedLoadout.Clone();
            _editingHero = true;
            GUIUtility.keyboardControl = 0;
            GUIUtility.ExitGUI();
        }

        private void DrawHeroOptions(Camera cam)
        {
            if (cam != null) DrawHeroFrame(cam);
            var saved = GUI.matrix;
            var origin = PanelOrigin;
            GUIUtility.ScaleAroundPivot(Vector2.one * EditScale, origin);
            GUI.BeginGroup(new Rect(origin.x, origin.y, PanelWidth, PanelHeight));
            GUI.Box(new Rect(0, 0, PanelWidth, PanelHeight), "", Theme.Panel);
            GUI.DrawTexture(new Rect(18, 0, 360, 2), Theme.TaperedGoldRuleTex);
            GUI.Label(new Rect(22, 14, 340, 24), GuideText("HORNET   /   START POSITION", "HORNET   /   BAŞLANGIÇ", "大黄蜂   /   初始位置"), Theme.SectionTitle);
            if (EditButton(22, 44, 168, _customStart ? GuideText("Custom start", "Özel başlangıç", "自定义起点") : GuideText("Arena entrance", "Arena girişi", "场地入口"), _customStart))
            {
                _customStart = !_customStart;
                SetHeroStart(_customStart ? _draftStart : null);
            }
            if (EditButton(198, 44, 176, !_customStart || _draftStart.FacingRight ? GuideText("Face right →", "Sağa bak →", "面向右 →") : GuideText("← Face left", "← Sola bak", "← 面向左")))
            {
                _draftStart.FacingRight = _customStart && !_draftStart.FacingRight;
                _customStart = true;
                SetHeroStart(_draftStart);
            }
            int dx = StepRow(84, GuideText("Position X", "X konumu", "X 坐标"), _heroPos.x.ToString("0.00"));
            int dy = StepRow(120, GuideText("Position Y", "Y konumu", "Y 坐标"), _heroPos.y.ToString("0.00"));
            if (dx != 0 || dy != 0)
            {
                _customStart = true;
                _draftStart.X = _heroPos.x + dx * 0.5f;
                _draftStart.Y = _heroPos.y + dy * 0.5f;
                SetHeroStart(_draftStart);
            }
            GUI.Label(new Rect(22, 158, 352, 24), GuideText("Drag Hornet in the arena for precise placement.", "Konumu ayarlamak için Hornet’i sürükle.", "拖动大黄蜂以精确定位。"), Theme.Muted);
            GUI.DrawTexture(new Rect(16, 188, 364, 1), Theme.TaperedRuleTex);
            GUI.Label(new Rect(22, 204, 226, 26), GuideText("RECOMMENDED LEVELS", "ÖNERİLEN SEVİYELER", "建议等级"), Theme.SectionTitle);
            if (EditButton(248, 200, 126, _draftLevels.Enabled ? GuideText("Enabled", "Açık", "启用") : GuideText("Disabled", "Kapalı", "禁用"), _draftLevels.Enabled))
                _draftLevels.Enabled = !_draftLevels.Enabled;
            int Level(float y, string name, int level)
            {
                int step = StepRow(y, name, $"{level} / 4");
                if (step != 0) _draftLevels.Enabled = true;
                return Mathf.Clamp(level + step, 0, 4);
            }
            _draftLevels.NeedleLevel = Level(242, GuideText("Needle level", "İğne seviyesi", "针等级"), _draftLevels.NeedleLevel);
            _draftLevels.ToolDamageLevel = Level(278, GuideText("Tool damage", "Alet hasarı", "工具伤害"), _draftLevels.ToolDamageLevel);
            _draftLevels.ToolCapacityLevel = Level(314, GuideText("Tool capacity", "Alet kapasitesi", "工具容量"), _draftLevels.ToolCapacityLevel);
            GUI.Label(new Rect(22, 356, 352, 40), GuideText("Players can opt out. Equipped tools, Crest and masks stay unchanged.", "Öneri isteğe bağlıdır. Aletler, arma ve maskeler korunur.", "可选择不使用。工具、纹章及面具保持不变。"), Theme.Muted);
            GUI.DrawTexture(new Rect(16, 402, 364, 1), Theme.TaperedRuleTex);
            bool cancel = EditButton(22, 415, 168, GuideText("Cancel (Esc)", "İptal (Esc)", "取消 (Esc)"));
            bool apply = EditButton(198, 415, 176, GuideText("Apply (Enter)", "Uygula (Enter)", "应用 (Enter)"), true);
            GUI.EndGroup();
            GUI.matrix = saved;
            if (apply || cancel)
            {
                FinishSpawnEdit(apply);
                GUIUtility.ExitGUI();
            }
        }
    }
}
