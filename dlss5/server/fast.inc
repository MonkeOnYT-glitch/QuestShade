// QuestShade's own frame loop for the DLSS 5 worker (build_worker.bat puts it in). Same picture as the original loop, but:
//  - reading, the graphics card and writing overlap instead of waiting for each other
//  - every pass runs inside the graphics card, the picture isn't sent out and back in between passes
#include <condition_variable>
#include <deque>
#include <mutex>
#include <thread>

namespace fast
{
constexpr int kSlots = 3;       // frames on their way at once (never more than the command ring, Host::kFrames)
struct Slot
{
    ID3D12Resource *up_color = nullptr, *up_mv = nullptr, *back = nullptr;
    BYTE *p_color = nullptr, *p_mv = nullptr, *p_back = nullptr;
    VideoFrameHeader fh = {}; UINT64 fence = 0; uint32_t result = 1; bool end = false;
};
struct Line     // slots waiting for the next step
{
    std::mutex m; std::condition_variable cv; std::deque<int> q; bool shut = false;
    void put(int i) { { std::lock_guard<std::mutex> l(m); q.push_back(i); } cv.notify_one(); }
    int get() { std::unique_lock<std::mutex> l(m); cv.wait(l, [&] { return !q.empty() || shut; }); if (q.empty()) return -1; int i = q.front(); q.pop_front(); return i; }
    void close() { { std::lock_guard<std::mutex> l(m); shut = true; } cv.notify_all(); }
};

static bool Buffer(D3D12_HEAP_TYPE type, UINT64 size, ID3D12Resource **r, BYTE **p)
{
    D3D12_HEAP_PROPERTIES hp = {}; hp.Type = type;
    D3D12_RESOURCE_DESC d = {}; d.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; d.Width = size; d.Height = 1; d.DepthOrArraySize = 1; d.MipLevels = 1;
    d.SampleDesc.Count = 1; d.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    return SUCCEEDED(h.dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &d, type == D3D12_HEAP_TYPE_UPLOAD ? D3D12_RESOURCE_STATE_GENERIC_READ : D3D12_RESOURCE_STATE_COPY_DEST,
        nullptr, __uuidof(ID3D12Resource), reinterpret_cast<void **>(r))) && SUCCEEDED((*r)->Map(0, nullptr, reinterpret_cast<void **>(p)));
}
static bool ReadAll(HANDLE f, void *p, size_t n)
{
    for (BYTE *b = static_cast<BYTE *>(p); n;) { DWORD got = 0; if (!ReadFile(f, b, static_cast<DWORD>((std::min)(n, size_t(1) << 26)), &got, nullptr) || !got) return false; b += got; n -= got; }
    return true;
}
static bool WriteAll(HANDLE f, const void *p, size_t n)
{
    for (const BYTE *b = static_cast<const BYTE *>(p); n;) { DWORD put = 0; if (!WriteFile(f, b, static_cast<DWORD>((std::min)(n, size_t(1) << 26)), &put, nullptr) || !put) return false; b += put; n -= put; }
    return true;
}
// One picture between the pipe and the memory the card reads. The card wants every row to start on a multiple of 256 bytes.
static bool ReadPicture(HANDLE f, BYTE *to, UINT pitch, UINT row, UINT rows, std::vector<BYTE> &tmp)
{
    if (pitch == row) return ReadAll(f, to, size_t(row) * rows);
    tmp.resize(size_t(row) * rows); if (!ReadAll(f, tmp.data(), tmp.size())) return false;
    for (UINT y = 0; y < rows; ++y) memcpy(to + size_t(y) * pitch, tmp.data() + size_t(y) * row, row);
    return true;
}

static void Copy(ID3D12Resource *buf, const D3D12_PLACED_SUBRESOURCE_FOOTPRINT &fp, ID3D12Resource *tex, bool up)
{
    D3D12_TEXTURE_COPY_LOCATION b = {}, t = {};
    b.pResource = buf; b.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT; b.PlacedFootprint = fp;
    t.pResource = tex; t.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    h.list->CopyTextureRegion(up ? &t : &b, 0, 0, 0, up ? &b : &t, nullptr);
}

static NVSDK_NGX_Result Eval(NVSDK_NGX_Handle *feature, DWORD *code)
{
    __try { return g_nr_evaluate(h.list, feature, h.params, nullptr); }
    __except (EXCEPTION_EXECUTE_HANDLER) { *code = GetExceptionCode(); return static_cast<NVSDK_NGX_Result>(0x7FFFFFFF); }
}

struct Chain { std::vector<NVSDK_NGX_Handle *> f; std::vector<ID3D12Resource *> out; };

// Records one trip through every pass. The last picture ends up in c.out.back(), ready to be copied from.
static bool Passes(VideoState &v, Chain &c, int reset)
{
    ID3D12Resource *in = v.color.tex;
    for (size_t k = 0; k < c.f.size(); ++k)
    {
        auto *p = h.params; const auto &o = g_video_options;
        p->Reset();
        p->Set("DLSSNR.Color", in); p->Set("DLSSNR.Output", c.out[k]); p->Set("DLSSNR.MVec", v.mv.tex);
        for (const char *n : { "DLSSNR.ColorSubrect", "DLSSNR.MVecSubrect", "DLSSNR.OutputSubrect" })
        {
            const std::string s(n);
            p->Set((s + "BaseX").c_str(), 0u); p->Set((s + "BaseY").c_str(), 0u); p->Set((s + "Width").c_str(), v.w); p->Set((s + "Height").c_str(), v.hgt);
        }
        p->Set("DLSSNR.MVecScaleX", 1.0f); p->Set("DLSSNR.MVecScaleY", 1.0f); p->Set("DLSSNR.Enabled", 1u); p->Set("DLSSNR.Reset", reset);
        p->Set("DLSSNR.Intensity", o.intensity); p->Set("DLSSNR.LocalToneStrength", o.local_tone); p->Set("DLSSNR.LocalStructureStrength", o.local_structure);
        p->Set("DLSSNR.SkinStructureStrength", o.skin_structure); p->Set("DLSSNR.UseAutoMask", o.auto_mask); p->Set("DLSSNR.Style", o.style); p->Set("DLSSNR.UICorrection", o.ui_correction);
        p->Set("DLSS.Pre.Exposure", 1.0f); p->Set("DLSS.Exposure.Scale", 1.0f);
        DWORD code = 0; const NVSDK_NGX_Result r = Eval(c.f[k], &code); g_last_eval_result = static_cast<uint32_t>(r);
        if (code != 0 || NVSDK_NGX_FAILED(r)) { Log("[qs] pass %u failed 0x%08X, exception 0x%08X", unsigned(k), r, code); return false; }
        const bool last = k + 1 == c.f.size();
        D3D12_RESOURCE_BARRIER b = Transition(c.out[k], D3D12_RESOURCE_STATE_UNORDERED_ACCESS, last ? D3D12_RESOURCE_STATE_COPY_SOURCE : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        h.list->ResourceBarrier(1, &b); in = c.out[k];
    }
    return true;
}
static void PassesDone(Chain &c)
{
    for (size_t k = 0; k < c.f.size(); ++k)
    {
        D3D12_RESOURCE_BARRIER b = Transition(c.out[k], k + 1 == c.f.size() ? D3D12_RESOURCE_STATE_COPY_SOURCE : D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        h.list->ResourceBarrier(1, &b);
    }
}
} // namespace fast

static int RunVideo()
{
    using namespace fast;
    const HANDLE in = GetStdHandle(STD_INPUT_HANDLE), out = GetStdHandle(STD_OUTPUT_HANDLE);
    VideoHeader vh = {};
    if (!ReadAll(in, &vh, sizeof(vh)) || vh.magic != VIDEO_MAGIC || vh.width < 64 || vh.height < 64 || vh.width > 7680 || vh.height > 4320)
    { Log("[qs] bad stream header"); return 2; }
    g_video_options = vh;
    char env[8] = {}; GetEnvironmentVariableA("QS_PASSES", env, sizeof(env));
    const int passes = (std::min)(6, (std::max)(1, atoi(env)));

    VideoState v; Chain c; Slot slot[kSlots];
    if (!CreateVideoResources(v, vh.width, vh.height)) { Log("[qs] out of video memory"); return 3; }
    const int flags = NVSDK_NGX_DLSS_Feature_Flags_MVLowRes | NVSDK_NGX_DLSS_Feature_Flags_AutoExposure | NVSDK_NGX_DLSS_Feature_Flags_DepthInverted;
    for (int k = 0; k < passes; ++k)
    {
        NVSDK_NGX_Result r = NVSDK_NGX_Result_Fail; h.feature = nullptr;
        if (!CreateFeature(vh.width, vh.height, flags, &r)) { Log("[qs] DLSS 5 didn't start for pass %d: 0x%08X", k, r); return 4; }
        c.f.push_back(h.feature);
        ID3D12Resource *t = k == 0 ? v.output : nullptr;
        if (k > 0)
        {
            D3D12_RESOURCE_DESC d = v.output->GetDesc(); D3D12_HEAP_PROPERTIES hp = {}; hp.Type = D3D12_HEAP_TYPE_DEFAULT;
            if (FAILED(h.dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, nullptr, __uuidof(ID3D12Resource), reinterpret_cast<void **>(&t)))) return 3;
        }
        c.out.push_back(t);
    }
    const UINT row = v.w * 4, cp = v.color.fp.Footprint.RowPitch, mp = v.mv.fp.Footprint.RowPitch, op = v.out_fp.Footprint.RowPitch;
    Line empty, full, done;
    for (int i = 0; i < kSlots; ++i)
    {
        Slot &s = slot[i];
        if (!Buffer(D3D12_HEAP_TYPE_UPLOAD, UINT64(cp) * v.hgt, &s.up_color, &s.p_color) || !Buffer(D3D12_HEAP_TYPE_UPLOAD, UINT64(mp) * v.hgt, &s.up_mv, &s.p_mv) ||
            !Buffer(D3D12_HEAP_TYPE_READBACK, UINT64(op) * v.hgt, &s.back, &s.p_back)) { Log("[qs] out of memory"); return 3; }
        empty.put(i);
    }

    std::thread reader([&] {
        std::vector<BYTE> tmp;
        for (int i; (i = empty.get()) >= 0;)
        {
            Slot &s = slot[i];
            s.end = !ReadAll(in, &s.fh, sizeof(s.fh)) || s.fh.magic != FRAME_MAGIC || !ReadPicture(in, s.p_color, cp, row, v.hgt, tmp) || !ReadPicture(in, s.p_mv, mp, row, v.hgt, tmp);
            full.put(i); if (s.end) return;
        }
    });
    int bad = 0;
    std::thread writer([&] {
        HANDLE ev = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        for (int i; (i = done.get()) >= 0;)
        {
            Slot &s = slot[i];
            if (h.fence->GetCompletedValue() < s.fence) { h.fence->SetEventOnCompletion(s.fence, ev); if (WaitForSingleObject(ev, 60000) != WAIT_OBJECT_0) { Log("[qs] the graphics card stopped answering"); ExitProcess(8); } }
            VideoResultHeader r = { OUT_MAGIC, s.fh.index, 1u, row * v.hgt, s.result, s.fh.pts };
            bool ok = WriteAll(out, &r, sizeof(r));
            if (op == row) ok = ok && WriteAll(out, s.p_back, size_t(row) * v.hgt);
            else
            {
                static std::vector<BYTE> tmp; tmp.resize(size_t(row) * v.hgt);
                for (UINT y = 0; y < v.hgt; ++y) memcpy(tmp.data() + size_t(y) * row, s.p_back + size_t(y) * op, row);
                ok = ok && WriteAll(out, tmp.data(), tmp.size());
            }
            if (!ok) ExitProcess(10);
            empty.put(i);
        }
    });

    bool first = true;
    for (int i; (i = full.get()) >= 0;)
    {
        Slot &s = slot[i];
        if (s.end) break;
        if (!BeginCommands()) { bad = 6; break; }
        if (!first)
        {
            D3D12_RESOURCE_BARRIER pre[] = { Transition(v.color.tex, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_DEST),
                                             Transition(v.mv.tex, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_DEST) };
            h.list->ResourceBarrier(2, pre);
        }
        Copy(s.up_color, v.color.fp, v.color.tex, true); Copy(s.up_mv, v.mv.fp, v.mv.tex, true);
        D3D12_RESOURCE_BARRIER post[] = { Transition(v.color.tex, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE),
                                          Transition(v.mv.tex, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE) };
        h.list->ResourceBarrier(2, post);
        if (first)
        {
            // DLSS 5 needs a moment on the first picture before it settles.
            for (uint32_t n = (std::min)(240u, (std::max)(1u, vh.warmup)), k = 0; k < n; ++k)
            {
                if (!Passes(v, c, k == 0)) { AbortCommands(); bad = 7; break; }
                PassesDone(c); const UINT64 f = EndCommands();
                if (!WaitFenceValue(h.fence, f, 60000) || !BeginCommands()) { bad = 7; break; }
            }
            if (bad) break;
        }
        if (!Passes(v, c, first || s.fh.reset)) { AbortCommands(); bad = 9; break; }
        Copy(s.back, v.out_fp, c.out.back(), false); PassesDone(c);
        s.result = g_last_eval_result; s.fence = EndCommands(); first = false;
        done.put(i);
    }
    done.close(); writer.join(); empty.close();
    Log("[qs] finished, code %d", bad);
    fflush(nullptr); ExitProcess(bad);      // the reader may still be waiting on the pipe
}
