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
- Optional: DLSS 5 on finished videos and photos. **On Quest this sends them to a server, it is not local.** On PC it runs on your own PC only. It is off until you turn it on, and your normal clip is kept

## Install

- Quest: copy the `Mods` and `Plugins` folders from the zip into `/sdcard/MelonLoader/com.StressLevelZero.BONELAB/`
- PC (Steam): install MelonLoader and BoneLib, then copy `Mods/QuestShade.dll` into BONELAB's `Mods` folder and, if you want updates, `Plugins/QuestShadeUpdater.dll` into `Plugins`. QS Extras is for Quest only
- `QuestShade.dll` is the mod, `QuestShadeUpdater.dll` (optional) installs updates when the game starts
- `QuestShadeExtras.dll` and `QuestShadeExtrasUpdater.dll` are QS Extras. Leave them out if you don't want it
- The first start shows "RESTARTING IN 10 TO UPDATE RUNTIME" and closes the game once. QuestShade then runs all code mods on an optimized build of LemonLoader's runtime (`libcoreclr.so`). Your original file is kept and comes back by itself if a start fails, or with BoneMenu > QuestShade > More > Fast runtime off
- `AutoUpdate = false` in `QuestShade.ini` keeps you on the version you have. Going back to an older one isn't possible: it gets replaced by the newest

Needs BoneLib. Everything is in BoneMenu under QuestShade. On the camera, tap the trigger for a photo and hold it to record.

## On PC (new in 2.8.0)

Made with the game running on a PC with a simulated headset. It hasn't been tried with every real PC headset yet, so please report what doesn't work.

- The PC version is kept small: presets, the camera, the Timeline studio, DLSS 5 and the real ReShade. BONELAB on PC has its own shadows, light and glow, so QuestShade leaves those alone there (since 2.8.2). BoneMenu > QuestShade > Presets > **Extra glow** adds more on top of the game's own
- Photos (1080p) go to `Pictures/QuestShade`, videos to `Videos/QuestShade`
- Timeline Overhaul also has its screen on your monitor: **F4** opens it
- **DLSS 5: STRONG PC REQUIRED.** It needs an NVIDIA RTX card and runs on your own PC. Nothing is sent anywhere. BoneMenu > QuestShade > DLSS 5 gets the kit (84 MB). NVIDIA's own file `nvngx_dlssnr.dll` isn't in it, we can't share it: QuestShade looks for it on your PC and tells you if it's missing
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

BoneMenu > QuestShade > DLSS 5 (new). On a PC it runs on your own PC, see above. This part is about Quest. A Quest can't run DLSS 5, so a PC does it: QuestShade sends your clip to our server, the server runs it through DLSS 5 and sends it back. The new file lands in your gallery next to the normal one, with `-DLSS5` at the end of its name.

- Nothing is sent unless you turn it on. While it is on, every new video and photo is sent by itself (turn off "Send new ones by itself" to choose each one)
- Works on videos up to 30 minutes and on photos
- Since 2.0.44 small 3D data goes with every clip: how far away things are and where the camera, hands, guns, NPCs and players in the shot are. The server uses it for exact motion and to take away shadows that can't be real. It only runs while you record or take a photo with DLSS 5 on. Off: `Send3DData = false` under `[DLSS5]` in QuestShade.ini
- If the server PC is off, the page says so and shows a **Queue for later** button. Queued clips send themselves when it's back
- No daily limit per person. The server works on up to three videos at once, the rest wait their turn
- The free Cloudflare plan in the middle has a daily limit for everybody together. If it is ever used up, the page says when it resets, and clips that send themselves wait for that
- Videos come back in 1080p: the server first makes them bigger with normal DLSS, then DLSS 5 works on the bigger picture
- Looks: Normal (natural, the usual one), Realistic (soft real-life light and skin), Faithful, Natural, Strong and Extreme
- "Don't reconstruct face lighting" (off by default): the server finds faces and gives them back the game's own light. The rest of the picture still gets DLSS 5
- Strength goes from 0 to 200%, 100% is normal for the look you picked
- Photos: "Delete normal photo when done" (More DLSS 5 settings, off by default) keeps only the DLSS 5 one, to save storage. Videos always keep both
- Small files by default that look the same as lossless ones. Lossless is under More DLSS 5 settings, about 5 times bigger and much slower to get back
- Videos travel in four pieces at a time, and the finished part already comes back while the rest is still being made
- The clip goes through a relay that stores nothing. The server deletes it after you got it back. All it keeps is a 5 character code made from your internet address, to count how many people use it. Thousands of addresses share each code, so it can't be traced back to you
- It changes finished clips only, not what you see in the headset, and it gives no fps
- It can make things up: faces, light and small details may not look exactly like the game
- The server is one PC. If it is off, the page says so and everything else keeps working

This isn't made or supported by NVIDIA. NVIDIA's own files (`nvngx_dlssnr.dll` for DLSS 5, `nvngx_dlss.dll` for the 1080p step) aren't in this repository. The server is in `dlss5/server`, the relay in `dlss5/relay`.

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

## License

GPL-3.0. See LICENSE.
