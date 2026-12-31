using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace QuestShade
{
    // Log lines that help find out why a game runs slow or looks wrong, without anyone having to describe it:
    //  - "Health:" once a minute: fps, 1% low, worst frame, stutters, memory, battery and heat, eye size.
    //  - "Quality:" once per level: what the game and QuestShade are drawing at.
    //  - "Drawing:" by itself whenever something draws wrong: pink (broken or PC-only) materials, missing materials,
    //    the game's own graphics errors, and camera pictures that come out black, pink, broken (NaN) or stuck.
    // All of it is cheap: the level scan is spread over many frames, the picture check reads 32x18 pixels every few seconds.
    internal static class Diag
    {
        public static Func<Transform> Head, Avatar;
        public static Func<string> State; // QuestShade's own settings, for the quality line

        // ---------- once a minute ----------
        private static readonly float[] _times = new float[8192];
        private static int _n, _stutters; private static float _worst, _sum, _next = 60f, _hz = 72f;
        private static int _gcAt = -1;

        public static void Tick(float dt)
        {
            float now = Time.unscaledTime;
            if (now < 20f || dt <= 0f) return;
            if (_n < _times.Length) _times[_n++] = dt;
            _sum += dt; if (dt > _worst) _worst = dt;
            if (dt > 2.2f / _hz) _stutters++;
            Scan();
            Nearby(now);
            if (now < _next) return;
            _next = now + 60f;
            try { Report(); } catch (Exception e) { Mod.Log.Msg("Health: couldn't be measured (" + e.Message + ")"); }
            _n = _stutters = 0; _worst = _sum = 0f;
        }

        private static void Report()
        {
            try { float r = XRDevice.refreshRate; if (r > 30f) _hz = r; } catch { }
            if (_n < 10) return;
            var a = new float[_n]; Array.Copy(_times, a, _n); Array.Sort(a);
            float avg = _sum / _n, p99 = a[Mathf.Min(_n - 1, (int)(_n * 0.99f))];
            var sb = new StringBuilder($"Health: {1f / avg:0} fps (headset {_hz:0} Hz), 1% low {1f / p99:0}, worst {_worst * 1000f:0} ms, {_stutters} stutters in the last minute");
            int gc = GC.CollectionCount(0); if (_gcAt >= 0) sb.Append($", .NET GC ran {gc - _gcAt}x"); _gcAt = gc;
            Memory(sb);
            try { float b = SystemInfo.batteryLevel; if (b >= 0f) sb.Append($", battery {b * 100f:0}%"); } catch { }
            Heat(sb);
            Mod.Log.Msg(sb.ToString());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Memory(StringBuilder sb)
        {
            try
            {
                long used = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(), res = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
                if (used > 0) sb.Append($", memory {used >> 20} MB used / {res >> 20} MB reserved");
                long mono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong(); if (mono > 0) sb.Append($", script heap {mono >> 20} MB");
            }
            catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Heat(StringBuilder sb)
        {
            if (Application.platform != RuntimePlatform.Android) return;
            try
            {
                float t = Unity.XR.Oculus.Stats.AdaptivePerformance.BatteryTemp; if (t > 0f) sb.Append($", battery {t:0.0} C");
                float g = Unity.XR.Oculus.Stats.PerfMetrics.GPUUtilization; if (g > 0f) sb.Append($", graphics chip {(g <= 1f ? g * 100f : g):0}% busy");
                if (Unity.XR.Oculus.Stats.AdaptivePerformance.PowerSavingMode) sb.Append(", POWER SAVING (headset is hot or low)");
            }
            catch { }
        }

        // ---------- once per level ----------
        private static float _levelAt = -1f; private static string _level = "";
        public static void OnLevel(string scene)
        {
            _level = scene; _levelAt = Time.unscaledTime + 15f;
            _scan = null; _scanI = 0; _seenMats.Clear(); _seenRoots.Clear(); _logged = 0; _bad = 0; _avatarId = 0; _unityLogs = 0;
        }

        private static void Quality()
        {
            var sb = new StringBuilder("Quality: ").Append(_level);
            try { sb.Append($", eye picture {XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight} (scale {XRSettings.eyeTextureResolutionScale:0.00})"); } catch { }
            try
            {
                var urp = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
                if (urp != null) sb.Append($", render scale {urp.renderScale:0.00}, MSAA {urp.msaaSampleCount}x, HDR {(urp.supportsHDR ? "on" : "off")}, shadows {(urp.supportsMainLightShadows ? urp.mainLightShadowmapResolution + " px to " + urp.shadowDistance.ToString("0") + " m" : "off")}");
            }
            catch { }
            if (Plat.Quest) Foveation(sb);
            try { sb.Append($", {QualitySettings.names[QualitySettings.GetQualityLevel()]} quality, textures 1/{1 << QualitySettings.masterTextureLimit}"); } catch { }
            try { sb.Append($", {Light.GetLights(LightType.Point, 0).Length + Light.GetLights(LightType.Spot, 0).Length} real-time lamps"); } catch { }
            try { var s = State?.Invoke(); if (!string.IsNullOrEmpty(s)) sb.Append(". QuestShade: ").Append(s); } catch { }
            Mod.Log.Msg(sb.ToString());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Foveation(StringBuilder sb)
        {
            if (Application.platform != RuntimePlatform.Android) return;
            try { sb.Append($", foveation level {Unity.XR.Oculus.Utils.foveatedRenderingLevel}"); } catch { }
        }

        // ---------- things drawing wrong ----------
        // Every renderer of the level once (200 per frame), then whatever is near you (spawned props, avatars) every 10 seconds.
        private static Il2CppArrayBase<Renderer> _scan; private static int _scanI;
        private static readonly HashSet<string> _seenMats = new HashSet<string>();
        private static readonly HashSet<int> _seenRoots = new HashSet<int>();
        private static int _logged, _bad;

        private static void Scan()
        {
            if (_levelAt < 0f || Time.unscaledTime < _levelAt) return;
            try
            {
                if (_scan == null)
                {
                    Quality();
                    _scan = UnityEngine.Object.FindObjectsOfType<Renderer>(); _scanI = 0;
                    if (_scan == null || _scan.Length == 0) { _levelAt = -1f; return; }
                }
                int end = Mathf.Min(_scanI + 200, _scan.Length);
                for (; _scanI < end; _scanI++) { var r = _scan[_scanI]; if (r != null) Check(r, "level"); }
                if (_scanI >= _scan.Length)
                {
                    Mod.Log.Msg(_bad == 0 ? $"Drawing: checked {_scan.Length} things in {_level}, nothing draws wrong" : $"Drawing: {_bad} broken materials in {_level} ({_scan.Length} things checked)");
                    _scan = null; _levelAt = -1f;
                }
            }
            catch (Exception e) { _scan = null; _levelAt = -1f; Mod.Log.Msg("Drawing: level check stopped (" + e.Message + ")"); }
        }

        private static float _nearAt; private static int _avatarId;
        private static void Nearby(float now)
        {
            if (now < _nearAt || _scan != null) return;
            _nearAt = now + 10f;
            try
            {
                var av = Avatar?.Invoke();
                if (av != null && av.GetInstanceID() != _avatarId) { _avatarId = av.GetInstanceID(); CheckAll(av, "your avatar"); }
                var head = Head?.Invoke(); if (head == null) return;
                // Never the NonAlloc version: with an Il2Cpp buffer it aborts the whole game on Quest (1.7.54 to 1.7.56, and again here from 2.0.22 to 2.0.30).
                var hits = Physics.OverlapSphere(head.position, 5f, ~0, QueryTriggerInteraction.Ignore); int n = hits != null ? Mathf.Min(hits.Length, 64) : 0;
                for (int i = 0, roots = 0; i < n && roots < 16; i++)
                {
                    var rb = hits[i]?.attachedRigidbody; if (rb == null) continue;
                    var t = rb.transform; while (t.parent != null && t.parent.GetComponent<Rigidbody>() != null) t = t.parent;
                    if (!_seenRoots.Add(t.GetInstanceID())) continue;
                    roots++; CheckAll(t, "nearby");
                }
            }
            catch { }
        }

        private static void CheckAll(Transform t, string where)
        {
            var rs = t.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length && i < 200; i++) Check(rs[i], where);
        }

        private static void Check(Renderer r, string where)
        {
            if (r.GetIl2CppType().Name == "ParticleSystemRenderer") return; // particles often have none on purpose
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                string why = null, key;
                if (m == null) { if (!r.enabled || mats.Length > 1 && i > 0) continue; why = "has no material (pink or invisible)"; key = "none:" + r.name; }
                else
                {
                    var s = m.shader; key = m.name;
                    if (_seenMats.Contains(key)) continue;
                    if (s == null) why = "has no shader";
                    else
                    {
                        string sn = s.name;
                        if (sn == "Hidden/InternalErrorShader") why = "uses a broken shader (draws pink)";
                        else if (!s.isSupported) why = $"uses shader '{sn}' that this headset can't run (draws pink)";
                        else if (sn == "Standard" || sn.StartsWith("Legacy Shaders/") || sn == "Standard (Specular setup)") why = $"uses the old '{sn}' shader the game can't draw (pink)";
                    }
                }
                if (!_seenMats.Add(key) || why == null) continue;
                _bad++;
                if (_logged++ < 15) Mod.Log.Warning($"Drawing: '{Path(r.transform)}' ({where}) {why}{(m != null ? ", material '" + m.name + "'" : "")}");
                else if (_logged == 16) Mod.Log.Warning("Drawing: more broken materials, not listing the rest");
            }
        }

        private static string Path(Transform t)
        {
            string p = t.name;
            for (int i = 0; i < 2 && t.parent != null; i++) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }

        // The game's own graphics errors (shaders that failed, textures that couldn't be made...), copied into the log once each.
        private static readonly HashSet<string> _seenLogs = new HashSet<string>();
        private static int _unityLogs; private static bool _hooked, _inLog;
        private static readonly string[] Words = { "shader", "material", "texture", "render", "graphics", "gpu", "vulkan", "gles", "mesh", "out of memory", "swapchain" };
        public static void HookUnityLog()
        {
            if (_hooked) return; _hooked = true;
            try { Application.add_logMessageReceived(DelegateSupport.ConvertDelegate<Application.LogCallback>(new Action<string, string, LogType>(OnUnityLog))); }
            catch (Exception e) { Mod.Log.Msg("Drawing: can't watch the game's graphics errors (" + e.Message + ")"); }
        }

        private static void OnUnityLog(string msg, string stack, LogType type)
        {
            if (_inLog) return; // our own line could come back through here
            _inLog = true;
            try
            {
                if (type == LogType.Log || string.IsNullOrEmpty(msg) || _unityLogs >= 25 || msg.StartsWith("[QuestShade")) return;
                string low = msg.ToLowerInvariant(); bool hit = false;
                foreach (var w in Words) if (low.Contains(w)) { hit = true; break; }
                if (!hit) return;
                string key = msg.Length > 100 ? msg.Substring(0, 100) : msg;
                if (!_seenLogs.Add(key)) return;
                _unityLogs++;
                Mod.Log.Warning($"Drawing: game {type.ToString().ToLowerInvariant()}: {(msg.Length > 300 ? msg.Substring(0, 300) + "..." : msg)}");
            }
            catch { }
            finally { _inLog = false; }
        }

        // Camera pictures: black, pink, NaN or stuck while the camera moves. One tiny read every 5 seconds at most.
        private static RenderTexture _tiny; private static AsyncGPUReadbackRequest _req; private static bool _reading;
        private static float _picAt; private static string _picWhat; private static Vector3 _picPos; private static float _lastSum = -1f; private static int _same, _picWarned;
        public static void CheckPicture(RenderTexture rt, string what, Vector3 camPos)
        {
            float now = Time.unscaledTime;
            try
            {
                if (_reading) { if (_req.done) Read(camPos); return; }
                if (rt == null || now < _picAt || _picWarned >= 10) return;
                _picAt = now + 5f;
                _tiny ??= new RenderTexture(32, 18, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { name = "QuestShade_Check", hideFlags = HideFlags.HideAndDontSave };
                Graphics.Blit(rt, _tiny);
                _req = AsyncGPUReadback.Request(_tiny, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
                _reading = true; _picWhat = what;
            }
            catch (Exception e) { _picWarned = 99; _reading = false; Mod.Log.Msg("Drawing: can't check camera pictures (" + e.Message + ")"); }
        }

        private static unsafe void Read(Vector3 camPos)
        {
            _reading = false;
            if (_req.hasError) return;
            var p = (float*)_req.GetDataRaw(0); int n = 32 * 18;
            int nan = 0, pink = 0, dark = 0; float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                float r = p[i * 4], g = p[i * 4 + 1], b = p[i * 4 + 2];
                if (float.IsNaN(r + g + b) || float.IsInfinity(r + g + b)) { nan++; continue; }
                if (r > 0.8f && b > 0.8f && g < 0.15f) pink++;
                if (r + g + b < 0.01f) dark++;
                sum += r * 0.3f + g * 0.6f + b * 0.1f + i * 1e-4f * (r + b);
            }
            string bad = nan > 0 ? $"{nan * 100 / n}% broken pixels (NaN)" : pink > n / 20 ? $"{pink * 100 / n}% pink (a broken material)" : dark == n ? "all black" : null;
            bool moved = (camPos - _picPos).sqrMagnitude > 0.04f; _picPos = camPos;
            if (bad == null && moved && _lastSum >= 0f && Mathf.Abs(sum - _lastSum) < 1e-5f) { if (++_same >= 2) bad = "stuck (the camera moved but the picture didn't change)"; } else _same = 0;
            _lastSum = sum;
            if (bad != null) { _picWarned++; _same = 0; Mod.Log.Warning($"Drawing: the {_picWhat} picture is {bad}"); }
        }
    }
}
