"""DLSS 5 on the player's own PC. Started by QuestShade (src/DlssLocal.cs) for one video or photo at a time. Nothing in here uses the internet.

    local.py <job.json>      {"file", "photo", "to", "status", "settings"}

The work is done by the same files the Quest server uses (dlss5/server): render.py and what it needs. What it says goes into the status file."""
import json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ["DLSS5_RUN"] = os.path.join(os.path.dirname(HERE), "run")
sys.path.insert(0, HERE)


def main():
    with open(sys.argv[1], encoding="utf-8") as f: job = json.load(f)

    def say(**k):
        with open(job["status"], "w", encoding="utf-8") as f: f.write(json.dumps(k))

    say(at=0)
    try:
        import av, limits, render
    except ImportError as e:
        say(error="The DLSS 5 kit is damaged. Get it again", why=str(e)); return 3
    try:
        limits.MAX_SIDE, limits.MAX_PIXELS, limits.MAX_FRAMES = 3840, 3840 * 2176, limits.MAX_SECONDS * 121        # the PC version records up to 4K and 120 fps
        render.say = say; render.polite(-1); s = limits.settings(job["settings"])
        with open(job["to"], "w+b") as f: r = (render.photo if job["photo"] else render.video)(job["file"], f, s)
        say(done=True, **r); return 0
    except render.Bad as e: say(error=str(e)); return 2
    except av.error.InvalidDataError as e: say(error="That video is damaged", why=str(e)); return 2
    except Exception as e:
        why = f"{type(e).__name__}: {e}".replace('"', "'").replace("\\", "/")
        say(error="DLSS 5 couldn't do that one. It needs a strong NVIDIA RTX card and a new driver", why=why); return 3


if __name__ == "__main__":
    code = main(); sys.stdout.flush(); os._exit(code)      # (not waiting for threads that are stuck in a video)
