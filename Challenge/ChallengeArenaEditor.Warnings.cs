// SPDX-License-Identifier: MPL-2.0
using System;
using UnityEngine;
using Theme = SilkSongGodHome.Challenge.ChallengeSilksongTheme;

namespace SilkSongGodHome.Challenge
{
    public partial class ChallengeArenaEditor
    {
        private static readonly Color RiskRed = new Color(1f, 0.40f, 0.38f);
        internal static readonly Color BossYellow = new Color(1f, 0.83f, 0.25f);
        internal static string UnsupportedBossText =>
            GuideText("Boss currently unsupported", "Şu an bu boss desteklenmiyor", "暂不支持此首领");
        private static readonly Color NormalGrey = new Color(0.79f, 0.79f, 0.79f);
        private string _riskMessage;
        private float _riskUntil;
        private Vector2 _hierarchyScroll;

        private static string WarningText(string id)
        {
            if (ChallengeEnemySources.Unsupported(id))
                return UnsupportedBossText;
            return ChallengeEnemySources.Risk(id) switch
            {
                "lava" => GuideText("Unstable • requires lava", "Kararsız • lav gerekli", "不稳定 • 需要熔岩"),
                "ground" => GuideText("Unstable • burrowing", "Kararsız • yer altı hareketi", "不稳定 • 潜地"),
                "wall" => GuideText("Unstable • surface / orientation", "Kararsız • yüzey / yön", "不稳定 • 表面或朝向"),
                "water" => GuideText("Unstable • water", "Kararsız • su", "不稳定 • 水域"),
                "path" => GuideText("Unstable • fixed path", "Kararsız • sabit rota", "不稳定 • 固定路线"),
                _ => null
            };
        }

        private static Color EntryColor(string id) => ChallengeEnemySources.Unsupported(id) ? BossYellow :
            ChallengeEnemySources.Risk(id) != null ? RiskRed : NormalGrey;

        private static void EntryLabel(Rect rect, string text, GUIStyle style, Color color)
        {
            var old = style.normal.textColor;
            try { style.normal.textColor = color; GUI.Label(rect, text, style); }
            finally { style.normal.textColor = old; }
        }

        private void WarnPlacement(string id)
        {
            if (ChallengeEnemySources.Risk(id) == null) return;
            _riskMessage = GuideText("This creature may behave erratically.", "Bu yaratık stabil çalışmayabilir.", "此生物可能运行不稳定。")
                + "  " + WarningText(id);
            _riskUntil = Time.unscaledTime + 4;
        }

        private void DrawHierarchy(ChallengeEnemyVault vault)
        {
            _hierarchyScroll = GUILayout.BeginScrollView(_hierarchyScroll);
            int selected = -1;
            for (int i = 0; i < Spawns.Count; i++)
            {
                var s = Spawns[i];
                var row = GUILayoutUtility.GetRect(100, 48, GUILayout.ExpandWidth(true));
                var tint = EntryColor(s.JournalId);
                if (GUI.Button(row, "", Theme.Pill) && !_importing) selected = i;
                Theme.DrawPortraitBox(new Rect(row.x + 4, row.y + 5, 38, 38), vault?.FindJournalEntry(s.JournalId)?.IconSprite);
                EntryLabel(new Rect(row.x + 48, row.y + 2, row.width - 50, 21),
                    $"{i + 1}. {s.DisplayName}", Theme.LabelBold, tint);
                EntryLabel(new Rect(row.x + 48, row.y + 22, row.width - 50, 25),
                    WarningText(s.JournalId) ?? $"X {s.X:0.#}    Y {s.Y:0.#}", Theme.Muted, tint);
                GUILayout.Space(3);
            }
            GUILayout.EndScrollView();
            if (selected >= 0) BeginSpawnEdit(selected);
        }
    }
}
