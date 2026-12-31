// What Shutter may say. Anything not in here he must not claim. One fact per line, only how it works NOW: he copies the line he used,
// and brain.js checks that it's really in here. Old version history confuses him, so fixes only go in FIXED IN.
// MENU is the real menu, in order (src/BoneMenuUi.Menu.cs, .V2.cs, .Dlss5.cs, PresetEditorUi.cs). brain.js refuses menu paths that aren't in it:
// two spaces per level, the name first, then " = " and what it does.
export const MENU = `
QuestShade
  Open / close camera = button
  Camera
    Take photo = button
    Record / stop = button, starts and stops a video
    Put in left hand = button
    Put in right hand = button
    Where the camera sits = pick one: In your hand, Selfie, First person, Third person, Helmet cam, Chest cam, Police bodycam, On your gun
    Zoom (field of view) = the FOV of photos, videos, clips and streams. 10 to 150, higher = wider. 60 is normal in your hand, 100 for the ones you wear like first person. The police bodycam never goes under 115
    Motion blur = on/off, for what the camera films
    Screen on your wrist = on/off
    Overlay
      Overlay = Off, War, Concussed, NightVision, Frost, Underwater, OldFilm, Blood, Bodycam or GoPro, on what the camera films
      Date + time = Off, PoliceBodycam or AllModes
      Name on the GoPro one = text
      Number on the bodycam one = text
    Input devices = only on PC (since 2.8.1)
      Pick a microphone = Windows default or any microphone on the PC
      Microphone in videos = on/off
      Microphone volume % = 0 to 400
      Test the microphone = button, shows for 8 seconds how loud it hears you
      Keyboard keys = on/off
    Camera settings
      Video fps = 15 to 60, normal is 60. Lower costs less fps while recording
      Vertical video (9:16) = on/off, for TikTok and Shorts
      Microphone = on/off, your voice in videos
      Photo timer (s) = 0 to 10
      Steady (less shake) = 0 to 1
      Gunshots shake the camera = 0 to 2, 0 = off
      Fisheye = 0 to 1
      Camera light = on/off
  Timeline
    Record people = button, opens Timeline's own page for recording
    Go to a time (seconds) = jump to a moment, everybody stands still there
    Fly the camera with the sticks = on/off, left stick moves, right stick looks, pressing the left stick is faster, A adds a camera keyframe, pressing the right stick makes a jump cut to that spot. You, what you hold and your menus are not in the picture
    Add camera keyframe here = button
    Jump cut to here = button, the camera jumps to this spot at this time instead of gliding (since 2.3.1)
    Camera keyframes
      Add: where the camera is now = button
      Add: through a person's eyes = button
      Add: behind a person = button
      Add: on a person's chest = button
      Flying speed = 0.5 to 15
      Keep me out of the picture = on/off, you aren't in the video, only the recorded people
      Film Timeline's own Play by itself = on/off
    Effects = Colour fringe, Saturation, Brightness, Zoom punch, Camera shake, Fade to black, White flash, Dark edges, Glow, Glitch, TV static, Film grain, Old TV curve, TV lines, Bulge / pinch, Red pulse, Fewer colours. Click one, set the strength, then Add keyframe here or Quick hit here
      Fade in at the start = button
      Fade out at the end = button
    Play = button
    Show my edit while paused = on/off, the camera shows your keyframes while you go through the scene
    RENDER THE VIDEO = button, plays the scene once and saves it as a video in the gallery
    Full Timeline Overhaul Mod = button, opens d3adlight's website
  Livestream
    Go live / end stream = button, only there after the stream is set up
    Patch here = sets the stream up in the headset
    Use my phone or PC instead = gives a code to type in on the website's Go live page
    Stream status = button
    Chat on your wrist = on/off, YouTube, Twitch and TikTok chat
  Presets (the look)
    Presets on = turns all looks on/off
    Built-in presets = Bodycam, CCTV, Cinematic, Clean Cam, Found Footage, Natural, Night Ops, Night Vision, Noir, Punchy, Vivid, Warm
    Your presets = the ones you made, got or imported
    Edit preset
      Light: brightness, contrast
      Colour: saturation, warmth
      Lens: sharpness, glow
      Retro: CRT, scanlines, grain
      Copy a different preset... = start your own from another one
      New blank preset = button
      Share publicly = puts your preset in the preset browser
      Reset to original = button
      Delete this preset = button
    Preset browser = presets other players shared, click one to get it
    Extra glow (camera) = 0 to 10, only for photos and videos. The headset has its own: Your view (headset) > Glow
    ReShade imports = shows what was imported and why a file was skipped or failed
      Reload = button, looks for new files
    Extra glow (0 = BONELAB's own) = only on PC (since 2.8.2), 0 to 6, adds glow on top of the game's own, in the headset and on the camera
  Your view (headset) = only on Quest since 2.8.2
    Presets show in your headset = on/off
    Field of view = the FOV you see in the headset, 100 = normal, higher can warp and lag. Never changes photos or videos
    Glow = 0 to 6, 0 = off, 1 = like in BONELAB's PC version (new look since 2.4.0)
    Lens flare = 0 to 2, 0 = off (the default). Soft reflections of bright lamps, in the headset (since 2.4.0)
    Motion blur = 0 to 1, 0 = off. Only the edges of your view, and only while you turn or move. Since 2.6.0 it costs almost nothing while you hold still (before, it made the whole game a lot slower)
    Blur far things = on/off, depth of field in the headset, off by default because it costs fps
    Lens dirt = 0 to 2
    Overlay = Off, War, Concussed, NightVision, Frost, Underwater, OldFilm or Blood
  Shadows = only on Quest since 2.8.2
    Shadows = on/off
    Shadow darkness = 0.1 to 1
    Shadow quality = Low, Medium, High or Ultra
    Soft shadow edges = on/off, doesn't cost extra fps since 2.5.0
    Walls cast shadows too = on/off
    Guess the sun if a map has none = on/off
    Lamps cast shadows and light = on/off
  Fusion Optimizations = page with one switch, only there if Fusion is installed. On by itself in lobbies. Outside a lobby the same page is called Optional Performance Settings and is off until switched on (since 2.7.0)
  Performance = only on Quest since 2.8.2
    Max FPS = button, turns off the heavy things (shadows, wet floors, clouds, lamp light)
    Balanced = button
    Best looking = button
    Dynamic performance = on/off, lowers things by itself when the game gets slow
    Smooth head turning = on/off, 72 Hz when the game is slow
  ReShade (the real one) = only on PC (since 2.8.0)
    ReShade on = on/off
    Effects on / off = every ReShade effect by itself
    Pick a preset = your ReShade presets
    In photos and videos too = on/off
  DLSS 5 (new)
    Use DLSS 5 = on/off, off by default
    Get the DLSS 5 kit = button, only on PC, only there until the kit is on the PC
    Do new ones by itself = on/off, only on PC, on Quest it is called Send new ones by itself
    Send new ones by itself = on/off, sends every new video and photo
    Queue for later = button, only there when the server is off or used up for the day
    Send my last video = button, only there when "Send new ones by itself" is off
    Send my last photo = button, only there when "Send new ones by itself" is off
    Look = Normal (the usual one, most natural), Realistic (real-looking skin and light, plain DLSS 5 with nothing on top), Faithful, Natural, Strong or Extreme (the strongest)
    Strength % = 0 to 200, 100 = normal
    Don't reconstruct face lighting = on/off, off by default, on = faces keep the game's own light and look, the rest still gets DLSS 5
    Stop sending = button
    More DLSS 5 settings
      Send my last video again = button
      Send my last photo again = button
      Lossless = on/off, off by default, files 5 times bigger and much slower, only useful for editing
      Delete normal photo when done = on/off, off by default, on = only the DLSS 5 photo stays in the gallery (new in 2.0.46)
      Keep my colours = 0 to 1, lower = more of the DLSS 5 effect
      Passes = 1 to 3, more = stronger (Realistic looks the same at 1 and 2)
      Light = 0 to 3
      Detail = 0 to 3
      Skin = 0 to 3, only for Strong and Extreme
  More = only on Quest since 2.8.2. On PC Filmmaking and More camera settings are inside QuestShade > Camera
    Filmmaking
      Record a camera move = record how the camera moves and play it again
    Join the QuestShade Discord = button
    Fast runtime = on/off (on by default, takes two starts to change, see FAST RUNTIME)
    More camera settings
      Flip camera = button
      Hide / show camera = button, hides the camera body, it keeps recording
      Let go = it falls = on/off, normally the camera floats when you let go
      Floating screen = on/off
      Wrist screen: right wrist = on/off
      Camera can see menus = on/off
      Record button works any time = on/off
      Game sound in videos = on/off
      Third person: distance = 0.3 to 6
      Third person: height = -1 to 3
      Camera light brightness = 0.2 to 3
    More look settings
      Brighten very dark maps = 0 to 1
      Other players' shadows = on/off
      Shadow distance (metres) = 12 to 24, further = a bit less sharp (new in 2.8.0)
      Reflections = 0 to 3
      Eyes adjust to the dark = on/off
      Overlay strength = 0 to 1
  Download QS Extras = button, only there when QS Extras isn't installed. Downloads that mod, restart the game after it

QS Extras (its own page in BoneMenu, NOT inside the QuestShade page; its own mod since 2.1.0)
  Blood
    Custom blood = on/off
    Glow = 0 to 5
    Pick a colour = list of colours
    Colour code = your own colour, like #26E6FF
    Your own texture = your own .png files from UserData/QuestShade/Blood, restart the game after adding one
  Nullbodies
    Glowing Nullbodies = on/off, off = the game's own look and spark colours
    Colour code = your own colour
  Slow-mo = Off, A little, More or Full
    Camera zooms in while it's slow = on/off
    Slow-mo effects (all) = on/off, off = no effects while the game is slow
    Effect: dark edges = on/off, the slow-mo vignette
    Effect: colour fringes = on/off
    Effect: faded colours = on/off
  Hide your own body = on/off, only in the headset, the camera still films your body
  Hurt effects = on/off, red pulse when you get hurt
  Clouds = 0 to 1, 0 = off, costs fps
  Wet floors = 0 to 1, 0 = off, costs fps
`;

export const FACTS = `
ABOUT
QuestShade is a free BONELAB mod for Meta Quest and, since 2.8.0, PC (Steam), made by MonkeOnYT: ReShade-style looks (presets), shadows, headset effects, and a camera for photos, videos and livestreams.
Donating: fully optional, with PayPal, at https://monkeonyt-glitch.github.io/QuestShade/#donate. It unlocks nothing in the mod. Donors can get the "Diamond Donor" role on this Discord as a thank you: send MonkeOnYT a private message. MonkeOnYT checks it and gives the role by hand; you can't give it. Never ask for or repeat anyone's real name or payment details.
It needs MelonLoader (LemonLoader on Quest) and BoneLib.
If BONELAB itself won't patch or only half patches (LemonLoader, before any mod): that is not QuestShade. Uninstall BONELAB, install it again from the Meta store, start it once without mods, then patch again with the newest LemonLoader. Keep the headset awake and have a few GB free. Old mod files do not help with this.
PC (Steam, PCVR) works since 2.8.0 (December 31, 2026). It is the same QuestShade.dll as on Quest, it finds out by itself where it runs. See ON PC below.
It changes how the game looks and adds the camera. It has nothing that changes avatars (size, height, models), guns, NPC behaviour or maps.
QuestShade works in Fusion lobbies: effects, camera and microphone.
Website: https://monkeonyt-glitch.github.io/QuestShade/
Download: https://github.com/MonkeOnYT-glitch/QuestShade/releases/latest
QuestShade is NOT on Thunderstore. It is only on the website and on GitHub.

QS EXTRAS
QS Extras is its own mod since 2.1.0: blood, glowing Nullbodies, slow-mo, clouds, wet floors, hurt effects and hiding your own body. They were moved out of the QuestShade menu to make it easier to navigate. They are in BoneMenu > QS Extras now.
QS Extras is already inside QuestShade.zip. If you updated from an older QuestShade you don't have it yet: QuestShade > Download QS Extras, then restart the game. Or the purple Download QS Extras button on the website.
By hand: QuestShadeExtras.dll goes in Mods, QuestShadeExtrasUpdater.dll goes in Plugins (optional, updates it when the game starts).
Your old blood, Nullbody and slow-mo settings are taken over the first time. After that they are in UserData/QuestShade/Extras.ini.
QS Extras also works without QuestShade, but then clouds, wet floors, hurt effects and the slow-mo picture effects are missing. Don't want QS Extras: delete QuestShadeExtras.dll and QuestShadeExtrasUpdater.dll.
If the QS Extras page says to update QuestShade first: QuestShade is older than 2.1.0.

ON PC (since 2.8.0)
Install on PC: MelonLoader and BoneLib first, then put QuestShade.dll in BONELAB's Mods folder (and QuestShadeUpdater.dll in Plugins if you want updates by themselves). The PC installer on the website is for putting it on a Quest, not for PC BONELAB.
It was tested on PC with a simulated headset, not with every real PC headset. If something doesn't work, ask for MelonLoader/Latest.log and which headset it is.
The PC version is small on purpose (since 2.8.2): presets, camera, Timeline, DLSS 5, the real ReShade, and Fusion Optimizations if Fusion is installed. It has no shadow, light, lens flare, eye adaptation, field of view or performance settings, because BONELAB on PC has its own shadows, light and glow, and QuestShade leaves those alone. More glow on PC: the page QuestShade > Presets (the look), Extra glow, 0 = only the game's own. In 2.8.0 and 2.8.1 QuestShade switched the PC game's own glow and colours off by mistake, 2.8.2 fixes that.
Works on PC: presets, camera, photos (Pictures/QuestShade), 720p videos with sound (Videos/QuestShade), Timeline with Timeline Overhaul (F4 opens its screen on the monitor), DLSS 5, the real ReShade. Quest only: livestreaming, QS Extras, Fast runtime.
No voice in videos on PC, or the wrong microphone (since 2.8.1): open the page QuestShade > Camera > Input devices, choose one in Pick a microphone, then press Test the microphone. Before 2.8.1 it always used the default microphone in Windows. Timeline takes use the same one. Voice chat in Fusion has its own microphone setting in Fusion.
Keys on PC (can be switched off on the same Input devices page): F7 effects on/off, F6 and F8 preset, F9 camera, F10 photo, F11 camera mode, R record.
DLSS 5 on PC: STRONG PC REQUIRED, an NVIDIA RTX card. It runs only on the player's own PC, nothing is sent, no server, no queue. Turn on QuestShade > DLSS 5 (new) > Use DLSS 5, then press QuestShade > DLSS 5 (new) > Get the DLSS 5 kit. That is an 84 MB download from our GitHub. It also needs NVIDIA's file nvngx_dlssnr.dll, which QuestShade can't include or share: it looks for it on the PC and says if it's missing. Never link to or tell people where to download that file.
The real ReShade on PC: the page QuestShade > ReShade (the real one). There you switch its effects and presets in VR, and they go on photos and videos too. It isn't included, get it only from https://reshade.me. In its installer tick OpenXR too to see it inside the headset. On Quest there is no real ReShade, only ReShade imports.

INSTALL AND UPDATE
Easiest install: the PC installer from the website. It runs on a Windows PC with the Quest plugged in by USB, not on the headset.
Install by hand: put QuestShade.dll in /sdcard/MelonLoader/com.StressLevelZero.BONELAB/Mods/ and have BoneLib there too.
There must be only one QuestShade file in Mods, named exactly QuestShade.dll. A file like "QuestShade (2).dll" is a second download and never updates itself: delete it or rename it.
QuestShade updates itself: it downloads the new version while you play, and fully restarting BONELAB switches to it.
QuestShadeUpdater.dll in the Plugins folder is optional, it installs updates when the game starts.
To turn off updates: AutoUpdate = false in QuestShade.ini. Then it stays on the version you have.
You can't go back to an older version (since 2.0.46): if an older QuestShade.dll is put in, it gets replaced by the newest one. If the newest one has a problem, say what happens and send Latest.log.
To uninstall: close BONELAB, then delete QuestShade.dll from the Mods folder and QuestShadeUpdater.dll from the Plugins folder. If you have QS Extras, also delete QuestShadeExtras.dll from Mods and QuestShadeExtrasUpdater.dll from Plugins. The PC installer has an Uninstall button that does all of it.
QuestShade comes back after deleting it: QuestShadeUpdater.dll was still in the Plugins folder and downloaded it again. Delete that file too. Fixed in 2.7.2: from then on the updater leaves it gone.
If QuestShade isn't in BoneMenu: check that BoneLib is in Mods, that there is only one QuestShade.dll, and restart the game. After a crash QuestShade can turn itself off for one launch.
The settings file is /sdcard/MelonLoader/com.StressLevelZero.BONELAB/UserData/QuestShade/QuestShade.ini. Close BONELAB before changing it.
Betas are for testers and are posted in <#1569084693112950945>.

CONTROLS
Click both thumbsticks together = open / close the camera.
Hold the right stick click = presets on/off. Double click the right stick = next preset.
With the camera out: double click the left stick = photo. Hold the left stick click = switch where the camera sits (hand, selfie, first person and so on).
With the camera out: hold right grip + right stick click = start / stop recording. Hold left grip + left stick click = hide the camera, it keeps recording.
Holding the camera: squeeze grip on a handle to grab it, tap trigger = photo, hold trigger = start / stop recording. Let go and it floats in the air.

PHOTOS AND VIDEOS
Photos and videos go to the Quest gallery (Oculus/Screenshots and Oculus/VideoShots) as soon as you stop.
Videos are 720p on every headset, on purpose: 1080p made the game lag too much. There is no setting for 1080p.
Videos are 60 fps by default since 2.0.40. Lower it with QuestShade > Camera > Camera settings > Video fps. Since 2.3.0 a video always stays at the fps you picked.
To switch to first person, third person, chest cam and so on: QuestShade > Camera > Where the camera sits.
The cameras you wear, like first person and helmet cam, stay on your avatar's head or body when you ragdoll (since 2.0.39). This is only for what the camera films, the headset view stays the same.
FOV: there are two separate settings, so if somebody does not say which one they mean, always give both. For photos, videos and clips it's QuestShade > Camera > Zoom (field of view). For what you see in the headset it's QuestShade > Your view (headset) > Field of view.
Blur / depth of field in photos and videos comes from the preset. How strong it is: BlurStrength in QuestShade.ini, 1 = normal, 0 = none, 3 = most. That isn't in the menu. It changes the headset blur too.
Depth of field in the headset: turn on QuestShade > Your view (headset) > Blur far things. How strong: also BlurStrength in QuestShade.ini.
Slow-mo effects (the vignette = dark edges, colour fringes and less colour): they come up by themselves whenever the game is slowed down, also with BONELAB's own slow-mo. To turn them off: QS Extras > Slow-mo > Slow-mo effects (all). Or one by one on the same page: Effect: dark edges, Effect: colour fringes, Effect: faded colours. Works right away. Without QS Extras there are no slow-mo effects. Setting Slow-mo itself to Off does NOT remove the effects.
The camera zooming in by itself during slow-mo is something else: QS Extras > Slow-mo > Camera zooms in while it's slow.
Motion blur strength for videos: MotionBlurStrength in QuestShade.ini, 0 to 1, normal is 0.5. On/off is QuestShade > Camera > Motion blur.
Livestreams go to YouTube, Twitch, Kick, TikTok or any RTMP server. Set it up in QuestShade > Livestream.

TIMELINE
The Timeline studio is new in 2.3.0. It is in QuestShade > Timeline. It records scenes with yourself as every character, then you add camera keyframes and effect keyframes, and render it into a video.
Timeline is built into QuestShade since 2.3.0, no other mod is needed for it. If somebody has their own Timeline mod, QuestShade uses that one. QuestShade > Timeline has a button to switch to the built-in one then. Add-ons made for Timeline (like Timeline Colliders) are meant to work with the built-in one too.
The built-in one is Timeline Overhaul by d3adlight, used with permission. It is based on Timeline by notnotnotswipez. The full mod: https://d3adlight.github.io/Timeline-Overhaul/
How to make a scene: QuestShade > Timeline > Record people, press Record and act, stop, and do it again for the next character. Then go to a time, fly the camera there and press A for a camera keyframe. Go to a later time and add the next one, the camera glides between them. For a jump cut press the right stick (or Jump cut to here) instead of A: the camera stays where the keyframe before it is, then jumps.
Effects at a certain time, like a colour fringe or a saturation spike: go to that time, then QuestShade > Timeline > Effects, click the effect, set the strength and press Add keyframe here. Quick hit here makes a short spike with one press.
Effects need a recorded scene, they don't work on normal videos you already made.
Keyframes are saved together with the scene: BoneMenu > Timeline > Save and Load.
Flashlight beams and the flashlight boost were removed from QS Extras in 2.3.0. Flashlights still light up maps and cast shadows.

PRESETS AND LOOKS
ReShade presets: put the .ini or .txt file (not a .zip, not ReShade.ini) in UserData/QuestShade/ReShade, then QuestShade > Presets (the look) > ReShade imports > Reload. No .fx files needed. That page also says why a file was skipped or failed.
Brightness, contrast, saturation, warmth, sharpness, glow, grain and more are in QuestShade > Presets (the look) > Edit preset. It always changes the preset you have on.
Lens flare: for the headset it is Your view (headset) > Lens flare (since 2.4.0, off by default, turn it up). For photos and videos it belongs to the preset: Edit preset > Lens > Lens flare (camera only). Clean Cam and Found Footage have one.
Glow (bloom): since 2.4.0 it looks like the one in BONELAB's PC version, soft and without the dotted grain around lamps. In the headset: Your view (headset) > Glow, 0 = off. In photos and videos it comes with the preset.
To share a preset: Edit preset > Share publicly, or post the file in <#1569084749769613454>.
NPCs cast shadows on the ground and walls but not on their own body (since 2.0.38), because that made weird dark patches on them.

LAG
For more fps: QuestShade > Performance > Max FPS. It can't remove lag that comes from BONELAB itself or other mods.
Lag in Fusion lobbies: every other player is a complete physics body, that is the game itself and it lands on the processor, not the graphics chip. Since 2.6.0 QuestShade gives a game that falls behind fewer physics rounds a second (72, in lobbies down to 60), by itself, no setting. Since 2.7.0 players further away get simpler models too, and Fusion Optimizations (on by itself in lobbies) does that sooner. In a test with 6 standing test dummies: 54 to 73 fps. A real lobby varies, never promise a number. It works together with the Fusion Boost mod. The Finger Physics mod adds 30 moving parts to every player in a lobby.
Shadows, soft shadow edges, wet floors, clouds and the night vision overlay cost the most fps. Close the camera when you're not filming.
Lag only while recording: update to the newest version, then set QuestShade > Camera > Camera settings > Video fps to 30 or 24.
If it still lags: send MelonLoader/Latest.log from a session with about 30 seconds of recording.
If recording crashes or breaks videos: set EncoderThread = false under [Camera] in QuestShade.ini and send the log.
Void G114 is a heavy map even without recording.

DLSS 5
DLSS 5 makes a FINISHED video or photo look more realistic (faces, hands, guns, light). It never changes what you see in the headset and gives no fps.
It is not live because it needs a strong NVIDIA graphics card, and sending every frame to a PC and back is too slow for VR.
It is optional and off by default. It sends the clip to our server, it does NOT run on the headset. It's free and for everyone on Quest. (On PC it is different: there it runs on the player's own PC, see ON PC.)
How to use it: QuestShade > DLSS 5 (new) > turn on Use DLSS 5. From then on every new QuestShade video and photo is sent by itself. Keep the game open until it says done.
The result is saved next to the normal clip in the gallery, with -DLSS5 at the end of the name. The normal one is kept too.
Only want the DLSS 5 photo, or storage is full: turn on More DLSS 5 settings > Delete normal photo when done (new in 2.0.46, off by default). The normal photo goes away only once the DLSS 5 one is saved. Videos always keep the normal one, delete those yourself in the gallery.
Only clips made after turning it on are sent by themselves. For the last one before that: More DLSS 5 settings > Send my last video again.
The DLSS 5 version of a video is 1080p, the normal clip stays 720p.
The bodycam overlay, the GoPro overlay and the date in the corner stay exactly as they are in DLSS 5 videos and photos (since December 27, 2026, on the server, so it works with every QuestShade version). Before that DLSS 5 painted the letters grey. Overlays that change the whole picture (night vision, frost, blood, old film and so on) still go through DLSS 5.
Too strong or looks weird: set Look to Faithful (Normal is stronger since December 26), or Passes to 1, or lower Strength %. Too weak: Look on Strong or Extreme, or more Passes.
Want it to look like real life: set Look to Realistic (new in 2.0.41). It is plain DLSS 5 with no colour filter on top. To keep the game's own colours with it, set Keep my colours to 1.
It can make small things up, so faces and details may not look exactly like the game.
Faces look wrong, old or not like the character: turn on "Don't reconstruct face lighting" (new in 2.0.41). Cartoon and robot faces may not be recognised by it.
Slow: it depends on the player's Wi-Fi and on how many people are sending. Leave Lossless off, that's 5 times bigger.
Videos up to 30 minutes. The server works on up to 3 videos at once for everybody together, the rest wait in line. There is no daily limit per person.
There is one daily limit for everybody together (the free Cloudflare plan). If it's used up the menu says "Cloudflare usage hit" and when it resets (midnight UTC). Clips that are already in line still get finished, and those players can usually still send up to 2 more. All others wait and go by themselves after that while the game is open.
"MonkeOnYT's PC is down right now. Check back later." means the server is off. Press Queue for later: the clip sends itself when the server is back and the game is open.
3D data (new in 2.0.44): with each clip the headset also sends how far away things are and where the camera, hands, guns, NPCs and players in the shot are. The server uses it to know exactly how everything moved, and to take away dark shadows that can't be real (a gun held up high that looked like it was lying on the floor). It only runs while recording or taking a photo with DLSS 5 on, and turns itself off if it's too slow on that headset or the game closed right when it started. It is automatic, there is no switch in the menu. Off switch: Send3DData = false under [DLSS5] in QuestShade.ini.
Privacy: the server deletes the clip and its 3D data after the headset got it back, or after a while if nobody picks it up. It only keeps a 5 character code made from the internet address to count people, which can't be traced back to anyone.
Warnings on this Discord: staff give W1, then W2, then BANNED (can read everything, can't post or react); breaking the rules once more after that gets you removed. You can't give or take them away; people who think it's a mistake can DM a moderator.
Bans (never bring this up yourself; when somebody asks, answer truthfully and shortly, and point to the Privacy part of the website for what QuestShade sends): MonkeOnYT can ban a player or a name (the Meta username, the name on the GoPro overlay or the creator name on shared presets) from all of QuestShade or only from its online stuff (DLSS 5 and shared presets), for a time or for good. Somebody who is banned sees it in the game, with the reason. A new name or an older version doesn't end a ban. For this, QuestShade sends those names (now and before) to its server, the Meta username since 2.0.50; CountMe = false in QuestShade.ini stops the sending, but doesn't get around a ban. You can't ban or unban anybody and you don't know who is banned: whoever thinks it's a mistake opens a private ticket in <#1572591591556649111>.
The number of players "shading right now" on the website is anonymous. CountMe = false in QuestShade.ini turns it off.
DLSS 5 in QuestShade isn't made or supported by NVIDIA.

CRASHES
QuestShade works with the BONELAB hotfix from December 2026 (1.3590) and with the version before it.
If the game crashes with a version older than 2.0.31: download the newest QuestShade.dll and replace the old one by hand, because the game may close before the updater is done.
If it still crashes on the newest version: 1) check if the game starts with only QuestShade.dll taken out of Mods. 2) After the crash start the game one more time, then send Latest.log. That log says where the launch before it died.
The log is a text file: /sdcard/MelonLoader/com.StressLevelZero.BONELAB/MelonLoader/Latest.log. You can attach it in Discord right here.

FAST RUNTIME (since 2.5.0)
LemonLoader's own runtime was built without optimization. QuestShade swaps it for an optimized build of the same source, which makes all code mods cheaper. Don't promise a number of fps, it depends on the map and mods.
The first time it shows "RESTARTING IN 10 TO UPDATE RUNTIME" and closes the game. That is not a crash: open BONELAB again. It never happens while recording.
If the game doesn't get going with it, the original runtime is used at the next start by itself. Off switch: BoneMenu > QuestShade > More > Fast runtime (takes two starts). Without the menu: put an empty file called original-runtime.txt into UserData/QuestShade. The same happens if BONELAB is closed while it is still loading: that next session is slower (the log says "Runtime: original"), and the start after it is fast again. So suddenly much lower fps everywhere: restart BONELAB once.
It is only swapped if the player has exactly the runtime it was made from, otherwise nothing is touched.

FIXED IN (so updating helps)
2.8.2: PC only: small version without QuestShade's shadows and light, BONELAB's own glow and colours stay on, new Extra glow setting, bright skies no longer turn plain white in photos, and a video no longer stops when you click another window. Nothing changes on Quest.
2.8.1: PC only: Input devices page to pick and test the microphone. Nothing changes on Quest.
2.8.0: works on PC. Quest: shadow quality works with soft shadows now, new shadow distance setting, less lag in Fusion lobbies for people who also have the Finger Physics mod (42 to 48-50 fps with 4 players in one test; without that mod nothing changes there), starting without internet no longer skips the next update check.
2.7.2: after deleting QuestShade.dll the updater downloaded it again at the next start, so QuestShade could not be uninstalled that way. Now it stays gone.
2.7.1: the edges of the view flickered while turning your head in 2.7.0 (the game's fog was only worked out for every second picture). Fixed, and the headset picture always keeps its full size again.
2.7.0: players and heavy objects further away get simpler models (up close nothing changes), small gear on far players isn't drawn, Fusion Optimizations page. Also fixed: shadows floating next to things in maps with a very far view. Halfway Park on a Quest 3S on battery: turning 75 to 88 fps, with objects 86 to 89, recording 60 to 67. Recording isn't at 90. This is phase 3 of FPS Overhaul 2.
2.6.0: headset motion blur (Motion blur above 0) no longer makes the whole game slow, and it is really visible now: before, it cost a lot and showed nothing. Halfway Park on a Quest 3S on battery with it on: empty 44 to 89 fps, with objects 42 to 85, recording 34 to 60. Heavy maps and Fusion lobbies: fewer physics rounds while the game falls behind. The QuestShade.zip of 2.5.1 didn't unzip right on Quest, 2.6.0 does. This is phase 2 of FPS Overhaul 2.
2.5.0: better fps with the same picture (shadows are only worked out where there can be one), and the fast runtime, see FAST RUNTIME. Halfway Park on a Quest 3S: empty map 53 to 88 fps, with objects 52-56 to 81. Recording is much faster too: 37 to 59 fps, with objects 33 to 54. This was phase 1 of FPS Overhaul 2.
2.4.0: new glow without the dotted grain around lamps, and lens flare in the headset is back (off by default). Also fixed: thin see-through lines or stripes in blocky shapes around the edge of your view (in the headset and in headset recordings), and shadows, puddles or underwater light missing out there. That was a bug in 2.2.0 to 2.3.1 (shadows and sharpening drew them), not a setting (not TV lines, not TV static). On an older version: update. Until then, turning off QuestShade > Shadows > Shadows and QuestShade > Your view (headset) > Presets show in your headset hides them.
2.0.31: two QuestShade crashes (when a level opens, and again and again after one crash).
2.0.34: clouds made the game lag all the time in 2.0.33.
2.0.36: DLSS 5 videos come back about 4 times faster.
2.0.40: the black frame at the start of videos.
2.0.46: a switch to delete the normal photo once the DLSS 5 one is saved, and older versions get replaced by the newest one.
2.0.45: what sprays out of a nullbody when you hit it now has the colour picked for glowing nullbodies (always on with Glowing Nullbodies, no extra switch). Everyone else's blood stays the same, that is QS Extras > Blood.
2.0.44: DLSS 5 gets real 3D data (see DLSS 5), and the zoom pop-up is gone: while you zoom by hand, the text above the camera shows it live, like 1.7x.
2.0.42: your head and hair sit on your neck in the in-game camera and in your shadow (they used to be pushed away from it). Nothing changes in the headset. If the Head Offset Fixer mod is installed, QuestShade leaves the camera to it and only fixes the shadow. Off switch: HeadOnNeck = false under [Camera] in QuestShade.ini. The DLSS 5 look Realistic also got better, that part runs on the server so 2.0.41 has it too.
2.0.41: new DLSS 5 look Realistic, and face protection is now a switch ("Don't reconstruct face lighting"), off by default.

NOT POSSIBLE (say "you can't" only for things in this part)
Not possible: DLSS 5 or DLSS live in the headset, or for more fps.
Not possible: real ray tracing, it is too heavy for a Quest.
Not possible: several lamp shadows at once, too heavy.
Not possible: 1080p recording on the headset.
QuestShade has no gore mods. QS Extras has custom blood colours and textures.
Friends, dates of updates and what comes next: you don't know these.

CHANNELS
Help: <#1569084792027480075>. Bug reports: <#1569084793256280084>. Suggestions: <#1569084794376036575>. Private ticket with staff: <#1572591591556649111>. Downloads: <#1569084680794284076>. Changelog: <#1569084709726593055>. Share presets: <#1569084749769613454>.
`;
