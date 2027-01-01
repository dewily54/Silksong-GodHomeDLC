// SPDX-License-Identifier: MPL-2.0
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private ChallengeEnemySpawn _pendingPair;

        private void DrawPairSetup()
        {
            var p = _pendingPair;
            float min = _arenaBounds.min.x, max = _arenaBounds.max.x;
            var area = ChallengeDancerSpec.Resolve(p, min, max);
            float left = area.Left, right = area.Right;
            const float gap = ChallengeDancerSpec.MinimumSpan;
            const float w = 490, h = 382;
            var matrix = GUI.matrix;
            var cam = GameCameras.instance?.mainCamera ?? Camera.main;
            if (cam != null)
                foreach (float x in new[] { left, right })
                    GUI.DrawTexture(new Rect(cam.WorldToScreenPoint(new Vector3(x, p.Y)).x - 1, 0, 2, Screen.height), Texture2D.whiteTexture);
            var origin = new Vector2(LayoutLeft, (Screen.height - h * LayoutScale) / 2);
            GUIUtility.ScaleAroundPivot(Vector2.one * LayoutScale, origin);
            GUI.BeginGroup(new Rect(origin.x, origin.y, w, h));
            GUI.Box(new Rect(0, 0, w, h), "", Theme.Panel);
            GUI.DrawTexture(new Rect(16, 0, w - 32, 2), Theme.TaperedGoldRuleTex);
            GUI.Label(new Rect(24, 14, w - 48, 30), p.DisplayName, Theme.Header);
            GUI.Label(new Rect(24, 50, w - 48, 44), GuideText(
                "Set the left and right edges on flat ground. Targets follow Hornet inside the gold span.",
                "Düz zeminde sol ve sağ sınırı seç. Hedefler altın çizgi boyunca Hornet’i takip eder.",
                "在平地上设置左右边界。攻击目标会在金线范围内跟随黄蜂。"), Theme.Label);

            float Edge(int y, string label, float value, float lo, float hi)
            {
                GUI.Label(new Rect(24, y + 3, 108, 26), $"{label}  {value:0.##}", Theme.LabelBold);
                if (EditButton(136, y, 36, "−")) value -= 0.5f;
                float v = GUI.HorizontalSlider(new Rect(186, y + 7, 230, 22), value, min, max);
                if (v != value) value = Mathf.Round(v * 10f) / 10f;
                if (EditButton(430, y, 36, "+")) value += 0.5f;
                return Mathf.Clamp(value, lo, hi);
            }
            left = Edge(100, GuideText("Left", "Sol", "左"), left, min, right - gap);
            right = Edge(140, GuideText("Right", "Sağ", "右"), right, left + gap, max);
            if (EditButton(310, 186, 156, GuideText("Full arena", "Tüm arena", "整个场地")))
            { left = min; right = max; }
            if (left != area.Left || right != area.Right || (left == min && right == max))
            {
                p.ArenaLeft = left == min && right == max ? 0 : left;
                p.ArenaRight = left == min && right == max ? 0 : right;
            }
            bool queen = ChallengeDancerSpec.IsQueen(p.JournalId);
            float span = right - left;
            float width = Mathf.Clamp(p.FullPattern || queen ? span : p.FormationWidth, 5, span);
            GUI.Label(new Rect(24, 191, 276, 25), GuideText("Pattern width", "Saldırı genişliği", "攻击宽度") +
                $"   {width:0.#}", Theme.SectionTitle);
            GUI.enabled = !queen;
            float desired = GUI.HorizontalSlider(new Rect(24, 232, 263, 22), width, 5, span);
            if (desired != width)
            {
                p.FormationWidth = Mathf.Round(desired * 10) / 10;
                p.FullPattern = desired >= span - 0.05f;
            }
            GUI.enabled = true;
            if (EditButton(310, 225, 156, GuideText("Match arena", "Arenaya eşitle", "与场地等宽"), p.FullPattern || queen))
                p.FullPattern = true;
            area = ChallengeDancerSpec.Resolve(p, min, max);
            float centre = area.Centre(p.X);
            float Axis(float x) => 24 + 442 * Mathf.InverseLerp(min, max, x);
            GUI.DrawTexture(new Rect(24, 280, 442, 1), Theme.TaperedRuleTex);
            GUI.DrawTexture(new Rect(Axis(left), 278, Axis(right) - Axis(left), 5), Theme.TaperedGoldRuleTex);
            foreach (float x in new[] { left, right })
                GUI.DrawTexture(new Rect(Axis(x) - 1, 272, 2, 17), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(Axis(centre - area.Span / 2), 292, Axis(centre + area.Span / 2) - Axis(centre - area.Span / 2), 3), Texture2D.whiteTexture);
            if (span > (ChallengeDancerSpec.IsPair(p.JournalId) ? 30 : 19))
                GUI.Label(new Rect(20, 298, 450, 26), GuideText("Warning: this boss may misbehave in such a wide arena.",
                    "Uyarı! Bu boss bu kadar geniş bir arenada hatalı davranabilir.", "警告：场地过宽可能导致此首领行为异常。"), Theme.Label);
            bool cancel = EditButton(24, 328, 214, GuideText("Cancel (Esc)", "Vazgeç (Esc)", "取消 (Esc)"));
            bool place = EditButton(252, 328, 214, _edit == null ? GuideText("Place", "Yerleştir", "放置") : GuideText("Apply", "Uygula", "应用"), true);
            GUI.EndGroup();
            GUI.matrix = matrix;

            if (!place && !cancel) return;
            _pendingPair = null;
            if (place && _edit != null)
            {
                _edit.Spawn.ArenaLeft = p.ArenaLeft;
                _edit.Spawn.ArenaRight = p.ArenaRight;
                _edit.Spawn.FormationWidth = p.FormationWidth;
                _edit.Spawn.FullPattern = p.FullPattern;
                _edit.Spawn.X = queen ? Mathf.Clamp(p.X, left + 2, right - 2) : centre;
                PositionPreview();
            }
            else if (place)
            {
                p.X = queen ? Mathf.Clamp(p.X, left + 2, right - 2) : centre;
                StartCoroutine(ImportEnemy(p.JournalId, p));
            }
            GUIUtility.ExitGUI();
        }
    }
}
