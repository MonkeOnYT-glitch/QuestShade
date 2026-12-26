# QuestShade

ReShade for BONELAB on Quest, plus a camera you can grab and film with.

## Features

- Colour grading, bloom, vignette, sharpening, grain, chromatic aberration, fisheye, CRT and scanlines
- 12 built-in presets, a preset editor in the headset, and a public preset browser
- Imports ReShade presets (drop the .ini in `UserData/QuestShade/ReShade/`)
- Eye adaptation, brighter dark maps, lamp, flashlight and sun shadows
- Headset view: field of view, far blur, lens dirt
- Overlays (night vision, frost, underwater, old film...)
- Camera move recording and Timeline mod support
- A physical camera with hand, selfie, first person, helmet, chest, shoulder, gun, police bodycam and third person modes
- Livestreaming to YouTube, Twitch, Kick and TikTok, set up from a web page in a minute, with YouTube and Twitch chat on your wrist
- Photos and videos (with game audio and mic) go straight to your Quest gallery

## Install

- Quest: copy the `Mods` and `Plugins` folders from the zip into `/sdcard/MelonLoader/com.StressLevelZero.BONELAB/`
- `QuestShade.dll` is the mod, `QuestShadeUpdater.dll` (optional) installs updates when the game starts
- `QuestShadeExtras.dll` and `QuestShadeExtrasUpdater.dll` are QS Extras. Leave them out if you don't want it

Needs BoneLib. Everything is in BoneMenu under QuestShade. On the camera, tap the trigger for a photo and hold it to record.

## QS Extras

Its own mod, in the same zip, with its own page: BoneMenu > QS Extras. Blood in any colour or with your own textures, glowing Nullbodies, slow-mo, clouds, wet floors, flashlight beams, hurt effects and hiding your own body. Its settings are in `UserData/QuestShade/Extras.ini`.

If you only have QuestShade: BoneMenu > QuestShade > Download QS Extras, then restart the game. Clouds, wet floors, hurt effects, the flashlight boost and the slow-mo picture effects are drawn by QuestShade, the rest also works without it.

## Thanks

- GravWarden's BONELAB Cinematic Camera, for the idea of using a real item as the camera body
- The reshade-shaders and SweetFX authors, whose colour shaders are ported here
- BoneLib
