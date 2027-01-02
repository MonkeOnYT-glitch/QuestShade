# QuestShade

ReShade for BONELAB on Quest and PC, plus a camera you can grab and film with. The same `QuestShade.dll` works on both.

## Features

- Colour grading, soft bloom like in the PC version (headset, photos and videos), lens flare, vignette, sharpening, grain, chromatic aberration, fisheye, CRT and scanlines
- 12 built-in presets, a preset editor in the headset, and a public preset browser
- Imports ReShade presets (drop the .ini in `UserData/QuestShade/ReShade/`)
- Eye adaptation, brighter dark maps, lamp, flashlight and sun shadows
- A physical camera with hand, selfie, first person, helmet, chest, police bodycam and third person modes
- Timeline studio: act out scenes with yourself as every character, fly the camera with the sticks, set camera and effect keyframes, and render it all into one video. Timeline Overhaul is built in
- Photos and videos (with game audio and mic) go straight to your Quest gallery
- Optional DLSS 5 on finished videos and photos, on your own PC (NVIDIA RTX card needed). On Quest the DLSS 5 PC Remote Controller does it. Off until you turn it on, and your normal clip is kept

## Install

- Quest: copy the `Mods` and `Plugins` folders from the zip into `/sdcard/MelonLoader/com.StressLevelZero.BONELAB/`
- PC (Steam): install MelonLoader and BoneLib, then copy `Mods/QuestShade.dll` into BONELAB's `Mods` folder and, if you want updates, `Plugins/QuestShadeUpdater.dll` into `Plugins`. QS Extras is for Quest only
- `QuestShade.dll` is the mod, `QuestShadeUpdater.dll` (optional) installs updates when the game starts
- `QuestShadeExtras.dll` and `QuestShadeExtrasUpdater.dll` are QS Extras. Leave them out if you don't want it
- The first start shows "RESTARTING IN 10 TO UPDATE RUNTIME" and closes the game once. QuestShade then runs all code mods on an optimized build of LemonLoader's runtime (`libcoreclr.so`). Your original file is kept and comes back by itself if a start fails, or with BoneMenu > QuestShade > More > Fast runtime off
- `AutoUpdate = false` in `QuestShade.ini` keeps you on the version you have. Going back to an older one isn't possible: it gets replaced by the newest

Needs BoneLib. Everything is in BoneMenu under QuestShade. On the camera, tap the trigger for a photo and hold it to record. **View** switches between selfie, first person, third person and the other views, also while you record.

## On PC (new in 2.8.0)

Made with the game running on a PC with a simulated headset. It hasn't been tried with every real PC headset yet, so please report what doesn't work.

- The PC version is kept small: presets, the camera, the Timeline studio, DLSS 5 and the real ReShade. BONELAB on PC has its own shadows, light and glow, so QuestShade leaves those alone there (since 2.8.2). BoneMenu > QuestShade > Presets > **Extra glow** adds more on top of the game's own
- **Your monitor shows the camera (since 2.9.1):** while the camera is out, the game's window shows what it sees, also when you're not recording. Close the camera and you get your headset's view back. Good for friends in the room, a screen share or OBS. Switch it off with BoneMenu > QuestShade > Camera > **PC screen shows the camera**
- Photos (1080p) go to `Pictures/QuestShade`, videos to `Videos/QuestShade`
- Videos on PC: BoneMenu > QuestShade > Camera > Camera settings has **Video resolution** (480p, 720p, 1080p, 4K) and **Video frame rate** (24, 30, 60, 120 FPS). A video can't have more frames than your game makes, so 120 needs a headset and a PC that run at 120
- Timeline Overhaul also has its screen on your monitor: **F4** opens it
- **DLSS 5: STRONG PC REQUIRED.** It needs an NVIDIA RTX card and runs on your own PC. Nothing is sent anywhere. BoneMenu > QuestShade > DLSS 5 gets the kit (84 MB) and NVIDIA's own files for it. Those come from a game on your PC that has them, or else straight from NVIDIA's GitHub (up to 219 MB)
- **The real ReShade:** BoneMenu > QuestShade > ReShade (the real one) switches its effects and presets on and off in VR and puts them on your photos and videos. Get ReShade from [reshade.me](https://reshade.me), it isn't included. Tick OpenXR in its installer to see it in your headset. Effects that need depth don't work on photos and videos
- Input devices (BoneMenu > QuestShade > Camera > Input devices): pick your microphone, set its volume, test if it hears you, and switch the keyboard keys on or off
- Keys: F7 effects, F6/F8 preset, F9 camera, F10 photo, R record, F11 camera mode
- Livestreaming, QS Extras and the runtime update are for Quest only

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

## DLSS 5 (optional, off by default)

**On Quest (since 2.9.0): your own PC does it.** A Quest can't run DLSS 5, so it hands the finished video or photo to a small app on your PC, and gets it back when it's done.

1. On your PC, get the [DLSS 5 PC Remote Controller (RTX Card Required)](https://github.com/MonkeOnYT-glitch/QuestShade/releases/download/tools/DLSS5-PC-Remote-Controller.exe), open it and press **Install DLSS 5 package** (84 MB). The app isn't signed yet, so Windows may warn you: More info > Run anyway. Its source is in [`remote`](remote)
2. On your Quest, turn on **Use DLSS 5 with my PC** in BoneMenu > QuestShade > DLSS 5. It shows a code with 12 digits
3. Type the code into the app and press **Connect**. That's only needed once

From then on every new video and photo is done while the app is open. If your PC is off, they wait for it, also after closing the game.

- Both have to be in the same home network. The clips go straight from your Quest to your PC and back, encrypted. Nothing goes online, and our old server isn't involved
- The code is made up by your headset, works once, and changes after 5 wrong tries. After that the two know each other by a key that never leaves them. "Forget my PC" (or "Forget this Quest" in the app) ends it
- NVIDIA's own file `nvngx_dlssnr.dll` isn't in our package, only NVIDIA may hand it out. The app gets it for you: from a game on your PC that has it, or else straight from NVIDIA's GitHub, where it's part of the free [RTX Remix](https://github.com/NVIDIAGameWorks/rtx-remix) (up to 219 MB). It's only used if NVIDIA really signed it
- While it's off, the headset doesn't listen for anybody

**On PC** it runs right there, see above: BoneMenu > QuestShade > DLSS 5 (new).

**Live in Headset (EXPERIMENTAL, since 2.8.5):** DLSS 5 on what you see while you play, PC only. Full size would be too much for any card, so DLSS 5 gets a small copy of both eyes and what it changes in the light and colours goes over your full picture. It costs a lot of fps, it's off after every start of the game, and it only changes what you see, not your videos. It needs the same DLSS 5 setup as videos. The code is in `src/Live.cs` and `windows/live`.

- Every new video and photo is done by itself while it is on (turn off "Do new ones by itself" to choose each one)
- Looks: Normal (natural, the usual one), Realistic (soft real-life light and skin), Faithful, Natural, Strong and Extreme. Strength goes from 0 to 200%
- "Don't reconstruct face lighting" (off by default) gives faces back the game's own light
- It changes finished clips only, not what you see in the headset, and it gives no fps
- It can make things up: faces, light and small details may not look exactly like the game

This isn't made or supported by NVIDIA. NVIDIA's own files (`nvngx_dlssnr.dll` for DLSS 5, `nvngx_dlss.dll` for the 1080p step) aren't in this repository or in our downloads (`src/NvidiaFiles.cs` gets them from NVIDIA). The old server for Quest (closed) is in `dlss5/server`, its relay in `dlss5/relay`. The app is in `remote`, the headset's side of it in `src/PcLink.cs` and `src/PcWire.cs`.

## Thanks

- d3adlight for Timeline Overhaul, and notnotnotswipez for Timeline, which it is based on. The Timeline studio stands on their work
- perseval-BLR's DLSS5-Video-Converter and DLSS5-Feeder, which showed how to run DLSS 5 on a video
- GravWarden's BONELAB Cinematic Camera, for the idea of using a real item as the camera body
- d3adlight's QuestShade-CameraLite: the camera only draws while one of its screens is in view
- The reshade-shaders and SweetFX authors, whose colour shaders are ported here
- BoneLib

## Building

- Shaders: `Unity.exe -batchmode -nographics -projectPath unity -executeMethod BuildBundles.Build -quit` (Unity 2021.3.16f1)
- Mod: `dotnet build QuestShade.csproj -c Release -p:QSTarget=Quest`
- DLSS 5 PC Remote Controller: `dotnet build remote/DlssRemote.csproj -c Release`

## License

GPL-3.0. See LICENSE.
