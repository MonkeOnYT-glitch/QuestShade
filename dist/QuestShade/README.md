# QuestShade

ReShade for BONELAB on Quest, plus a camera you can grab and film with.

## Features

- Colour grading, soft bloom like in the PC version (headset, photos and videos), lens flare, vignette, sharpening, grain, chromatic aberration, fisheye, CRT and scanlines
- 12 built-in presets, a preset editor in the headset, and a public preset browser
- Imports ReShade presets (drop the .ini in `UserData/QuestShade/ReShade/`)
- Eye adaptation, brighter dark maps, lamp, flashlight and sun shadows
- Headset view: field of view, far blur, lens dirt
- Overlays (night vision, frost, underwater, old film...)
- Timeline studio: act out scenes with yourself as every character, fly the camera with the sticks, set camera and effect keyframes, and render it all into one video. Timeline Overhaul is built in
- Camera move recording
- A physical camera with hand, selfie, first person, helmet, chest, shoulder, gun, police bodycam and third person modes
- Livestreaming to YouTube, Twitch, Kick and TikTok, set up from a web page in a minute, with YouTube and Twitch chat on your wrist
- Photos and videos (with game audio and mic) go straight to your Quest gallery

## Install

- Quest: copy the `Mods` and `Plugins` folders from the zip into `/sdcard/MelonLoader/com.StressLevelZero.BONELAB/`
- `QuestShade.dll` is the mod, `QuestShadeUpdater.dll` (optional) installs updates when the game starts
- `QuestShadeExtras.dll` and `QuestShadeExtrasUpdater.dll` are QS Extras. Leave them out if you don't want it
- The first start shows "RESTARTING IN 10 TO UPDATE RUNTIME" and closes the game once. QuestShade then runs all code mods on an optimized build of LemonLoader's runtime (`libcoreclr.so`). Your original file is kept and comes back by itself if a start fails, or with BoneMenu > QuestShade > More > Fast runtime off

Needs BoneLib. Everything is in BoneMenu under QuestShade. On the camera, tap the trigger for a photo and hold it to record.

## Timeline studio

BoneMenu > QuestShade > Timeline. You don't need a Timeline mod for it, [Timeline Overhaul](https://d3adlight.github.io/Timeline-Overhaul/) by d3adlight is built in. If you have a Timeline mod of your own, QuestShade uses that one.

1. **Record people**: act, stop, act again as somebody else. Everybody plays together
2. **Go to a time**, then **fly the camera** there: left stick moves, right stick looks, pressing the left stick is faster. **A** adds a camera keyframe, pressing the right stick makes a **jump cut** to that spot
3. Go to a later time and add the next one. The camera glides from one to the next (or goes straight, or cuts). It can also look through a person's eyes, follow them, or sit on their chest
4. **Effects** work the same way: colour fringe, saturation, brightness, zoom punch, shake, fades, flash, glitch, old TV and more, each with its own keyframes. **Quick hit** makes a short spike with one press
5. **Play** shows it, **RENDER THE VIDEO** saves it to your gallery with everybody's voices

Saving the scene in Timeline (Timeline > Save and Load) saves the keyframes too, in `UserData/QuestShade/Timeline edits/`.

## QS Extras

Its own mod, in the same zip, with its own page: BoneMenu > QS Extras. Blood in any colour or with your own textures, glowing Nullbodies, slow-mo, clouds, wet floors, hurt effects and hiding your own body. Its settings are in `UserData/QuestShade/Extras.ini`.

If you only have QuestShade: BoneMenu > QuestShade > Download QS Extras, then restart the game. Clouds, wet floors, hurt effects and the slow-mo picture effects are drawn by QuestShade, the rest also works without it.

## Thanks

- d3adlight for Timeline Overhaul, and notnotnotswipez for Timeline, which it is based on. The Timeline studio stands on their work
- GravWarden's BONELAB Cinematic Camera, for the idea of using a real item as the camera body
- The reshade-shaders and SweetFX authors, whose colour shaders are ported here
- BoneLib
