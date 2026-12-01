#!/usr/bin/env python3
"""Second pass: collapse the namespace tree back onto the Acrux root.

HISTORY: this pass has already run. It is kept because it records why the tree keeps the
Acrux root; tools/rename.py holds the authoritative single-pass mapping.

The first pass promoted each subsystem brand to its own namespace root (Cruxism,
Aurora, Prism -> Cruxism / Cruxism.Aurora / Prism). That broke the compiler for a
reason worth writing down: a namespace-qualified reference such as ``Dom.Element`` resolves
through the *enclosing* namespace chain, so code inside ``UpBrowser.Core.Layout`` could say
``Dom.Element`` because ``UpBrowser.Core`` was an ancestor that owns ``UpBrowser.Core.Dom``.
Lifting layout to a root namespace removed that ancestor and 54 references stopped
resolving.

The tree therefore keeps its original shape with only the brand root swapped:

    UpBrowser                 -> Acrux                  (shell)
    UpBrowser.Core            -> Acrux.Core             (engine kernel, brand: Cruxism)
    UpBrowser.Core.Layout     -> Acrux.Core.Layout      (layout engine, brand: Aurora)
    UpBrowser.Rendering       -> Acrux.Rendering        (rendering engine, brand: Prism)
    UpBrowser.PageContract    -> Acrux.PageContract
    ...

Cruxism / Aurora / Prism stay as the names the engines carry in prose, type vocabulary
(AuroraBox, LayoutAurora) and headings - subordinate brands under the Acrux root, not
namespace prefixes.

Because the first pass already ran, this script maps from the *current* state:

    Cruxism            -> Acrux.Core     (all bare occurrences are namespace/using lines)
    Cruxism.Aurora     -> Acrux.Core.Layout
    Cruxism.<sub>      -> Acrux.<sub>    (PageContract, PageHost, JsEngineHost, ...)
    Prism              -> Acrux.Rendering  only at namespace positions; the word is also
                                          the rendering engine's name in comments, and
                                          those keep reading "Prism"

Usage: python tools/rename_step2.py [--apply]
"""

import os
import re
import sys

ROOT = os.path.abspath(os.path.dirname(__file__) + "/..")

# Applied in order to file contents. Entries marked (anchored) only fire on a line that
# declares or imports a namespace, which is what protects prose from being rewritten.
DOTTED = [
    ("Cruxism.Aurora", "Acrux.Core.Layout"),
    ("Cruxism.Tests", "Acrux.Core.Tests"),
    ("Cruxism.PageContract", "Acrux.PageContract"),
    ("Cruxism.PageHost", "Acrux.PageHost"),
    ("Cruxism.JsEngineProtocol", "Acrux.JsEngineProtocol"),
    ("Cruxism.JsEngineHost", "Acrux.JsEngineHost"),
    ("Cruxism.Resources", "Acrux.Core.Resources"),
    ("Cruxism.", "Acrux.Core."),          # Dom / Css / Performance / JavaScript / ...
    ("CruxismJsonContext", "AcruxJsonContext"),
    ("CruxismBuiltins", "AcruxBuiltins"),
    ("Cruxism_JS_", "Acrux_JS_"),
]

# Directory-name forms that appear in project files: ..\Cruxism\Cruxism.csproj
DIRPATH = [
    ("Cruxism.JsEngineHost", "Acrux.JsEngineHost"),
    ("Cruxism.JsEngineProtocol", "Acrux.JsEngineProtocol"),
    ("Cruxism.PageContract", "Acrux.PageContract"),
    ("Cruxism.PageHost", "Acrux.PageHost"),
    ("Cruxism.Tests", "Acrux.Core.Tests"),
    ("Cruxism", "Acrux.Core"),
    ("Prism", "Acrux.Rendering"),
]

SKIP_DIR = {"bin", "obj", ".git", ".vs", "snapshots", "third_party", "node_modules",
            ".qoder", ".qoder-cn", ".qoder-credits"}
TEXT_EXT = {".cs", ".csproj", ".slnx", ".props", ".targets", ".json", ".md", ".html",
            ".css", ".ps1", ".sh", ".editorconfig", ".yml", ".yaml", ".js"}

DECL = re.compile(r"^(\s*(?:namespace|using)\s+)Cruxism\b", re.M)
BARE = re.compile(r"(?<![\w.])Cruxism(?![\w.])")
PRISM_DECL = re.compile(r"^(\s*(?:namespace|using)\s+)Prism\b", re.M)
PRISM_REF = re.compile(r"(?<![\w.])Prism(?=\.[A-Za-z])")
# "Prism" glued into a name (there are none today) would need its own rule.


def read(path):
    raw = open(path, "rb").read()
    if b"\0" in raw[:8192]:
        return None, None
    try:
        return raw.decode("utf-8"), "utf-8"
    except UnicodeDecodeError:
        return raw.decode("latin-1"), "latin-1"


def convert(text):
    hits = 0
    for old, new in DOTTED:
        text, n = re.subn(re.escape(old), new, text)
        hits += n
    # namespace/using decls, then any remaining bare token (all 15 were decls; the second
    # pass catches anything a decl line shape missed, e.g. "global::Cruxism;")
    text, n = DECL.subn(r"\1Acrux.Core", text); hits += n
    text, n = BARE.subn("Acrux.Core", text); hits += n
    text, n = PRISM_DECL.subn(r"\1Acrux.Rendering", text); hits += n
    text, n = PRISM_REF.subn("Acrux.Rendering", text); hits += n
    return text, hits


def main():
    apply = "--apply" in sys.argv
    mode = "APPLY" if apply else "DRY-RUN"
    changed = total = 0
    for dp, dn, fn in os.walk(ROOT):
        dn[:] = [d for d in dn if d not in SKIP_DIR]
        for name in fn:
            ext = os.path.splitext(name)[1]
            if ext not in TEXT_EXT:
                continue
            full = os.path.join(dp, name)
            rel = os.path.relpath(full, ROOT).replace("\\", "/")
            if rel == "tools/rename_step2.py":
                continue
            text, enc = read(full)
            if text is None:
                continue
            new_text, hits = convert(text)
            if not hits:
                continue
            changed += 1
            total += hits
            if apply:
                open(full, "wb").write(new_text.encode(enc))
    print(f"[{mode}] {changed} files, {total} tokens collapsed")

    # --- renames: deepest first so a child moves inside its parent's old path ---
    moves = [
        ("dir", "Cruxism/Aurora", "Layout"),
        ("file", "Cruxism/JavaScript/CruxismJsonContext.cs", "AcruxJsonContext.cs"),
        ("file", "Cruxism/Cruxism.csproj", "Acrux.Core.csproj"),
        ("file", "Cruxism/Cruxism.csproj.user", "Acrux.Core.csproj.user"),
        ("file", "Cruxism.Tests/Cruxism.Tests.csproj", "Acrux.Core.Tests.csproj"),
        ("file", "Cruxism.PageContract/Cruxism.PageContract.csproj", "Acrux.PageContract.csproj"),
        ("file", "Cruxism.PageHost/Cruxism.PageHost.csproj", "Acrux.PageHost.csproj"),
        ("file", "Cruxism.JsEngineHost/Cruxism.JsEngineHost.csproj", "Acrux.JsEngineHost.csproj"),
        ("file", "Cruxism.JsEngineHost/Cruxism.JsEngineHost.csproj.user", "Acrux.JsEngineHost.csproj.user"),
        ("file", "Cruxism.JsEngineProtocol/Cruxism.JsEngineProtocol.csproj", "Acrux.JsEngineProtocol.csproj"),
        ("file", "Prism/Prism.csproj", "Acrux.Rendering.csproj"),
        ("file", "Prism/Prism.csproj.user", "Acrux.Rendering.csproj.user"),
        ("dir", "Cruxism", "Acrux.Core"),
        ("dir", "Cruxism.Tests", "Acrux.Core.Tests"),
        ("dir", "Cruxism.PageContract", "Acrux.PageContract"),
        ("dir", "Cruxism.PageHost", "Acrux.PageHost"),
        ("dir", "Cruxism.JsEngineHost", "Acrux.JsEngineHost"),
        ("dir", "Cruxism.JsEngineProtocol", "Acrux.JsEngineProtocol"),
        ("dir", "Prism", "Acrux.Rendering"),
    ]
    for kind, rel, target in moves:
        src = os.path.join(ROOT, rel)
        dst = os.path.join(os.path.dirname(src), target)
        if not os.path.exists(src):
            print(f"[{mode}] SKIP (missing) {rel}")
            continue
        if os.path.exists(dst):
            print(f"[{mode}] ABORT {rel} -> {target}: target exists")
            sys.exit(1)
        if apply:
            os.rename(src, dst)
        print(f"[{mode}] {kind:4} {rel} -> {target}")


if __name__ == "__main__":
    main()
