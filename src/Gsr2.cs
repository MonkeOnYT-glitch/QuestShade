using UnityEngine;

namespace QuestShade
{
    // Snapdragon Game Super Resolution 2 (Qualcomm, BSD-3-Clause) for videos: the camera draws 720p, nudged by a different fraction of a pixel
    // every frame, and GSR 2 builds the 1080p video out of the last frames together, so it holds more detail than any single 720p frame.
    // The game has no motion data, so how things moved on screen comes from depth and the camera's own movement; GSR 2's depth check keeps
    // moving people and props from smearing. Passes 13-16 of the post shader.
    internal sealed class Gsr2
    {
        private readonly Material _m;
        private RenderTexture _depth, _motion, _h0, _h1, _out;
        private int _idx, _jit, _still;
        private bool _reset = true, _haveCur;
        private Matrix4x4 _vpPrev, _vpCur, _c2w;
        private float _near, _far, _tanX, _tanY;
        private Vector2 _jitter;
        private Vector3 _lastPos;

        private static readonly int GDepth = Shader.PropertyToID("_G_Depth"), GMotion = Shader.PropertyToID("_G_Motion"), GPrev = Shader.PropertyToID("_G_Prev"),
            GRaw = Shader.PropertyToID("_G_Raw"), GSize = Shader.PropertyToID("_G_Size"), GRcp = Shader.PropertyToID("_G_Rcp"), GJit = Shader.PropertyToID("_G_Jit"),
            GMisc = Shader.PropertyToID("_G_Misc"), GCam = Shader.PropertyToID("_G_Cam"), GM = Shader.PropertyToID("_G_M");

        public Gsr2(Shader post) { _m = new Material(post) { name = "QuestShade_GSR2", hideFlags = HideFlags.HideAndDontSave }; }

        private static float Halton(int i, int b) { float f = 1f, r = 0f; while (i > 0) { f /= b; r += f * (i % b); i /= b; } return r; }

        public void Reset() => _reset = true;

        // Right before the camera draws: remember where it looks (without the nudge), then nudge it.
        public void BeforeRender(Camera cam, int rw, int rh)
        {
            cam.ResetProjectionMatrix();
            var p = cam.projectionMatrix;
            var vp = p * cam.worldToCameraMatrix;
            var pos = cam.transform.position;
            if (_haveCur && (pos - _lastPos).sqrMagnitude > 2.25f) _reset = true; // a jump (teleport, new spot): start over
            _lastPos = pos;
            float diff = 0f; for (int i = 0; i < 16; i++) diff += Mathf.Abs(vp[i] - _vpCur[i]);
            _still = _haveCur && diff < 1e-5f ? _still + 1 : 0;
            _vpPrev = _haveCur ? _vpCur : vp; _vpCur = vp; _haveCur = true;
            _c2w = cam.cameraToWorldMatrix; _near = cam.nearClipPlane; _far = cam.farClipPlane;
            _tanX = 1f / p.m00; _tanY = 1f / p.m11;
            int k = (_jit++ % 32) + 1;
            _jitter = new Vector2(Halton(k, 2) - 0.5f, Halton(k, 3) - 0.5f);
            p.m02 -= 2f * _jitter.x / rw; p.m12 -= 2f * _jitter.y / rh;
            cam.projectionMatrix = p;
        }

        // Right after the camera drew (its depth is still the current one).
        public void CopyDepth(int rw, int rh)
        {
            Fit(ref _depth, rw, rh, RenderTextureFormat.RFloat, FilterMode.Point, "QuestShade_GSR2Depth");
            Graphics.Blit(Texture2D.blackTexture, _depth, _m, 13);
        }

        public RenderTexture Upscale(RenderTexture raw, int ow, int oh)
        {
            int rw = raw.width, rh = raw.height;
            Fit(ref _depth, rw, rh, RenderTextureFormat.RFloat, FilterMode.Point, "QuestShade_GSR2Depth");
            Fit(ref _motion, rw, rh, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "QuestShade_GSR2Motion");
            bool fresh = Fit(ref _h0, ow, oh, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "QuestShade_GSR2History") | Fit(ref _h1, ow, oh, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "QuestShade_GSR2History");
            Fit(ref _out, ow, oh, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear, "QuestShade_GSR2Out");
            if (fresh) _reset = true;
            float area = (float)ow * oh / ((float)rw * rh);
            _m.SetVector(GSize, new Vector4(rw, rh, ow, oh));
            _m.SetVector(GRcp, new Vector4(1f / rw, 1f / rh, 1f / ow, 1f / oh));
            _m.SetVector(GJit, new Vector4(_jitter.x, _jitter.y, _still > 5 ? 0.3f : 0f, _reset ? 1f : 0f));
            _m.SetVector(GMisc, new Vector4(_tanX, (float)ow / rw, Mathf.Min(20f, area * area * area), 0f));
            _m.SetVector(GCam, new Vector4(_tanX, _tanY, _near, _far));
            _m.SetMatrix(GM, _vpPrev * _c2w);
            _m.SetTexture(GDepth, _depth);
            _m.SetTexture(GRaw, raw);
            Graphics.Blit(raw, _motion, _m, 14);
            var prev = _idx == 0 ? _h0 : _h1; var next = _idx == 0 ? _h1 : _h0;
            _m.SetTexture(GMotion, _motion);
            _m.SetTexture(GPrev, prev);
            Graphics.Blit(raw, next, _m, 15);
            Graphics.Blit(next, _out, _m, 16);
            _idx ^= 1; _reset = false;
            return _out;
        }

        public void Stop(Camera cam)
        {
            try { if (cam != null) cam.ResetProjectionMatrix(); } catch { }
            Free(ref _depth); Free(ref _motion); Free(ref _h0); Free(ref _h1); Free(ref _out);
            _reset = true; _haveCur = false; _still = 0;
        }

        private static bool Fit(ref RenderTexture rt, int w, int h, RenderTextureFormat f, FilterMode fm, string name)
        {
            if (rt != null && rt.width == w && rt.height == h) return false;
            Free(ref rt);
            rt = new RenderTexture(w, h, 0, f, RenderTextureReadWrite.Linear) { name = name, filterMode = fm, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            return true;
        }

        private static void Free(ref RenderTexture rt) { if (rt == null) return; rt.Release(); Object.Destroy(rt); rt = null; }
    }
}
