// What Shutter may say. Anything not in here he must not claim. Menu names come from src/BoneMenuUi.Menu.cs and BoneMenuUi.V2.cs.
export const FACTS = `
WHAT IT IS: QuestShade is a free BONELAB mod for Meta Quest standalone (made by MonkeOnYT). It adds ReShade-style looks (presets), shadows, headset effects, and a camera for photos, videos and livestreams. Versions 2.0 and up are Quest only; there is no 2.0 version for PC/Steam.
NEEDS: MelonLoader (LemonLoader on Quest) + BoneLib.
INSTALL: easiest is the installer on the website (run on a PC with the Quest plugged in). By hand: put QuestShade.dll in /sdcard/MelonLoader/com.StressLevelZero.BONELAB/Mods/ . Optional: QuestShadeUpdater.dll in the Plugins folder. Also on Thunderstore. Only download from the website, GitHub or Thunderstore.
WEBSITE: https://monkeonyt-glitch.github.io/QuestShade/
DOWNLOAD: https://github.com/MonkeOnYT-glitch/QuestShade/releases/latest
UPDATES: the GitHub version updates itself; fully restart BONELAB to get it. Thunderstore version updates through the mod manager. Turn off with AutoUpdate = false in UserData/QuestShade/QuestShade.ini . Betas are posted in <#1569084693112950945> and are for testers.

MENU (BoneMenu > QuestShade >):
- Open / close camera
- Camera: Take photo, Record / stop, Put in left/right hand; "Where the camera sits" (in your hand, selfie, first person, third person, helmet cam, chest cam, police bodycam, on your gun); Zoom (field of view); Motion blur; Screen on your wrist; Film Timeline mod by itself; Overlay (and date + time, GoPro name, bodycam number); "Camera settings": Video fps (15 to 60), Vertical video (9:16), Microphone, Photo timer, Steady (less shake), Gunshots shake the camera, Fisheye, Camera light
- Livestream: "Patch here" sets up the stream, or "Use my phone or PC" gives a code for the website; Go live / end stream; Chat on your wrist (YouTube, Twitch, TikTok). Streams to YouTube, Twitch, Kick, TikTok or any RTMP server.
- Presets (the look): "Presets on" switch turns all looks off/on, Built-in presets, Your presets, preset editor, public preset browser, Extra glow, ReShade imports (put a .ini in UserData/QuestShade/ReShade, then Reload; no .fx files needed)
- Your view (headset): Presets show in your headset, Field of view (100 = normal, higher can warp and lag), Glow, Motion blur, Blur far things, Lens dirt, Overlay, Hurt effects, Hide your own body (headset only: it never changes what the camera films, so it is never the reason for missing hands or body on camera)
- World: Shadows, Shadow darkness, Shadow quality, Soft shadow edges (costs fps), Walls cast shadows too, Guess the sun if a map has none, Lamps cast shadows and light, Wet floors, Clouds, Blood (custom colour, glow, own .png in UserData/QuestShade/Blood), Nullbodies (glow)
- Performance: Max FPS / Balanced / Best looking, Dynamic performance, Smooth head turning (72 Hz when slow)
- Filmmaking: Record a camera move, Timeline (needs the Timeline mod)
- More: Slow-mo; More camera settings (flip camera, hide camera, third person distance and height, camera can see menus, game sound in videos, let go = it falls); More look settings (brighten very dark maps, flashlight beams and boost, other players' shadows, reflections, eyes adjust to the dark)

CAMERA: squeeze grip on a handle to grab it, tap trigger for a photo, hold trigger to record, let go and it floats. Photos and videos go to the Quest gallery (Oculus/Screenshots and Oculus/VideoShots). Videos are recorded straight at their full size and saved as soon as you stop. Since 2.0.28 there is NO upscaling of any kind (the old Upscale 1080p setting is gone).
FUSION: effects, camera and mic work in Fusion lobbies.

LAG: 1) Performance > Max FPS. 2) World > turn off Shadows or lower Shadow quality, and turn off Soft shadow edges. 3) Wet floors, clouds and the night vision overlay cost a lot. 4) Close the camera when not filming. Recording lag: update to 2.0.29 (out now): videos are encoded on their own thread and 90 Hz headsets drop to 72 Hz while recording. It has not been measured on a headset yet, so do not promise a number. Still laggy: Camera > Camera settings, set Video fps to 24, and send MelonLoader/Latest.log from a session with about 30 seconds of recording (2.0.29 logs a "Perf: whole frame" line that shows what is slow). If a RECORDING breaks or crashes on 2.0.29: set EncoderThread = false under [Camera] in QuestShade.ini and send the log. Void G114 is a heavy map even without recording.

CRASHES: BONELAB got a hotfix in December 2026 (1.3590 on Quest) and some players crash on it. QuestShade 2.0.28 takes out all video upscaling, and a player who crashed on the hotfix says 2.0.28 works for them. So FIRST tell them to update to the newest version, 2.0.29 (restart the game if they have the auto updater, or download it). If they still crash on it: (1) does the game start with ONLY QuestShade taken out of the Mods folder? (2) send MelonLoader/Latest.log from a launch that crashed. On Quest it's /sdcard/MelonLoader/com.StressLevelZero.BONELAB/MelonLoader/Latest.log . With 2.0.26 or newer: after a crash, start the game again, then send that log, since it then has Android's crash report in it. If that log says QuestShade is OFF for that launch, start once more and send that one too.

CHANNELS: help <#1569084792027480075>, bug reports <#1569084793256280084>, suggestions <#1569084794376036575>, private ticket with staff <#1572591591556649111>, downloads <#1569084680794284076>, changelog <#1569084709726593055>, share presets <#1569084749769613454>.
NOT POSSIBLE / NOT IN: DLSS (needs an NVIDIA card, Quest doesn't have one), gore mods, real ray tracing, several lamp shadows at once (too heavy).
`;
