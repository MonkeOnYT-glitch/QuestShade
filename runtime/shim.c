// QuestShade's starter for the .NET runtime of LemonLoader. It stands where libcoreclr.so was, loads either
// the optimized build or the untouched original, and hands every function over to it.
//   qsrt_fast.so      optimized build of the same source
//   qsrt_original.so  the file that was here before
//   qsrt_pending      there while a start with the fast one has not been confirmed by QuestShade. If it is
//                     still there on the next start, that start went wrong: use the original.
//   qsrt_off          always use the original
#include <dlfcn.h>
#include <fcntl.h>
#include <string.h>
#include <unistd.h>
#include <stdlib.h>
#include <android/log.h>
#include "names.h"
#define LOG(...) __android_log_print(ANDROID_LOG_INFO, "QuestShade", __VA_ARGS__)
__attribute__((visibility("hidden"))) void* qs_table[QS_N];
static int which; // 1 = fast, 2 = original
__attribute__((visibility("default"))) int qsrt_which(void) { return which; }
static void missing(void) { LOG("runtime starter: a function that the runtime does not have was called"); abort(); }

static int fill(const char* path, int all)
{
    void* h = dlopen(path, RTLD_NOW | RTLD_LOCAL);
    if (!h) { LOG("runtime starter: %s", dlerror()); return 0; }
    for (int i = 0; i < QS_N; i++)
    {
        void* p = dlsym(h, names[i]);
        if (!p && all && strncmp(names[i], "m_class", 7) != 0) { // those are getters inside the runtime, inlined in an optimized build
            LOG("runtime starter: %s is missing", names[i]); return 0; }
        qs_table[i] = p ? p : (void*)missing;
    }
    return 1;
}

__attribute__((constructor)) static void start(void)
{
    Dl_info me; char dir[512], p[600];
    if (!dladdr((void*)&start, &me) || !me.dli_fname || strlen(me.dli_fname) >= sizeof dir) { LOG("runtime starter: where am I?"); abort(); }
    strcpy(dir, me.dli_fname); char* s = strrchr(dir, '/'); if (s) s[1] = 0; else dir[0] = 0;
#define AT(n) (strcpy(p, dir), strcat(p, n), p)
    if (access(AT("qsrt_off"), F_OK) != 0 && access(AT("qsrt_pending"), F_OK) != 0)
    {
        // no note, no fast start: without it a crash could not be noticed
        int f = open(AT("qsrt_pending"), O_CREAT | O_WRONLY | O_TRUNC, 0600);
        if (f >= 0)
        {
            int ok = write(f, "1", 1) == 1 && fsync(f) == 0; close(f);
            if (ok && fill(AT("qsrt_fast.so"), 1)) { which = 1; LOG("runtime starter: fast runtime"); return; }
            unlink(AT("qsrt_pending")); // it was never started, so nothing went wrong
        }
    }
    if (!fill(AT("qsrt_original.so"), 0)) abort();
    which = 2; LOG("runtime starter: original runtime");
}
