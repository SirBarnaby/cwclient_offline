/* CWKexHdr.dll: sends CW Kex's finished HDR frame to the display.
 *
 * The game (Unity 4.1.5, Direct3D 11) owns a normal 8-bit swap chain and cannot be told to make an
 * HDR one. So the HDR picture gets a swap chain of its own: a child window that covers the game
 * window's client area, never takes the mouse or the keyboard, and shows a 16-bit float (scRGB)
 * flip-model swap chain. Windows' compositor sends that to an HDR display as HDR; 1.0 is 80 nits.
 *
 * CW Kex builds each frame in a half-float render texture and hands its native pointer over. Once a
 * frame this DLL copies that texture into the swap chain's back buffer and presents it. It does so
 * on Unity's render thread when Unity calls UnityRenderEvent (the DLL is then in <game>_Data\Plugins),
 * or straight from the caller when CW Kex calls KexHdr_Present after it has made sure the render
 * thread is idle.
 *
 * Nothing of the game or of Direct3D is hooked or patched: only public Direct3D 11 / DXGI calls on
 * the device the game already made.
 *
 * Build: i686-w64-mingw32-gcc -O2 -shared -static-libgcc -o CWKexHdr.dll CWKexHdr.c -ldxgi -luuid -lgdi32 -luser32
 */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_6.h>

#define KEX_API __declspec(dllexport) __cdecl
#define KEX_EVENT 0x4B584844 /* "KXHD" */

enum
{
    S_STARTED, S_PRESENTS, S_RENDER_EVENTS, S_DIRECT_PRESENTS, S_LAST_HR, S_FAILED_STEP, S_RENDER_THREAD_IS_OTHER,
    S_SET_DEVICE_CALLS, S_WIDTH, S_HEIGHT, S_SCRGB_SUPPORTED, S_DEVICE_TYPE, S_SIZE_MISMATCHES, S_COUNT
};

static LONG g_status[S_COUNT];
static CRITICAL_SECTION g_lock;
static BOOL g_lockReady;
static ID3D11Device *g_dev;
static ID3D11DeviceContext *g_ctx;
static IDXGISwapChain1 *g_sc;
static ID3D11Texture2D *g_frame;
static HWND g_parent, g_child;
static LONG_PTR g_parentStyle;
static BOOL g_parentStyleChanged;
static int g_wantW, g_wantH, g_scW, g_scH;
static DWORD g_mainThread;
static ATOM g_class;
static HINSTANCE g_module;

static const GUID kIID_IDXGIDevice = {0x54ec77fa, 0x1377, 0x44e6, {0x8c, 0x32, 0x88, 0xfd, 0x5f, 0x44, 0xc8, 0x4c}};
static const GUID kIID_IDXGIFactory1 = {0x770aae78, 0xf26f, 0x4dba, {0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87}};
static const GUID kIID_IDXGIFactory2 = {0x50c83a1c, 0xe072, 0x4c48, {0x87, 0xb0, 0x36, 0x30, 0xfa, 0x36, 0xa6, 0xd0}};
static const GUID kIID_IDXGISwapChain3 = {0x94d99bdb, 0xf1f8, 0x4ab0, {0xb2, 0x36, 0x7d, 0xa0, 0x17, 0x0e, 0xda, 0xb1}};
static const GUID kIID_IDXGIOutput6 = {0x068346e8, 0xaaec, 0x4b84, {0xad, 0xd7, 0x13, 0x7f, 0x51, 0x3f, 0x77, 0xa1}};
static const GUID kIID_ID3D11Texture2D = {0x6f15aaf2, 0xd208, 0x4e89, {0x9a, 0xb4, 0x48, 0x95, 0x35, 0xd3, 0x4f, 0x9c}};

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        InitializeCriticalSection(&g_lock);
        g_lockReady = TRUE;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}

/* True when p looks like a live Direct3D 11 object: its method table lies inside d3d11.dll. Keeps a
 * pointer that is something else (another engine version, another renderer) from being called. */
static BOOL IsD3D11Object(void *p)
{
    MEMORY_BASIC_INFORMATION mbi;
    HMODULE d3d = GetModuleHandleW(L"d3d11.dll");
    void *table;
    if (!p || !d3d) return FALSE;
    if (!VirtualQuery(p, &mbi, sizeof mbi) || mbi.State != MEM_COMMIT || (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return FALSE;
    table = *(void **)p;
    if (!table || !VirtualQuery(table, &mbi, sizeof mbi) || mbi.State != MEM_COMMIT) return FALSE;
    return mbi.AllocationBase == (void *)d3d;
}

static int Fail(int step, HRESULT hr)
{
    g_status[S_FAILED_STEP] = step;
    g_status[S_LAST_HR] = (LONG)hr;
    return -step;
}

static LRESULT CALLBACK ChildProc(HWND h, UINT msg, WPARAM w, LPARAM l)
{
    switch (msg)
    {
    case WM_NCHITTEST: return HTTRANSPARENT; /* the mouse belongs to the game window underneath */
    case WM_ERASEBKGND: return 1;
    case WM_PAINT: ValidateRect(h, NULL); return 0;
    case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
    }
    return DefWindowProcW(h, msg, w, l);
}

/* Copies the frame into the back buffer and presents. Runs on whichever thread owns the device context right now. */
static int PresentLocked(void)
{
    ID3D11Texture2D *back = NULL;
    D3D11_TEXTURE2D_DESC fd, bd;
    HRESULT hr;
    if (!g_sc || !g_frame || !g_ctx) return 0;
    if (g_wantW != g_scW || g_wantH != g_scH)
    {
        hr = IDXGISwapChain1_ResizeBuffers(g_sc, 0, (UINT)g_wantW, (UINT)g_wantH, DXGI_FORMAT_UNKNOWN, 0);
        if (FAILED(hr)) return Fail(20, hr);
        g_scW = g_wantW;
        g_scH = g_wantH;
        g_status[S_WIDTH] = g_scW;
        g_status[S_HEIGHT] = g_scH;
    }
    hr = IDXGISwapChain1_GetBuffer(g_sc, 0, &kIID_ID3D11Texture2D, (void **)&back);
    if (FAILED(hr)) return Fail(21, hr);
    ID3D11Texture2D_GetDesc(g_frame, &fd);
    ID3D11Texture2D_GetDesc(back, &bd);
    if (fd.Width == bd.Width && fd.Height == bd.Height && fd.SampleDesc.Count == 1
        && (fd.Format == DXGI_FORMAT_R16G16B16A16_FLOAT || fd.Format == DXGI_FORMAT_R16G16B16A16_TYPELESS))
    {
        ID3D11DeviceContext_CopyResource(g_ctx, (ID3D11Resource *)back, (ID3D11Resource *)g_frame);
        ID3D11Texture2D_Release(back);
        hr = IDXGISwapChain1_Present(g_sc, 0, 0);
        if (FAILED(hr)) return Fail(22, hr);
        InterlockedIncrement(&g_status[S_PRESENTS]);
        return 1;
    }
    ID3D11Texture2D_Release(back);
    InterlockedIncrement(&g_status[S_SIZE_MISMATCHES]);
    return 0;
}

/* Unity calls this when it loads the DLL from its Plugins folder, and again when the device goes away. */
void KEX_API UnitySetGraphicsDevice(void *device, int deviceType, int eventType)
{
    (void)device;
    (void)eventType;
    InterlockedIncrement(&g_status[S_SET_DEVICE_CALLS]);
    g_status[S_DEVICE_TYPE] = deviceType;
}

/* Unity calls this on its render thread for GL.IssuePluginEvent. */
void KEX_API UnityRenderEvent(int eventId)
{
    if (eventId != KEX_EVENT || !g_lockReady) return;
    InterlockedIncrement(&g_status[S_RENDER_EVENTS]);
    if (g_mainThread && GetCurrentThreadId() != g_mainThread) g_status[S_RENDER_THREAD_IS_OTHER] = 1;
    EnterCriticalSection(&g_lock);
    PresentLocked();
    LeaveCriticalSection(&g_lock);
}

int KEX_API KexHdr_EventId(void) { return KEX_EVENT; }

/* Present from the caller's thread. Only safe when the render thread is idle (or rendering is not threaded). */
int KEX_API KexHdr_Present(void)
{
    int r;
    if (!g_lockReady) return 0;
    EnterCriticalSection(&g_lock);
    r = PresentLocked();
    if (r > 0) InterlockedIncrement(&g_status[S_DIRECT_PRESENTS]);
    LeaveCriticalSection(&g_lock);
    return r;
}

/* The frame to show from now on (a half-float render texture's native pointer), or NULL for none. Main thread. */
void KEX_API KexHdr_SetFrame(void *texture, int width, int height)
{
    ID3D11Texture2D *tex = NULL, *old;
    if (!g_lockReady) return;
    if (texture && IsD3D11Object(texture)) IUnknown_QueryInterface((IUnknown *)texture, &kIID_ID3D11Texture2D, (void **)&tex);
    EnterCriticalSection(&g_lock);
    old = g_frame;
    g_frame = tex;
    if (tex && width > 0 && height > 0)
    {
        g_wantW = width;
        g_wantH = height;
    }
    LeaveCriticalSection(&g_lock);
    if (old) ID3D11Texture2D_Release(old);
    if (g_child && tex && width > 0 && height > 0)
    {
        RECT rc;
        GetClientRect(g_parent, &rc);
        SetWindowPos(g_child, HWND_TOP, 0, 0, rc.right - rc.left, rc.bottom - rc.top, SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }
}

/* Makes the child window and its swap chain over the game window. Main thread. 1 on success, minus the failed step otherwise. */
int KEX_API KexHdr_Start(void *gameWindow, void *texture, int width, int height)
{
    IDXGIDevice *dxgiDevice = NULL;
    IDXGIAdapter *adapter = NULL;
    IDXGIFactory2 *factory = NULL;
    IDXGISwapChain3 *sc3 = NULL;
    ID3D11Resource *res = (ID3D11Resource *)texture;
    DXGI_SWAP_CHAIN_DESC1 d;
    WNDCLASSW wc;
    RECT rc;
    HRESULT hr;
    UINT support = 0;

    if (!g_lockReady) return -1;
    if (g_status[S_STARTED]) return 1;
    if (!gameWindow || !texture || width <= 0 || height <= 0) return Fail(1, E_INVALIDARG);
    if (!IsD3D11Object(texture)) return Fail(9, E_POINTER);
    g_mainThread = GetCurrentThreadId();
    g_parent = (HWND)gameWindow;

    ID3D11Resource_GetDevice(res, &g_dev);
    if (!g_dev) return Fail(2, E_FAIL);
    ID3D11Device_GetImmediateContext(g_dev, &g_ctx);

    hr = ID3D11Device_QueryInterface(g_dev, &kIID_IDXGIDevice, (void **)&dxgiDevice);
    if (FAILED(hr)) return Fail(3, hr);
    hr = IDXGIDevice_GetAdapter(dxgiDevice, &adapter);
    IDXGIDevice_Release(dxgiDevice);
    if (FAILED(hr)) return Fail(4, hr);
    hr = IDXGIAdapter_GetParent(adapter, &kIID_IDXGIFactory2, (void **)&factory);
    IDXGIAdapter_Release(adapter);
    if (FAILED(hr)) return Fail(5, hr); /* Windows 7 without the platform update */

    if (!g_class)
    {
        ZeroMemory(&wc, sizeof wc);
        wc.lpfnWndProc = ChildProc;
        wc.hInstance = g_module;
        wc.lpszClassName = L"CWKexHdrView";
        g_class = RegisterClassW(&wc);
        if (!g_class) { IDXGIFactory2_Release(factory); return Fail(6, HRESULT_FROM_WIN32(GetLastError())); }
    }
    GetClientRect(g_parent, &rc);
    g_child = CreateWindowExW(WS_EX_NOPARENTNOTIFY | WS_EX_NOACTIVATE, L"CWKexHdrView", L"", WS_CHILD | WS_DISABLED,
                              0, 0, rc.right - rc.left, rc.bottom - rc.top, g_parent, NULL, g_module, NULL);
    if (!g_child) { IDXGIFactory2_Release(factory); return Fail(7, HRESULT_FROM_WIN32(GetLastError())); }

    ZeroMemory(&d, sizeof d);
    d.Width = (UINT)width;
    d.Height = (UINT)height;
    d.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
    d.SampleDesc.Count = 1;
    d.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    d.BufferCount = 2;
    d.Scaling = DXGI_SCALING_STRETCH;
    d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    d.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
    hr = IDXGIFactory2_CreateSwapChainForHwnd(factory, (IUnknown *)g_dev, g_child, &d, NULL, NULL, &g_sc);
    if (FAILED(hr))
    {
        d.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL; /* Windows 8.1 */
        hr = IDXGIFactory2_CreateSwapChainForHwnd(factory, (IUnknown *)g_dev, g_child, &d, NULL, NULL, &g_sc);
    }
    if (SUCCEEDED(hr)) IDXGIFactory2_MakeWindowAssociation(factory, g_child, DXGI_MWA_NO_WINDOW_CHANGES | DXGI_MWA_NO_ALT_ENTER);
    IDXGIFactory2_Release(factory);
    if (FAILED(hr))
    {
        DestroyWindow(g_child);
        g_child = NULL;
        return Fail(8, hr);
    }
    if (SUCCEEDED(IDXGISwapChain1_QueryInterface(g_sc, &kIID_IDXGISwapChain3, (void **)&sc3)))
    {
        if (SUCCEEDED(IDXGISwapChain3_CheckColorSpaceSupport(sc3, DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709, &support))
            && (support & DXGI_SWAP_CHAIN_COLOR_SPACE_SUPPORT_FLAG_PRESENT))
        {
            g_status[S_SCRGB_SUPPORTED] = SUCCEEDED(IDXGISwapChain3_SetColorSpace1(sc3, DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709)) ? 1 : 0;
        }
        IDXGISwapChain3_Release(sc3);
    }
    g_scW = g_wantW = width;
    g_scH = g_wantH = height;
    g_status[S_WIDTH] = width;
    g_status[S_HEIGHT] = height;

    /* The game's own picture must not be painted over the child. */
    g_parentStyle = GetWindowLongPtrW(g_parent, GWL_STYLE);
    if (!(g_parentStyle & WS_CLIPCHILDREN))
    {
        SetWindowLongPtrW(g_parent, GWL_STYLE, g_parentStyle | WS_CLIPCHILDREN);
        g_parentStyleChanged = TRUE;
    }
    g_status[S_STARTED] = 1;
    KexHdr_SetFrame(texture, width, height);
    ShowWindow(g_child, SW_SHOWNA);
    return 1;
}

/* Takes the child window and the swap chain away again; the game's own picture shows as before. Main thread. */
void KEX_API KexHdr_Stop(void)
{
    IDXGISwapChain1 *sc;
    ID3D11Texture2D *frame;
    if (!g_lockReady) return;
    EnterCriticalSection(&g_lock);
    sc = g_sc;
    frame = g_frame;
    g_sc = NULL;
    g_frame = NULL;
    g_status[S_STARTED] = 0;
    LeaveCriticalSection(&g_lock);
    if (frame) ID3D11Texture2D_Release(frame);
    if (sc) IDXGISwapChain1_Release(sc);
    if (g_child)
    {
        DestroyWindow(g_child);
        g_child = NULL;
    }
    if (g_parentStyleChanged && IsWindow(g_parent))
    {
        SetWindowLongPtrW(g_parent, GWL_STYLE, GetWindowLongPtrW(g_parent, GWL_STYLE) & ~(LONG_PTR)WS_CLIPCHILDREN);
        g_parentStyleChanged = FALSE;
        InvalidateRect(g_parent, NULL, FALSE);
    }
    if (g_ctx) { ID3D11DeviceContext_Release(g_ctx); g_ctx = NULL; }
    if (g_dev) { ID3D11Device_Release(g_dev); g_dev = NULL; }
}

/* Borderless full screen: the game window without its frame, exactly over its monitor. An HDR
 * picture cannot be shown in exclusive full screen (the game's own 8-bit swap chain owns the
 * display there), so CW Kex leaves that mode and calls this. on = 0 puts the frame back. Main thread. */
static LONG_PTR g_framedStyle;
static RECT g_framedRect;
static BOOL g_borderless;

int KEX_API KexHdr_Borderless(void *gameWindow, int on)
{
    HWND h = (HWND)gameWindow;
    MONITORINFO mi;
    if (!IsWindow(h)) return 0;
    if (on)
    {
        LONG_PTR style = GetWindowLongPtrW(h, GWL_STYLE);
        if (!g_borderless)
        {
            g_framedStyle = style;
            GetWindowRect(h, &g_framedRect);
        }
        mi.cbSize = sizeof mi;
        if (!GetMonitorInfoW(MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST), &mi)) return 0;
        SetWindowLongPtrW(h, GWL_STYLE, (style & ~(LONG_PTR)(WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU)) | WS_POPUP);
        SetWindowPos(h, NULL, mi.rcMonitor.left, mi.rcMonitor.top, mi.rcMonitor.right - mi.rcMonitor.left, mi.rcMonitor.bottom - mi.rcMonitor.top,
                     SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        g_borderless = TRUE;
        return 1;
    }
    if (g_borderless)
    {
        LONG_PTR keep = GetWindowLongPtrW(h, GWL_STYLE) & WS_CLIPCHILDREN;
        SetWindowLongPtrW(h, GWL_STYLE, (g_framedStyle & ~(LONG_PTR)WS_CLIPCHILDREN) | keep);
        SetWindowPos(h, NULL, g_framedRect.left, g_framedRect.top, g_framedRect.right - g_framedRect.left, g_framedRect.bottom - g_framedRect.top,
                     SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        g_borderless = FALSE;
    }
    return 1;
}

int KEX_API KexHdr_Status(int *out, int count)
{
    int i;
    for (i = 0; i < count && i < S_COUNT; i++) out[i] = (int)g_status[i];
    return S_COUNT;
}

/* Windows' "SDR content brightness" for the display called gdiName, in nits; 0 when it cannot be read. */
static int SdrWhiteNits(const WCHAR *gdiName)
{
    UINT32 paths = 0, modes = 0, i;
    DISPLAYCONFIG_PATH_INFO *p;
    DISPLAYCONFIG_MODE_INFO *m;
    int nits = 0;
    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &paths, &modes) != ERROR_SUCCESS || paths == 0) return 0;
    p = (DISPLAYCONFIG_PATH_INFO *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(*p) * paths);
    m = (DISPLAYCONFIG_MODE_INFO *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof(*m) * (modes ? modes : 1));
    if (p && m && QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &paths, p, &modes, m, NULL) == ERROR_SUCCESS)
    {
        for (i = 0; i < paths && nits == 0; i++)
        {
            DISPLAYCONFIG_SOURCE_DEVICE_NAME src;
            DISPLAYCONFIG_SDR_WHITE_LEVEL white;
            ZeroMemory(&src, sizeof src);
            src.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            src.header.size = sizeof src;
            src.header.adapterId = p[i].sourceInfo.adapterId;
            src.header.id = p[i].sourceInfo.id;
            if (DisplayConfigGetDeviceInfo(&src.header) != ERROR_SUCCESS || lstrcmpiW(src.viewGdiDeviceName, gdiName) != 0) continue;
            ZeroMemory(&white, sizeof white);
            white.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
            white.header.size = sizeof white;
            white.header.adapterId = p[i].targetInfo.adapterId;
            white.header.id = p[i].targetInfo.id;
            if (DisplayConfigGetDeviceInfo(&white.header) == ERROR_SUCCESS) nits = (int)(white.SDRWhiteLevel * 80 / 1000);
        }
    }
    if (p) HeapFree(GetProcessHeap(), 0, p);
    if (m) HeapFree(GetProcessHeap(), 0, m);
    return nits;
}

/* What the display under the game window can do.
 * out[0] 1 when Windows has HDR switched on for it, out[1] peak nits, out[2] full-frame peak nits,
 * out[3] black level in 1/10000 nit, out[4] bits per colour, out[5] Windows' SDR brightness in nits (0 unknown),
 * out[6] DXGI colour space. Returns 1 when the display was found. */
int KEX_API KexHdr_Display(void *gameWindow, int *out, int count)
{
    IDXGIFactory1 *factory = NULL;
    IDXGIAdapter1 *adapter = NULL;
    IDXGIOutput *output = NULL;
    HMONITOR monitor = MonitorFromWindow((HWND)gameWindow, MONITOR_DEFAULTTONEAREST);
    int found = 0, v[7] = {0, 0, 0, 0, 0, 0, 0}, i;
    UINT a, o;
    if (FAILED(CreateDXGIFactory1(&kIID_IDXGIFactory1, (void **)&factory))) return 0;
    for (a = 0; !found && IDXGIFactory1_EnumAdapters1(factory, a, &adapter) == S_OK; a++)
    {
        for (o = 0; !found && IDXGIAdapter1_EnumOutputs(adapter, o, &output) == S_OK; o++)
        {
            DXGI_OUTPUT_DESC od;
            IDXGIOutput6 *o6 = NULL;
            if (SUCCEEDED(IDXGIOutput_GetDesc(output, &od)) && od.Monitor == monitor)
            {
                found = 1;
                v[5] = SdrWhiteNits(od.DeviceName);
                if (SUCCEEDED(IDXGIOutput_QueryInterface(output, &kIID_IDXGIOutput6, (void **)&o6)))
                {
                    DXGI_OUTPUT_DESC1 d1;
                    if (SUCCEEDED(IDXGIOutput6_GetDesc1(o6, &d1)))
                    {
                        v[0] = d1.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 ? 1 : 0;
                        v[1] = (int)(d1.MaxLuminance + 0.5f);
                        v[2] = (int)(d1.MaxFullFrameLuminance + 0.5f);
                        v[3] = (int)(d1.MinLuminance * 10000.0f + 0.5f);
                        v[4] = (int)d1.BitsPerColor;
                        v[6] = (int)d1.ColorSpace;
                    }
                    IDXGIOutput6_Release(o6);
                }
            }
            IDXGIOutput_Release(output);
        }
        IDXGIAdapter1_Release(adapter);
    }
    IDXGIFactory1_Release(factory);
    for (i = 0; i < count && i < 7; i++) out[i] = v[i];
    return found;
}
