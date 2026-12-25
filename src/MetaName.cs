using System;
using System.IO;
using System.Runtime.CompilerServices;
using Il2CppOculus.Platform;

namespace QuestShade
{
    // The player's Meta username, asked for the way BONELAB's own leaderboards do, for the bans (Bans.cs). Asked once per start and only after the
    // game itself has signed in to Meta. It's never written to the log, because logs get shared.
    internal static class MetaName
    {
        private const float First = 12f, Again = 5f, GiveUp = 180f, Answer = 60f;
        public static string Name { get; private set; } // null = not known
        private static float _next = First, _asked;
        private static bool _waiting, _done;
        private static object _keepRequest, _keepCall; // the game calls back later, so these have to stay alive
        private static string Version => typeof(Mod).Assembly.GetName().Version.ToString();
        private static string Mark => Path.Combine(Config.Root, "meta.txt");

        public static void Tick(float now)
        {
            if (_done || now < _next) return;
            _next = now + Again;
            try
            {
                if (_waiting) { if (now > _asked + Answer) Done("no answer"); return; }
                if (!Ready()) { if (now > GiveUp) Done("the game isn't signed in to Meta"); return; }
                // Left behind twice by this version = the game ended right while asking, so never again.
                int left = 0; var was = File.Exists(Mark) ? File.ReadAllText(Mark).Split(' ') : null;
                if (was != null && was.Length == 2 && was[0] == Version) int.TryParse(was[1], out left);
                if (left >= 2) { _done = true; Mod.Log.Msg("Meta name: not asked, the game ended while asking before"); return; }
                File.WriteAllText(Mark, Version + " " + (left + 1));
                _waiting = true; _asked = now;
                Ask();
            }
            catch (Exception e) { Done(e.GetType().Name + ", " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Ready() => Core.IsInitialized();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Ask()
        {
            var asked = Users.GetLoggedInUser();
            if (asked == null || asked.RequestID == 0) { Done("the game couldn't ask"); return; }
            // The plain kind of request, as the game's own start-up check uses it: no generic callback needed.
            var request = new Request(asked.RequestID); Message.Callback call = new Action<Message>(Got);
            _keepRequest = request; _keepCall = call;
            request.OnComplete(call);
        }

        private static void Got(Message m)
        {
            try
            {
                if (_done) return;
                if (m == null || m.IsError) { Done("Meta said no: " + BanList.One(m?.GetError()?.Message)); return; }
                var name = BanList.One(m.GetUser()?.OculusID);
                if (BanList.Key(name) == null) { Done("Meta didn't give one"); return; }
                Name = name; Done(null);
            }
            catch (Exception e) { Done(e.GetType().Name + ", " + e.Message); }
        }

        private static void Done(string problem)
        {
            if (_done) return;
            _done = true; _waiting = false;
            Mod.Log.Msg(problem == null ? "Meta name: known" : "Meta name: not known (" + problem + ")");
            try { File.Delete(Mark); } catch { }
        }
    }
}
