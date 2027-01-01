// SPDX-License-Identifier: MPL-2.0
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace SilkSongGodHome.Challenge
{
    [HarmonyPatch(typeof(AlertRange), "IsHeroInRange")]
    internal static class ChallengeAggro
    {
        // Weak keys keep the registration local to the clone's lifetime.
        private static readonly ConditionalWeakTable<AlertRange, ChallengeEnemyReadinessGuard> Sensors =
            new ConditionalWeakTable<AlertRange, ChallengeEnemyReadinessGuard>();

        internal static void Register(ChallengeEnemyReadinessGuard owner)
        {
            foreach (var sensor in owner.GetComponentsInChildren<AlertRange>(true))
            {
                if (sensor == null || !ChallengeEnemySources.IsAwarenessRange(sensor.gameObject.name)) continue;
                Sensors.Remove(sensor);
                Sensors.Add(sensor, owner);
            }
        }

        private static void Postfix(AlertRange __instance, ref bool __result)
        {
            if (__result || ChallengeRoomRunner.Instance?.IsPlaying != true ||
                !Sensors.TryGetValue(__instance, out var owner) || owner == null) return;
            // The readiness guard stops updating after entry. Its sensors remain
            // registered until the actor leaves play, including reinforcements.
            if (owner.CanTrackHero && HeroController.instance != null) __result = true;
        }
    }
}
