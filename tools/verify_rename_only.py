#!/usr/bin/env python3
"""Prove the rename touched identifiers only.

The rename moved ~530 files' worth of names. A reviewer cannot eyeball that, and "it
compiles" does not prove behaviour: an embedded-resource logical name, a named-pipe
prefix or a string compared across a process boundary all compile fine while changing
what the program does at runtime.

So reconstruct what each file *should* look like if only brand tokens were touched:
take HEAD's version, apply the expected name mapping to it, and compare against the
file on disk today (at its mapped path). Anything that still differs is a change the
rename did not explain, and gets reported with a diff.

Paths that are known to have needed hand-editing after the mechanical pass are listed
in HAND_EDITED with the reason, so the tool stays honest about its own exceptions.
"""

import difflib
import os
import re
import subprocess
import sys

ROOT = os.path.abspath(os.path.dirname(__file__) + "/..")

# HEAD content -> expected content. Longest first, so a sub-namespace is never eaten by
# its own prefix.
MAP = [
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
    ("UpBrowserJsonContext", "AcruxJsonContext"),
    ("UpBrowserBuiltins", "AcruxBuiltins"),
    ("UpBrowserWindowClass", "AcruxWindowClass"),
    ("UpBrowser_JS_", "Acrux_JS_"),
    ("UpBrowser_Tab_", "Acrux_Tab_"),
    ("UpBrowser_Mmap_", "Acrux_Mmap_"),
    ("UpBrowser_TestFrames_", "Acrux_TestFrames_"),
    ("UpBrowser_Nope_", "Acrux_Nope_"),
    ("UPBROWSER_", "ACRUX_"),
    ("upbrowser://", "acrux://"),
    ("__upbrowser", "__acrux"),
    ("upbrowser_", "acrux_"),
    ("upbrowser", "acrux"),
    ("UpBrowser", "Acrux"),
]

# Expected to differ from a purely mechanical rename, with the reason.
HAND_EDITED = {
    "AGENTS.md": "project table rewritten, naming section added",
    "UpBrowser.slnx": "solution paths regenerated after the second pass",
    "UpBrowser.BrowserUi/UpBrowser.BrowserUi.csproj": "stale 'namespaces still read UpBrowser.Rendering' note removed",
    "UpBrowser/UpBrowser.csproj": "ProjectReference / TrimmerRootAssembly path to the rendering project",
    "UpBrowser.Core.Tests/UpBrowser.Core.Tests.csproj": "ProjectReference path",
    "UpBrowser.PageHost/UpBrowser.PageHost.csproj": "ProjectReference path",
    "UpBrowser.PerfSmokeTest/UpBrowser.PerfSmokeTest.csproj": "ProjectReference path",
    "UpBrowser.SmokeTest/UpBrowser.SmokeTest.csproj": "ProjectReference path",
    "UpBrowser.DiagProbe/UpBrowser.DiagProbe.csproj": "ProjectReference path",
    "UpBrowser.BrowserUi/UpBrowser.BrowserUi.csproj": "ProjectReference path + stale note",
    "UpBrowser.Core/Layout/FragmentRepeater.cs": "namespace line was BOM-prefixed and escaped the anchored rewrite",
    "UpBrowser.Rendering/SkiaTextMeasurer.cs": "commented-out namespace line, same BOM case",
    "UpBrowser.SmokeTest/UpBrowser.SmokeTest.csproj": "ProjectReference path",
    "UpBrowser.SmokeTest/Program.cs": "box-model fixture set BorderLeftWidth without a border "
                                      "style, so the engine (correctly, per CSS) collapsed the "
                                      "used width to 0 and four assertions failed; the fixture "
                                      "now declares the styles",
}


def expected_text(text):
    for old, new in MAP:
        if old == "UpBrowser":
            text = re.sub(r"\bUpBrowser\b", new, text)
        else:
            text = text.replace(old, new)
    return text


def expected_path(path):
    parts = path.split("/")
    parts = [expected_text(p) for p in parts]
    if parts[0] == "Acrux.Core" and len(parts) > 2 and parts[1] == "Layout":
        pass  # the Layout folder kept its name
    return "/".join(parts)


def main():
    # The Windows console here is cp936; a diff line with a replacement char would raise
    # UnicodeEncodeError and hide the very report we are running for.
    try:
        sys.stdout.reconfigure(errors="replace")
    except Exception:
        pass

    # HEAD's own path list, not the index: once the rename is staged, `git ls-files`
    # returns the *new* paths and looking those up in HEAD yields nothing, which the
    # check would report as a content difference. -z + quotepath=off so a path like
    # docs/html/总结.txt survives intact.
    listed = subprocess.run(["git", "-c", "core.quotepath=off", "ls-tree", "-r",
                             "--name-only", "-z", "HEAD"],
                            cwd=ROOT, capture_output=True, check=True).stdout.decode("utf-8")
    files = [f for f in listed.split("\0") if f]
    bad, missing, ok, hand = [], [], 0, 0
    for rel in files:
        if not rel:
            continue
        head = subprocess.run(["git", "show", f"HEAD:{rel}"], cwd=ROOT,
                              capture_output=True).stdout
        if b"\0" in head[:8192]:
            continue
        try:
            text = head.decode("utf-8-sig")
        except UnicodeDecodeError:
            text = head.decode("latin-1")
        want = expected_text(text)
        new_rel = expected_path(rel)
        full = os.path.join(ROOT, new_rel)
        if not os.path.isfile(full):
            missing.append((rel, new_rel))
            continue
        raw = open(full, "rb").read()
        try:
            got = raw.decode("utf-8-sig")
        except UnicodeDecodeError:
            got = raw.decode("latin-1")
        if got == want:
            ok += 1
            continue
        if rel in HAND_EDITED:
            hand += 1
            continue
        # The repository normalizes text on check-out (.gitattributes: * text=auto), so
        # HEAD's blob and the working file differ in line endings alone. That is not a
        # rename artefact and must not drown the real signal.
        if want.replace("\r\n", "\n") == got.replace("\r\n", "\n"):
            ok += 1
            continue
        diff = list(difflib.unified_diff(want.splitlines(), got.splitlines(),
                                        lineterm="", n=0))
        bad.append((rel, new_rel, diff))

    print(f"{ok} files match a pure-identifier rename, {hand} whitelisted hand edits")
    for rel, new_rel in missing:
        print(f"MISSING at expected path: {rel} -> {new_rel}")
    for rel, new_rel, diff in bad:
        print(f"\nDIFFERS beyond identifiers: {rel} -> {new_rel}")
        for line in diff[2:24]:
            print("   " + line)
    if missing or bad:
        sys.exit(1)
    print("VERDICT: rename touched identifiers only")


if __name__ == "__main__":
    main()
