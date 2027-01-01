// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;

namespace SilkSongGodHome.Challenge
{
    // Only the roots placed in the editor own slots. Neither a summon nor a second
    // death callback for the same root can consume another enemy's slot.
    internal sealed class ChallengeWaveProgress
    {
        private readonly HashSet<int> _remaining = new HashSet<int>();
        private readonly HashSet<int> _reserves = new HashSet<int>();
        private int _releaseAt;

        public int Index { get; private set; } = -1;
        public bool Active { get; private set; }
        public int Pending => _reserves.Count;
        public int Remaining => _remaining.Count + Pending;

        public bool TryBegin(int index, IEnumerable<int> rootIds) => TryBegin(index, rootIds, null);

        public bool TryBegin(int index, IEnumerable<int> opening, IEnumerable<int> reserves)
        {
            if (Active || index != Index + 1) return false;
            _remaining.UnionWith(opening);
            if (reserves != null) _reserves.UnionWith(reserves);
            if (Remaining == 0) return false;
            // Three starters require two kills. If every starter was unavailable,
            // promote the reserves immediately so there is always a playable wave.
            _releaseAt = _remaining.Count / 2;
            if (_remaining.Count == 0) ReleaseReserves();
            Index = index;
            Active = true;
            return true;
        }

        public void ConfirmDeath(int rootId) => _remaining.Remove(rootId);

        public bool TryReleaseReinforcements()
        {
            if (!Active || Pending == 0 || _remaining.Count > _releaseAt) return false;
            ReleaseReserves();
            return true;
        }

        private void ReleaseReserves()
        {
            _remaining.UnionWith(_reserves);
            _reserves.Clear();
        }

        public bool TryEnd()
        {
            if (!Active || Remaining != 0) return false;
            Active = false;
            return true;
        }
    }
}
