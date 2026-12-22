using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // A tiny copy of a shadow map: per square of it only the nearest and the furthest thing in there. The headset's final pass looks in here
    // first, and for most of the picture (nothing in the way of the light, or all of it blocked) that one look is the whole shadow.
    internal sealed class ShadowTiles
    {
        private static Material _mat; private static bool _failed;
        private static readonly int ParamsId = Shader.PropertyToID("_QS_TileP");
        private readonly int _tex, _size; private RenderTexture _a, _b; private CommandBuffer _cb; private RenderTexture _of; private bool _recorded;
        public ShadowTiles(string name) { _tex = Shader.PropertyToID(name); _size = Shader.PropertyToID(name + "s"); }

        // two: two maps side by side, each gets its own half.
        public void Record(CommandBuffer cb, RenderTexture map, int w, int h, bool two = false)
        {
            _recorded = false;
            if (_failed || ShaderPack.Post == null || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf)) return;
            try
            {
                _mat ??= new Material(ShaderPack.Post) { name = "QuestShade_ShadowTiles", hideFlags = HideFlags.HideAndDontSave };
                if (_mat.passCount < 17) { _failed = true; return; } // an older shader pack: every pixel does it the long way
                _a ??= Make(w, h); _b ??= Make(w, h);
                cb.SetGlobalVector(ParamsId, new Vector4(w, h, map.height / h, two ? 1f : 0f));
                cb.Blit(new RenderTargetIdentifier(map), new RenderTargetIdentifier(_a), _mat, 14);
                cb.Blit(new RenderTargetIdentifier(_a), new RenderTargetIdentifier(_b), _mat, 15);
                _recorded = true;
            }
            catch (Exception e) { _failed = true; Mod.Log.Warning("Shadow tiles: " + e.Message); }
        }

        // Right after the recorded list was drawn.
        public void Use()
        {
            if (_recorded) Shader.SetGlobalTexture(_tex, _b);
            Shader.SetGlobalVector(_size, _recorded ? new Vector4(_b.width, _b.height, 1f, 0f) : Vector4.zero);
        }

        public void Draw(RenderTexture map, int w, int h)
        {
            if (_of != map || !_recorded)
            {
                if (_failed) { Use(); return; }
                _cb ??= new CommandBuffer { name = "QuestShade shadow tiles" };
                _cb.Clear(); _of = map; Record(_cb, map, w, h);
            }
            if (_recorded) Graphics.ExecuteCommandBuffer(_cb);
            Use();
        }

        private static RenderTexture Make(int w, int h)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear)
            { name = "QuestShade_ShadowTiles", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            rt.Create(); return rt;
        }
    }
}
