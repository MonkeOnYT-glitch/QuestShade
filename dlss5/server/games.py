"""Is a game running on this PC? Then the server holds back (server.py). Reads names of programs only, nothing leaves the PC."""
import ctypes as C, winreg
from ctypes import wintypes as W

k = C.WinDLL("kernel32"); ps = C.WinDLL("psapi")
k.OpenProcess.restype = W.HANDLE; k.OpenProcess.argtypes = [W.DWORD, W.BOOL, W.DWORD]; k.CloseHandle.argtypes = [W.HANDLE]
k.QueryFullProcessImageNameW.argtypes = [W.HANDLE, W.DWORD, W.LPWSTR, C.POINTER(W.DWORD)]
WHERE = ("\\steamapps\\common\\", "\\epic games\\", "\\riot games\\", "\\xboxgames\\", "\\oculus\\software\\software\\", "\\ea games\\", "\\gog galaxy\\games\\", "\\ubisoft game launcher\\games\\", "\\roblox\\versions\\")
NAMES = ("javaw.exe", "minecraft.windows.exe", "robloxplayerbeta.exe", "fortniteclient-win64-shipping.exe")
NOT = ("wallpaper_engine", "\\epic games\\launcher\\", "\\epic games\\epic online services\\", "\\riot client\\", "steamworks shared", "\\steamvr\\", "crashhandler", "crashpad")      # always there, or no game


def is_game(path):
    p = path.lower(); return not any(n in p for n in NOT) and (any(w in p for w in WHERE) or p.rsplit("\\", 1)[-1] in NAMES)


def window(pid):
    """Does this program have a window (a minimized one counts)?"""
    found = []; u = C.windll.user32
    @C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
    def one(h, _):
        p = W.DWORD(); u.GetWindowThreadProcessId(W.HWND(h), C.byref(p))
        if p.value == pid and u.IsWindowVisible(W.HWND(h)): found.append(h)
        return not found
    u.EnumWindows(one, 0); return bool(found)


def programs():
    ids = (W.DWORD * 4096)(); n = W.DWORD()
    if not ps.EnumProcesses(ids, C.sizeof(ids), C.byref(n)): return
    b = C.create_unicode_buffer(1024)
    for pid in ids[:n.value // 4]:
        h = k.OpenProcess(0x1000, False, pid)
        if not h: continue
        size = W.DWORD(1024)
        if k.QueryFullProcessImageNameW(h, 0, b, C.byref(size)): yield pid, b.value
        k.CloseHandle(h)


def playing():
    """The name of the game, or None."""
    for pid, p in programs():
        if is_game(p) and ("\\roblox\\" not in p.lower() or window(pid)): return p.rsplit("\\", 1)[-1]       # Roblox starts with Windows and waits by the clock, that's not playing
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam") as s:
            if winreg.QueryValueEx(s, "RunningAppID")[0] not in (0, 431960, 250820): return "a Steam game"       # not Wallpaper Engine, not SteamVR alone
    except OSError: pass
    how = C.c_int()
    if C.windll.shell32.SHQueryUserNotificationState(C.byref(how)) == 0 and how.value == 3: return "something in full screen"
    return None
