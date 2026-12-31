# Timeline inside QuestShade

This folder is [Timeline Overhaul](https://d3adlight.github.io/Timeline-Overhaul/) by **d3adlight**, which is based on
**Timeline** by **notnotnotswipez**. It is here with d3adlight's permission and under the MIT license in `LICENSE.txt`.
Want the full mod on its own? Get it from [d3adlight's page](https://d3adlight.github.io/Timeline-Overhaul/).

QuestShade carries the built `Timeline.dll` inside its own DLL and starts it when you don't have a Timeline mod yourself
(`src/TimelineHost.cs`). Changes made for that, all marked with `QuestShade:` in the code:

- The headset only counts as "always worn" while a scene records or plays, and the mirror's jaw only gets moved during a take.
- No record button is set until you pick one, so nobody starts a take by accident.
- Starting it twice does nothing.
- Playing from the middle also works when the music is shorter than the scene.
- Saving or loading a scene tells QuestShade its name, so the camera and effect keyframes get saved with it (`SaveManager`).
- Scenes keep their real speed below 30 fps, so they stay together with the voices.
- It loads before MelonLoader looks through the mods, so add-ons like Timeline Colliders find it.
- It is built for .NET 6, so the same file runs on Quest and on PC.
- Its own updater (Timeline > Updates) is left out: this copy gets updated together with QuestShade.

Version here: Timeline Overhaul 0.7.2 (branch `faster-loading`, commit `d2746b3b`).
