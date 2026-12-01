#!/usr/bin/env python3
"""Generate an echo-only A/B probe: every row sets one property to a distinctive
value and reads it back. The same page runs in our engine (--textops) and Edge
(browser-use), and the two computed-value lists are diffed."""
import json, subprocess, sys, os

# (property, value, expected-echo) — expected filled from Edge truth after a run
ROWS = [
    ("position-anchor", "--a"),
    ("anchor-name", "--b"),
    ("text-spacing-trim", "space-first"),
    ("backdrop-filter", "blur(2px)"),
    ("view-transition-name", "hero"),
    ("animation-timeline", "--t"),
    ("interpolate-size", "allow-keywords"),
    ("container-type", "inline-size"),
    ("container-name", "cards"),
    ("text-underline-offset", "3px"),
    ("text-decoration-thickness", "2px"),
    ("font-optical-sizing", "auto"),
    ("font-variation-settings", '"wght" 700'),
    ("caret-shape", "underscore"),
    ("will-change", "transform"),
    ("aspect-ratio", "16 / 9"),
    ("image-rendering", "pixelated"),
    ("mix-blend-mode", "multiply"),
    ("isolation", "isolate"),
    ("object-fit", "contain"),
    ("object-position", "25% 75%"),
    ("scroll-behavior", "smooth"),
    ("overscroll-behavior", "contain"),
    ("text-underline-position", "under"),
    ("text-emphasis-position", "under left"),
    ("hyphens", "auto"),
    ("line-break", "strict"),
    ("overflow-wrap", "anywhere"),
    ("word-break", "keep-all"),
    ("forced-color-adjust", "none"),
    ("print-color-adjust", "exact"),
    ("content-visibility", "hidden"),
    ("contain-intrinsic-size", "100px"),
    ("scrollbar-gutter", "stable"),
    ("touch-action", "pan-y"),
    ("user-select", "none"),
    ("-webkit-app-region", "drag"),
]

def gen(path):
    style = "\n".join(f"#r{i}{{ {p}: {v} }}" for i, (p, v) in enumerate(ROWS))
    divs = "\n".join(f'<div id="r{i}">x</div>' for i in range(len(ROWS)))
    props = json.dumps([p for p, _ in ROWS])
    js = f"""(() => {{
  const props = {props};
  const out = props.map((p, i) => i + "=" + getComputedStyle(document.getElementById("r" + i)).getPropertyValue(p));
  document.getElementById("o").textContent = out.join("\\n");
}})()"""
    html = f"""<!doctype html><html><head><meta charset=utf-8><style>
body{{font:12px monospace}}{style}
</style></head><body>{divs}
<pre id="o"></pre>
<script>{js}</script></body></html>
"""
    with open(path, "w") as f:
        f.write(html)

if __name__ == "__main__":
    gen(sys.argv[1] if len(sys.argv) > 1 else "snapshots/_probe_b568_ab.html")
