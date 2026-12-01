#!/usr/bin/env python3
"""One-off repair: a directory listing that still names the rendering project by its
brand instead of its folder, and any project-file path separator form the anchored
passes could not reach.

Run: python tools/fix_dir_names.py
"""

import glob
import os

ROOT = os.path.abspath(os.path.dirname(__file__) + "/..")

REPLACEMENTS = [
    ("Prism/", "Acrux.Rendering/"),
    ("Prism" + chr(92), "Acrux.Rendering" + chr(92)),
]


def targets():
    yield os.path.join(ROOT, "README.md")
    yield from glob.glob(os.path.join(ROOT, "snapshots", "*.ps1"))
    yield from glob.glob(os.path.join(ROOT, "*.txt"))


def main():
    for path in targets():
        if not os.path.isfile(path):
            continue
        raw = open(path, "rb").read()
        try:
            text = raw.decode("utf-8")
            enc = "utf-8"
        except UnicodeDecodeError:
            # These docs are legacy GBK on disk. latin-1 round-trips bytes 1:1, so the
            # replacement can only ever touch the ASCII name we are after.
            text = raw.decode("latin-1")
            enc = "latin-1"
        before = text
        for old, new in REPLACEMENTS:
            text = text.replace(old, new)
        if text != before:
            open(path, "wb").write(text.encode(enc))
            print("fixed", os.path.relpath(path, ROOT), "(read as", enc + ")")
    print("done")


if __name__ == "__main__":
    main()
