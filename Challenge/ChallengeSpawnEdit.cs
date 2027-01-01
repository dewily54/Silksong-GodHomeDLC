// SPDX-License-Identifier: MPL-2.0
namespace SilkSongGodHome.Challenge
{
    // A cancelled edit must leave the original wave and its ordering untouched.
    internal sealed class ChallengeSpawnEdit
    {
        private readonly ChallengeWaveData _wave;
        private readonly ChallengeEnemySpawn _original;
        public int Index { get; }
        public ChallengeEnemySpawn Spawn { get; }

        public ChallengeSpawnEdit(ChallengeWaveData wave, int index)
        {
            _wave = wave;
            Index = index;
            _original = wave.Spawns[index];
            Spawn = _original.Clone();
        }

        public void ReplaceCreature(string journalId, string displayName, string donor, string source)
        {
            Spawn.JournalId = journalId;
            Spawn.DisplayName = displayName;
            Spawn.DonorScene = donor;
            Spawn.SourceObjectName = source;
        }

        public bool Apply()
        {
            if (Index >= _wave.Spawns.Count || !ReferenceEquals(_wave.Spawns[Index], _original))
                return false;
            _wave.Spawns[Index] = Spawn.Clone();
            return true;
        }
    }
}
