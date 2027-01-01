using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using UnityEngine;
using UnityEngine.Experimental.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace QuestShade
{
    // BONELAB draws straight into the headset's own eye picture, and there a Quest saves a lot of work by itself: the edges of that picture, which
    // the lenses blur anyway, are drawn with far fewer pixels. QuestShade needs the finished picture once more for its colours and shadows, so with
    // it on the level is drawn into a picture in between first. That saving belongs to the headset's own picture, so it was gone for the whole
    // level: every pixel at the edge was worked out in full, and the last step (which does have the saving) threw most of that away again.
    // The heavier the level, the more it cost.
    // Since 2.2.0 the headset's picture comes along as a second one while the level is drawn. Nothing in it is kept, it gets its colours at the very
    // end like always, but with it there the saving counts for the whole level. The same change saves trips to memory, each as big as both eyes:
    // the depth picture isn't copied any more, and the last step doesn't read back what was in the headset's picture before (it draws over all of it).
    // How: the engine's drawing steps are virtual methods, looked up in a table for every call. Two entries of that table are pointed here, the same
    // way as in WideFov.cs; no game code is patched. It only stays on after the finished picture was compared, on this very headset, with one drawn
    // the old way. If anything doesn't fit, the old way is used, which looks the same and only costs more.
    internal static unsafe class HeadPass
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Exec(IntPtr step, IntPtr context, IntPtr data, IntPtr method);

        private static Exec _objMine, _objGame, _endMine, _endGame; // keep all four alive
        private static RenderObjectsPass _first, _bind; private static IntPtr _firstAt, _bindAt;
        private static CommandBuffer _depthCb;
        private static bool _attached, _dead;

        // ---- this frame
        private static bool _now, _depth, _go, _bound; private static Material _mat; private static IntPtr _matAt, _head, _renderer; private static Camera _cam;

        // ---- where things are
        private static int _oCam, _oXr, _oRenderer, _oDesc, _oRect, _oCamera;  // in the frame's data
        private static int _oEye, _oEyeDesc, _oEyeTex, _oCopy;                  // in the headset's part of it
        private static int _oColor, _oDepth, _oFirstC, _oFirstD, _oQueue;       // in the renderer
        private static int _oStoreC, _oStoreD, _oOwn, _oEvent, _oBlit;          // in a step

        private static readonly int SourceId = Shader.PropertyToID("_SourceTex"), ScaleId = Shader.PropertyToID("_ScaleBias"), DepthId = Shader.PropertyToID("_CameraDepthTexture");
        private const int ByName = -4; // BuiltinRenderTextureType.PropertyName
        private static Vector4 _flip = new Vector4(1f, -1f, 0f, 1f); private static Matrix4x4 _one;

        public static bool On => _at == Stage.On && !_dead;

        // 2.2.0 took a Quest 3S down here (see List), 2.2.1 had this off, and since 2.2.2 it's on again after a run on that same headset.
        // For testing: with a file "headset-picture.on" next to the settings every step is written to headset-picture-steps.txt before it is taken,
        // so after a crash the last line says where it ended.
        private static readonly bool Steps = Asked();
        private static bool Asked() { try { return File.Exists(Path.Combine(Config.Root, "headset-picture.on")); } catch { return false; } }
        private static int _said;
        private static void Say(string what)
        {
            if (!Steps || _said >= 400) return;
            _said++; try { File.AppendAllText(Path.Combine(Config.Root, "headset-picture-steps.txt"), Time.frameCount + " " + what + "\n"); } catch { }
        }

        // Once per frame, right before the headset's camera draws. True: this frame goes the new way and needs no copy of the depth picture.
        public static bool Begin(UniversalRenderer r, Camera cam, Material mat, bool depth)
        {
            _now = _go = _bound = false;
            if (r == null || cam == null || mat == null) return false;
            _cam = cam; _head = cam.Pointer; _mat = mat; _matAt = mat.Pointer; _depth = depth; // before anything else: the glow needs these in the old way too
            if (_dead) return false;
            try
            {
                if (!_attached) { _attached = true; Layout(); Attach(); }
                if (_renderer != r.Pointer) { _renderer = r.Pointer; _shoot = false; if (_at != Stage.On) Again(0f); Known(r); if (_dead) return false; }
                _now = Next();
                if (_now) { r.EnqueuePass(_first); r.EnqueuePass(_bind); }
            }
            catch (Exception e) { Fail(e.Message); _now = false; }
            return _now;
        }

        private static void Fail(string why)
        {
            if (_dead) return;
            _dead = true; Done();
            Mod.Log.Warning("Headset picture: the lighter way isn't possible here, using the normal one (" + why + ")");
        }

        // ---- the two steps of its own

        private static void OnObjects(IntPtr step, IntPtr context, IntPtr data, IntPtr method)
        {
            if (step == _firstAt) { try { First((byte*)data); } catch (Exception e) { _go = false; Fail(e.Message); } return; }
            if (step == _bindAt) { try { Bind(context, (byte*)data); } catch (Exception e) { Fail(e.Message); } return; }
            _objGame(step, context, data, method);
        }

        // Is everything like it should be? Two eyes in one picture, no smoothing by the engine, and both pictures the same size.
        private static string _why = "it never drew";
        private static bool Fits(byte* data)
        {
            byte* cam = data + _oCam;
            if (*(IntPtr*)(cam + _oCamera) != _head) { _why = "another camera"; return false; }
            byte* xr = *(byte**)(cam + _oXr), r = *(byte**)(cam + _oRenderer);
            if (xr == null || r == null || (IntPtr)r != _renderer) { _why = "no headset"; return false; }
            int* a = (int*)(cam + _oDesc), b = (int*)(xr + _oEyeDesc); // width, height, smoothing, eyes
            if (!_made) _like = *(RenderTextureDescriptor*)a;
            if (xr[_oEyeTex] != 0 || b[3] != 2) { _why = "the eyes are drawn one by one"; return false; }
            if (a[2] > 1 || b[2] > 1) { _why = "smoothing " + a[2] + "x"; return false; }
            if (a[0] != b[0] || a[1] != b[1] || a[3] != b[3] || a[0] < 400) { _why = $"sizes {a[0]}x{a[1]} and {b[0]}x{b[1]}"; return false; }
            var c = (RenderTargetIdentifier*)(r + _oColor); var d = (RenderTargetIdentifier*)(r + _oDepth);
            if ((int)c->m_Type != ByName || (int)d->m_Type != ByName || c->m_NameID == d->m_NameID) { _why = "no picture in between"; return false; }
            return true;
        }

        // Before anything is drawn: the engine would empty both pictures when it first uses them. That happens in Bind, together with the rest.
        private static void First(byte* data)
        {
            _go = Fits(data);
            if (!_go) return;
            byte* r = *(byte**)(data + _oCam + _oRenderer);
            r[_oFirstC] = 0; r[_oFirstD] = 0;
        }

        // The engine has just picked its pictures and set both eyes up. Same pictures again, with the headset's own one next to them.
        private static void Bind(IntPtr context, byte* data)
        {
            if (!_go) return;
            _go = false; Say("bind");
            byte* cam = data + _oCam, xr = *(byte**)(cam + _oXr), r = *(byte**)(cam + _oRenderer);
            // The engine asks for the same pictures again before every step, and leaves them alone as long as nothing about them changes.
            bool keep = _depth || xr[_oCopy] != 0;
            IntPtr list = *(IntPtr*)(r + _oQueue);
            if (list != IntPtr.Zero)
            {
                IntPtr items = *(IntPtr*)(list + 16); int n = *(int*)(list + 24);
                for (int i = 0; items != IntPtr.Zero && i < n; i++)
                {
                    byte* p = *(byte**)(items + 32 + i * 8); if (p == null) continue;
                    int at = *(int*)(p + _oEvent); if (at < BindEvent) continue;
                    if (at < 1000 && !IsKnown((IntPtr)p)) keep = true; // someone else's step: it may want the depth picture back after its own work
                    if (p[_oOwn] != 0) continue;
                    IntPtr s = *(IntPtr*)(p + _oStoreC); if (s != IntPtr.Zero) *(int*)(s + 32) = 0;
                    *(int*)(p + _oStoreD) = 0;
                }
            }
            ref var rec = ref Scene((RenderTargetIdentifier*)(r + _oColor), (RenderTargetIdentifier*)(r + _oDepth), (RenderTargetIdentifier*)(xr + _oEye), keep, Lens(xr));
            var ctx = *(ScriptableRenderContext*)&context;
            Say("bind: run"); ctx.ExecuteCommandBuffer(rec.Cb); Say("bind: done");
            _bound = true;
        }

        // The corners the lens never shows. The headset hands their shape to the engine, but the engine only draws it where a triangle can pick its eye
        // by itself, which the Quest can't. Covered up first, nothing of the level gets worked out there.
        public static bool LensOn = true;
        private static int _oMask = -1, _oMaskMat = -1, _lensPass; private static Mesh _lens; private static Material _lensMat; private static IntPtr _lensAt = (IntPtr)1; private static bool _lensDead;
        private static IntPtr Lens(byte* xr)
        {
            if (_lensDead || !LensOn) return IntPtr.Zero;
            try
            {
                if (_oMask < 0) { _oMask = Off(typeof(XRPass), "occlusionMeshCombined"); _oMaskMat = Off(typeof(XRPass), "occlusionMeshMaterial"); if (_oMask < 16) { _lensDead = true; return IntPtr.Zero; } }
                IntPtr at = *(IntPtr*)(xr + _oMask);
                if (at == _lensAt) return _lens != null ? at : IntPtr.Zero;
                _lensAt = at; _lens = null;
                if (at == IntPtr.Zero) { Mod.Log.Msg("Lens corners: the headset gave no shape" + (_oMaskMat >= 16 && *(IntPtr*)(xr + _oMaskMat) == IntPtr.Zero ? " (the game has no shader for it)" : "")); return IntPtr.Zero; }
                if (_lensMat == null)
                {
                    if (ShaderPack.HeadGlow == null) { _lensDead = true; return IntPtr.Zero; }
                    _lensMat = new Material(ShaderPack.HeadGlow) { name = "QuestShade_LensMask", hideFlags = HideFlags.HideAndDontSave };
                    ShaderPack.SetStereo(_lensMat, true); _lensPass = _lensMat.FindPass("LensMask");
                    if (_lensPass < 0) { _lensDead = true; return IntPtr.Zero; }
                }
                var m = new Mesh(at); int n = m.vertexCount; var b = m.bounds;
                Mod.Log.Msg($"Lens corners: {n} points, {b.min.x:0.00},{b.min.y:0.00} to {b.max.x:0.00},{b.max.y:0.00}");
                if (n < 3) return IntPtr.Zero;
                _lens = m; return at;
            }
            catch (Exception e) { _lensDead = true; Mod.Log.Warning("Lens corners: not skipped (" + e.Message + ")"); return IntPtr.Zero; }
        }

        private static Color _back; private static int _backAt = -1000;

        // The headset swaps between a few pictures, so there is one list per picture. They are only written again when something about them changes.
        private struct Rec
        {
            public CommandBuffer Cb, End; public Pic Color, Depth, Eye; public bool Keep; public Color Back;
            public IntPtr Mask; public bool EndDepth, EndGamma; public int EndWay; public IntPtr EndMat; public Rect EndRect;
        }
        private struct Pic { public long A, B, C, D, E; public bool Is(Pic o) => A == o.A && B == o.B && C == o.C && D == o.D && E == o.E; }
        private static readonly Rec[] _recs = new Rec[4]; private static int _recNext, _recNow;
        // The three lists for the engine, made and filled by hand. The mod loader's own wrapper (Il2CppStructArray) took the game down on a Quest 3S
        // right here: asked for the length of a list it had just made, it handed on a bad address. The two with load and store actions are plain
        // numbers, which is what the engine reads anyway. Pinned and never let go, so their addresses stay good.
        private static IntPtr _pics, _load, _store;
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, RenderTargetIdentifier*, IntPtr, IntPtr, int, int, int, int, int, void> _target =
            (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, RenderTargetIdentifier*, IntPtr, IntPtr, int, int, int, int, int, void>)Call("UnityEngine.Rendering.CommandBuffer::SetRenderTargetMultiSubtarget_Injected");
        private static IntPtr Call(string name) { try { return IL2CPP.il2cpp_resolve_icall(name); } catch { return IntPtr.Zero; } }
        private static IntPtr List(IntPtr cls, int size, string what)
        {
            if (cls == IntPtr.Zero) throw new Exception("no " + what);
            int each = (int)IL2CPP.il2cpp_class_array_element_size(cls); Say("list of " + what + ": class " + cls.ToString("x") + ", " + each + " bytes each");
            if (each != size) throw new Exception(what + " are " + each + " bytes");
            IntPtr l = IL2CPP.il2cpp_array_new(cls, 2); Say("list at " + l.ToString("x"));
            if (l == IntPtr.Zero) throw new Exception("no list of " + what);
            IL2CPP.il2cpp_gchandle_new(l, true);
            if (*(long*)(l + 24) != 2) throw new Exception("a list of " + what + " looks different");
            return l;
        }
        private static ref Rec Scene(RenderTargetIdentifier* color, RenderTargetIdentifier* depth, RenderTargetIdentifier* eye, bool keep, IntPtr mask)
        {
            if (Time.frameCount - _backAt > 30) { _backAt = Time.frameCount; _back = _cam.backgroundColor.linear; }
            var back = _back; Pic c = *(Pic*)color, d = *(Pic*)depth, e = *(Pic*)eye;
            int slot = -1;
            for (int i = 0; i < _recs.Length; i++) if (_recs[i].Cb != null && _recs[i].Eye.Is(e)) { slot = i; break; }
            if (slot < 0) { slot = _recNext; _recNext = (_recNext + 1) % _recs.Length; }
            _recNow = slot;
            ref var o = ref _recs[slot];
            if (o.Cb != null && o.Eye.Is(e) && o.Color.Is(c) && o.Depth.Is(d) && o.Keep == keep && o.Mask == mask && o.Back.r == back.r && o.Back.g == back.g && o.Back.b == back.b && o.Back.a == back.a) return ref o;
            if (_pics == IntPtr.Zero)
            {
                Say("lists: make");
                if (_target == null) throw new Exception("no way to draw into two pictures");
                var plain = Il2CppClassPointerStore<int>.NativeClassPtr;
                _load = List(plain, 4, "numbers"); _store = List(plain, 4, "numbers");
                var pics = List(Il2CppClassPointerStore<RenderTargetIdentifier>.NativeClassPtr, sizeof(RenderTargetIdentifier), "pictures");
                int* l = (int*)(_load + 32), t = (int*)(_store + 32);
                l[0] = l[1] = (int)RenderBufferLoadAction.DontCare; t[0] = (int)RenderBufferStoreAction.Store; t[1] = (int)RenderBufferStoreAction.DontCare;
                _pics = pics;
            }
            Say("lists: ready");
            o.Cb ??= new CommandBuffer { name = "QuestShade headset picture" };
            o.Cb.Clear();
            Say("lists: fill"); var into = (RenderTargetIdentifier*)(_pics + 32); into[0] = *color; into[1] = *eye; Say("lists: filled");
            _target(o.Cb.Pointer, _pics, depth, _load, _store, (int)RenderBufferLoadAction.DontCare, (int)(keep ? RenderBufferStoreAction.Store : RenderBufferStoreAction.DontCare), 0, (int)CubemapFace.Unknown, -1);
            Say("target set"); o.Cb.ClearRenderTarget(true, true, back);
            if (mask != IntPtr.Zero) o.Cb.DrawMesh(_lens, Matrix4x4.identity, _lensMat, 0, _lensPass);
            o.Mask = mask;
            o.Color = c; o.Depth = d; o.Eye = e; o.Keep = keep; o.Back = back; o.EndMat = IntPtr.Zero;
            return ref o;
        }

        // ---- the last step: from the picture in between to the headset

        private static void OnEnd(IntPtr step, IntPtr context, IntPtr data, IntPtr method)
        {
            bool mine = false, head = false; byte* d = (byte*)data;
            try
            {
                if (*(IntPtr*)(d + _oCam + _oCamera) == _head)
                {
                    if (HeadGlow.Want) Glow(context, d);
                    head = !_dead;
                    if (_dead) { }
                    else if (_bound && *(IntPtr*)(step + _oBlit) == _matAt) { mine = true; End(context, d); }
                    else if (_now) { _missed++; if (_depth) Depth(context, d); } // set up for the new way, but something didn't fit this time
                    else if (Fits(d)) _fits++; else _fits = 0;
                }
            }
            catch (Exception e) { mine = false; Fail(e.Message); }
            _bound = _now = false;
            if (!mine) _endGame(step, context, data, method);
            if (Live.On && *(IntPtr*)(d + _oCam + _oCamera) == _head)
            {
                try
                {
                    byte* xr = *(byte**)(d + _oCam + _oXr), r = *(byte**)(d + _oCam + _oRenderer);
                    if (xr != null && r != null) Live.Draw(context, *(RenderTargetIdentifier*)(xr + _oEye), default, false);
                }
                catch (Exception e) { Live.Broke(e); }
            }
            if (head && _shoot && !_dead) { try { Shoot(context, d, mine); } catch (Exception e) { Fail(e.Message); } }
        }

        // The level is finished and nothing is in the headset yet: time for the glow and the lens flare. Same place in both ways.
        private static void Glow(IntPtr context, byte* data)
        {
            try
            {
                byte* cam = data + _oCam, r = *(byte**)(cam + _oRenderer); int* a = (int*)(cam + _oDesc);
                if (r == null || *(byte**)(cam + _oXr) == null || a[3] != 2 || a[0] < 400) { HeadGlow.Skip("the eyes are drawn one by one"); return; }
                var level = (RenderTargetIdentifier*)(r + _oColor);
                if ((int)level->m_Type != ByName) { HeadGlow.Skip("no picture in between"); return; }
                Say("glow"); HeadGlow.Draw(context, level, (RenderTextureDescriptor*)a); Say("glow: done");
            }
            catch (Exception e) { HeadGlow.Fail(e.Message); }
        }
        // True: the engine's last step couldn't be reached at all, so there is no place for a glow.
        public static bool Missing => _attached && _endGame == null;

        // Brighter than white in 4 bytes a pixel instead of 8: half as much to write and read back, and never more than 1 of 255 apart.
        // Pass 7 (Flare) now blends in-shader, so FormatUsage.Blend is no longer required (Unity 2021.3 Vulkan reports false for Blend on B10G11R11).
        private static UnityEngine.Experimental.Rendering.GraphicsFormat _light;
        private static UnityEngine.Experimental.Rendering.GraphicsFormat Light()
        {
            if (_light != UnityEngine.Experimental.Rendering.GraphicsFormat.None) return _light;
            const UnityEngine.Experimental.Rendering.GraphicsFormat small = UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32;
            bool ok = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)
                || SystemInfo.IsFormatSupported(small, UnityEngine.Experimental.Rendering.FormatUsage.Render);
            if (ok)
            {
                // Unity 2021.3 Android Vulkan mis-reports FormatUsage.Linear on B10G11R11; probe actual RT creation once.
                RenderTexture probe = null;
                try
                {
                    probe = new RenderTexture(4, 4, 0, RenderTextureFormat.RGB111110Float, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Bilinear };
                    ok = probe.Create();
                }
                catch { ok = false; }
                finally { if (probe != null) { probe.Release(); UnityEngine.Object.Destroy(probe); } }
            }
            return _light = ok ? small : UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat;
        }
        public static RenderTextureFormat HdrFormat => Light() == UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32 ? RenderTextureFormat.RGB111110Float : RenderTextureFormat.ARGBHalf;
        public static bool HdrIs32 => Light() == UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32;

        // A small two-eye picture like the ones the game draws into. hdr: brighter than white, and in finer steps.
        public static RenderTexture Picture(RenderTextureDescriptor like, int w, int h, bool hdr, string name)
        {
            int* a = (int*)&like;
            a[0] = w; a[1] = h; a[2] = 1; a[3] = 2; a[_oMips] = 1; a[_oStencil] = a[_oStencil2] = 0;
            a[_oFormat] = (int)(hdr ? Light() : UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB);
            a[_oFlags] = (a[_oFlags] & ~(1 | 2 | 4 | 1024)) | (hdr ? 0 : 4); // no smaller copies, never resized
            var rt = new RenderTexture(like) { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            if (!rt.Create())
            {
                if (hdr && _light == UnityEngine.Experimental.Rendering.GraphicsFormat.B10G11R11_UFloatPack32)
                {
                    UnityEngine.Object.Destroy(rt);
                    _light = UnityEngine.Experimental.Rendering.GraphicsFormat.R16G16B16A16_SFloat;
                    a[_oFormat] = (int)_light;
                    rt = new RenderTexture(like) { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    if (rt.Create()) return rt;
                }
                throw new Exception("no picture for " + name);
            }
            return rt;
        }

        private static void End(IntPtr context, byte* data)
        {
            byte* cam = data + _oCam, xr = *(byte**)(cam + _oXr), r = *(byte**)(cam + _oRenderer);
            ref var o = ref _recs[_recNow];
            var rect = *(Rect*)(cam + _oRect); bool gamma = (((int*)(xr + _oEyeDesc))[_oFlags] & 4) == 0;
            float* a = (float*)&rect; var was = o.EndRect; float* b = (float*)&was;
            int way = Way((RenderTextureDescriptor*)(cam + _oDesc));
            if (o.EndMat != _matAt || o.EndWay != way || o.EndDepth != _depth || o.EndGamma != gamma || a[0] != b[0] || a[1] != b[1] || a[2] != b[2] || a[3] != b[3])
            {
                var cb = o.End ??= new CommandBuffer { name = "QuestShade last step" };
                cb.Clear();
                if (gamma) cb.EnableShaderKeyword("_LINEAR_TO_SRGB_CONVERSION"); // (the engine switches this off again at the start of every camera)
                cb.SetGlobalTexture(SourceId, *(RenderTargetIdentifier*)(r + _oColor));
                if (_depth) cb.SetGlobalTexture(DepthId, *(RenderTargetIdentifier*)(r + _oDepth));
                if (way > 0)
                {
                    // Where can a shadow be at all? One pixel per square of 16.
                    cb.SetRenderTarget(new RenderTargetIdentifier(_squares, 0, CubemapFace.Unknown, -1), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                    cb.SetViewport(new Rect(0f, 0f, _sqX, _sqY));
                    cb.SetGlobalVector(SquaresId, new Vector4(_sqX, _sqY, 0f, 0f));
                    cb.DrawProcedural(_one, _mat, 3, MeshTopology.Quads, 4);
                    cb.SetGlobalTexture(SquareTexId, new RenderTargetIdentifier(_squares, 0, CubemapFace.Unknown, -1));
                }
                cb.SetRenderTarget(*(RenderTargetIdentifier*)(xr + _oEye), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                if (way > 0) cb.ClearRenderTarget(false, true, Color.black, 1f); // the squares behind the edge of the lens aren't drawn at all
                cb.SetViewport(rect);
                cb.SetGlobalVector(ScaleId, _flip);
                if (way > 0)
                {
                    // Every square once, by the smallest program that can do it. (With clouds, the lamp squares are done by the big one.)
                    int light = (way & 2) != 0 ? 2 : 1; bool lamp = (way & 4) != 0;
                    int n = _sqX * _sqY * 6;
                    bool blur = (way & 8) != 0; if (blur) light = 5;
                    cb.SetGlobalVector(SquaresId, new Vector4(_sqX, _sqY, -1f, 0.06f)); cb.DrawProcedural(_one, _mat, light, MeshTopology.Triangles, n);
                    if (lamp) { cb.SetGlobalVector(SquaresId, new Vector4(_sqX, _sqY, 0.25f, 0.75f)); cb.DrawProcedural(_one, _mat, blur ? 6 : 4, MeshTopology.Triangles, n); }
                    cb.SetGlobalVector(SquaresId, new Vector4(_sqX, _sqY, lamp ? 0.75f : 0.25f, 2f)); cb.DrawProcedural(_one, _mat, blur ? 7 : 0, MeshTopology.Triangles, n);
                    cb.SetGlobalVector(SquaresId, Vector4.zero);
                }
                else cb.DrawProcedural(_one, _mat, way < 0 ? (Shadows ? 7 : 5) : 0, MeshTopology.Quads, 4);
                o.EndWay = way; o.EndMat = _matAt; o.EndDepth = _depth; o.EndGamma = gamma; o.EndRect = rect;
            }
            var ctx = *(ScriptableRenderContext*)&context;
            Say("end: run"); ctx.ExecuteCommandBuffer(o.End); Say("end: done");
            _missed = 0; _drawn++;
        }

        // Most of what you see has no shadow anywhere near it, and still every pixel ran the whole shadow program, which costs more than the level itself.
        // So it only runs in the squares of the picture where one of the lights has something in its way. The rest looks exactly the same without it.
        // 0 = not now, 1 = on, + 2 = there are clouds, + 4 = a lamp or the flashlight is on, + 8 = motion blur. Below 0: motion blur, but no squares.
        public static bool Shadows, Sky, Blur; // Blur: your view moves and the motion blur is on
        // The motion blur has small programs of its own (passes 5 to 7). They need this way of drawing, the scene's depth, and no menu held back in the dark.
        public static bool CanBlur => Test != 4 && !_dead && _missed == 0 && _drawn > 30 && _depth && _mat != null && _mat.passCount > 7 && Panels.Gain <= 1f; public static int Test; // Test: 1 = off, 2 = the lamp gets no program of its own
        private static readonly int SquaresId = Shader.PropertyToID("_QS_Squares"), SquareTexId = Shader.PropertyToID("_QS_SquareTex");
        private static RenderTexture _squares; public static int SquareSide = 16; private static int _sqSide, _sqX, _sqY, _sqW, _sqH; private static bool _sqBad, _sqSaid;
        private static int Way(RenderTextureDescriptor* like) { int way = Squares(like); return !Blur || !_depth ? way : way > 0 ? way | 8 : Shadows ? -7 : -5; }
        private static int Squares(RenderTextureDescriptor* like)
        {
            if (!Shadows || !_depth || _sqBad || Test == 1 || Panels.Gain > 1f) return 0;
            int w = ((int*)like)[0], h = ((int*)like)[1];
            if (_squares == null || _sqSide != SquareSide || w != _sqW || h != _sqH || !_squares.IsCreated())
            {
                if (_mat.passCount < 5) { _sqBad = true; return 0; }
                try
                {
                    if (_squares != null) { _squares.Release(); UnityEngine.Object.Destroy(_squares); _squares = null; }
                    _sqW = w; _sqH = h; _sqX = Math.Max(1, (w + SquareSide / 2) / SquareSide); _sqY = Math.Max(1, (h + SquareSide / 2) / SquareSide); _sqSide = SquareSide;
                    _squares = Picture(*like, _sqX, _sqY, false, "QuestShade_Squares"); _squares.filterMode = FilterMode.Point;
                    for (int i = 0; i < _recs.Length; i++) _recs[i].EndMat = IntPtr.Zero;
                    if (!_sqSaid) { _sqSaid = true; Mod.Log.Msg($"Headset picture: shadows are only worked out where there can be some ({_sqX}x{_sqY} squares)"); }
                }
                catch (Exception e) { _sqBad = true; Mod.Log.Warning("Headset picture: shadows are worked out everywhere (" + e.Message + ")"); return 0; }
            }
            return 1 | (Sky ? 2 : ShadowMap.LampOn && Test != 2 ? 4 : 0);
        }

        private static void Depth(IntPtr context, byte* data)
        {
            byte* r = *(byte**)(data + _oCam + _oRenderer);
            var d = *(RenderTargetIdentifier*)(r + _oDepth); if ((int)d.m_Type != ByName) return;
            _depthCb.Clear(); _depthCb.SetGlobalTexture(DepthId, d);
            var ctx = *(ScriptableRenderContext*)&context;
            ctx.ExecuteCommandBuffer(_depthCb);
        }

        // ---- one careful step at a time

        // One frame drawn the old way and, right after it, one drawn the new way. Both are drawn a second time into a tiny picture, with everything the
        // last step does (colours, shadows, both eyes), and those two are read back. Only when they show the same it stays on. A headset where they
        // don't, or where they can't be compared, keeps the old way and says so in the log.
        private enum Stage { Look, Old, New, Read, On }
        private static Stage _at; private static int _fits, _missed, _drawn, _count, _tries, _errors, _dark, _still; private static float _next;
        private static bool _shoot, _shot, _shotMine; private static AsyncGPUReadbackRequest _reqA, _reqB; private static int _gotA, _gotB; // 0 = nothing asked, 1 = waiting, 2 = here, 3 = failed
        private static RenderTexture _small, _flatA, _flatB; private static CommandBuffer _shotCb; private static bool _made;
        private const int Side = 240, Blocks = 12, Per = Side / Blocks, Count = Blocks * Blocks * 3;
        private static readonly float[] _old = new float[Count * 2], _new = new float[Count * 2];
        private static Vector3 _pos, _posA; private static Quaternion _rot, _rotA;

        private static bool Next()
        {
            float now = Time.unscaledTime;
            // What was read back is only there for one frame, so each of the two is picked up as soon as it's done.
            if (_gotA == 1 && _reqA.done) _gotA = Read(_reqA, _old) ? 2 : 3;
            if (_gotB == 1 && _reqB.done) _gotB = Read(_reqB, _new) ? 2 : 3;
            switch (_at)
            {
                case Stage.Look:
                    if (_fits < 60 || now < _next) return false;
                    // Your head has to be still for a moment, or the two pictures show different things.
                    Pose(out var p, out var q); float went = Apart(p, q, _pos, _rot); _pos = p; _rot = q;
                    if (went > 0.35f) { _still = 0; return false; }
                    if (++_still < 6) return false;
                    _still = 0;
                    if (!_made) Make();
                    if (!Trial()) return false;
                    _posA = p; _rotA = q; _shoot = true; _shot = false; _at = Stage.Old; _count = 0; _gotA = _gotB = 0;
                    return false;

                case Stage.Old:
                    if (!_shot) { if (++_count > 30) Skip(now, 5f, "nothing was drawn"); return false; }
                    _shoot = false; _reqA = Ask(_flatA); _gotA = 1; _count = _drawn; _missed = 0; _at = Stage.New;
                    return true;

                case Stage.New: // two frames to settle, the third one is looked at
                    if (_missed > 30) { Skip(now, 10f, _why); return false; }
                    if (_drawn - _count < 2) return true;
                    if (!_shoot) { _shoot = true; _shot = false; return true; }
                    if (!_shot || !_shotMine) return true;
                    _shoot = false; Pose(out p, out q); went = Apart(p, q, _posA, _rotA); _reqB = Ask(_flatB); _gotB = 1; _at = Stage.Read;
                    if (went > 2f) _posA.x = float.NaN; // moved too much in between: doesn't count
                    return false;

                case Stage.Read:
                    if (_gotA == 1 || _gotB == 1) return false;
                    if (_gotA != 2 || _gotB != 2) { Done(); if (++_errors >= 12) Fail("the two ways can't be compared on this headset"); else Again(now + 1f); return false; }
                    float light = Bright(_old);
                    if (light < 5f) { Done(); if (++_dark == 40) Mod.Log.Msg("Headset picture: too dark to compare so far, still trying"); Again(now + 1f); return false; }
                    if (Same(light, out float off, out int spots)) { Ready(off); return true; }
                    if (float.IsNaN(_posA.x)) { Done(); Again(now + 0.5f); return false; }
                    if (++_tries >= 8) { Fail($"the picture came out different, {off:0.0} of 255 apart, {spots} spots"); return false; }
                    if (_tries == 1) Mod.Log.Msg($"Headset picture: something moved or looked different ({off:0.0} of 255 apart, {spots} spots), comparing again");
                    Done(); Again(now + _tries * 1.5f);
                    return false;

                default:
                    if (_missed > 200) { Mod.Log.Msg("Headset picture: back to the old way for now (" + _why + ")"); _missed = 0; Again(now + 10f); return false; }
                    if (_guard && _drawn - _count > 300) Done();
                    return Measure(now);
            }
        }

        private static void Skip(float now, float wait, string why) { _shoot = false; _missed = 0; Done(); if (_errors++ % 10 == 0) Mod.Log.Msg("Headset picture: not now (" + why + ")"); Again(now + wait); }
        private static void Again(float when) { _at = Stage.Look; _fits = 0; _still = 0; _next = when; }
        private static void Ready(float off)
        {
            _at = Stage.On; _count = _drawn; if (_testAt < 0f && _win < 0) _testAt = Time.unscaledTime + 40f;
            Mod.Log.Msg($"Headset picture: the edges are drawn the light way again, like the game does without mods. Compared with the old way: same picture ({off:0.0} of 255 apart)");
        }

        private static void Pose(out Vector3 p, out Quaternion q) { var t = _cam.transform; p = t.position; q = t.rotation; }
        // How far the picture moved, in degrees (a centimetre counts as one).
        private static float Apart(Vector3 a, Quaternion b, Vector3 c, Quaternion d)
        {
            float x = a.x - c.x, y = a.y - c.y, z = a.z - c.z; double k = Math.Min(1.0, Math.Abs((double)b.x * d.x + (double)b.y * d.y + (double)b.z * d.z + (double)b.w * d.w));
            return (float)(Math.Sqrt(x * x + y * y + z * z) * 100.0 + Math.Acos(k) * 114.6);
        }

        // Two eyes in one picture, exactly like the ones the game draws into, only tiny. And the same side by side, because that can be read everywhere.
        private static RenderTextureDescriptor _like;
        private static void Make()
        {
            Say("make"); _made = true;
            var d = _like; int* a = (int*)&d;
            a[0] = a[1] = Side; a[2] = 1; a[3] = 2; a[_oMips] = 1; a[_oStencil] = a[_oStencil2] = 0; if (a[_oFormat] != 8) a[_oFormat] = 4; // plain 8 bit colours
            a[_oFlags] &= ~(1 | 2 | 1024); // no smaller copies, never resized
            _small = new RenderTexture(d) { name = "QuestShade_Compare", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
            a[0] = Side * 2; a[3] = 1; a[_oDim] = (int)TextureDimension.Tex2D; a[_oUsage] = 0;
            _flatA = new RenderTexture(d) { name = "QuestShade_CompareA", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
            _flatB = new RenderTexture(d) { name = "QuestShade_CompareB", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
            if (!_small.Create() || !_flatA.Create() || !_flatB.Create()) throw new Exception("no picture to compare with");
            _shotCb = new CommandBuffer { name = "QuestShade compare" };
        }

        private static void Shoot(IntPtr context, byte* data, bool mine)
        {
            byte* r = *(byte**)(data + _oCam + _oRenderer);
            Say("shoot " + (mine ? "new" : "old")); var cb = _shotCb; cb.Clear();
            cb.SetGlobalTexture(SourceId, *(RenderTargetIdentifier*)(r + _oColor));
            cb.SetRenderTarget(new RenderTargetIdentifier(_small, 0, CubemapFace.Unknown, -1), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cb.SetViewport(new Rect(0f, 0f, Side, Side));
            cb.SetGlobalVector(ScaleId, _flip);
            cb.DrawProcedural(_one, _mat, 0, MeshTopology.Quads, 4);
            var ctx = *(ScriptableRenderContext*)&context;
            ctx.ExecuteCommandBuffer(cb);
            _shot = true; _shotMine = mine; Say("shoot: done");
        }

        private static AsyncGPUReadbackRequest Ask(RenderTexture to)
        {
            Say("ask"); for (int eye = 0; eye < 2; eye++) Graphics.CopyTexture(_small, eye, 0, 0, 0, Side, Side, to, 0, 0, eye * Side, 0);
            Say("ask: copied"); return AsyncGPUReadback.Request(to, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
        }

        private static bool Read(AsyncGPUReadbackRequest req, float[] to)
        {
            Say("read"); if (req.hasError || req.layerDataSize != Side * 2 * Side * 4) return false;
            var p = (byte*)req.GetDataRaw(0); if (p == null) return false;
            Array.Clear(to, 0, to.Length);
            for (int y = 0; y < Side; y++)
                for (int x = 0; x < Side * 2; x++)
                {
                    int o = ((y / Per) * Blocks + (x % Side) / Per) * 3 + (x / Side) * Count; var q = p + (y * Side * 2 + x) * 4;
                    to[o] += q[0]; to[o + 1] += q[1]; to[o + 2] += q[2];
                }
            for (int i = 0; i < to.Length; i++) to[i] /= Per * Per;
            return true;
        }

        private static float Bright(float[] v) { float s = 0f; foreach (var x in v) s += x; return s / v.Length; }

        // They are three frames apart, so something may have moved a little: a few spots may differ, the rest has to be the same in both eyes.
        private static bool Same(float light, out float off, out int spots)
        {
            off = 0f; spots = 0;
            for (int eye = 0; eye < 2; eye++)
            {
                float d = 0f;
                for (int i = 0; i < Count; i += 3)
                {
                    int o = eye * Count + i; float x = Math.Abs(_old[o] - _new[o]) + Math.Abs(_old[o + 1] - _new[o + 1]) + Math.Abs(_old[o + 2] - _new[o + 2]);
                    d += x; if (x > 30f + light * 0.3f) spots++;
                }
                off = Math.Max(off, d / Count);
            }
            return off < 1.2f + light * 0.02f && spots <= Blocks * Blocks / 12;
        }

        // The game went down right after this was switched on: leave it off in this version.
        private static string File1 => Path.Combine(Config.Root, "headset-picture.try"); private static bool _guard; private static int _starts = -1;
        private static bool Trial()
        {
            if (_starts < 0)
            {
                _starts = 0;
                try { if (File.Exists(File1)) { var s = File.ReadAllText(File1).Split(' '); if (s.Length == 2 && s[0] == Mod.BuildVersion) int.TryParse(s[1], out _starts); } } catch { }
                if (_starts >= 2) { _guard = false; Fail("the game closed right after it started twice in a row, delete headset-picture.try to try again"); return false; }
            }
            try { File.WriteAllText(File1, Mod.BuildVersion + " " + (_starts + 1)); _guard = true; _paused = false; } catch { }
            return true;
        }
        // Closing the game (Quest menu, headset off, our own restart) isn't a crash: the note only counts while the game is in front.
        private static bool _paused;
        public static void Front(bool front)
        {
            if (!_guard || front == !_paused) return;
            _paused = !front;
            try { if (front) File.WriteAllText(File1, Mod.BuildVersion + " " + (_starts + 1)); else File.Delete(File1); } catch { }
        }
        private static void Done() { if (!_guard) return; _guard = false; _starts = 0; try { File.Delete(File1); } catch { } }

        // ---- once per launch, for the log: what it saves on this headset, in this level. A second and a half each way, twice.
        private static float _testAt = -1f, _winAt; private static int _win = -1; private static readonly double[] _gpu = new double[2], _time = new double[2]; private static readonly int[] _n = new int[2], _f = new int[2];
        private static bool Measure(float now)
        {
            if (_testAt < 0f || now < _testAt) return true;
            if (_win < 0)
            {
                if (Timing.Graphics <= 0f || Time.timeScale < 0.9f) { _testAt = now + 10f; return true; }
                _win = 0; _winAt = now;
            }
            int way = _win & 1; // 0 = new, 1 = old
            if (now - _winAt > 0.6f)
            {
                float g = Timing.Graphics; if (g > 0f) { _gpu[way] += g; _n[way]++; }
                _time[way] += Time.unscaledDeltaTime; _f[way]++;
            }
            if (now - _winAt > 1.5f)
            {
                _winAt = now; _win++;
                if (_win >= 4)
                {
                    _testAt = -1f;
                    if (_n[0] > 0 && _n[1] > 0 && _f[0] > 0 && _f[1] > 0)
                        Mod.Log.Msg($"Headset picture: the graphics chip needs {_gpu[0] / _n[0]:0.0} ms per frame, it was {_gpu[1] / _n[1]:0.0} ms the old way ({_f[0] / _time[0]:0} and {_f[1] / _time[1]:0} fps, measured here just now)");
                    return true;
                }
                way = _win & 1;
            }
            return way == 0;
        }

        // ---- getting in place

        private const int BindEvent = 249;
        private static IntPtr[] _known = new IntPtr[0];
        private static bool IsKnown(IntPtr p) { for (int i = 0; i < _known.Length; i++) if (_known[i] == p) return true; return false; }
        private static void Known(UniversalRenderer r)
        {
            var steps = new ScriptableRenderPass[] { r.m_XROcclusionMeshPass, r.m_RenderOpaqueForwardPass, r.m_RenderOpaqueForwardOnlyPass, r.m_DrawSkyboxPass, r.m_TransparentSettingsPass, r.m_RenderTransparentForwardPass, r.m_OnRenderObjectCallbackPass, _first, _bind };
            _known = new IntPtr[steps.Length];
            for (int i = 0; i < steps.Length; i++) _known[i] = steps[i] != null ? steps[i].Pointer : IntPtr.Zero;
            // The game's own extras (there are none on Quest) could draw somewhere else halfway through.
            var list = r.rendererFeatures;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                var f = list[i]; if (f == null || !f.isActive) continue;
                string n = ""; try { n = f.GetIl2CppType().Name; } catch { }
                if (n.IndexOf("VRS", StringComparison.OrdinalIgnoreCase) < 0) { Fail("render feature '" + n + "' is on"); return; }
            }
        }

        private static int _oFlags, _oMips, _oFormat, _oStencil, _oStencil2, _oDim, _oUsage;
        private static void Layout()
        {
            if (sizeof(ScriptableRenderContext) != 8 || sizeof(RenderTargetIdentifier) != 40) throw new Exception($"unexpected sizes ({sizeof(ScriptableRenderContext)}, {sizeof(RenderTargetIdentifier)})");
            // Offsets inside plain structs come with the size of an object header on top.
            _oCam = Off(typeof(RenderingData), "cameraData") - 16;
            _oXr = Off(typeof(CameraData), "xr") - 16; _oRenderer = Off(typeof(CameraData), "renderer") - 16; _oDesc = Off(typeof(CameraData), "cameraTargetDescriptor") - 16;
            _oRect = Off(typeof(CameraData), "pixelRect") - 16; _oCamera = Off(typeof(CameraData), "camera") - 16;
            _oEye = Off(typeof(XRPass), "_renderTarget_k__BackingField"); _oEyeDesc = Off(typeof(XRPass), "_renderTargetDesc_k__BackingField");
            _oEyeTex = Off(typeof(XRPass), "_renderTargetIsRenderTexture_k__BackingField"); _oCopy = Off(typeof(XRPass), "_copyDepth_k__BackingField");
            _oColor = Off(typeof(ScriptableRenderer), "m_CameraColorTarget"); _oDepth = Off(typeof(ScriptableRenderer), "m_CameraDepthTarget");
            _oFirstC = Off(typeof(ScriptableRenderer), "m_FirstTimeCameraColorTargetIsBound"); _oFirstD = Off(typeof(ScriptableRenderer), "m_FirstTimeCameraDepthTargetIsBound");
            _oQueue = Off(typeof(ScriptableRenderer), "m_ActiveRenderPassQueue");
            _oStoreC = Off(typeof(ScriptableRenderPass), "m_ColorStoreActions"); _oStoreD = Off(typeof(ScriptableRenderPass), "m_DepthStoreAction");
            _oOwn = Off(typeof(ScriptableRenderPass), "_overrideCameraTarget_k__BackingField"); _oEvent = Off(typeof(ScriptableRenderPass), "_renderPassEvent_k__BackingField");
            _oBlit = Off(typeof(FinalBlitPass), "m_BlitMaterial");
            // Width, height, smoothing and the number of eyes are the first four numbers of a picture's description.
            int f = Off(typeof(RenderTextureDescriptor), "_flags") - 16;
            if (Off(typeof(RenderTextureDescriptor), "_width_k__BackingField") != 16 || Off(typeof(RenderTextureDescriptor), "_height_k__BackingField") != 20 || Off(typeof(RenderTextureDescriptor), "_msaaSamples_k__BackingField") != 24
                || Off(typeof(RenderTextureDescriptor), "_volumeDepth_k__BackingField") != 28 || f < 16 || (f & 3) != 0) throw new Exception("pictures are described differently");
            _oFlags = f / 4;
            _oMips = Num("_mipCount_k__BackingField"); _oFormat = Num("_graphicsFormat"); _oStencil = Num("_stencilFormat_k__BackingField"); _oStencil2 = Num("_depthStencilFormat_k__BackingField");
            _oDim = Num("_dimension_k__BackingField"); _oUsage = Num("_vrUsage_k__BackingField");
            if (_oCam < 0 || _oXr < 8 || _oRenderer < 8 || _oDesc < 8 || _oRect < 8 || _oCamera < 8 || _oEye < 16 || _oEyeDesc < 16 || _oColor < 16 || _oDepth < 16 || _oQueue < 16 || _oStoreC < 16 || _oBlit < 16) throw new Exception("unexpected layout");
        }

        private static int Num(string field)
        {
            int o = Off(typeof(RenderTextureDescriptor), field) - 16;
            if (o < 16 || (o & 3) != 0 || o + 4 > sizeof(RenderTextureDescriptor)) throw new Exception("pictures are described differently");
            return o / 4;
        }

        private static int Off(Type t, string field)
        {
            var f = t.GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new Exception("no " + field);
            IntPtr p = (IntPtr)f.GetValue(null); if (p == IntPtr.Zero) throw new Exception("no " + field);
            return (int)IL2CPP.il2cpp_field_get_offset(p);
        }

        private static void Attach()
        {
            if (!SystemInfo.graphicsUVStartsAtTop) _flip = new Vector4(1f, 1f, 0f, 0f);
            _one = Matrix4x4.identity; _depthCb = new CommandBuffer { name = "QuestShade depth" };
            _endMine = OnEnd; Point(typeof(FinalBlitPass), Il2CppClassPointerStore<FinalBlitPass>.NativeClassPtr, _endMine, ref _endGame); // first, because the glow only needs this one
            _first = new RenderObjectsPass("QuestShade start", (RenderPassEvent)100, null, RenderQueueType.Transparent, 0, new RenderObjects.CustomCameraSettings());
            _first.ConfigureTarget(new RenderTargetIdentifier(0)); // no picture of its own: the engine leaves everything as it is
            _bind = new RenderObjectsPass("QuestShade edges", (RenderPassEvent)BindEvent, null, RenderQueueType.Transparent, 0, new RenderObjects.CustomCameraSettings());
            _firstAt = _first.Pointer; _bindAt = _bind.Pointer;
            _objMine = OnObjects;
            Point(typeof(RenderObjectsPass), Il2CppClassPointerStore<RenderObjectsPass>.NativeClassPtr, _objMine, ref _objGame);
            Mod.Log.Msg("Headset picture: in place, checking it once there is something to see");
        }

        private static void Point(Type t, IntPtr cls, Exec mine, ref Exec game)
        {
            IntPtr info = IntPtr.Zero;
            foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (f.Name.StartsWith("NativeMethodInfoPtr_Execute_", StringComparison.Ordinal)) info = (IntPtr)f.GetValue(null);
            if (info == IntPtr.Zero || cls == IntPtr.Zero) throw new Exception("this game version works differently");
            IL2CPP.il2cpp_runtime_class_init(cls);
            var c = UnityVersionHandler.Wrap((Il2CppClass*)cls);
            var table = (VirtualInvokeData*)c.VTable; int count = c.VtableCount, at = -1;
            if (count < 4 || count > 512) throw new Exception("unexpected method table (" + count + ")");
            for (int i = 0; i < count; i++) if ((IntPtr)table[i].method == info) { at = i; break; }
            // The entry has to be exactly the method we know, with code behind it.
            if (at < 0 || table[at].methodPtr == IntPtr.Zero) throw new Exception("the method table looks different (" + at + " of " + count + ")");
            game = Marshal.GetDelegateForFunctionPointer<Exec>(table[at].methodPtr); // before the swap: a call can come right after it
            table[at].methodPtr = Marshal.GetFunctionPointerForDelegate(mine);
        }
    }
}
