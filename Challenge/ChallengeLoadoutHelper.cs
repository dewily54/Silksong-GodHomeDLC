// SPDX-License-Identifier: MPL-2.0
using System;
using SilkSongGodHome.Core;
using SilkSongGodHome.Data;
using UnityEngine;

namespace SilkSongGodHome.Challenge
{
    public static class ChallengeLoadoutHelper
    {
        private static ChallengeLoadoutData _savedOriginal;
        public static bool HasSavedOverride => _savedOriginal != null;

        public static ChallengeLoadoutData CaptureCurrentLoadout()
        {
            var pd = PlayerData.instance;
            return pd == null ? null : new ChallengeLoadoutData
            {
                Enabled = true,
                NeedleLevel = pd.nailUpgrades,
                ToolDamageLevel = pd.ToolKitUpgrades,
                ToolCapacityLevel = pd.ToolPouchUpgrades
            };
        }

        private static void SetLevels(PlayerData pd, ChallengeLoadoutData levels)
        {
            pd.nailUpgrades = levels.NeedleLevel;
            pd.ToolKitUpgrades = levels.ToolDamageLevel;
            pd.ToolPouchUpgrades = levels.ToolCapacityLevel;
            // Storage caps are calculated from ToolPouchUpgrades on demand.
            // Refresh the HUD without clamping the player's stored tool amounts.
            ToolItemManager.ReportAllBoundAttackToolsUpdated();
            GodhomeManager.Instance?.RefreshGodhomeHud(logDetails: false);
        }

        public static void ApplyRecommendedLoadoutTemporarily(ChallengeLoadoutData rec)
        {
            var pd = PlayerData.instance;
            if (pd == null || rec == null || !rec.Enabled) return;
            _savedOriginal ??= CaptureCurrentLoadout();
            try
            {
                SetLevels(pd, new ChallengeLoadoutData
                {
                    NeedleLevel = Mathf.Clamp(rec.NeedleLevel, 0, 4),
                    ToolDamageLevel = Mathf.Clamp(rec.ToolDamageLevel, 0, 4),
                    ToolCapacityLevel = Mathf.Clamp(rec.ToolCapacityLevel, 0, 4)
                });
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Could not apply levels: {ex.Message}");
                RestoreSavedLoadoutIfNeeded();
            }
        }

        public static void RestoreSavedLoadoutIfNeeded()
        {
            if (_savedOriginal == null) return;
            var original = _savedOriginal;
            _savedOriginal = null;
            try
            {
                if (PlayerData.instance != null) SetLevels(PlayerData.instance, original);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Could not restore levels: {ex.Message}");
            }
        }

        public static string FormatSummary(ChallengeLoadoutData rec)
        {
            if (rec == null || !rec.Enabled) return GodhomeLocale.T("CHAL_NONE");
            return $"{GodhomeLocale.T("OPT_NEEDLE_LBL")} {rec.NeedleLevel}/4   •   " +
                $"{GodhomeLocale.T("OPT_TOOLDMG_LBL")} {rec.ToolDamageLevel}/4   •   " +
                $"{GodhomeLocale.T("OPT_TOOLCAP_LBL")} {rec.ToolCapacityLevel}/4";
        }
    }
}
