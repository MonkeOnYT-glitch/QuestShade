using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // A tiny copy of a shadow map: per square of it only the nearest and the furthest thing in there. The headset's final pass looks in here
    // first, and for most of the picture (nothing in the way of the light, or all of it blocked) that one look is the whole shadow.
    internal sealed class ShadowTiles
    {
        private static Material _mat; private static bool _failed, _packFailed; public static int Test = 63; // (apart: one going wrong must not switch the other off)
        private static readonly int ParamsId = Shader.PropertyToID("_QS_TileP");
        private readonly int _tex, _size, _plane; private RenderTexture _a, _b, _pa, _pb, _few; private bool _flat; private CommandBuffer _cb; private RenderTexture _of; private bool _recorded;
        public ShadowTiles(string name) { _tex = Shader.PropertyToID(name); _size = Shader.PropertyToID(name + "s"); _plane = Shader.PropertyToID(name.Replace("Tile", "Plane")); }

        // two: two maps side by side, each gets its own half.
        public void Record(CommandBuffer cb, RenderTexture map, int w, int h, bool two = false, bool flat = false)
        {
            _recorded = _flat = false;
            if ((Test & 16) == 0 || _failed || ShaderPack.Post == null || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf)) return;
            try
            {
                _mat ??= new Material(ShaderPack.Post) { name = "QuestShade_ShadowTiles", hideFlags = HideFlags.HideAndDontSave };
                if (_mat.passCount < 17) { _failed = true; return; } // an older shader pack: every pixel does it the long way
                Size(ref _a, w, h, RenderTextureFormat.RGHalf); Size(ref _b, w, h, RenderTextureFormat.RGHalf);
                cb.SetGlobalVector(ParamsId, new Vector4(w, h, map.height / h, two ? 1f : 0f));
                int side = map.height / h;
                if (side == 4 && _mat.passCount > 24) Step(cb, map, _a, 24);
                else if (side >= 16 && side <= 64 && side % 8 == 0 && map.height == h * side && _mat.passCount > 25)
                {
                    // A big map in two goes, see the shader: 8x8 dots first.
                    First(cb, map); cb.SetGlobalVector(ParamsId, new Vector4(w, h, side / 8, two ? 1f : 0f)); cb.SetGlobalVector(AtlasId, new Vector4(0f, 0f, 0f, 1f));
                    Step(cb, _few, _a, 17); cb.SetGlobalVector(ParamsId, new Vector4(w, h, side, two ? 1f : 0f));
                }
                else Step(cb, map, _a, 14);
                Step(cb, _a, _b, 15);
                // The level's own map also gets to know how floors and walls run, or every one of them would look like something in its own way.
                if ((Test & 32) != 0 && flat && _mat.passCount > 23 && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                {
                    Size(ref _pa, w, h, RenderTextureFormat.ARGBFloat); Size(ref _pb, w, h, RenderTextureFormat.ARGBFloat);
                    Step(cb, map, _pa, 22); Step(cb, _pa, _pb, 23);
                    _flat = true;
                }
                _recorded = true;
            }
            catch (Exception e) { _failed = true; Mod.Log.Warning("Shadow tiles: " + e.Message); }
        }

        // The packed map: every square is looked up where it was put, and the copy remembers where that is (ShadowAtlas).
        public bool CanPack => (Test & 8) != 0 && CanTile; private bool CanTile => !_packFailed && ShaderPack.Post != null && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf) && ((_mat ??= new Material(ShaderPack.Post) { name = "QuestShade_ShadowTiles", hideFlags = HideFlags.HideAndDontSave }).passCount > 25);
        // Single values, never a list: on the headset the game hands back a broken one for this kind, and writing into it hits memory that belongs to something else.
        private static readonly int[] AtId = Ids("_QS_TileG"), ById = Ids("_QS_TileM");
        private static int[] Ids(string name) { var a = new int[ShadowAtlas.MaxGroups]; for (int i = 0; i < a.Length; i++) a[i] = Shader.PropertyToID(name + i); return a; }
        private static readonly int AtlasId = Shader.PropertyToID("_QS_TileA");
        public void RecordPacked(CommandBuffer cb, RenderTexture map, int n, int count)
        {
            _recorded = false; if ((Test & 1) == 0 || !CanTile) return; int step = 0;
            try {
            Size(ref _a, 128, 64, RenderTextureFormat.ARGBHalf); Size(ref _b, 128, 64, RenderTextureFormat.ARGBHalf);
            step = 1; IntPtr list = Fast.Of(cb); for (int i = 0; i < count; i++) { ShadowAtlas.Where(i, out var at, out var by); Fast.Set(cb, list, AtId[i], at.x, at.y, at.z, at.w); Fast.Set(cb, list, ById[i], by.x, by.y, 0f, 0f); }
            step = 2; First(cb, map); cb.SetGlobalVector(ParamsId, new Vector4(128f, 64f, n / 8, 1f));
            cb.SetGlobalVector(AtlasId, new Vector4(map.width, map.height, count, 0f));
            step = 3; Step(cb, _few, _a, 17); Step(cb, _a, _b, 18);
            _recorded = (Test & 4) != 0;
            }
            catch (Exception e) { _packFailed = true; Mod.Log.Warning($"Packed shadow map, using the whole one from now on: step {step}, {e}"); }
        }

        // The nearest and the furthest of every 8x8 dots.
        private void First(CommandBuffer cb, RenderTexture map) { Size(ref _few, map.width / 8, map.height / 8, RenderTextureFormat.RGHalf); Step(cb, map, _few, (Test & 64) != 0 && _mat.passCount > 26 ? 26 : 25); }
        private static readonly int FromId = Shader.PropertyToID("_QS_TileFrom"); private static Matrix4x4 _one = Matrix4x4.identity;
        private static void Step(CommandBuffer cb, RenderTexture from, RenderTexture to, int pass)
        {
            cb.SetRenderTarget(new RenderTargetIdentifier(to), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cb.SetViewport(new Rect(0f, 0f, to.width, to.height));
            cb.SetGlobalTexture(FromId, new RenderTargetIdentifier(from));
            cb.DrawProcedural(_one, _mat, pass, MeshTopology.Triangles, 3);
        }
        // Right after the recorded list was drawn.
        public void Use()
        {
            if (_recorded) Shader.SetGlobalTexture(_tex, _b);
            if (_flat) Shader.SetGlobalTexture(_plane, _pb);
            Shader.SetGlobalVector(_size, _recorded ? new Vector4(_b.width, _b.height, 1f, _flat ? 1f : 0f) : Vector4.zero);
        }

        public void Draw(RenderTexture map, int w, int h)
        {
            if (_of != map || !_recorded || _b.width != w || _b.height != h)
            {
                if (_failed) { Use(); return; }
                _cb ??= new CommandBuffer { name = "QuestShade shadow tiles" };
                _cb.Clear(); _of = map; Record(_cb, map, w, h);
            }
            if (_recorded) Graphics.ExecuteCommandBuffer(_cb);
            Use();
        }

        private static void Size(ref RenderTexture rt, int w, int h, RenderTextureFormat f)
        {
            if (rt != null && rt.width == w && rt.height == h && rt.format == f) return;
            if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
            rt = new RenderTexture(w, h, 0, f, RenderTextureReadWrite.Linear)
            { name = "QuestShade_ShadowTiles", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
        }
    }
}
