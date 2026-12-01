#!/usr/bin/env python3
"""Generates the b242 record page: the single-axis position grammars, the far-edge offsets
and the per-layer cycling of the background geometry longhands. The wants are the placeholders
the baker replaces with the reference engine's own answers."""

BOXES = [
    ("ax01XRightPct", "background-position-x: right 10%", ["position", "position-x"]),
    ("ax02XRightPx", "background-position-x: right 10px", ["position", "position-x"]),
    ("ax03XCenter", "background-position-x: center", ["position", "position-x"]),
    ("ax04YBottomPx", "background-position-y: bottom 20px", ["position", "position-y"]),
    ("ax05PosBottomOff", "background-position: bottom 20px", ["position"]),
    ("ax06PosLenBottom", "background-position: 50% bottom 20px", ["position"]),
    ("ax07FarBothPct", "background-position: right 10% bottom 20%", ["position", "position-x", "position-y"]),
    ("ax08NearFarPct", "background-position: left 10px bottom 20%", ["position"]),
    ("ax09XPairLens", "background-position-x: 10px 20px", ["position-x"]),
    ("ax10XZero", "background-position-x: 0", ["position-x"]),
    ("ax11XCalc", "background-position-x: calc(100% - 10px)", ["position-x"]),
    ("ax12PosZero", "background-position: 0", ["position", "position-x", "position-y"]),
    ("ax13PosZeroZero", "background-position: 0 0", ["position"]),
    ("ax14PosRight", "background-position: right", ["position", "position-x", "position-y"]),
    ("ax15RightBottom", "background-position: right 10px bottom", ["position"]),
    ("ax16BottomLeft", "background-position: bottom 20px left", ["position"]),
    ("ax17CaseUnit", "background-position: 10PX 20px", ["position"]),
    ("ax18CaseKeyword", "background-position: CENTER BOTTOM", ["position"]),
    ("ax19XCaseRight", "background-position-x: RIGHT", ["position-x"]),
    ("ax20XList", "background-position-x: left 10px, right 20px", ["position-x"]),
    ("ax21YPercent", "background-position-y: 20%", ["position-y"]),
    ("ax22PosTopOff", "background-position: TOP 10px", ["position"]),
    ("ax23YLeft", "background-position-y: left", ["position-y"]),
    ("ax24XCenterOff", "background-position-x: center 10px", ["position-x"]),
    ("ly01TwoPosition", "background-image: url(a.png), url(b.png); background-position: 10px 20px",
     ["image", "position", "position-x", "position-y", "size", "repeat", "origin", "clip", "attachment"]),
    ("ly02ThreeTwo", "background-image: url(a.png), url(b.png); background-position: 10px, 20px, 30px",
     ["position", "position-x"]),
    ("ly03TwoThree", "background-image: url(a.png), url(b.png), url(c.png); background-position: 10px, 20px",
     ["position", "position-x"]),
    ("ly04XListOnly", "background-image: url(a.png), url(b.png); background-position-x: 10px",
     ["position", "position-x", "position-y"]),
    ("ly05YListTwo", "background-image: url(a.png), url(b.png); background-position-y: 10px, 20px",
     ["position", "position-x", "position-y"]),
    ("ly06XAndYLists", "background-image: url(a.png), url(b.png); background-position-x: 10px, 20px; background-position-y: 5px",
     ["position", "position-x", "position-y"]),
    ("ly07SizeOneThree", "background-image: url(a.png), url(b.png), url(c.png); background-size: 30px", ["size"]),
    ("ly08RepeatCycle", "background-image: url(a.png), url(b.png); background-repeat: repeat, no-repeat, space", ["repeat"]),
    ("ly09OriginCycle", "background-image: url(a.png), url(b.png); background-origin: border-box", ["origin", "clip"]),
    ("ly10AttachCycle", "background-image: url(a.png), url(b.png); background-attachment: fixed", ["attachment"]),
    ("ly11PositionThenAxis", "background-position: 10px 20px; background-position-x: 30px",
     ["position", "position-x", "position-y"]),
    ("ly12AxisThenPosition", "background-position-x: 30px; background-position: 10px 20px",
     ["position", "position-x", "position-y"]),
    ("ly13FarTwoLayers", "background-image: url(a.png), url(b.png); background-position: right 10px bottom 20px", ["position"]),
    ("ly14SizeListCycle", "background-image: url(a.png), url(b.png); background-size: cover, contain, 30px", ["size"]),
    ("ly15ClipTextCycle", "background-image: url(a.png), url(b.png); background-clip: text, border-box", ["clip", "origin"]),
]

PROPS = {
    "position": "background-position",
    "position-x": "background-position-x",
    "position-y": "background-position-y",
    "size": "background-size",
    "repeat": "background-repeat",
    "origin": "background-origin",
    "clip": "background-clip",
    "attachment": "background-attachment",
}

HEAD = """<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>b242 background axis grammars and layer cycling</title><!--
  The single-axis position longhands, the far-edge offsets they and the position shorthand take,
  and the way a background geometry list is reported against the image layers
  (CSS Position 3 §5.2, CSS Backgrounds 3 §2, §4.1.1.1).

  Every box carries the base rule below, so a declaration the grammar rejects is still readable:
  the base value survives only when the declaration was dropped.  The base values are chosen so
  that none of them can be produced by a row's own value.
-->
<style>
  body { margin: 0; padding: 0; font: 12px Consolas, monospace; color: #111; background: #fff; }
  .b { width: 60px; height: 12px; background-color: rgb(0, 0, 255);
       background-position: 7px 9px; background-size: 5px 6px; background-repeat: round;
       background-origin: content-box; background-clip: content-box; }
  #report div { white-space: pre; }
</style>
</head>
<body>
"""

SCRIPT_HEAD = """
<div id="report"></div>

<script>
const out = [];
const cs = id => getComputedStyle(document.getElementById(id));
const g = (id, prop) => cs(id).getPropertyValue(prop);
// A url() prints its resolved address, which the two engines spell differently, so the image
// list is read as its layer count — the geometry lists are reported against that number.
const img = id => g(id, 'background-image') === 'none'
  ? 'none' : g(id, 'background-image').split(/,(?![^(]*\\))/g).length;
const ok = (name, got, want) => { out.push(`${name}=${JSON.stringify(got)} want=${JSON.stringify(want)} ok=${got === want}`); };
"""

TAIL = """
const rep = document.getElementById('report');
for (const line of out) { const d = document.createElement('div'); d.textContent = line; rep.appendChild(d); }
</script>
</body></html>
"""

path = "/home/master/Acrux/snapshots/css-standard-verify242-background-axis-layers.html"
with open(path, "w", encoding="utf-8") as fh:
    fh.write(HEAD)
    for box_id, style, _ in BOXES:
        fh.write(f'<div class="b" id="r_{box_id}" style="{style}"></div>\n')
    fh.write(SCRIPT_HEAD)
    for box_id, _, props in BOXES:
        for prop in props:
            name = f"{box_id}_{prop.replace('-', '')}"
            getter = f"img('r_{box_id}')" if prop == "image" else f"g('r_{box_id}', '{PROPS[prop]}')"
            fh.write(f"ok('{name}', {getter}, \"WANT\");\n")
    fh.write(TAIL)
print("wrote", path)
