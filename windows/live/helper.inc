// Live DLSS 5, the half that runs DLSS 5: goes into the DLSS 5 worker (it starts like for a video) and is used with --live <name> <game's pid>.
// It opens the pictures the game shares (game.cpp), and for each new one: copy it in, DLSS 5, copy the result back. It ends with the game.
namespace live
{
struct Board    // settings and news, shared with src/Live.cs. Every entry is 4 bytes
{
    LONG state, width, height, quit;            // state: 0 starting, 1 running, below 0 it didn't work
    float intensity, tone, structure, skin;
    uint32_t style, mask; LONG reset[3]; LONG count;
};
template <class T> static bool Open(const wchar_t *base, const wchar_t *what, int i, T **to)
{
    wchar_t n[160]; if (i < 0) swprintf_s(n, L"%s-%s", base, what); else swprintf_s(n, L"%s-%s%d", base, what, i);
    HANDLE a = nullptr; HRESULT r = h.dev->OpenSharedHandleByName(n, GENERIC_ALL, &a);
    if (SUCCEEDED(r)) { r = h.dev->OpenSharedHandle(a, __uuidof(T), reinterpret_cast<void **>(to)); CloseHandle(a); }
    if (FAILED(r)) Log("[live] %ls: 0x%08X", n, r);
    return SUCCEEDED(r);
}
}
static int RunLive(const wchar_t *base, DWORD pid)
{
    using namespace live;
    HANDLE game = OpenProcess(SYNCHRONIZE, FALSE, pid);
    wchar_t bn[160]; swprintf_s(bn, L"%s-board", base);
    HANDLE m = OpenFileMappingW(FILE_MAP_ALL_ACCESS, FALSE, bn); volatile Board *b = m ? static_cast<volatile Board *>(MapViewOfFile(m, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(Board))) : nullptr;
    if (!game || !b) { Log("[live] no game"); return 20; }
    if (!InitDisguise() || !InitNgx()) { b->state = -1; return 21; }
    const UINT w = b->width, hgt = b->height; if (w < 128 || hgt < 128 || w > 4096 || hgt > 4096) { b->state = -2; return 22; }
    ID3D12Resource *in[3] = {}, *mv[3] = {}, *out[3] = {}; ID3D12Fence *go = nullptr, *done = nullptr;
    for (int i = 0; i < 3; ++i) if (!Open(base, L"in", i, &in[i]) || !Open(base, L"mv", i, &mv[i]) || !Open(base, L"out", i, &out[i])) { b->state = -3; return 23; }
    if (!Open(base, L"go", -1, &go) || !Open(base, L"done", -1, &done)) { b->state = -3; return 23; }
    VideoState v; fast::Chain c; NVSDK_NGX_Result r = NVSDK_NGX_Result_Fail;
    if (!CreateVideoResources(v, w, hgt)) { b->state = -4; return 24; }
    if (!CreateFeature(w, hgt, 0, &r)) { Log("[live] DLSS 5 didn't start: 0x%08X", r); b->state = -5; return 25; }
    c.f.push_back(h.feature); c.out.push_back(v.output);
    const D3D12_RESOURCE_STATES srv = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE, dst = D3D12_RESOURCE_STATE_COPY_DEST;
    HANDLE ev = CreateEventW(nullptr, FALSE, FALSE, nullptr), on[2] = { ev, game }; b->state = 1; Log("[live] running, %ux%u", w, hgt);
    for (UINT64 n = 1;; ++n)
    {
        if (go->GetCompletedValue() < n)
        {
            go->SetEventOnCompletion(n, ev);
            while (go->GetCompletedValue() < n) { const DWORD x = WaitForMultipleObjects(2, on, FALSE, 250); if (x == WAIT_OBJECT_0 + 1 || b->quit) { Log("[live] finished after %llu", n - 1); return 0; } }
        }
        if (b->quit || go->GetCompletedValue() == UINT64_MAX) return 0;
        const int s = int(n % 3);
        g_video_options.intensity = b->intensity; g_video_options.local_tone = b->tone; g_video_options.local_structure = b->structure; g_video_options.skin_structure = b->skin;
        g_video_options.style = b->style; g_video_options.auto_mask = b->mask; g_video_options.ui_correction = 0;
        if (!BeginCommands()) { b->state = -6; return 26; }
        if (n > 1) { D3D12_RESOURCE_BARRIER x[] = { Transition(v.color.tex, srv, dst), Transition(v.mv.tex, srv, dst) }; h.list->ResourceBarrier(2, x); }
        h.list->CopyResource(v.color.tex, in[s]); h.list->CopyResource(v.mv.tex, mv[s]);
        { D3D12_RESOURCE_BARRIER x[] = { Transition(v.color.tex, dst, srv), Transition(v.mv.tex, dst, srv) }; h.list->ResourceBarrier(2, x); }
        if (!fast::Passes(v, c, n == 1 || b->reset[s], v.color.tex)) { AbortCommands(); b->state = -7; return 27; }
        h.list->CopyResource(out[s], c.out[0]); fast::PassesDone(c);
        EndCommands(); h.queue->Signal(done, n); b->count = LONG(n);
    }
}
