#nullable disable
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Timeline.Serialization;
using Timeline.WorldRecording;
using Timeline.WorldRecording.Recorders;

namespace TimelineGore
{
    // Remembers how every actor fell, and puts it into the save file next to the actor.
    internal static class Falls
    {
        private const string Key = "gorefall"; private const int Piece = 240; // Timeline's texts can't be longer than 255
        private sealed class Slot { public FallTape Tape; public bool Changed; }
        private static readonly ConditionalWeakTable<ObjectRecorder, Slot> _slots = new ConditionalWeakTable<ObjectRecorder, Slot>();

        private static Slot Of(ObjectRecorder rec)
        {
            if (_slots.TryGetValue(rec, out var slot)) return slot;
            slot = new Slot(); _slots.Add(rec, slot);
            Mod.Try("reading a saved fall", () => slot.Tape = Load(rec));
            return slot;
        }

        public static FallTape Get(ObjectRecorder rec) => Of(rec).Tape;
        public static void Set(ObjectRecorder rec, FallTape tape) { var s = Of(rec); s.Tape = tape; s.Changed = true; }
        public static void Touch(ObjectRecorder rec) => Of(rec).Changed = true;

        public static void ForgetAll()
        {
            var player = WorldPlayer.Instance;
            if (player == null) return;
            foreach (var r in player.playbackRecorders) if (r is RigmanagerRecorder) Set(r, null);
        }

        private static int Pieces(ObjectRecorder rec) => rec.TryGetMetadata(Key, out var n) && int.TryParse(n, out int count) ? count : 0;

        private static FallTape Load(ObjectRecorder rec)
        {
            int n = Pieces(rec);
            if (n <= 0) return null;
            var all = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++) { if (!rec.TryGetMetadata(Key + i, out var piece)) return null; all.Append(piece); }
            return FallTape.Parse(all.ToString());
        }

        public static void Save()
        {
            var player = WorldPlayer.Instance;
            if (player == null) return;
            int saved = 0;
            foreach (var r in player.playbackRecorders)
            {
                if (!_slots.TryGetValue(r, out var slot) || !slot.Changed) continue;
                string text = slot.Tape != null && slot.Tape.Count > 0 ? slot.Tape.Write() : "";
                int before = Pieces(r), n = (text.Length + Piece - 1) / Piece;
                for (int i = 0; i < n; i++) r.SetMetadata(Key + i, text.Substring(i * Piece, Math.Min(Piece, text.Length - i * Piece)));
                for (int i = n; i < before; i++) r.SetMetadata(Key + i, "");
                if (n > 0 || before > 0) r.SetMetadata(Key, n.ToString());
                slot.Changed = false;
                if (n > 0) saved++;
            }
            if (saved > 0) Mod.Log.Msg($"Saved how {saved} actors fell");
        }
    }

    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveToFile))]
    internal static class SavePatch
    {
        private static void Prefix() => Mod.Try("saving the falls", Falls.Save);
    }
}
