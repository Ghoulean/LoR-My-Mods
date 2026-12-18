#!/usr/bin/env python3
"""Install a save file into Library of Ruina's save folder, overwriting the current save.

Usage:
    python install_save.py <save file> [--name <file name>] [--save-dir <path>]

The game reads only save_slot_1.dat (see README.docx), so the given file is copied there under that
name by default, whatever it is called now. The source file is left untouched.

--name      File name to install the save as. Default: save_slot_1.dat.
--save-dir  Folder to install into. Default:
            %USERPROFILE%\\AppData\\LocalLow\\Project Moon\\LibraryOfRuina

The existing save is overwritten without a backup. Close the game first: it keeps its save in memory
and writes it back, which would undo the install.
"""

import argparse
import os
import shutil
import sys
from pathlib import Path

DEFAULT_NAME = "save_slot_1.dat"


def default_save_dir():
    profile = os.environ.get("USERPROFILE") or str(Path.home())
    return Path(profile) / "AppData" / "LocalLow" / "Project Moon" / "LibraryOfRuina"


def main():
    parser = argparse.ArgumentParser(description="Install a Library of Ruina save, overwriting the current one.")
    parser.add_argument("save", type=Path, help="Path to the save data to install (any name or extension).")
    parser.add_argument("--name", default=DEFAULT_NAME, help=f"File name to install as (default: {DEFAULT_NAME}).")
    parser.add_argument("--save-dir", type=Path, default=None, help="Game save folder (default: the game's LocalLow folder).")
    args = parser.parse_args()

    source = args.save.resolve()
    if not source.is_file():
        sys.exit(f"error: save file not found: {source}")

    # The name must be a bare file name so it can't place the file outside the save folder.
    if not args.name or Path(args.name).name != args.name:
        sys.exit(f"error: --name must be a file name, not a path: {args.name!r}")

    save_dir = (args.save_dir or default_save_dir()).resolve()
    if not save_dir.is_dir():
        # Don't create it: a missing folder usually means a typo or the game was never run.
        sys.exit(f"error: save folder not found: {save_dir}")

    dest = save_dir / args.name
    if dest.exists() and dest.samefile(source):
        sys.exit(f"error: source and destination are the same file: {dest}")

    shutil.copyfile(source, dest)
    print(f"Installed {source} -> {dest}")


if __name__ == "__main__":
    main()
