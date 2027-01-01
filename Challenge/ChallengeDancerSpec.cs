// SPDX-License-Identifier: MPL-2.0
using System;

namespace SilkSongGodHome.Challenge
{
    internal static class ChallengeDancerSpec
    {
        public const string Clover = "Clover Dancer";
        public const string Cogwork = "Cogwork Dancers";
        public static bool IsPair(string id) => string.Equals(id, Clover, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, Cogwork, StringComparison.OrdinalIgnoreCase);

        public static bool IsStag(string id) => string.Equals(id, "Cloverstag White", StringComparison.OrdinalIgnoreCase);
        public static bool IsQueen(string id) => string.Equals(id, "Hunter Queen", StringComparison.OrdinalIgnoreCase);
        public static bool NeedsLayout(string id) => IsPair(id) || IsStag(id) || IsQueen(id);

        // Distance between the two outer marker columns, in world units.
        public static float Width(float value) => float.IsNaN(value) || float.IsInfinity(value) || value <= 0 ? 19f : Math.Max(5f, value);
        public static float FitCentre(float x, float width, float left, float right)
        {
            float margin = Width(width) / 2 + 1.5f;
            return right - left <= 2 * margin ? (left + right) / 2 : Math.Max(left + margin, Math.Min(right - margin, x));
        }

        public static float SafeStagX(float target, float hero, float left, float right)
        {
            float inset = Math.Min(1.5f, (right - left) * 0.12f);
            float lo = left + inset, hi = right - inset;
            target = Math.Max(lo, Math.Min(hi, target));
            if (Math.Abs(target - hero) >= 5) return target;
            return hero - lo > hi - hero ? Math.Max(lo, hero - 6) : Math.Min(hi, hero + 6);
        }

        public const float MinimumSpan = 8f;
        public static bool ValidRange(float left, float right) =>
            !float.IsInfinity(right - left) && right - left >= MinimumSpan;

        public readonly struct Arena
        {
            public readonly float Left, Right, Span;
            public Arena(ChallengeEnemySpawn spawn, float min, float max)
            {
                float l = Math.Max(min, spawn.ArenaLeft), r = Math.Min(max, spawn.ArenaRight);
                bool custom = ValidRange(spawn.ArenaLeft, spawn.ArenaRight) && ValidRange(l, r);
                Left = custom ? l : min;
                Right = custom ? r : max;
                Span = spawn.FullPattern || IsQueen(spawn.JournalId) ? Right - Left :
                    Math.Min(Width(spawn.FormationWidth), Math.Max(0, Right - Left));
            }
            public float Centre(float target) => FitCentre(target, Span, Left, Right);
        }

        public static Arena Resolve(ChallengeEnemySpawn spawn, float min, float max) => new Arena(spawn, min, max);

        // Clover ends with a shared death. Cogwork continues solo after its first death.
        public static bool Finished(bool clover, string state) =>
            state == "End" || state == "Final Kill" || state == "Final Kill Pause" || (clover && state == "Dancer Death");
    }
}
