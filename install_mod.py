#!/usr/bin/env python3
"""Build (optionally) and install a mod from this repo into the game's Mods folder.

Usage:
    python install_mod.py <ModName> [--build] [--game-dir <path>] [--dest-name <folder>]

The game folder is taken from, in order: --game-dir, the GameDir environment variable,
Directory.Build.user.props, then the default Steam location (the same lookup the build uses).

The deployed folder name is taken from, in order: --dest-name, the last part of `contentfolder` in the
mod's workshop.vdf (so the install lands where SteamCMD uploads from), then the mod's folder name.

The deployed folder is replaced, not merged, so files removed from the repo don't linger there and
get uploaded to the Workshop.
"""

import argparse
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent
DEFAULT_GAME_DIR = r"C:\Program Files (x86)\Steam\steamapps\common\Library Of Ruina"
# Top-level entries of a mod folder that the game (or the Workshop page) uses. Everything else
# (Source/, .vdf files, notes) is development-only.
RUNTIME_ENTRIES = ["StageModInfo.xml", "Assemblies", "Resource"]
PREVIEW_SUFFIXES = {".jpg", ".jpeg", ".png"}
# PDBs are git-ignored and shouldn't be uploaded with the mod.
IGNORED_PATTERNS = shutil.ignore_patterns("*.pdb")


def find_game_dir(cli_value):
    if cli_value:
        return Path(cli_value)
    if os.environ.get("GameDir"):
        return Path(os.environ["GameDir"])
    user_props = REPO_ROOT / "Directory.Build.user.props"
    if user_props.is_file():
        match = re.search(r"<GameDir>\s*(.*?)\s*</GameDir>", user_props.read_text(encoding="utf-8"))
        if match:
            return Path(match.group(1))
    return Path(DEFAULT_GAME_DIR)


def find_dest_name(mod_dir, cli_value):
    if cli_value:
        return cli_value
    vdf = mod_dir / "workshop.vdf"
    if vdf.is_file():
        match = re.search(r'"contentfolder"\s+"([^"]+)"', vdf.read_text(encoding="utf-8"))
        if match:
            # Paths in a .vdf are written with escaped backslashes.
            name = match.group(1).replace("\\\\", "\\").rstrip("\\/")
            return re.split(r"[\\/]", name)[-1]
    return mod_dir.name


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("mod", help="mod folder name in this repo, e.g. AsyncAutosave")
    parser.add_argument("--build", "-b", action="store_true", help="run dotnet build before installing")
    parser.add_argument("--game-dir", help="Library of Ruina install folder (the one holding LibraryOfRuina_Data)")
    parser.add_argument("--dest-name", help="folder name to install as under Mods/")
    args = parser.parse_args()

    mod_dir = REPO_ROOT / args.mod.strip("\\/")
    if not (mod_dir / "StageModInfo.xml").is_file():
        mods = sorted(p.name for p in REPO_ROOT.iterdir() if (p / "StageModInfo.xml").is_file())
        sys.exit(f"'{args.mod}' is not a mod in this repo. Mods: {', '.join(mods)}")

    game_dir = find_game_dir(args.game_dir)
    mods_root = game_dir / "LibraryOfRuina_Data" / "Mods"
    if not mods_root.is_dir():
        sys.exit(f"Mods folder not found: {mods_root}\nPass --game-dir with the game's install folder.")

    if args.build:
        csproj = mod_dir / "Source" / f"{mod_dir.name}.csproj"
        build_cmd = ["dotnet", "build", str(csproj)]
        if args.game_dir:
            build_cmd.append(f"-p:GameDir={game_dir}")
        if subprocess.run(build_cmd).returncode != 0:
            sys.exit("Build failed; nothing installed.")

    if not any((mod_dir / "Assemblies").glob("*.dll")):
        sys.exit(f"No DLLs in {mod_dir / 'Assemblies'}. Build first (--build).")

    dest = mods_root / find_dest_name(mod_dir, args.dest_name)
    if dest.exists():
        shutil.rmtree(dest)
    dest.mkdir()

    for name in RUNTIME_ENTRIES:
        src = mod_dir / name
        if src.is_dir():
            shutil.copytree(src, dest / name, ignore=IGNORED_PATTERNS)
        elif src.is_file():
            shutil.copy2(src, dest / name)
    for src in mod_dir.iterdir():
        if src.is_file() and src.suffix.lower() in PREVIEW_SUFFIXES:
            shutil.copy2(src, dest / src.name)

    print(f"Installed {mod_dir.name} -> {dest}")
    for path in sorted(dest.rglob("*")):
        if path.is_file():
            print(f"  {path.relative_to(dest)}")
    print("Restart the game to load the new DLLs.")


if __name__ == "__main__":
    main()
