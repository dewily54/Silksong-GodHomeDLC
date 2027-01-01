// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using SilkSongGodHome.Core;
using UnityEngine;

namespace SilkSongGodHome.Data
{
    /// <summary>
    /// Lets players import their own Silksong save file (.dat encrypted or .json plain) into Godhome Mode:
    /// - Strictly copies ONLY the player's genuinely unlocked Crests, Tools (NEVER granting Plasmium Phial /
    ///   Lifeblood Syringe or Flea Brew if the player has not unlocked them!), Needle Upgrade, Max Masks,
    ///   Silk Max, and Movement/Silk Skills.
    /// - Marks GodhomeSlotProgress.UsingImportedPlayerSave = true so EnsureFullGodhomeLoadout NEVER
    ///   overwrites their authentic imported loadout.
    /// - Saves and cleanly reloads the Godhome Hub scene!
    /// </summary>
    public static class PlayerSaveImporter
    {
        // Standard Hollow Knight / Silksong AES-256-ECB save key
        private static readonly byte[] TeamCherrySaveKey = Encoding.UTF8.GetBytes("UKu52ePUBwetZ9wNX88o54dnfKRu0T1l");

        public static bool TryImportSaveFile(string rawPath, out string message)
        {
            message = "";
            string path = (rawPath ?? "").Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path))
            {
                message = "Please paste the full path to a Silksong save file (.dat or .json).";
                return false;
            }
            if (!File.Exists(path))
            {
                message = $"File not found: {path}";
                return false;
            }

            try
            {
                byte[] rawBytes = File.ReadAllBytes(path);
                string json = ExtractJsonFromSaveBytes(rawBytes);
                if (string.IsNullOrWhiteSpace(json) || json.IndexOf('{') < 0)
                {
                    message = "Could not decrypt/parse this file as a Silksong save.";
                    return false;
                }

                SaveGameData imported = SaveDataUtility.DeserializeSaveData<SaveGameData>(json);
                if (imported == null || imported.playerData == null)
                {
                    message = "Save file deserialized empty PlayerData.";
                    return false;
                }

                PlayerData dst = PlayerData.instance;
                if (dst == null)
                {
                    message = "Load into a Godhome save slot first before importing.";
                    return false;
                }

                ApplyImportedLoadoutStrictly(imported.playerData, dst);

                var mgr = GodhomeManager.Instance;
                if (mgr != null)
                {
                    var prog = mgr.CurrentProgress;
                    prog.UsingImportedPlayerSave = true;
                    prog.CustomMaxHealth = Mathf.Clamp(imported.playerData.maxHealthBase, 4, 10);
                    prog.CustomNeedleUpgrade = Mathf.Clamp(imported.playerData.nailUpgrades, 0, 4);
                    prog.CustomToolKitUpgrade = Mathf.Clamp(imported.playerData.ToolKitUpgrades, 0, 4);
                    prog.CustomToolPouchUpgrade = Mathf.Clamp(imported.playerData.ToolPouchUpgrades, 0, 4);
                    GodhomeStorage.Save(prog);

                    try { GodhomeManager.RefreshToolUpgradeCaps(refillTools: false); } catch { }
                    try { ToolItemManager.RefreshEquippedState(); } catch { }
                    try { ToolItemManager.SendEquippedChangedEvent(true); } catch { }
                    try { GameManager.instance?.SaveGame(_ => { }); } catch { }

                    mgr.RefreshGodhomeHud();
                    mgr.ReturnToHub(PantheonBenchRest: false, isPantheonFinal: false, skipTransitionFx: true);
                }

                message = $"Imported! Masks={dst.maxHealthBase}, Needle={dst.nailUpgrades}, Crest={dst.CurrentCrestID}. Reloading Hub...";
                GodhomePlugin.Log.LogInfo($"[Godhome Save Import] {message} (Source: {path})");
                return true;
            }
            catch (Exception ex)
            {
                message = $"Import failed: {ex.GetBaseException().Message}";
                GodhomePlugin.Log.LogError($"[Godhome Save Import] {ex}");
                return false;
            }
        }

        private static string ExtractJsonFromSaveBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;

            // 1. Plain UTF-8 JSON file?
            string asUtf8 = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (asUtf8.StartsWith("{")) return asUtf8;

            // 2. Try Silksong's native Encryption.Decrypt via reflection if present
            try
            {
                Type encType = AccessTools.TypeByName("Encryption");
                var decBytes = AccessTools.Method(encType, "Decrypt", new[] { typeof(byte[]) });
                if (decBytes != null && decBytes.Invoke(null, new object[] { bytes }) is byte[] outB && outB.Length > 0)
                {
                    string s = Encoding.UTF8.GetString(outB).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                    if (s.StartsWith("{")) return s;
                }
            }
            catch { }

            // 3. Standard Team Cherry C# BinaryFormatter-wrapped Base64 + AES-256-ECB decryption
            try
            {
                string base64 = UnwrapCSharpBinaryHeader(bytes);
                if (!string.IsNullOrEmpty(base64))
                {
                    byte[] cipher = Convert.FromBase64String(base64);
                    string plain = DecryptAesEcb(cipher);
                    if (!string.IsNullOrEmpty(plain) && plain.TrimStart().StartsWith("{"))
                        return plain;
                }
            }
            catch { }

            // 4. Raw AES-256-ECB (no BinaryFormatter header)
            try
            {
                string plain = DecryptAesEcb(bytes);
                if (!string.IsNullOrEmpty(plain) && plain.TrimStart().StartsWith("{"))
                    return plain;
            }
            catch { }

            return null;
        }

        private static string UnwrapCSharpBinaryHeader(byte[] bytes)
        {
            // Team Cherry .dat files begin with 22-byte .NET BinaryFormatter SerializedStreamHeader + ObjectString,
            // followed by a 7-bit encoded length integer, the UTF-8 Base64 payload, and trailing 0x0B byte.
            if (bytes.Length < 26 || bytes[0] != 0x00 || bytes[1] != 0x01) return null;

            int idx = 22;
            int length = 0;
            int shift = 0;
            while (idx < bytes.Length)
            {
                byte b = bytes[idx++];
                length |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
                if (shift > 28) return null;
            }

            if (length <= 0 || idx + length > bytes.Length)
            {
                // Fallback: read up to trailing 0x0B
                int end = bytes.Length;
                if (end > idx && bytes[end - 1] == 0x0B) end--;
                length = end - idx;
            }
            if (length <= 0) return null;
            return Encoding.UTF8.GetString(bytes, idx, length);
        }

        private static string DecryptAesEcb(byte[] cipherBytes)
        {
            using var aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = TeamCherrySaveKey;
            using var decryptor = aes.CreateDecryptor();
            byte[] plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }

        /// <summary>
        /// Strictly copies ONLY what the imported save actually unlocked:
        /// - Preserves exact Tool unlock states (Plasmium Phial, Flea Brew, etc. stay LOCKED if not unlocked in src!)
        /// - Preserves exact Crests, Memory Locket slots, Needle Upgrades, Max Masks, Silk Max, and Skills.
        /// - Keeps Godhome Mode active and keeps Hub respawn clean.
        /// </summary>
        private static void ApplyImportedLoadoutStrictly(PlayerData src, PlayerData dst)
        {
            // Core stats
            dst.maxHealthBase = Mathf.Clamp(src.maxHealthBase, 4, 10);
            dst.maxHealth = dst.maxHealthBase;
            dst.health = dst.maxHealthBase;
            dst.prevHealth = dst.maxHealthBase;
            dst.heartPieces = src.heartPieces;
            dst.nailUpgrades = Mathf.Clamp(src.nailUpgrades, 0, 4);
            dst.ToolPouchUpgrades = Mathf.Clamp(src.ToolPouchUpgrades, 0, 4);
            dst.ToolKitUpgrades = Mathf.Clamp(src.ToolKitUpgrades, 0, 4);
            dst.silkMax = Mathf.Clamp(src.silkMax, 9, 18);
            dst.silkSpoolParts = src.silkSpoolParts;
            dst.silk = dst.silkMax;
            dst.silkRegenMax = src.silkRegenMax;
            dst.IsSilkSpoolBroken = false;

            if (!GodhomePlugin.InfiniteToolsAndCurrencyInGodhome.Value)
            {
                dst.geo = src.geo;
                dst.ShellShards = src.ShellShards;
            }

            // Movement & Silk Skills
            dst.hasDash = src.hasDash;
            dst.hasWalljump = src.hasWalljump;
            dst.hasDoubleJump = src.hasDoubleJump;
            dst.hasBrolly = src.hasBrolly;
            dst.hasSuperJump = src.hasSuperJump;
            dst.hasHarpoonDash = src.hasHarpoonDash;
            dst.hasNeedolin = src.hasNeedolin;
            dst.hasNeedolinMemoryPowerup = src.hasNeedolinMemoryPowerup;
            dst.hasChargeSlash = src.hasChargeSlash;
            dst.hasQuill = src.hasQuill;
            dst.hasJournal = src.hasJournal;
            dst.hasSilkSpecial = src.hasSilkSpecial;
            dst.silkSpecialLevel = src.silkSpecialLevel;
            dst.hasNeedleThrow = src.hasNeedleThrow;
            dst.hasThreadSphere = src.hasThreadSphere;
            dst.hasParry = src.hasParry;
            dst.hasSilkCharge = src.hasSilkCharge;
            dst.hasSilkBomb = src.hasSilkBomb;
            dst.hasSilkBossNeedle = src.hasSilkBossNeedle;
            dst.UnlockedExtraBlueSlot = src.UnlockedExtraBlueSlot;
            dst.UnlockedExtraYellowSlot = src.UnlockedExtraYellowSlot;
            dst.HasBoundCrestUpgrader = src.HasBoundCrestUpgrader;
            dst.upgradedSeafarerCrest = src.upgradedSeafarerCrest;
            dst.HasLocketLure = src.HasLocketLure;
            dst.HasSeenShellShards = src.HasSeenShellShards;
            dst.HasSeenSilkHearts = src.HasSeenSilkHearts;

            // Exact Crests, Tool Slots, and Tool Unlock Data (NEVER grants locked Plasmium Phial or Flea Brew!)
            dst.CurrentCrestID = string.IsNullOrEmpty(src.CurrentCrestID) ? "Hunter" : src.CurrentCrestID;
            dst.PreviousCrestID = src.PreviousCrestID;
            if (src.ToolEquips != null) dst.ToolEquips = src.ToolEquips;
            if (src.Tools != null) dst.Tools = src.Tools;
            if (src.ExtraToolEquips != null) dst.ExtraToolEquips = src.ExtraToolEquips;

            // Full Inventory Collections (Rosary Strings/Bracelets, Keys, Relics, Materium, Mementos, Liquids, Journal, Maps)
            if (src.Collectables != null) dst.Collectables = src.Collectables;
            if (src.Relics != null) dst.Relics = src.Relics;
            if (src.MateriumCollected != null) dst.MateriumCollected = src.MateriumCollected;
            if (src.MementosDeposited != null) dst.MementosDeposited = src.MementosDeposited;
            if (src.ReelbugsDeposited != null) dst.ReelbugsDeposited = src.ReelbugsDeposited;
            if (src.ToolLiquids != null) dst.ToolLiquids = src.ToolLiquids;
            if (src.ToolLiquidsOverride != null) dst.ToolLiquidsOverride = src.ToolLiquidsOverride;
            if (src.EnemyJournalKillData != null) dst.EnemyJournalKillData = src.EnemyJournalKillData;
            if (src.StoryEvents != null) dst.StoryEvents = src.StoryEvents;
            if (src.scenesMapped != null) dst.scenesMapped = src.scenesMapped;
            if (src.placedMarkers != null) dst.placedMarkers = src.placedMarkers;
            if (src.PlacedMarkersIsolatedSceneGroups != null) dst.PlacedMarkersIsolatedSceneGroups = src.PlacedMarkersIsolatedSceneGroups;

            // Copy all map, pin, key, and collected-item booleans cleanly
            foreach (var fi in typeof(PlayerData).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (fi.FieldType != typeof(bool)) continue;
                string fn = fi.Name;
                bool isInventoryBool =
                    (fn.StartsWith("Has", StringComparison.Ordinal) && fn.EndsWith("Map", StringComparison.Ordinal)) ||
                    fn.StartsWith("hasPin", StringComparison.Ordinal) ||
                    fn.IndexOf("Key", StringComparison.Ordinal) >= 0 ||
                    fn.StartsWith("Collected", StringComparison.Ordinal) ||
                    fn == "gotPickledRoachEgg";
                if (!isInventoryBool) continue;
                try { fi.SetValue(dst, fi.GetValue(src)); } catch { }
            }

            // Ensure Godhome Mode & HUD flags stay active
            dst.bossRushMode = true;
            dst.showHealthUI = true;
            dst.bindCutscenePlayed = true;
            dst.completedTutorial = true;
            dst.isFirstGame = false;
            dst.openingCreditsPlayed = true;
        }
    }
}
