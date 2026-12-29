# The fast runtime

LemonLoader's .NET runtime (`libcoreclr.so`, Mono) was compiled without optimization. Every call from any mod into the game goes through it. QuestShade puts an optimized build of the same source in its place, see `src/FastRuntime.cs`.

- `fast.gz`: `libcoreclr.so` from https://github.com/LemonLoader/runtime, branch `il2cpp-patch`, commit `18eef9f6ddd3bb1639661aed0d889b919bdc8438`, with a fix (`fix.patch`): il2cpp's memory cleaner and mono's used the same two signals (SIGPWR and SIGXCPU), so one could catch the other's and crash the game. Mono now uses free signals of its own, and leaves il2cpp's open while its threads are stopped. The two also take turns now (both use il2cpp's own lock), because when both stopped the game at the same moment they waited for each other forever. And Mono stops threads right where they are instead of asking them to stop: a thread that was busy inside the game never answered, and the game froze.
- `shim.gz`: a small starter (`shim.c`, `gen.sh`, `exports.txt`) that opens the fast one, or the original if the last start with the fast one didn't get into the game
- The player's own file is kept next to them as `qsrt_original.so`. It's only replaced if it is exactly the file this was built from (checked by SHA-256)
- Turning it off: BoneMenu > QuestShade > More > Fast runtime. The original is put back

Built with CMake and the Android NDK from `src/mono`: `-DCMAKE_BUILD_TYPE=Release -DANDROID_ABI=arm64-v8a -DANDROID_PLATFORM=android-21 -DSTATIC_COMPONENTS=1 -DENABLE_MINIMAL=ssa,logging -DGC_SUSPEND=hybrid -DMONO_COMPONENTS_RID=linux-bionic-arm64 -DMONO_SHARED_LIB_NAME=coreclr -DFEATURE_PERFTRACING_PAL_TCP=1 -DFEATURE_PERFTRACING_DISABLE_DEFAULT_LISTEN_PORT=1`

The runtime is licensed like this:

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
