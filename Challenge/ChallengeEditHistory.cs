// SPDX-License-Identifier: MPL-2.0
using System.Collections.Generic;

namespace SilkSongGodHome.Challenge
{
    // One snapshot per committed action, never per mouse movement.
    internal sealed class ChallengeEditHistory
    {
        private const int Limit = 64;
        private readonly List<(CustomChallengeRoomData Room, int Wave)> _undo = new List<(CustomChallengeRoomData, int)>();
        private readonly List<(CustomChallengeRoomData Room, int Wave)> _redo = new List<(CustomChallengeRoomData, int)>();
        private string _group;
        public int Wave { get; private set; }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            _group = null;
        }

        public void EndGroup() => _group = null;

        public void Record(CustomChallengeRoomData room, int wave, string group = null)
        {
            if (!string.IsNullOrEmpty(group) && _group == group) return;
            _group = group;
            if (_undo.Count >= Limit) _undo.RemoveAt(0);
            _undo.Add((room.Clone(), wave));
            _redo.Clear();
        }

        public CustomChallengeRoomData Step(CustomChallengeRoomData room, int wave, bool redo)
        {
            _group = null;
            var source = redo ? _redo : _undo;
            var target = redo ? _undo : _redo;
            if (source.Count == 0) return null;
            var state = source[source.Count - 1];
            source.RemoveAt(source.Count - 1);
            target.Add((room.Clone(), wave));
            Wave = state.Wave;
            return state.Room;
        }
    }
}
