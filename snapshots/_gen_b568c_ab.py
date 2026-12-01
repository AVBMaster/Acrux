#!/usr/bin/env python3
"""Second A/B probe: echo-only properties set to CSS-wide keywords (initial/unset/
inherit), which must resolve the way the cascade resolves them for anything else."""
import sys

# (property, value) — each its own element; the echo after keyword resolution
ROWS = [
    ("position-anchor", "initial"),
    ("position-anchor", "unset"),
    ("anchor-name", "initial"),
    ("text-spacing-trim", "initial"),
    ("container-name", "unset"),
    ("view-transition-name", "initial"),
    ("text-underline-offset", "initial"),
    ("caret-shape", "unset"),
    ("forced-color-adjust", "initial"),
    ("content-visibility", "initial"),
    ("scrollbar-gutter", "initial"),
    ("touch-action", "initial"),
    ("user-select", "unset"),
    ("aspect-ratio", "initial"),
    ("will-change", "initial"),
    ("interpolate-size", "initial"),
    ("text-box", "normal"),
    ("field-sizing", "content"),
    ("position-area", "center"),
]

def gen(path):
    style = "\n".join(f"#r{i}{{ {p}: {v} }}" for i, (p, v) in enumerate(ROWS))
    divs = "\n".join(f'<div id="r{i}">x</div>' for i in range(len(ROWS)))
    props = ",".join(f'["{p}","{v}"]' for p, v in ROWS)
    js = f"""(() => {{
  const rows = [{props}];
  const out = rows.map((r, i) => i + "=" + getComputedStyle(document.getElementById("r" + i)).getPropertyValue(r[0]));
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
    gen(sys.argv[1] if len(sys.argv) > 1 else "snapshots/_probe_b568c_ab.html")
