#!/usr/bin/env python3
"""One-off: fold the pre-rename profile into the new one, then remove the old folder.

The rename moved the profile directory (AppPaths keys it off the product name), so the
browser came up on a fresh, all-defaults profile and lost the user's tuned settings —
including the TabMode that keeps tabs in child processes. AppPaths.AdoptLegacyProfile now
does this for entries the new profile does not have; this script finishes the job for the
one file where both sides have every key: settings.json.

The rule for a key both files carry: the new value only wins if it differs from what the
code writes by default. A new profile is created by serializing defaults, so a key sitting
on its default proves nobody chose it, and the older, deliberately-tuned value wins. A key
the user did change today (TabMode) matches the old file anyway.

Everything is backed up inside the new profile before anything is deleted.
"""

import json
import os
import shutil
import sys

# RenderingSettings field initializers, as of this writing. Anything not listed is
# treated as "no default known", so the old value never overrides it.
CODE_DEFAULTS = {
    "Preset": 0,                    # PerformancePreset.Balanced
    "GpuAcceleration": True,
    "VSync": False,
    "TargetFps": 60,
    "AntiAliasing": 2,              # AntiAliasMode.High  (None0 Normal1 High2 Subpixel3)
    "DirtyRegions": True,
    "PictureCaching": True,
    "SmoothScrolling": True,
    "ResolutionScale": 1,
    "ShowFps": False,
    "JsEngine": "Jint",
    "UseCustomHtmlParser": True,
    "TabMode": "process",           # default is now multi-process
}


def main():
    roaming = os.environ["APPDATA"]
    new_dir = os.path.join(roaming, "Acrux")
    old_dir = os.path.join(roaming, "UpBrowser")
    new_file = os.path.join(new_dir, "settings.json")
    old_file = os.path.join(old_dir, "settings.json")

    if not os.path.isfile(new_file):
        print("no current profile; nothing to do")
        return 1

    new = json.load(open(new_file, encoding="utf-8"))
    old = json.load(open(old_file, encoding="utf-8")) if os.path.isfile(old_file) else {}

    merged = dict(new)
    changed = []
    for key, legacy in old.items():
        current = merged.get(key, "<missing>")
        if key not in merged:
            changed.append((key, current, legacy, "missing from the new profile"))
            merged[key] = legacy
        elif current != legacy and CODE_DEFAULTS.get(key, object()) == current:
            changed.append((key, current, legacy, "new value is just the code default"))
            merged[key] = legacy

    stamp = "pre-acrux"
    shutil.copy2(new_file, os.path.join(new_dir, f"settings.{stamp}-new.json"))
    if old:
        shutil.copy2(old_file, os.path.join(new_dir, f"settings.{stamp}-old.json"))

    with open(new_file, "w", encoding="utf-8") as fh:
        json.dump(merged, fh, indent=2)
        fh.write("\n")

    print(f"merged settings.json ({len(changed)} key(s) restored from the pre-rename profile):")
    for key, was, now, why in changed:
        print(f"  {key}: {was!r} -> {now!r}   ({why})")
    for key in ("VSync", "AntiAliasing", "TabMode"):
        print(f"  final {key} = {merged.get(key)!r}")

    if os.path.isdir(old_dir):
        leftover = os.listdir(old_dir)
        if leftover == ["settings.json"] or not leftover:
            shutil.rmtree(old_dir)
            print(f"removed {old_dir} (its settings.json is kept in the new profile as "
                  f"settings.{stamp}-old.json)")
        else:
            print(f"left {old_dir} in place, it still holds: {leftover}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
