using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime;
using QuestShade;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShadeExtras
{
    // The way to QuestShade (src/ExtrasLink.cs there), found by name while the game runs: Extras works without QuestShade.dll, only the parts
    // that QuestShade draws are missing then.
    internal static class Link
    {
        public enum With { Nothing, TooOld, QuestShade }
        public static With State { get; private set; }

        private static Type _t;
        private static Func<int> _head, _lens; private static Func<bool> _known;
        private static Action<string, float> _set; private static Action<string, string, float> _say;
        private static readonly List<Transform> _none = new List<Transform>();
        private static bool _draws; // QuestShade tells us before a camera draws

        public static List<Transform> Npcs { get; private set; } = _none;
        public static bool NpcsKnown => _known != null && Ask(_known, false);
        public static int HeadsetLayer => _head != null ? Ask(_head, -1) : -1;   // a layer the in-game camera doesn't see, -1 = none
        public static int LensLayer => _lens != null ? Ask(_lens, -1) : -1;      // a layer only the in-game camera sees
        private static T Ask<T>(Func<T> f, T no) { try { return f(); } catch { return no; } }

        private static T Get<T>(string name, T no)
        {
            try
            {
                object v = _t?.GetField(name)?.GetValue(null) ?? _t?.GetProperty(name)?.GetValue(null);
                return v is T t ? t : no;
            }
            catch { return no; }
        }
        private static void Put(string name, object v) { try { _t?.GetField(name)?.SetValue(null, v); } catch (Exception e) { Mod.Log.Warning($"Telling QuestShade '{name}': {e.Message}"); } }

        // After every mod had its start, so QuestShade is ready whatever the order was.
        public static void Find()
        {
            var a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "QuestShade");
            if (a == null) { State = With.Nothing; return; }
            _t = a.GetType("QuestShade.ExtrasLink");
            if (_t == null) { State = With.TooOld; return; }
            State = With.QuestShade;
            _head = Get<Func<int>>("HeadsetLayer", null); _lens = Get<Func<int>>("LensLayer", null); _known = Get<Func<bool>>("NpcsKnown", null);
            Npcs = Get("Npcs", _none); _say = Get<Action<string, string, float>>("Say", null);
            try { _set = (Action<string, float>)_t.GetMethod("Set")?.CreateDelegate(typeof(Action<string, float>)); } catch (Exception e) { Mod.Log.Warning("QuestShade's settings: " + e.Message); }
            _draws = Get("Ready", false);
            if (_draws) Put("BeginCamera", (Action<bool>)Mod.BeginCamera);
            Put("Here", true);
        }

        public static void Menu(object root) => Put("MenuRoot", root);
        public static bool Banned => State == With.QuestShade ? Get("Banned", false) : State == With.Nothing && OnList();
        public static bool BannedNow => State == With.QuestShade && Get("Banned", false);
        public static bool Ready => _draws;

        // Somebody picked a performance mode in QuestShade: null = nothing new, true = Max FPS.
        private static int _picks;
        public static bool? PerfPicked()
        {
            int n = Get("PerfPicks", 0); if (n == _picks) return null;
            _picks = n; return Get("PerfMax", false);
        }

        // Without QuestShade its last known ban still counts, until it runs out.
        private static bool OnList()
        {
            try
            {
                var f = Path.Combine(Config.Root, "names.txt"); if (!File.Exists(f)) return false;
                var b = BanList.Load(File.ReadAllText(f), new List<BanList.Used>());
                return b != null && b.What == 2 && !BanList.Over(b, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            }
            catch { return false; }
        }

        // What QuestShade draws for us.
        public static void Send(Config c)
        {
            if (_set == null) return;
            void S(string n, float v) { try { _set(n, v); } catch (Exception e) { Mod.Log.Warning(n + ": " + e.Message); } }
            S("Wet", c.Wet); S("Clouds", c.Clouds); S("CloudSpeed", c.CloudSpeed); S("HeadsetHurt", c.HeadsetHurt ? 1f : 0f); S("FlashlightBoost", c.FlashlightBoost);
            S("SlowMoZoom", c.SlowMoZoom ? 1f : 0f); S("SlowFx", c.SlowFx ? 1f : 0f); S("SlowFxFringe", c.SlowFxFringe); S("SlowFxSaturation", c.SlowFxSaturation);
            S("SlowFxGrain", c.SlowFxGrain); S("SlowFxVignette", c.SlowFxVignette);
        }

        public static bool Say(string text, float seconds)
        {
            if (_say == null) return false;
            try { _say("QS Extras", text, seconds); return true; } catch { return false; }
        }

        // Without QuestShade we have to listen for cameras ourselves.
        private static bool _hooked;
        public static void OwnHook(Func<Camera> head)
        {
            if (_hooked || _draws) return;
            _hooked = true;
            RenderPipelineManager.add_beginCameraRendering(DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
                new Action<ScriptableRenderContext, Camera>((ctx, cam) => { try { var h = head(); Mod.BeginCamera(cam != null && h != null && cam.Pointer == h.Pointer); } catch { } })));
        }
    }
}
