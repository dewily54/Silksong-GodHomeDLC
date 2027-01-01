// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace SilkSongGodHome.Challenge
{
    [HarmonyPatch]
    internal static class ChallengeSceneSafety
    {
        internal static bool Ready(Scene arena)
        {
            var gm = GameManager.instance;
            var hero = HeroController.instance;
            return arena.IsValid() && arena.isLoaded && SceneManager.GetActiveScene() == arena &&
                gm != null && !gm.IsInSceneTransition && hero != null && hero.cState != null &&
                !hero.cState.transitioning;
        }

        internal static IEnumerator WaitForEntry(Scene arena)
        {
            // Same-room reloads can briefly have two scenes with the same name.
            // Do not move Hornet until the actual incoming scene owns the camera.
            yield return null;
            float deadline = Time.realtimeSinceStartup + 18f;
            while (!Ready(arena) && arena.isLoaded && Time.realtimeSinceStartup < deadline)
            {
                if (IsWrongOwner(arena)) SceneManager.SetActiveScene(arena);
                yield return null;
            }
            if (Ready(arena)) yield return new WaitForSecondsRealtime(0.1f);
        }

        private static bool IsWrongOwner(Scene arena)
        {
            var active = SceneManager.GetActiveScene();
            return active.IsValid() && active != arena && GameManager.instance != null && !GameManager.instance.IsInSceneTransition &&
                (ChallengeEnemyVault.IsDonor(active) || active.name.StartsWith(arena.name + "_", StringComparison.OrdinalIgnoreCase));
        }

        // A disabled loader can have registered in OnEnable before sceneLoaded
        // becomes true. Its own OnDisable then returns without removing it.
        // Unload dereferences every entry, including those from destroyed scenes.
        private static readonly FieldInfo Loaders =
            AccessTools.Field(typeof(SceneAdditiveLoadConditional), "_additiveSceneLoads");

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SceneAdditiveLoadConditional), "Unload",
            new[] { typeof(Scene), typeof(List<AsyncOperationHandle<SceneInstance>>) })]
        private static void BeforeUnload() => RemoveDestroyedLoaders();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(SceneAdditiveLoadConditional), "LoadAll")]
        private static void BeforeLoadAll() => RemoveDestroyedLoaders();

        internal static void RemoveDestroyedLoaders()
        {
            if (Loaders?.GetValue(null) is List<SceneAdditiveLoadConditional> loaders)
                loaders.RemoveAll(loader => loader == null);
        }
    }

    public partial class ChallengeEnemyVault
    {
        private readonly List<AsyncOperationHandle<SceneInstance>> _arenaHandles = new List<AsyncOperationHandle<SceneInstance>>();
        private readonly List<AsyncOperationHandle<SceneInstance>> _unloads = new List<AsyncOperationHandle<SceneInstance>>();
        private readonly HashSet<string> _isolated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _releasingLoads;
        private Scene _donorOwner;
        private int _generation;
        private Scene _closingArena;

        internal void KeepUntilSceneCloses(Scene arena)
        {
            if (!arena.IsValid() || !arena.isLoaded) return;
            _closingArena = arena;
            SceneManager.sceneUnloaded -= ArenaClosed;
            SceneManager.sceneUnloaded += ArenaClosed;
        }

        private void ArenaClosed(Scene unloaded)
        {
            if (unloaded != _closingArena) return;
            SceneManager.sceneUnloaded -= ArenaClosed;
            _closingArena = default;
            if (this != null) ReleaseAllDonorScenes();
        }
        public bool HasPendingUnloads => _releasingLoads > 0 || _unloads.Count != 0;

        internal static bool IsDonor(string name) => Instance != null && Instance._isolated.Contains(name);

        internal static bool IsDonor(Scene scene) =>
            Instance != null && Instance._isolated.Count > 0 && scene.IsValid() && IsDonor(scene.name);

        internal void IsolateDonor(Scene scene)
        {
            if (!_isolated.Contains(scene.name)) return;
            if (_donorHandles.ContainsKey(scene.name)) HarvestSceneNow(scene, scene.name);
            foreach (var root in scene.GetRootGameObjects())
                if (root != null && root.activeSelf) root.SetActive(false);
            RestoreArenaIfNeeded();
        }

        private void RestoreArenaIfNeeded()
        {
            if (_donorOwner.IsValid() && _donorOwner.isLoaded && IsDonor(SceneManager.GetActiveScene()))
                SceneManager.SetActiveScene(_donorOwner);
        }

        // Unity destroys wave objects after the frame. Keep their shared
        // sprites/materials alive until the last renderer has been removed.
        private void RetireScene(AsyncOperationHandle<SceneInstance> handle)
        {
            if (!handle.IsValid()) return;
            if (!isActiveAndEnabled || !handle.IsDone) { QueueUnload(handle); return; }
            _releasingLoads++;
            StartCoroutine(ReleaseAfterDestroy(handle));
        }

        private IEnumerator ReleaseAfterDestroy(AsyncOperationHandle<SceneInstance> handle)
        {
            yield return null;
            _releasingLoads--;
            QueueUnload(handle);
        }

        private void QueueUnload(AsyncOperationHandle<SceneInstance> handle)
        {
            if (!handle.IsValid()) return;
            if (!handle.IsDone)
            {
                _releasingLoads++;
                handle.Completed += loaded => { _releasingLoads--; QueueUnload(loaded); };
                return;
            }
            try
            {
                if (handle.Status == AsyncOperationStatus.Succeeded && handle.Result.Scene.isLoaded)
                    _unloads.Add(Addressables.UnloadSceneAsync(handle, true));
                else Addressables.Release(handle);
            }
            catch (Exception ex)
            {
                GodhomePlugin.Log.LogWarning($"[ChallengeForge] Scene cleanup: {ex.Message}");
            }
        }

        private void LateUpdate()
        {
            if (_isolated.Count != 0) RestoreArenaIfNeeded();
            if (!HasPendingUnloads) return;
            _unloads.RemoveAll(op => !op.IsValid() || op.IsDone);
            if (!HasPendingUnloads)
            {
                _isolated.RemoveWhere(name => !_donorHandles.ContainsKey(name));
                ChallengeSceneSafety.RemoveDestroyedLoaders();
            }
        }

        internal IEnumerator WaitForSceneCleanup()
        {
            float until = Time.realtimeSinceStartup + 12f;
            while (HasPendingUnloads && Time.realtimeSinceStartup < until) yield return null;
            if (HasPendingUnloads)
                GodhomePlugin.Log.LogWarning("[ChallengeForge] Timed out waiting for scene unload.");
            ChallengeSceneSafety.RemoveDestroyedLoaders();
        }
    }
}
