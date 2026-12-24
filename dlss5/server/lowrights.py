"""Windows "low integrity" for the process that opens other people's videos: it can't change your files, settings or other programs,
even if a video managed to break the video decoder. And a job object, so nothing keeps running after the server window closes."""
import ctypes as C
from ctypes import wintypes as W

k = C.WinDLL("kernel32", use_last_error=True); a = C.WinDLL("advapi32", use_last_error=True)
k.GetCurrentProcess.restype = W.HANDLE
k.CreateJobObjectW.restype = W.HANDLE; k.CreateJobObjectW.argtypes = [C.c_void_p, W.LPCWSTR]
k.SetInformationJobObject.argtypes = [W.HANDLE, C.c_int, C.c_void_p, W.DWORD]
k.AssignProcessToJobObject.argtypes = [W.HANDLE, W.HANDLE]
a.OpenProcessToken.argtypes = [W.HANDLE, W.DWORD, C.POINTER(W.HANDLE)]
a.ConvertStringSidToSidW.argtypes = [W.LPCWSTR, C.POINTER(C.c_void_p)]
a.SetTokenInformation.argtypes = [W.HANDLE, C.c_int, C.c_void_p, W.DWORD]
a.GetTokenInformation.argtypes = [W.HANDLE, C.c_int, C.c_void_p, W.DWORD, C.POINTER(W.DWORD)]
a.GetLengthSid.argtypes = [C.c_void_p]


class _Label(C.Structure):
    _fields_ = [("sid", C.c_void_p), ("attr", W.DWORD)]


def drop():
    tok = W.HANDLE(); sid = C.c_void_p()
    if not a.OpenProcessToken(k.GetCurrentProcess(), 0x0080 | 0x0008, C.byref(tok)): raise C.WinError(C.get_last_error())
    if not a.ConvertStringSidToSidW("S-1-16-4096", C.byref(sid)): raise C.WinError(C.get_last_error())
    l = _Label(sid, 0x20)
    if not a.SetTokenInformation(tok, 25, C.byref(l), C.sizeof(l) + a.GetLengthSid(sid)): raise C.WinError(C.get_last_error())


def lock():
    """For good, until the process ends: it can't start programs, can't make machine code while it runs, and loads no libraries from the network or from
    places a low-rights process can write to. So a video made to break the decoder has nothing to run. Everything it needs has to be started before this."""
    k.SetProcessMitigationPolicy.argtypes = [C.c_int, C.c_void_p, C.c_size_t]
    for which, flags in ((13, 1), (2, 1), (10, 3), (6, 1)):      # child processes, dynamic code, library places, old plug-in points
        if not k.SetProcessMitigationPolicy(which, C.byref(W.DWORD(flags)), 4): raise C.WinError(C.get_last_error())


class _Basic(C.Structure):
    _fields_ = [("t1", C.c_int64), ("t2", C.c_int64), ("flags", W.DWORD), ("min", C.c_size_t), ("max", C.c_size_t), ("active", W.DWORD),
                ("aff", C.c_size_t), ("prio", W.DWORD), ("sched", W.DWORD)]


class _Ext(C.Structure):
    _fields_ = [("basic", _Basic), ("io", C.c_uint64 * 6), ("procmem", C.c_size_t), ("jobmem", C.c_size_t), ("peak1", C.c_size_t), ("peak2", C.c_size_t)]


def job(max_bytes, max_processes):
    """Everything put in this job dies with it, and together it can't use more memory than this."""
    h = k.CreateJobObjectW(None, None); e = _Ext()
    e.basic.flags = 0x2000 | 0x0200 | 0x0008; e.basic.active = max_processes; e.jobmem = max_bytes
    if not h or not k.SetInformationJobObject(h, 9, C.byref(e), C.sizeof(e)): raise C.WinError(C.get_last_error())
    return h


def put_in(jobh, popen):
    if not k.AssignProcessToJobObject(jobh, int(popen._handle)): raise C.WinError(C.get_last_error())


def end(jobh):
    k.CloseHandle.argtypes = [W.HANDLE]; k.CloseHandle(jobh)


def pause(jobh, on):
    """Everything in the job stands still, or goes on."""
    nt = C.WinDLL("ntdll"); k.OpenProcess.restype = W.HANDLE; k.OpenProcess.argtypes = [W.DWORD, W.BOOL, W.DWORD]; k.CloseHandle.argtypes = [W.HANDLE]
    k.QueryInformationJobObject.argtypes = [W.HANDLE, C.c_int, C.c_void_p, W.DWORD, C.c_void_p]
    b = (C.c_size_t * 33)()          # two 32 bit counts, then the ids
    if not k.QueryInformationJobObject(jobh, 3, b, C.sizeof(b), None): return
    for pid in b[1:1 + (b[0] >> 32)]:
        h = k.OpenProcess(0x0800, False, pid)
        if h: (nt.NtSuspendProcess if on else nt.NtResumeProcess)(W.HANDLE(h)); k.CloseHandle(h)
