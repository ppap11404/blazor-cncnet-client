"""Run the real, packaged player protocol in an isolated directory. Never starts a match."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from stage import stage_campaigns


def require(ok, description):
    if not ok:
        raise RuntimeError(description)


def exercise(root, source, book):
    game = root / "Oreo 单人战役" / "Game"
    game.mkdir(parents=True)
    shutil.copyfile(source / "Oreo.exe", game / "Oreo.exe")
    stage_campaigns(game, source / "OreoPlayer.exe", [book])
    require(not (game / "UserData").exists(), "Verification created a player profile")

    def call(op, *, name=book.name, reject=False, **fields):
        payload = json.dumps(dict(op=op, **fields), ensure_ascii=False).encode()
        p = subprocess.run([game / "OreoPlayer.exe", "--campaign", name], cwd=game,
                           input=payload, capture_output=True, timeout=90,
                           creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        reply = json.loads(p.stdout)
        require((p.returncode != 0) == reject and ("error" in reply) == reject,
                f"Unexpected {op} result {p.returncode}: {str(reply)[:200]}")
        return reply

    info = call("inspect")
    key = info["package"]
    require(info["protocol"] == 1 and info["mode"] == "solo", "Unexpected player protocol")
    call("cover", package=key)
    call("inspect", name="../outside.oreopak", reject=True)
    call("open", slot="../invalid", package=key, reject=True)
    call("open", package="0" * 64, reject=True)
    call("settle", outcome="won", reward=999, reject=True)
    call("flow.play", inputs=[], reject=True)
    empty = call("open", package=key, slot="default")
    require({s["slot"] for s in empty["slots"]} == {"default", "second", "third"}, "Missing slots")
    state = empty["state"]
    require(state["cleared"] == 0 and not state["running"], "Unexpected initial state")
    version = state["version"]
    levels = [level["id"] for level in state["difficulties"] if level["id"] != state["difficulty"]]
    if levels:
        patch = dict(action="difficulty", id=levels[0], version=version, package=key, slot="default")
        changed = call("change", **patch)["state"]
        require(changed["difficulty"] == levels[0], "Difficulty not changed")
        call("change", reject=True, **patch)
        require(call("open", slot="second", package=key)["state"]["difficulty"] == state["difficulty"],
                "A change affected a different slot")
        reset = call("archive", slot="default", version=changed["version"], package=key)
        require(reset["hasArchive"], "Archive not registered")
        restored = call("restore", slot="default", version=reset["state"]["version"], package=key)
        require(restored["state"]["difficulty"] == levels[0], "Archive not restored")

    truncated = game / "Campaigns" / "broken.oreopak"
    with book.open("rb") as src:
        truncated.write_bytes(src.read(20))
    call("verify", name=truncated.name, reject=True)
    require(call("verify")["package"] == key, "An invalid import changed the installed campaign")
    print(f"PASS {info['title']} ({info['id']} v{info['season']})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path, help="Game directory in the staged Windows client")
    args = parser.parse_args()
    source = args.game.resolve(strict=True)
    books = sorted((source / "Campaigns").glob("*.oreopak"))
    require(books, "Supply at least one playable campaign")
    for book in books:
        with TemporaryDirectory(prefix="oreo-campaign-") as temp:
            root = Path(temp)
            try:
                exercise(root, source, book)
            finally:
                # Windows can briefly hold the executable image after process exit.
                image = root / "Oreo 单人战役" / "Game" / "OreoPlayer.exe"
                for attempt in range(10):
                    try:
                        image.unlink(missing_ok=True)
                        break
                    except PermissionError:
                        if attempt == 9:
                            raise
                        time.sleep(0.1)


if __name__ == "__main__":
    main()
