using System;
using System.Linq;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(QuestShadeExtras.Mod), "QS Extras", QuestShadeExtras.BuildInfo.Version, "MonkeOnYT")]
[assembly: MelonGame("Stress Level Zero", "BONELAB")]
[assembly: MelonPlatformDomain(MelonPlatformDomainAttribute.CompatibleDomains.IL2CPP)]
[assembly: MelonOptionalDependencies("BoneLib")]

namespace QuestShadeExtras
{
    // Everything fun that isn't about pictures or the camera, so QuestShade's own menu stays small.
    public sealed class Mod : MelonMod
    {
        internal static MelonLogger.Instance Log;
        private readonly Config _cfg = new Config();
        private bool _loaded, _on, _boneLib;
        private Camera _cam; private IntPtr _levelCam; private bool _inLevel; private float _nextCam, _since = -1f, _nextLook, _nextMark;

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance;
            if (Application.platform != RuntimePlatform.Android) { Log.Warning("QS Extras is Quest only, it does nothing on PC"); return; }
            try { _cfg.Load(); _loaded = true; }
            catch (Exception e) { Log.Error("QS Extras is off, its settings can't be read: " + e); }
        }

        // Every mod is up now.
        public override void OnLateInitializeMelon()
        {
            if (!_loaded) return;
            try
            {
                _boneLib = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "BoneLib");
                Link.Find();
                if (Link.Banned) { Log.Msg("QS Extras is off: banned from QuestShade"); return; }
                if (Link.State == Link.With.TooOld)
                {
                    // That QuestShade still has all of this built in. Two of everything would fight over the same blood.
                    Log.Warning("This QuestShade is older than 2.1.0 and still has everything built in. QS Extras is off until QuestShade is updated");
                    if (_boneLib) ExtrasMenu.OnlySay("Update QuestShade first (2.1.0 or newer)");
                    return;
                }
                if (_boneLib) try { ExtrasMenu.Build(_cfg, Changed); } catch (Exception e) { Log.Warning("Menu: " + e); }
                Link.PerfPicked(); // whatever was picked before we came doesn't count
                Link.Send(_cfg);
                _on = true;
                Log.Msg($"Ready, {(Link.State == Link.With.Nothing ? "without QuestShade: clouds, wet floors, hurt and slow-mo effects are missing" : "together with QuestShade")}");
            }
            catch (Exception e) { Log.Error("QS Extras is off: " + e); }
        }

        private void Changed() { _cfg.Save(); Link.Send(_cfg); }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (!_on) return;
            void Try(Action a) { try { a(); } catch (Exception e) { Log.Warning("New level: " + e.Message); } }
            Try(NullGlow.OnLevel); Try(Blood.OnLevel); Try(SelfHide.OnLevel); Try(FlashBeams.Reset); Try(SlowMo.OnLevel);
            _nextCam = 0f; _since = -1f;
        }

        public override void OnUpdate()
        {
            if (!_on) return;
            float now = Time.unscaledTime;
            if (now >= _nextCam) { _nextCam = now + 1f; FindCamera(now); }
            if (now >= _nextLook)
            {
                _nextLook = now + 1f;
                if (Link.BannedNow) { StopAll(); return; }
                var max = Link.PerfPicked();
                if (max != null) { _cfg.NullbodyGlow = _cfg.FlashlightBeams = !max.Value; if (max.Value) _cfg.Wet = _cfg.Clouds = 0f; Changed(); }
            }
            // The first seconds of a level belong to the game.
            bool calm = _cam != null && _since >= 0f && now - _since > 5f;
            for (int i = 0; i < _fails.Length; i++)
            {
                if (_fails[i] >= 3) continue;
                try { Part(i, now, calm); }
                catch (Exception e) { _fails[i]++; Log.Error($"{Names[i]} failed{(_fails[i] >= 3 ? ", off until you restart" : "")}: {e}"); }
            }
        }

        // Each on its own: one that breaks gets switched off instead of taking the others with it.
        private static readonly string[] Names = { "Nullbodies", "Blood", "Hide your own body", "Flashlight beams", "Slow-mo", "Menu" };
        private readonly int[] _fails = new int[6];
        private void Part(int i, float now, bool calm)
        {
            switch (i)
            {
                case 0: if (calm) NullGlow.Tick(_cfg, _cam.transform.position, true); break;
                case 1: if (calm) { if (_cfg.BloodOn) Link.OwnHook(() => _cam); Blood.Tick(_cfg, true); } break;
                case 2: if (_boneLib) { if (_cfg.HideSelf) Link.OwnHook(() => _cam); SelfHide.Tick(_cfg.HideSelf); } break;
                case 3: if (_boneLib) FlashBeams.Frame(_cfg.FlashlightBeams, now); break;
                case 4: SlowMo.Tick(Time.unscaledDeltaTime); break;
                case 5: if (_boneLib && now >= _nextMark) { _nextMark = now + 0.25f; ExtrasMenu.Mark(SlowMo.Level); } break;
            }
        }

        private void FindCamera(float now)
        {
            var c = Camera.main;
            if (c == null) { _cam = null; _since = -1f; return; }
            if (_cam == null || c.Pointer != _levelCam) { _levelCam = c.Pointer; _inLevel = c.name != "Main Camera"; _since = -1f; } // that one is the loading room's
            _cam = c;
            if (_inLevel) { if (_since < 0f) _since = now; } else _since = -1f;
        }

        // Before a camera draws. True = the headset.
        internal static void BeginCamera(bool headset)
        {
            try { SelfHide.BeginCamera(headset); } catch { }
            try { Blood.BeginCamera(headset); } catch { }
        }

        // Banned while playing.
        private void StopAll()
        {
            _on = false; Log.Msg("QS Extras is off now: banned from QuestShade");
            void Try(Action a) { try { a(); } catch { } }
            Try(() => NullGlow.Tick(_cfg, Vector3.zero, false)); Try(() => Blood.Tick(_cfg, false)); Try(() => SelfHide.Tick(false)); Try(FlashBeams.Reset); Try(() => { if (SlowMo.Level != 0) SlowMo.Set(0); });
            Try(() => Link.Send(new Config { HeadsetHurt = false, FlashlightBoost = 0f, SlowFx = false, SlowMoZoom = false }));
        }
    }
}
