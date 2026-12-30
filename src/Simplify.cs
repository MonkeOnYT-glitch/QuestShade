using System;
using System.Collections.Generic;

namespace QuestShade
{
    // Makes a model with fewer triangles out of a heavy one, for seeing it from further away. Corners are only ever moved onto other corners that already
    // exist, so textures, normals and bones stay exactly right. The flattest and smallest details go first (each corner remembers the surfaces it stood for
    // and how far it has moved away from them); outlines, holes and texture seams are kept in place. Pure numbers, runs on a worker thread.
    internal static class Simplify
    {
        private struct Q { public float A, B, C, D, E, F, G, H, I, J, W; } // sum of planes: xx yy zz xy xz yz, linear xyz, constant, weight

        // pos: x y z per corner. idx: three corners per triangle. sub: which material a triangle belongs to. Gives back the shorter lists (triangles stay grouped by material).
        public static void Run(float[] pos, int[] idx, int[] sub, int target, float maxErr, out int[] outIdx, out int[] outSub, out float err)
        {
            int nv = pos.Length / 3, nt = idx.Length / 3; idx = (int[])idx.Clone(); sub = (int[])sub.Clone(); err = 0f;
            // corners in the same place belong together (they differ in texture position or normal)
            var g = new int[nv]; var first = new Dictionary<(int, int, int), int>(nv); int ng = 0; var gp = new float[nv * 3];
            for (int i = 0; i < nv; i++)
            {
                var k = (BitConverter.SingleToInt32Bits(pos[i * 3] + 0f), BitConverter.SingleToInt32Bits(pos[i * 3 + 1] + 0f), BitConverter.SingleToInt32Bits(pos[i * 3 + 2] + 0f));
                if (!first.TryGetValue(k, out int id)) { id = ng++; first[k] = id; gp[id * 3] = pos[i * 3]; gp[id * 3 + 1] = pos[i * 3 + 1]; gp[id * 3 + 2] = pos[i * 3 + 2]; }
                g[i] = id;
            }
            nt = Compact(idx, sub, nt, g);
            var q = new Q[ng]; var edge = new Dictionary<long, int>(nt * 3); // directed edge between places -> how often
            long Key(int a, int b) => unchecked((((long)a << 32) | (uint)b) * -7046029254386353131L); // still one number per pair, but spread out, or the lookup crawls
            void Edges() { edge.Clear(); for (int t = 0; t < nt; t++) for (int e = 0; e < 3; e++) { long k = Key(g[idx[t * 3 + e]], g[idx[t * 3 + (e + 1) % 3]]); edge.TryGetValue(k, out int c); edge[k] = c + 1; } }
            Edges();
            var wedge = new HashSet<long>(nt * 3); for (int t = 0; t < nt; t++) for (int e = 0; e < 3; e++) wedge.Add(Key(idx[t * 3 + e], idx[t * 3 + (e + 1) % 3]));
            for (int t = 0; t < nt; t++)
            {
                int a = g[idx[t * 3]], b = g[idx[t * 3 + 1]], c = g[idx[t * 3 + 2]];
                Normal(gp, a, b, c, out float nx, out float ny, out float nz); float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz); if (len <= 0f) continue;
                nx /= len; ny /= len; nz /= len; float d = -(nx * gp[a * 3] + ny * gp[a * 3 + 1] + nz * gp[a * 3 + 2]);
                Add(ref q[a], nx, ny, nz, d, len); Add(ref q[b], nx, ny, nz, d, len); Add(ref q[c], nx, ny, nz, d, len);
                for (int e = 0; e < 3; e++)
                {
                    int i0 = idx[t * 3 + e], i1 = idx[t * 3 + (e + 1) % 3], u = g[i0], v = g[i1]; bool open = !edge.ContainsKey(Key(v, u)); if (!open && wedge.Contains(Key(i1, i0))) continue;
                    float ex = gp[v * 3] - gp[u * 3], ey = gp[v * 3 + 1] - gp[u * 3 + 1], ez = gp[v * 3 + 2] - gp[u * 3 + 2], l2 = ex * ex + ey * ey + ez * ez; if (l2 <= 0f) continue;
                    float px = ey * nz - ez * ny, py = ez * nx - ex * nz, pz = ex * ny - ey * nx, pl = MathF.Sqrt(px * px + py * py + pz * pz); if (pl <= 0f) continue;
                    px /= pl; py /= pl; pz /= pl; float pd = -(px * gp[u * 3] + py * gp[u * 3 + 1] + pz * gp[u * 3 + 2]), w = l2 * (open ? 8f : 1f);
                    Add(ref q[u], px, py, pz, pd, w); Add(ref q[v], px, py, pz, pd, w);
                }
            }
            var start = new int[ng + 1]; var of = new int[nt * 3]; var best = new int[ng]; var cost = new float[ng]; var order = new int[ng]; var keys = new float[ng]; var move = new int[nv]; var gone = new int[ng]; var busy = new bool[ng];
            var ws = new List<int>(16); var wt = new List<int>(16); float lim = maxErr * maxErr;
            for (int pass = 0; pass < 60 && nt > target; pass++)
            {
                if (pass > 0) Edges();
                Array.Clear(start, 0, start.Length); for (int i = 0; i < nt * 3; i++) start[g[idx[i]] + 1]++;
                for (int i = 0; i < ng; i++) start[i + 1] += start[i]; var fill = gone; Array.Copy(start, fill, ng); for (int t = 0; t < nt; t++) for (int e = 0; e < 3; e++) of[fill[g[idx[t * 3 + e]]]++] = t;
                int n = 0;
                for (int a = 0; a < ng; a++)
                {
                    best[a] = -1; if (start[a] == start[a + 1]) continue; float bc = float.MaxValue; bool open = false;
                    for (int k = start[a]; k < start[a + 1] && !open; k++) for (int e = 0; e < 3; e++) { int u = g[idx[of[k] * 3 + e]], v = g[idx[of[k] * 3 + (e + 1) % 3]]; if ((u == a || v == a) && !edge.ContainsKey(Key(v, u))) { open = true; break; } }
                    for (int k = start[a]; k < start[a + 1]; k++) for (int e = 0; e < 3; e++)
                    {
                        int b = g[idx[of[k] * 3 + e]]; if (b == a || b == best[a]) continue;
                        if (open && edge.ContainsKey(Key(a, b)) && edge.ContainsKey(Key(b, a))) continue; // an outline only gets shorter along itself
                        float c = Eval(q[a], gp, b); if (c < bc) { if (!Partner(a, b, idx, g, start, of, ws, wt)) continue; bc = c; best[a] = b; }
                    }
                    if (best[a] >= 0 && bc <= lim) { keys[n] = bc; order[n++] = a; }
                }
                if (n == 0) break;
                Array.Sort(keys, order, 0, n);
                int need = nt - target, goal = Math.Min(n - 1, need / 2); float cap = MathF.Max(keys[goal] * 1.5f, 1e-12f); int saved = 0, done = 0;
                Array.Clear(busy, 0, ng); for (int i = 0; i < ng; i++) gone[i] = i; for (int i = 0; i < nv; i++) move[i] = i;
                for (int o = 0; o < n && saved < need; o++)
                {
                    if (keys[o] > cap) break; int a = order[o], b = best[a]; if (busy[a] || busy[b]) continue;
                    bool flip = false; int cut = 0;
                    for (int k = start[a]; k < start[a + 1] && !flip; k++)
                    {
                        int t = of[k] * 3, x = g[idx[t]], y = g[idx[t + 1]], z = g[idx[t + 2]]; if (x == b || y == b || z == b) { cut++; continue; }
                        x = gone[x]; y = gone[y]; z = gone[z]; Normal(gp, x, y, z, out float ax, out float ay, out float az);
                        Normal(gp, x == a ? b : x, y == a ? b : y, z == a ? b : z, out float bx, out float by, out float bz);
                        float dot = ax * bx + ay * by + az * bz; flip = dot <= 0.25f * MathF.Sqrt((ax * ax + ay * ay + az * az) * (bx * bx + by * by + bz * bz));
                    }
                    if (flip || !Partner(a, b, idx, g, start, of, ws, wt)) continue;
                    for (int i = 0; i < ws.Count; i++) move[ws[i]] = wt[i];
                    gone[a] = b; busy[a] = busy[b] = true; Sum(ref q[b], q[a]); saved += cut; done++; if (keys[o] > err) err = keys[o];
                }
                if (done == 0) break;
                for (int i = 0; i < nt * 3; i++) idx[i] = move[idx[i]];
                nt = Compact(idx, sub, nt, g);
            }
            outIdx = new int[nt * 3]; Array.Copy(idx, outIdx, nt * 3); outSub = new int[nt]; Array.Copy(sub, outSub, nt); err = MathF.Sqrt(err);
        }

        // Every corner standing in place a needs a neighbour in place b on its own side of a texture seam to turn into.
        private static bool Partner(int a, int b, int[] idx, int[] g, int[] start, int[] of, List<int> ws, List<int> wt)
        {
            ws.Clear(); wt.Clear();
            for (int k = start[a]; k < start[a + 1]; k++)
            {
                int t = of[k] * 3, w = -1, to = -1; for (int e = 0; e < 3; e++) { int i = idx[t + e]; if (g[i] == a) w = i; else if (g[i] == b) to = i; }
                int at = ws.IndexOf(w); if (at < 0) { ws.Add(w); wt.Add(to); } else if (wt[at] < 0) wt[at] = to;
            }
            for (int i = 0; i < wt.Count; i++) if (wt[i] < 0) return false;
            return true;
        }

        private static int Compact(int[] idx, int[] sub, int nt, int[] g)
        {
            int o = 0;
            for (int t = 0; t < nt; t++) { int a = idx[t * 3], b = idx[t * 3 + 1], c = idx[t * 3 + 2]; if (g[a] == g[b] || g[b] == g[c] || g[a] == g[c]) continue; idx[o * 3] = a; idx[o * 3 + 1] = b; idx[o * 3 + 2] = c; sub[o++] = sub[t]; }
            return o;
        }
        private static void Normal(float[] p, int a, int b, int c, out float x, out float y, out float z)
        {
            a *= 3; b *= 3; c *= 3; float ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
            x = uy * vz - uz * vy; y = uz * vx - ux * vz; z = ux * vy - uy * vx;
        }
        private static void Add(ref Q q, float x, float y, float z, float d, float w) { q.A += x * x * w; q.B += y * y * w; q.C += z * z * w; q.D += x * y * w; q.E += x * z * w; q.F += y * z * w; q.G += x * d * w; q.H += y * d * w; q.I += z * d * w; q.J += d * d * w; q.W += w; }
        private static void Sum(ref Q q, in Q o) { q.A += o.A; q.B += o.B; q.C += o.C; q.D += o.D; q.E += o.E; q.F += o.F; q.G += o.G; q.H += o.H; q.I += o.I; q.J += o.J; q.W += o.W; }
        private static float Eval(in Q q, float[] p, int b) // squared distance to all the surfaces it stood for
        {
            float x = p[b * 3], y = p[b * 3 + 1], z = p[b * 3 + 2]; if (q.W <= 0f) return 0f;
            float r = q.A * x * x + q.B * y * y + q.C * z * z + 2f * (q.D * x * y + q.E * x * z + q.F * y * z + q.G * x + q.H * y + q.I * z) + q.J; return MathF.Abs(r) / q.W;
        }
    }
}
