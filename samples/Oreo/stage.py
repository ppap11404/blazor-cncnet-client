"""Create a fresh Oreo client distribution from a clean local installation."""
import argparse
import hashlib
import json
from pathlib import Path
from shutil import copy2
import subprocess

HERE = Path(__file__).resolve().parent
OPTIONAL = {"AsterRing", "TrellisFortress"}
BUNDLED = ("PolarEcho.oreopak", "Nightwatch.oreopak", "SignalRun.oreopak")


def copy(src, dst):
    if src.is_symlink() or not src.is_file():
        raise ValueError(f"Expected a regular file: {src}")
    dst.parent.mkdir(parents=True, exist_ok=True)
    copy2(src, dst)


def tree(src, dst, *, slim=False):
    if not src.is_dir():
        raise FileNotFoundError(src)
    for file in src.rglob("*"):
        rel = file.relative_to(src)
        if not file.is_file() or any(part.lower() in {"logs", "bin", "obj", "cache", "userdata"}
                                     or part.startswith(".") for part in rel.parts):
            continue
        if file.suffix.lower() in {".pdb", ".bak", ".log", ".tmp", ".old", ".sav"}:
            continue
        if slim and file.suffix.lower() == ".xnb":
            continue
        copy(file, dst / rel)


def build_plugins(client, dest):
    launcher = dest / "OreoLauncher.exe"
    subprocess.run(["csc.exe", "/nologo", "/target:winexe", "/codepage:65001",
                    "/win32icon:Resources\\clienticon.ico", "/out:" + str(launcher), "OreoLauncher.cs"],
                   cwd=HERE, check=True)
    for proj in sorted((HERE / "Plugins").glob("*/*.csproj")):
        plugin = dest / "Plugins" / proj.parent.name
        subprocess.run(["dotnet", "build", str(proj), "-c", "Release",
                        "-p:CncNetClientDir=" + str(client), "-o", str(plugin)], check=True)
        for file in plugin.glob("*.pdb"):
            file.unlink()
        license_file = proj.parent / "LICENSE"
        if license_file.is_file():
            copy(license_file, plugin / "LICENSE")


def render_assets(engine, game):
    manifest = json.loads((engine / "RenderAssets.json").read_text(encoding="utf-8"))
    for section, entries in manifest.items():
        for name, expected in entries.items():
            src = (engine / name).resolve()
            if ".." in Path(name).parts or not src.is_relative_to(engine) or not name.startswith(("RenderAssets/", "RenderFilters/")):
                raise ValueError(name)
            if hashlib.sha256(src.read_bytes()).hexdigest() != expected:
                raise ValueError(f"Asset hash mismatch: {src}")
            if section == "runtime":
                copy(src, game / name)
    copy(engine / "RenderAssets/Presets/moonlight.json", game / "oreo-render-preset.json")


def stage_campaigns(game, player, books):
    """Copy only explicitly distributed books. Never ship the authoring tools or player slots."""
    runtime = (game / "OreoPlayer.exe").resolve()
    copy(player, runtime)
    folder = game / "Campaigns"
    folder.mkdir()
    identities = set()
    for src in books:
        target = folder / src.name
        if (src.suffix.lower() != ".oreopak" or src.name.lower().startswith("installing-")
                or target.exists()):
            raise ValueError(f"Expected a distinct campaign file: {src}")
        copy(src, target)
        result = subprocess.run([str(runtime), "--campaign", src.name], cwd=game,
                                input=b'{"op":"verify"}', stdout=subprocess.PIPE, timeout=120)
        if result.returncode:
            raise ValueError(f"Invalid campaign {src.name}: {result.stdout.decode('utf-8', 'replace')}")
        info = json.loads(result.stdout)
        identity = (info["id"], info["season"])
        digest = hashlib.sha256()
        with target.open("rb") as stream:
            for block in iter(lambda: stream.read(1 << 20), b""):
                digest.update(block)
        if (info["protocol"] != 1 or info["mode"] != "solo" or identity in identities
                or info["package"] != digest.hexdigest()):
            raise ValueError(f"Duplicate or incompatible campaign {src.name}: {identity}")
        identities.add(identity)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("install", type=Path, help="Clean Oreo-CnCNet content directory")
    parser.add_argument("engine", type=Path, help="Oreo source checkout")
    parser.add_argument("output", type=Path, help="New directory outside the install")
    parser.add_argument("--standard", action="store_true", help="Separate two optional mods and omit legacy XNB")
    parser.add_argument("--exe", type=Path, help="Override Game/Oreo.exe with a fresh build")
    parser.add_argument("--player", type=Path, help="Matching oreo-player build (default Game/OreoPlayer.exe)")
    parser.add_argument("--campaign", action="append", type=Path,
                        help="Include this .oreopak (repeatable). Replaces the list of bundled samples.")
    parser.add_argument("--data", type=Path, help="Local retail data for private testing only")
    parser.add_argument("--client", type=Path, help="Clean Windows self-contained client publish directory")
    args = parser.parse_args()
    base, engine, out = (p.resolve() for p in (args.install, args.engine, args.output))
    client = (args.client or base / "ClientApp").resolve()
    if any(out.is_relative_to(parent) for parent in [base, engine, client, HERE]):
        parser.error("Choose a separate output directory")
    out.mkdir(parents=True, exist_ok=False)
    dest = out / "Oreo"
    game = dest / "Game"
    tree(client, dest / "ClientApp")
    tree(base / "Resources", dest / "Resources", slim=args.standard)
    tree(HERE / "Resources", dest / "Resources")
    tree(HERE / "Game/INI", game / "INI")
    copy(HERE / "launcher.ini", dest / "launcher.ini")
    for folder in ["Maps", "MapPreviews", "Resources", "languages", "Terrain"]:
        tree(base / "Game" / folder, game / folder)
    for mod in ["GatewayUrban", "MirageSlate", *sorted(OPTIONAL)]:
        target = out / "Extras/Game" if args.standard and mod in OPTIONAL else game
        tree(base / "Game/Mods" / mod, target / "Mods" / mod)
    copy(args.exe or base / "Game/Oreo.exe", game / "Oreo.exe")
    books = args.campaign
    if books is None:
        books = [p for name in BUNDLED if (p := base / "Game/Campaigns" / name).is_file()]
    stage_campaigns(game, args.player or base / "Game/OreoPlayer.exe", books)
    for filename in ["dxcompiler.dll", "LICENSE-DXC.txt", "LICENSE-GPL", "THIRD_PARTY_LICENSES.html"]:
        copy(base / "Game" / filename, game / filename)
    render_assets(engine, game)
    build_plugins(dest / "ClientApp", dest)
    theme = dest / "Plugins/oreo-afterfall"
    tree(HERE / "Plugins/oreo-afterfall", theme)
    for name in ["lock.wav", "steel-hit.wav"]:
        local = base / "Plugins/oreo-afterfall/assets" / name
        if local.is_file():
            copy(local, theme / "assets" / name)
    catalog = dest / "ClientApp/PluginCenter/plugin-catalog.json"
    entries = json.loads(catalog.read_text(encoding="utf-8-sig"))
    entries["plugins"] = [p for p in entries["plugins"] if p["id"] != theme.name]
    entries["plugins"].append(json.loads((theme / "catalog-entry.json").read_text(encoding="utf-8")))
    catalog.write_text(json.dumps(entries, ensure_ascii=False, indent=2), encoding="utf-8")
    music = dest / "Resources/MainMenuTheme.wma"
    if music.exists():
        if not any(music.with_suffix(ext).is_file() for ext in (".ogg", ".mp3", ".wav")):
            raise ValueError("Run Convert-MenuMusic.ps1 on the source Resources folder first")
        music.unlink()
    for folder in ["Client", "RuntimeTemp", "ClientApp/logs", "Game/logs", "Game/replays",
                   "Game/saves", "Game/Data", "Game/Maps/Custom"]:
        (dest / folder).mkdir(parents=True, exist_ok=True)
    if args.data:
        for f in args.data.iterdir():
            if f.suffix.lower() in {".mix", ".csf"}:
                copy(f, game / "Data" / f.name)
    (game / "config.toml").write_text('[paths]\nra2_dir = "Data"\nsettings_dir = "."\n', encoding="ascii")
    (game / "VERA.INI").write_text("[VERA]\nLanguage=zh-CN\nSkipIntro=yes\n", encoding="ascii")
    (game / "RA2MD.ini").write_text("[Video]\nScreenWidth=1280\nScreenHeight=720\n[Intro]\nPlay=no\n", encoding="ascii")
    (dest / "ClientSettings.ini").write_text("[Options]\nTranslation=zh-CN\n[MultiPlayer]\nTheme=afterfall\n[Channels]\nOREO=True\nYR=False\n", encoding="ascii")
    print(dest)


if __name__ == "__main__":
    main()
