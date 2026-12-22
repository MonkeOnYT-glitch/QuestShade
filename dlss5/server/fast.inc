// QuestShade's own frame loop for the DLSS 5 worker (build_worker.bat puts it in). Same picture as the original loop, but:
//  - reading, the graphics card and writing overlap instead of waiting for each other
//  - DLSS can make the picture bigger first, so every DLSS 5 pass works on the bigger one. It needs sr\nvngx_dlss.dll and QS_BIGGER=1
//  - it gives up its rights (Windows "low integrity") before it hears anything about the video, and says so with one line, "RDY1"
//  - every pass runs inside the graphics card, the picture isn't sent out and back in between passes
#include <sddl.h>
#include <d3dcompiler.h>
#pragma comment(lib, "d3dcompiler.lib")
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

// DLSS upscaling. A game shakes its camera a little every frame and tells DLSS how far away everything is. A video has neither, and with that missing
// DLSS smears fine patterns away over time. So it starts fresh on every frame, and its clean edges are mixed with an ordinary sharp resize that keeps the
// patterns. Measured against real 1080p clips, that came out closer than DLSS alone or the resize alone.
static const char kMixer[] = R"(
Texture2D<float4> low : register(t0), dlss : register(t1), mid : register(t2);
RWTexture2D<unorm float4> outMid : register(u0), outEnd : register(u1);
cbuffer C : register(b0) { uint2 a; uint2 b; };
float L(float x) { x = abs(x); if (x < 1e-4) return 1; if (x >= 3) return 0; float p = 3.14159265 * x; return 3 * sin(p) * sin(p / 3) / (p * p); }
[numthreads(8, 8, 1)] void Mix(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= b)) return;
    float2 p = (id.xy + 0.5) * a / b - 0.5, f = frac(p); int2 at = (int2)floor(p); float3 sum = 0; float all = 0;
    for (int y = -2; y <= 3; ++y) for (int x = -2; x <= 3; ++x)
    { float w = L(x - f.x) * L(y - f.y); sum += w * low[clamp(at + int2(x, y), 0, int2(a) - 1)].rgb; all += w; }
    outMid[id.xy] = float4(saturate((sum / all + dlss[id.xy].rgb) * 0.5), 1);
}
[numthreads(8, 8, 1)] void Sharpen(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= b)) return;
    float3 sum = 0; float all = 0;
    for (int y = -3; y <= 3; ++y) for (int x = -3; x <= 3; ++x) { float w = exp(-0.5 * (x * x + y * y)); sum += w * mid[clamp(int2(id.xy) + int2(x, y), 0, int2(b) - 1)].rgb; all += w; }
    float3 c = mid[id.xy].rgb; outEnd[id.xy] = float4(saturate(c + 0.8 * (c - sum / all)), 1);
}
)";
struct Upscale
{
    bool on = false; UINT w = 0, hgt = 0, ow = 0, oh = 0;
    VideoTex color, depth; ID3D12Resource *dlss = nullptr, *mid = nullptr, *out = nullptr; NVSDK_NGX_Handle *f = nullptr;
    ID3D12RootSignature *root = nullptr; ID3D12PipelineState *mix = nullptr, *sharpen = nullptr; ID3D12DescriptorHeap *heap = nullptr;
};
static ID3D12PipelineState *Shader(ID3D12RootSignature *root, const char *name)
{
    ID3DBlob *code = nullptr, *err = nullptr; ID3D12PipelineState *p = nullptr;
    if (FAILED(D3DCompile(kMixer, sizeof(kMixer) - 1, nullptr, nullptr, nullptr, name, "cs_5_1", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &code, &err))) { Log("[qs] shader %s: %s", name, err ? static_cast<const char *>(err->GetBufferPointer()) : "?"); return nullptr; }
    D3D12_COMPUTE_PIPELINE_STATE_DESC d = {}; d.pRootSignature = root; d.CS = { code->GetBufferPointer(), code->GetBufferSize() };
    h.dev->CreateComputePipelineState(&d, __uuidof(ID3D12PipelineState), reinterpret_cast<void **>(&p)); return p;
}
static bool StartMixer(Upscale &u)
{
    D3D12_DESCRIPTOR_RANGE r[2] = {}; r[0].RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_SRV; r[0].NumDescriptors = 3; r[1].RangeType = D3D12_DESCRIPTOR_RANGE_TYPE_UAV; r[1].NumDescriptors = 2; r[1].OffsetInDescriptorsFromTableStart = 3;
    D3D12_ROOT_PARAMETER p[2] = {}; p[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE; p[0].DescriptorTable = { 2, r }; p[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS; p[1].Constants = { 0, 0, 4 };
    D3D12_ROOT_SIGNATURE_DESC d = {}; d.NumParameters = 2; d.pParameters = p; ID3DBlob *b = nullptr, *e = nullptr;
    using Fn = HRESULT(WINAPI *)(const D3D12_ROOT_SIGNATURE_DESC *, D3D_ROOT_SIGNATURE_VERSION, ID3DBlob **, ID3DBlob **);
    const auto make = reinterpret_cast<Fn>(GetProcAddress(LoadLibraryW(L"d3d12.dll"), "D3D12SerializeRootSignature"));
    if (!make || FAILED(make(&d, D3D_ROOT_SIGNATURE_VERSION_1, &b, &e)) || FAILED(h.dev->CreateRootSignature(0, b->GetBufferPointer(), b->GetBufferSize(), __uuidof(ID3D12RootSignature), reinterpret_cast<void **>(&u.root)))) return false;
    u.mix = Shader(u.root, "Mix"); u.sharpen = Shader(u.root, "Sharpen"); if (!u.mix || !u.sharpen) return false;
    D3D12_DESCRIPTOR_HEAP_DESC hd = {}; hd.Type = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV; hd.NumDescriptors = 5; hd.Flags = D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE;
    if (FAILED(h.dev->CreateDescriptorHeap(&hd, __uuidof(ID3D12DescriptorHeap), reinterpret_cast<void **>(&u.heap)))) return false;
    D3D12_CPU_DESCRIPTOR_HANDLE at = u.heap->GetCPUDescriptorHandleForHeapStart(); const UINT step = h.dev->GetDescriptorHandleIncrementSize(hd.Type);
    for (ID3D12Resource *t : { u.color.tex, u.dlss, u.mid }) { h.dev->CreateShaderResourceView(t, nullptr, at); at.ptr += step; }
    for (ID3D12Resource *t : { u.mid, u.out }) { h.dev->CreateUnorderedAccessView(t, nullptr, nullptr, at); at.ptr += step; }
    return true;
}
constexpr D3D12_RESOURCE_STATES kRead = static_cast<D3D12_RESOURCE_STATES>(D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_COPY_SOURCE);

// Loaded by hand, like DLSS 5, and before the rights are gone: without them NVIDIA's startup stalls for 7 seconds. In its own folder, or it would load for photos too.
static PFN_NR_Create g_sr_create; static PFN_NR_Evaluate g_sr_evaluate;
static bool LoadUpscaler()
{
    wchar_t dir[MAX_PATH] = {}; GetModuleFileNameW(nullptr, dir, MAX_PATH); if (wchar_t *e = wcsrchr(dir, L'\\')) e[1] = 0;
    const HMODULE m = LoadLibraryW((std::wstring(dir) + L"sr\\nvngx_dlss.dll").c_str());
    if (!m) { Log("[qs] no sr\\nvngx_dlss.dll: %lu", GetLastError()); return false; }
    const auto init = reinterpret_cast<PFN_NR_InitExt>(GetProcAddress(m, "NVSDK_NGX_D3D12_Init_Ext"));
    g_sr_create = reinterpret_cast<PFN_NR_Create>(GetProcAddress(m, "NVSDK_NGX_D3D12_CreateFeature")); g_sr_evaluate = reinterpret_cast<PFN_NR_Evaluate>(GetProcAddress(m, "NVSDK_NGX_D3D12_EvaluateFeature"));
    if (!init || !g_sr_create || !g_sr_evaluate) return false;
    const NVSDK_NGX_Result r = init(0x1000000ULL, dir, h.dev, NVSDK_NGX_Version_API, h.params); if (NVSDK_NGX_FAILED(r)) Log("[qs] DLSS init 0x%08X", r);
    return NVSDK_NGX_SUCCEED(r);
}
static bool DropRights()
{
    HANDLE t = nullptr; PSID sid = nullptr; TOKEN_MANDATORY_LABEL l = {};
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_DEFAULT | TOKEN_QUERY, &t) || !ConvertStringSidToSidW(L"S-1-16-4096", &sid)) return false;
    l.Label.Sid = sid; l.Label.Attributes = SE_GROUP_INTEGRITY;
    return SetTokenInformation(t, TokenIntegrityLevel, &l, sizeof(l) + GetLengthSid(sid)) != 0;
}
static NVSDK_NGX_Result CreateUpscale(NVSDK_NGX_Handle **f, DWORD *code)
{
    __try { return g_sr_create(h.list, NVSDK_NGX_Feature_SuperSampling, h.params, f); }
    __except (EXCEPTION_EXECUTE_HANDLER) { *code = GetExceptionCode(); return static_cast<NVSDK_NGX_Result>(0x7FFFFFFF); }
}

static bool StartUpscale(Upscale &u, UINT w, UINT hgt, const VideoState &v)
{
    u.w = w; u.hgt = hgt; u.ow = v.w; u.oh = v.hgt;
    if (!CreateVideoTex(u.color, w, hgt, DXGI_FORMAT_R8G8B8A8_UNORM, w * 4) || !CreateVideoTex(u.depth, w, hgt, DXGI_FORMAT_R32_FLOAT, w * 4)) return false;
    D3D12_RESOURCE_DESC d = v.output->GetDesc(); D3D12_HEAP_PROPERTIES hp = {}; hp.Type = D3D12_HEAP_TYPE_DEFAULT;
    for (ID3D12Resource **t : { &u.dlss, &u.mid, &u.out })
        if (FAILED(h.dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, nullptr, __uuidof(ID3D12Resource), reinterpret_cast<void **>(t)))) return false;
    if (!StartMixer(u)) { Log("[qs] the mixer didn't start"); return false; }
    BYTE *z = nullptr; if (FAILED(u.depth.upload->Map(0, nullptr, reinterpret_cast<void **>(&z)))) return false;
    for (UINT y = 0; y < hgt; ++y) for (UINT x = 0; x < w; ++x) reinterpret_cast<float *>(z + size_t(y) * u.depth.fp.Footprint.RowPitch)[x] = 0.5f;
    u.depth.upload->Unmap(0, nullptr);
    const unsigned preset = NVSDK_NGX_DLSS_Hint_Render_Preset_M;      // the best one of J, K, E, L and M for this
    if (!BeginCommands()) return false;
    Copy(u.depth.upload, u.depth.fp, u.depth.tex, true);
    D3D12_RESOURCE_BARRIER b = Transition(u.depth.tex, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE); h.list->ResourceBarrier(1, &b);
    h.params->Reset();
    for (const char *n : { "DLAA", "Quality", "Balanced", "Performance", "UltraPerformance" }) h.params->Set((std::string("DLSS.Hint.Render.Preset.") + n).c_str(), preset);
    const float times = float(v.w) / w; auto *p = h.params;
    p->Set("CreationNodeMask", 1u); p->Set("VisibilityNodeMask", 1u); p->Set("Width", w); p->Set("Height", hgt); p->Set("OutWidth", v.w); p->Set("OutHeight", v.hgt);
    p->Set("PerfQualityValue", int(times < 1.6f ? NVSDK_NGX_PerfQuality_Value_MaxQuality : times < 1.85f ? NVSDK_NGX_PerfQuality_Value_Balanced : times < 2.5f ? NVSDK_NGX_PerfQuality_Value_MaxPerf : NVSDK_NGX_PerfQuality_Value_UltraPerformance));
    p->Set("DLSS.Feature.Create.Flags", 0); p->Set("DLSS.Enable.Output.Subrects", 0);      // ordinary colours, motion as fine as the finished picture
    DWORD code = 0; const NVSDK_NGX_Result r = CreateUpscale(&u.f, &code);
    if (code != 0 || NVSDK_NGX_FAILED(r) || u.f == nullptr) { AbortCommands(); Log("[qs] DLSS upscaling didn't start: 0x%08X, exception 0x%08X", r, code); return false; }
    if (!WaitFenceValue(h.fence, EndCommands(), 60000)) return false;
    Log("[qs] DLSS makes %ux%u into %ux%u, preset %u", w, hgt, v.w, v.hgt, preset); u.on = true; return true;
}
static NVSDK_NGX_Result EvalUpscale(NVSDK_NGX_Handle *f, DWORD *code)
{
    __try { return g_sr_evaluate(h.list, f, h.params, nullptr); }
    __except (EXCEPTION_EXECUTE_HANDLER) { *code = GetExceptionCode(); return static_cast<NVSDK_NGX_Result>(0x7FFFFFFF); }
}
static bool DoUpscale(Upscale &u, VideoState &v)
{
    auto *p = h.params; p->Reset();
    p->Set("Color", u.color.tex); p->Set("Output", u.dlss); p->Set("Depth", u.depth.tex); p->Set("MotionVectors", v.mv.tex);
    p->Set("DLSS.Render.Subrect.Dimensions.Width", u.w); p->Set("DLSS.Render.Subrect.Dimensions.Height", u.hgt); p->Set("Reset", 1);
    for (const char *n : { "Jitter.Offset.X", "Jitter.Offset.Y", "Sharpness" }) p->Set(n, 0.0f);
    for (const char *n : { "MV.Scale.X", "MV.Scale.Y", "DLSS.Pre.Exposure", "DLSS.Exposure.Scale" }) p->Set(n, 1.0f);
    DWORD code = 0; const NVSDK_NGX_Result r = EvalUpscale(u.f, &code);
    if (code != 0 || NVSDK_NGX_FAILED(r)) { Log("[qs] DLSS upscaling failed 0x%08X, exception 0x%08X", r, code); return false; }
    const auto turn = [](ID3D12Resource *t) { D3D12_RESOURCE_BARRIER b = Transition(t, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, kRead); h.list->ResourceBarrier(1, &b); };
    const UINT sizes[4] = { u.w, u.hgt, u.ow, u.oh };
    turn(u.dlss); h.list->SetDescriptorHeaps(1, &u.heap); h.list->SetComputeRootSignature(u.root);
    h.list->SetComputeRootDescriptorTable(0, u.heap->GetGPUDescriptorHandleForHeapStart()); h.list->SetComputeRoot32BitConstants(1, 4, sizes, 0);
    h.list->SetPipelineState(u.mix); h.list->Dispatch((u.ow + 7) / 8, (u.oh + 7) / 8, 1); turn(u.mid);
    h.list->SetPipelineState(u.sharpen); h.list->Dispatch((u.ow + 7) / 8, (u.oh + 7) / 8, 1); turn(u.out);
    return true;
}
static void UpscaleDone(Upscale &u)
{
    for (ID3D12Resource *t : { u.dlss, u.mid, u.out }) { D3D12_RESOURCE_BARRIER b = Transition(t, kRead, D3D12_RESOURCE_STATE_UNORDERED_ACCESS); h.list->ResourceBarrier(1, &b); }
}

// Records one trip through every pass. The last picture ends up in c.out.back(), ready to be copied from.
static bool Passes(VideoState &v, Chain &c, int reset, ID3D12Resource *in)
{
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
    char env[8] = {}; const bool canGrow = GetEnvironmentVariableA("QS_BIGGER", env, sizeof(env)) != 0;
    if (canGrow && !LoadUpscaler()) return 11;
    if (!DropRights()) { Log("[qs] couldn't give up its rights"); return 12; }
    if (!WriteAll(out, "RDY1", 4)) return 10;
    uint32_t extra[3] = {}; VideoHeader vh = {};     // passes, finished width, finished height
    if (!ReadAll(in, extra, sizeof(extra)) || !ReadAll(in, &vh, sizeof(vh)) || vh.magic != VIDEO_MAGIC || vh.width < 64 || vh.height < 64 || vh.width > 7680 || vh.height > 4320)
    { Log("[qs] bad stream header"); return 2; }
    g_video_options = vh;
    const int passes = int((std::min)(6u, (std::max)(1u, extra[0])));
    const UINT ow = extra[1], oh = extra[2];
    if (ow < vh.width || oh < vh.height || ow > 7680 || oh > 4320 || (!canGrow && (ow != vh.width || oh != vh.height))) { Log("[qs] bad size %ux%u", ow, oh); return 2; }

    VideoState v; Chain c; Upscale u; Slot slot[kSlots];
    if (!CreateVideoResources(v, ow, oh)) { Log("[qs] out of video memory"); return 3; }
    if ((ow != vh.width || oh != vh.height) && !StartUpscale(u, vh.width, vh.height, v)) return 11;
    VideoTex &color = u.on ? u.color : v.color; ID3D12Resource *bigger = u.on ? u.out : v.color.tex;
    const UINT iw = vh.width, ih = vh.height, pics = u.on ? 2 : 1;      // with upscaling, the bigger picture without DLSS 5 goes back too: faces and colours are taken from it
    const int flags = NVSDK_NGX_DLSS_Feature_Flags_MVLowRes | NVSDK_NGX_DLSS_Feature_Flags_AutoExposure | NVSDK_NGX_DLSS_Feature_Flags_DepthInverted;
    for (int k = 0; k < passes; ++k)
    {
        NVSDK_NGX_Result r = NVSDK_NGX_Result_Fail; h.feature = nullptr;
        if (!CreateFeature(ow, oh, flags, &r)) { Log("[qs] DLSS 5 didn't start for pass %d: 0x%08X", k, r); return 4; }
        c.f.push_back(h.feature);
        ID3D12Resource *t = k == 0 ? v.output : nullptr;
        if (k > 0)
        {
            D3D12_RESOURCE_DESC d = v.output->GetDesc(); D3D12_HEAP_PROPERTIES hp = {}; hp.Type = D3D12_HEAP_TYPE_DEFAULT;
            if (FAILED(h.dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAG_NONE, &d, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, nullptr, __uuidof(ID3D12Resource), reinterpret_cast<void **>(&t)))) return 3;
        }
        c.out.push_back(t);
    }
    const UINT row = v.w * 4, irow = iw * 4, cp = color.fp.Footprint.RowPitch, mp = v.mv.fp.Footprint.RowPitch, op = v.out_fp.Footprint.RowPitch;
    Line empty, full, done;
    for (int i = 0; i < kSlots; ++i)
    {
        Slot &s = slot[i];
        if (!Buffer(D3D12_HEAP_TYPE_UPLOAD, UINT64(cp) * ih, &s.up_color, &s.p_color) || !Buffer(D3D12_HEAP_TYPE_UPLOAD, UINT64(mp) * v.hgt, &s.up_mv, &s.p_mv) ||
            !Buffer(D3D12_HEAP_TYPE_READBACK, UINT64(op) * v.hgt * pics, &s.back, &s.p_back)) { Log("[qs] out of memory"); return 3; }
        empty.put(i);
    }

    std::thread reader([&] {
        std::vector<BYTE> tmp;
        for (int i; (i = empty.get()) >= 0;)
        {
            Slot &s = slot[i];
            s.end = !ReadAll(in, &s.fh, sizeof(s.fh)) || s.fh.magic != FRAME_MAGIC || !ReadPicture(in, s.p_color, cp, irow, ih, tmp) || !ReadPicture(in, s.p_mv, mp, row, v.hgt, tmp);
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
            VideoResultHeader r = { OUT_MAGIC, s.fh.index, 1u, row * v.hgt * pics, s.result, s.fh.pts };
            bool ok = WriteAll(out, &r, sizeof(r));
            if (op == row) ok = ok && WriteAll(out, s.p_back, size_t(row) * v.hgt * pics);
            else
            {
                static std::vector<BYTE> tmp; tmp.resize(size_t(row) * v.hgt * pics);
                for (UINT y = 0; y < v.hgt * pics; ++y) memcpy(tmp.data() + size_t(y) * row, s.p_back + size_t(y) * op, row);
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
            D3D12_RESOURCE_BARRIER pre[] = { Transition(color.tex, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_DEST),
                                             Transition(v.mv.tex, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, D3D12_RESOURCE_STATE_COPY_DEST) };
            h.list->ResourceBarrier(2, pre);
        }
        Copy(s.up_color, color.fp, color.tex, true); Copy(s.up_mv, v.mv.fp, v.mv.tex, true);
        D3D12_RESOURCE_BARRIER post[] = { Transition(color.tex, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE),
                                          Transition(v.mv.tex, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE) };
        h.list->ResourceBarrier(2, post);
        if (first)
        {
            // DLSS 5 needs a moment on the first picture before it settles.
            for (uint32_t n = (std::min)(240u, (std::max)(1u, vh.warmup)), k = 0; k < n; ++k)
            {
                if ((u.on && !DoUpscale(u, v)) || !Passes(v, c, k == 0, bigger)) { AbortCommands(); bad = 7; break; }
                PassesDone(c); if (u.on) UpscaleDone(u);
                const UINT64 f = EndCommands();
                if (!WaitFenceValue(h.fence, f, 60000) || !BeginCommands()) { bad = 7; break; }
            }
            if (bad) break;
        }
        if ((u.on && !DoUpscale(u, v)) || !Passes(v, c, first || s.fh.reset, bigger)) { AbortCommands(); bad = 9; break; }
        Copy(s.back, v.out_fp, c.out.back(), false);
        if (u.on) { D3D12_PLACED_SUBRESOURCE_FOOTPRINT second = v.out_fp; second.Offset = UINT64(op) * v.hgt; Copy(s.back, second, u.out, false); UpscaleDone(u); }
        PassesDone(c);
        s.result = g_last_eval_result; s.fence = EndCommands(); first = false;
        done.put(i);
    }
    done.close(); writer.join(); empty.close();
    Log("[qs] finished, code %d", bad);
    fflush(nullptr); ExitProcess(bad);      // the reader may still be waiting on the pipe
}
