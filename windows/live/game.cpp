// Live DLSS 5, the half that sits in the game (src/Live.cs calls it). It only copies pictures between Unity and the three shared sets that the helper
// (helper.inc, a program of its own) reads and writes. It never waits for the helper, so the game can't hang or go down with it.
// Built with: cl /nologo /O1 /GS- /LD game.cpp /link d3d11.lib kernel32.lib /OUT:live_game.dll
#include <windows.h>
#include <d3d11_4.h>
#include <stdint.h>
#define OUTSIDE extern "C" __declspec(dllexport)
static const int kSets = 3;
static ID3D11Device *dev; static ID3D11DeviceContext4 *ctx;
static ID3D11Texture2D *in[kSets], *mv[kSets], *out[kSets]; static HANDLE names[kSets * 3 + 2];
static ID3D11Fence *fin, *fout;
static ID3D11Resource *uIn[kSets], *uMv, *uOut; static CRITICAL_SECTION gate; static bool gateMade;
template <class T> static void Drop(T *&p) { if (p) p->Release(); p = nullptr; }

OUTSIDE void QsStop()
{
    if (!gateMade) return;
    EnterCriticalSection(&gate);
    for (int i = 0; i < kSets; ++i) { Drop(in[i]); Drop(mv[i]); Drop(out[i]); Drop(uIn[i]); }
    Drop(uMv); Drop(uOut); Drop(fin); Drop(fout); Drop(ctx); Drop(dev);
    for (HANDLE &n : names) { if (n) CloseHandle(n); n = nullptr; }
    LeaveCriticalSection(&gate);
}
static HRESULT Share(ID3D11Texture2D **t, UINT w, UINT h, DXGI_FORMAT f, const wchar_t *base, const wchar_t *what, int i, HANDLE *keep)
{
    D3D11_TEXTURE2D_DESC d = {}; d.Width = w; d.Height = h; d.MipLevels = d.ArraySize = 1; d.Format = f; d.SampleDesc.Count = 1;
    d.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET; d.MiscFlags = D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE;
    HRESULT r = dev->CreateTexture2D(&d, nullptr, t); if (FAILED(r)) return r;
    IDXGIResource1 *x = nullptr; r = (*t)->QueryInterface(__uuidof(IDXGIResource1), (void **)&x); if (FAILED(r)) return r;
    wchar_t n[128]; wsprintfW(n, L"%s-%s%d", base, what, i);
    r = x->CreateSharedHandle(nullptr, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, n, keep); x->Release(); return r;
}
// unity: three pictures to read, the movement, and the one to write. 0 = fine
OUTSIDE int QsStart(void **unity, UINT w, UINT h, const wchar_t *base)
{
    if (!gateMade) { InitializeCriticalSection(&gate); gateMade = true; }
    QsStop(); EnterCriticalSection(&gate);
    HRESULT r = E_FAIL; ID3D11Device5 *d5 = nullptr; ID3D11DeviceContext *c = nullptr;
    do
    {
        for (int i = 0; i < kSets; ++i) { uIn[i] = (ID3D11Resource *)unity[i]; uIn[i]->AddRef(); }
        uMv = (ID3D11Resource *)unity[3]; uMv->AddRef(); uOut = (ID3D11Resource *)unity[4]; uOut->AddRef();
        uOut->GetDevice(&dev); dev->GetImmediateContext(&c);
        if (FAILED(r = c->QueryInterface(__uuidof(ID3D11DeviceContext4), (void **)&ctx)) || FAILED(r = dev->QueryInterface(__uuidof(ID3D11Device5), (void **)&d5))) break;
        int k = 0;
        for (int i = 0; i < kSets && SUCCEEDED(r); ++i)
        {
            if (FAILED(r = Share(&in[i], w, h, DXGI_FORMAT_R8G8B8A8_UNORM, base, L"in", i, &names[k++]))) break;
            if (FAILED(r = Share(&mv[i], w, h, DXGI_FORMAT_R16G16_FLOAT, base, L"mv", i, &names[k++]))) break;
            r = Share(&out[i], w, h, DXGI_FORMAT_R8G8B8A8_UNORM, base, L"out", i, &names[k++]);
        }
        if (FAILED(r)) break;
        wchar_t n[128];
        if (FAILED(r = d5->CreateFence(0, D3D11_FENCE_FLAG_SHARED, __uuidof(ID3D11Fence), (void **)&fin)) || FAILED(r = d5->CreateFence(0, D3D11_FENCE_FLAG_SHARED, __uuidof(ID3D11Fence), (void **)&fout))) break;
        wsprintfW(n, L"%s-go", base); if (FAILED(r = fin->CreateSharedHandle(nullptr, GENERIC_ALL, n, &names[k++]))) break;
        wsprintfW(n, L"%s-done", base); r = fout->CreateSharedHandle(nullptr, GENERIC_ALL, n, &names[k++]);
    } while (false);
    Drop(d5); Drop(c); LeaveCriticalSection(&gate);
    if (FAILED(r)) { QsStop(); return (int)r; }
    return 0;
}
// The newest picture the helper has finished (they're numbered from 1).
OUTSIDE int QsDone() { int n = 0; if (gateMade) { EnterCriticalSection(&gate); if (fout) { UINT64 v = fout->GetCompletedValue(); n = v > 0x7FFFFFFF ? -1 : (int)v; } LeaveCriticalSection(&gate); } return n; }

// On Unity's drawing thread
static void __stdcall Send(int n)
{
    EnterCriticalSection(&gate);
    if (ctx && n > 0) { int s = n % kSets; ctx->CopyResource(in[s], uIn[s]); ctx->CopyResource(mv[s], uMv); ctx->Signal(fin, (UINT64)n); ctx->Flush(); }
    LeaveCriticalSection(&gate);
}
static void __stdcall Fetch(int n) { EnterCriticalSection(&gate); if (ctx && n > 0) ctx->CopyResource(uOut, out[n % kSets]); LeaveCriticalSection(&gate); }
OUTSIDE void *QsSend() { return (void *)&Send; }
OUTSIDE void *QsFetch() { return (void *)&Fetch; }
