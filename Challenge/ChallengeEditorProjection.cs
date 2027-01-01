// SPDX-License-Identifier: MPL-2.0
using System;

namespace SilkSongGodHome.Challenge
{
    internal static class ChallengeEditorProjection
    {
        public static float Step(float current, float delta)
        {
            int tick = (int)Math.Round(current * 10);
            return Math.Max(1, Math.Min(40, tick - Math.Sign(delta))) / 10f;
        }

        // tk2d divides its authored FOV by ZoomFactor. Convert the requested
        // linear magnification to an angle first, so scrolling scales distances.
        public static float PerspectiveFov(float original, float magnification)
        {
            double halfAngle = original * Math.PI / 360;
            double angle = Math.Atan(Math.Tan(halfAngle) / Math.Max(0.01f, magnification));
            return (float)Math.Max(2, Math.Min(155, angle * 360 / Math.PI));
        }

        public static float Fit(float halfHeight, float aspect, float halfWidth, float halfArenaHeight)
        {
            float needed = Math.Max(halfArenaHeight, halfWidth / Math.Max(0.1f, aspect));
            return halfHeight / Math.Max(0.1f, needed * 1.12f);
        }
    }
}
