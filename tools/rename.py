#!/usr/bin/env python3
"""Rename the product: UpBrowser -> Acrux.

Written as a script rather than by hand because the names live in places a compiler
cannot check: the embedded-resource logical name is built from a literal prefix
(``UpBrowser.Core.Resources.`` in DocumentManager), the default namespace and assembly
name of every project come from its file name, the child engine host is located by a
hard-coded ``UpBrowser.JsEngineHost.exe`` path, the snapshot tooling under ``snapshots/``
invokes ``dotnet run --project UpBrowser``, and the IPC object names are strings on both
sides of a process boundary. One ordered pass over the whole surface is the only way
these stay consistent - and tools/verify_rename_only.py exists to prove the pass was
identifier-only.

THE TREE KEEPS ITS ORIGINAL SHAPE. Only the brand root changes:

    UpBrowser                 -> Acrux              (shell)
    UpBrowser.Core            -> Acrux.Core         (engine kernel)
    UpBrowser.Core.Layout     -> Acrux.Core.Layout  (layout)
    UpBrowser.Rendering       -> Acrux.Rendering    (rendering)
    UpBrowser.PageContract    -> Acrux.PageContract
    UpBrowser.PageHost        -> Acrux.PageHost
    UpBrowser.JsEngine*       -> Acrux.JsEngine*
    UpBrowser.<rest>          -> Acrux.<rest>

The engines' brand names - Cruxism (core), Aurora (layout), Prism (rendering) - are
subordinate to Acrux and are carried in prose, type vocabulary (AuroraBox, LayoutAurora)
and headings, NOT in the namespace tree. Promoting a subsystem to a namespace root
breaks resolution for every reference that leaned on the enclosing chain: code inside
``UpBrowser.Core.Layout`` can write ``Dom.Element`` because ``UpBrowser.Core`` is an
ancestor that owns ``UpBrowser.Core.Dom``; make layout a root called ``Aurora`` and 54
of those references stop compiling. That was tried and reverted.

Every identifier that crosses a boundary is rewritten here, in the same pass as its
writer and its reader, because leaving one half behind fails *silently*:

* named pipes / shared memory: ``UpBrowser_Tab_*``, ``UpBrowser_JS_*``, ``UpBrowser_Mmap_*``
* the internal URL scheme ``upbrowser://``
* diagnostics files (``upbrowser_*.log``) and the env switches ``UPBROWSER_*``
* ``Process.GetProcessesByName("UpBrowser")`` in the orphan check - it asserts on the
  shell executable name, and if that keeps the old name the check passes while proving
  nothing
* the injected JS bridge global ``__upbrowser``
* source-generated type names with the brand glued on (``UpBrowserJsonContext``)

Deliberately NOT touched: the developer CLI switches (``--proctest``, ``--localshot``,
``--interact`` ...). They carry no brand, and renaming them would only break the gate
commands this repository is verified with.

Usage:
    python tools/rename.py            # dry run: report what would change
    python tools/rename.py --apply    # rewrite contents, then rename files and dirs
"""

import os
import re
import subprocess
import sys

ROOT = os.path.abspath(os.path.dirname(__file__) + "/..")

# Longest and most specific first: "UpBrowser.Core.Layout" has to be consumed before
# "UpBrowser.Core", and the bare "UpBrowser" rule runs last so nothing shorter can eat a
# prefix it needs. No rule's replacement contains any rule's pattern, so applying them
# left to right is safe.
MAPPING = [
    ("UpBrowser.Core.Layout", "Acrux.Core.Layout"),
    ("UpBrowser.Core.Tests", "Acrux.Core.Tests"),
    ("UpBrowser.Core", "Acrux.Core"),
    ("UpBrowser.PageContract", "Acrux.PageContract"),
    ("UpBrowser.PageHost", "Acrux.PageHost"),
    ("UpBrowser.JsEngineProtocol", "Acrux.JsEngineProtocol"),
    ("UpBrowser.JsEngineHost", "Acrux.JsEngineHost"),
    ("UpBrowser.Rendering", "Acrux.Rendering"),
    ("UpBrowser.BrowserUi", "Acrux.BrowserUi"),
    ("UpBrowser.Platform", "Acrux.Platform"),
    ("UpBrowser.Native", "Acrux.Native"),
    ("UpBrowser.Input", "Acrux.Input"),
    ("UpBrowser.PerfSmokeTest", "Acrux.PerfSmokeTest"),
    ("UpBrowser.SmokeTest", "Acrux.SmokeTest"),
    ("UpBrowser.DiagProbe", "Acrux.DiagProbe"),
    # --- identifiers with the brand glued to the rest of the name (no separator, so a
    #     word boundary would not find them) ---
    ("UpBrowserJsonContext", "AcruxJsonContext"),
    ("UpBrowserBuiltins", "AcruxBuiltins"),
    ("UpBrowserWindowClass", "AcruxWindowClass"),
    # --- cross-process object names: keep the suffix, move the brand ---
    ("UpBrowser_JS_", "Acrux_JS_"),
    ("UpBrowser_Tab_", "Acrux_Tab_"),
    ("UpBrowser_Mmap_", "Acrux_Mmap_"),
    ("UpBrowser_TestFrames_", "Acrux_TestFrames_"),
    ("UpBrowser_Nope_", "Acrux_Nope_"),
    # --- user-visible lower-case surface ---
    ("upbrowser://", "acrux://"),
    ("__upbrowser", "__acrux"),
    ("UPBROWSER_", "ACRUX_"),
    ("upbrowser_", "acrux_"),
    ("upbrowser", "acrux"),
    # --- the shell itself ---
    ("UpBrowser", "Acrux"),
]

TEXT_EXT = {".cs", ".csproj", ".slnx", ".props", ".targets", ".json", ".md", ".html",
            ".css", ".ps1", ".sh", ".py", ".editorconfig", ".yml", ".yaml", ".js",
            ".txt", ".manifest", ".rc", ".ini"}

# third_party is vendored source, .git and bin/obj are tool and build state. The
# snapshots/ corpus is *not* skipped: its baseline PNGs are filtered out by extension,
# but its regen and diff scripts name the project they build, and a stale
# ``--project UpBrowser`` there silently stops the pixel gate from working.
SKIP_DIR = {"bin", "obj", ".git", ".vs", "third_party", "node_modules",
            ".qoder", ".qoder-cn", ".qoder-credits"}

# These scripts hold the mapping as data; rewriting them would corrupt the very table
# they apply (and the verifier that reconstructs it from HEAD).
SELF_FILES = {"tools/rename.py", "tools/rename_step2.py", "tools/verify_rename_only.py"}


def rewrite_text(text):
    """Apply the mapping in order. Returns (new_text, hits)."""
    hits = 0
    for old, new in MAPPING:
        if old == "UpBrowser":
            pattern = r"\bUpBrowser\b"   # bare rule only: glued forms are listed above
        else:
            pattern = re.escape(old)
        text, n = re.subn(pattern, new, text)
        hits += n
    return text, hits


def read_text(path):
    """Return (text, encoding). Files that are not UTF-8 are round-tripped through
    latin-1, which maps bytes 0-255 one-to-one, so a non-decodable byte survives the
    pass unchanged instead of becoming mojibake."""
    with open(path, "rb") as fh:
        raw = fh.read()
    if b"\0" in raw[:8192]:
        return None, None
    try:
        return raw.decode("utf-8"), "utf-8"
    except UnicodeDecodeError:
        return raw.decode("latin-1"), "latin-1"


def walk_files():
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIR]
        for name in filenames:
            full = os.path.join(dirpath, name)
            if os.path.splitext(name)[1] in TEXT_EXT:
                yield os.path.relpath(full, ROOT).replace("\\", "/")


def name_target(name, parent=None):
    """New name for one path component, or None when it does not change."""
    new, _ = rewrite_text(name)
    return new if new != name else None


def collect_renames():
    """Every file or directory whose own name carries the brand, deepest first so a
    child is renamed inside its parent's old path before the parent moves."""
    out = []
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIR]
        rel_dir = os.path.relpath(dirpath, ROOT).replace("\\", "/")
        if rel_dir == ".":
            rel_dir = ""
        parent = os.path.basename(rel_dir) if rel_dir else None
        for kind, names in (("dir", dirnames), ("file", filenames)):
            for name in names:
                target = name_target(name, parent)
                if target is None:
                    continue
                rel = (rel_dir + "/" + name) if rel_dir else name
                out.append((rel.count("/"), kind, rel, target))
    out.sort(key=lambda e: (-e[0], e[1] == "file"))
    return [(kind, rel, tgt) for _, kind, rel, tgt in out]


def main():
    apply = "--apply" in sys.argv
    mode = "APPLY" if apply else "DRY-RUN"

    listed = subprocess.run(["git", "-c", "core.quotepath=off", "ls-files", "-z"],
                            cwd=ROOT, capture_output=True, text=True).stdout.split("\0")
    files = sorted(set(walk_files()) | {f for f in listed if f})
    files = [f for f in files
             if f and f.replace("\\", "/") not in SELF_FILES
             and not any(p in SKIP_DIR for p in f.split("/"))
             and os.path.splitext(f)[1] in TEXT_EXT]

    total = changed = 0
    for rel in files:
        full = os.path.join(ROOT, rel)
        if not os.path.isfile(full):
            continue
        text, enc = read_text(full)
        if text is None:
            print(f"[{mode}] SKIPPED (binary) {rel}")
            continue
        new_text, hits = rewrite_text(text)
        if not hits:
            continue
        changed += 1
        total += hits
        if apply:
            with open(full, "wb") as fh:
                fh.write(new_text.encode(enc))
    print(f"[{mode}] {changed} files, {total} occurrences rewritten")

    renames = collect_renames()
    for kind, rel, target in renames:
        src = os.path.join(ROOT, rel)
        dst = os.path.join(os.path.dirname(src), target)
        # Idempotent by design: the pass has to be safe to re-run over a tree where the
        # rename already happened, and over one where a stale build server recreated an
        # old project folder as a bin/obj husk. Neither case may overwrite anything, so
        # both are reported and skipped rather than aborting the whole loop.
        if not os.path.exists(src):
            print(f"[{mode}] SKIP (already gone) {rel}")
            continue
        if os.path.exists(dst):
            print(f"[{mode}] SKIP (target exists, not merging) {rel} -> {target}")
            continue
        if apply:
            os.rename(src, dst)
        print(f"[{mode}] {kind:4} {rel} -> {target}")
    if not apply:
        print(f"[DRY-RUN] {len(renames)} renames pending; nothing written.")


if __name__ == "__main__":
    main()
