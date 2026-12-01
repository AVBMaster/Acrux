#!/usr/bin/env python3
"""Generate snapshots/css-standard-verify241-background-grammar-edge.html.

Each row is one box carrying a base rule (so a dropped declaration is visible as the base
value) plus the declaration under test, and prints the computed values the reference engine
is measured against.  The wants are filled in from Edge afterwards by bake241.py.
"""
import json

BASE = ".b { background-color: rgb(0, 0, 255); background-position: 7px 9px;" \
       " background-size: 5px 6px; background-repeat: round;" \
       " background-origin: content-box; background-clip: content-box; }"

# (name, css declaration, [properties to read])
P = "background-position"
S = "background-size"
R = "background-repeat"
O = "background-origin"
C = "background-clip"
BG = "background"
X = "background-position-x"
Y = "background-position-y"
I = "background-image"

rows = [
    # --- 1. <bg-position>: the three accepted shapes ------------------------------------
    ("pos01TopOffset",      f"{P}: top 10px",            [P]),
    ("pos02OffsetTop",      f"{P}: 10px top",                        [P]),
    ("pos03LeftOffTop",     f"{P}: left 10px top",                   [P]),
    ("pos04LeftOffCenter",  f"{P}: left 10px center",                [P]),
    ("pos05CenterOffTop",   f"{P}: center 10px top",                 [P]),
    ("pos06LeftTopOff",     f"{P}: left top 10px",                   [P]),
    ("pos07CenterTop",      f"{P}: center top",                      [P]),
    ("pos08TopCenter",      f"{P}: top center",                      [P]),
    ("pos09Bottom",         f"{P}: bottom",                          [P]),
    ("pos10LeftRight",      f"{P}: left right",                      [P]),
    ("pos11TopBottom",      f"{P}: top bottom",                      [P]),
    ("pos12LeftOffRight",   f"{P}: left 10px right",                 [P]),
    ("pos13CenterOffOff",   f"{P}: center 10px 20px",                [P]),
    ("pos14LeftOffOff",     f"{P}: left 10px 20px",                  [P]),
    ("pos15OffOffTop",      f"{P}: 10px 20px top",                   [P]),
    ("pos16ThreeLengths",   f"{P}: 10px 20px 30px",                  [P]),
    ("pos17FourLengths",    f"{P}: 10px 20px 30px 40px",             [P]),
    ("pos18LeftOffTopOff",  f"{P}: left 10px top 20px",              [P]),
    ("pos19RightOffBotOff", f"{P}: right 10px bottom 20px",          [P]),
    ("pos20TopOffLeftOff",  f"{P}: top 10px left 20px",              [P]),
    ("pos21LeftOffBotOff",  f"{P}: left 10px bottom 20px",           [P]),
    ("pos22ListInvalid",    f"{P}: 10px 20px, top 10px",             [P]),
    ("pos23ListOk",         f"{P}: 10px 20px, 30px 40px",            [P]),
    ("pos24Case",           f"{P}: CENTER TOP",                      [P]),
    ("pos25CaseLength",     f"{P}: 10PX TOP",                        [P]),
    ("pos26LeftOffset",     f"{P}: left 10px",                       [P]),
    ("pos27CenterOffset",   f"{P}: center 10px",                     [P]),
    ("pos28OffsetLeft",     f"{P}: 10px left",                       [P]),
    ("pos29CenterCenterC",  f"{P}: center center center",            [P]),
    ("pos30CalcZero",       f"{P}: calc(100% - 10px) 0",             [P]),

    # --- 2. <bg-size> ------------------------------------------------------------------
    ("size01ThreeTerms",    f"{S}: 30px 40px 50px",                  [S]),
    ("size02CoverTwice",    f"{S}: cover cover",                     [S]),
    ("size03ContainAuto",   f"{S}: contain auto",                    [S]),
    ("size04AutoCover",     f"{S}: auto cover",                      [S]),
    ("size05None",          f"{S}: none",                            [S]),
    ("size06AutoAuto",      f"{S}: auto auto",                       [S]),
    ("size07LengthAuto",    f"{S}: 30px auto",                       [S]),
    ("size08AutoLength",    f"{S}: auto 30px",                       [S]),
    ("size09TwoLengths",    f"{S}: 10px 20px",                       [S]),
    ("size10Calc",          f"{S}: calc(10px + 5px) 20px",           [S]),
    ("size11PercentAuto",   f"{S}: 50% auto",                        [S]),
    ("size12ListInvalid",   f"{S}: 10px 20px, 30px 40px 50px",       [S]),
    ("size13ListTwo",       f"{S}: cover, contain",                  [S]),
    ("size14ListLengths",   f"{S}: 10px 20px, 30px",                 [S]),
    ("size15ThreeAuto",     f"{S}: auto auto auto",                  [S]),

    # --- 3. <repeat-style> -------------------------------------------------------------
    ("rep01XY",             f"{R}: repeat no-repeat",                [R]),
    ("rep02YX",             f"{R}: no-repeat repeat",                [R]),
    ("rep03RepeatTwice",    f"{R}: repeat repeat",                   [R]),
    ("rep04RepeatXPair",    f"{R}: repeat-x no-repeat",              [R]),
    ("rep05NoRepeatY",      f"{R}: no-repeat repeat-y",              [R]),
    ("rep06SpaceY",         f"{R}: space repeat-y",                  [R]),
    ("rep07ThreeValues",    f"{R}: repeat repeat repeat",            [R]),
    ("rep08SpaceRound",     f"{R}: space round",                     [R]),
    ("rep09RoundSpace",     f"{R}: round space",                     [R]),
    ("rep10List",           f"{R}: repeat, no-repeat",               [R]),
    ("rep11Case",           f"{R}: REPEAT NO-REPEAT",                [R]),

    # --- 4. origin and clip ------------------------------------------------------------
    ("org01Pair",           f"{O}: padding-box border-box",          [O]),
    ("org02Duplicate",      f"{O}: content-box content-box",         [O]),
    ("org03List",           f"{O}: padding-box, border-box",         [O]),
    ("org04MarginBox",      f"{O}: margin-box",                      [O]),
    ("org05Auto",           f"{O}: auto",                            [O]),
    ("org06Three",          f"{O}: border-box, padding-box, content-box", [O]),
    ("clip01Pair",          f"{C}: padding-box content-box",         [C]),
    ("clip02Duplicate",     f"{C}: border-box border-box",           [C]),
    ("clip03List",          f"{C}: border-box, padding-box",         [C]),
    ("clip04Margin",        f"{C}: margin-box",                      [C]),
    ("clip05Three",         f"{C}: padding-box, border-box, content-box", [C]),

    # --- 5. background-position-x / -y -------------------------------------------------
    ("axis01XTop",          f"{X}: top",                             [X]),
    ("axis02XLeft",         f"{X}: left",                            [X]),
    ("axis03XPair",         f"{X}: 10px 20px",                       [X]),
    ("axis04XList",         f"{X}: 10px, 20px",                      [X]),
    ("axis05XUnitless",     f"{X}: 0",                               [X]),
    ("axis06XCalc",         f"{X}: calc(10px + 5px)",                [X]),
    ("axis07XStart",        f"{X}: start",                           [X]),
    ("axis08YLeft",         f"{Y}: left",                            [Y]),
    ("axis09YTop",          f"{Y}: top",                             [Y]),
    ("axis10YPair",         f"{Y}: 10px 20px",                       [Y]),
    ("axis11YList",         f"{Y}: 10px, 20px",                      [Y]),
    ("axis12YBottom",       f"{Y}: bottom",                          [Y]),

    # --- 6. the shorthand's <position> / <size> pair ----------------------------------
    ("sh01SizeNoPosition",  f"{BG}: url(a.png) / 30px",              [S, P, I]),
    ("sh02PositionSize",    f"{BG}: url(a.png) 10px / 30px",         [S, P, I]),
    ("sh03RepeatBetween",   f"{BG}: url(a.png) 10px repeat / 30px",  [S, P, I]),
    ("sh04RepeatBefore",    f"{BG}: url(a.png) repeat 10px / 30px",  [S, P, I]),
    ("sh05SizeThenRepeat",  f"{BG}: url(a.png) / 30px repeat",       [S, P, I]),
    ("sh06SizeThree",       f"{BG}: url(a.png) 10px / 30px 40px 50px", [S, P, I]),
    ("sh07CoverAuto",       f"{BG}: url(a.png) 10px / cover auto",   [S, P, I]),
    ("sh08SizeNone",        f"{BG}: url(a.png) 10px / none",         [S, P, I]),
    ("sh09SizeEmpty",       f"{BG}: url(a.png) 10px /",              [S, P, I]),
    ("sh10SlashAttached",   f"{BG}: url(a.png) 10px/30px",           [S, P, I]),
    ("sh11BoxAfterSize",    f"{BG}: url(a.png) 10px / 30px content-box", [S, P, O]),
    ("sh12CoverNoRepeat",   f"{BG}: url(a.png) 10px / cover no-repeat", [S, P, R]),
    ("sh13TopOffset",       f"{BG}: url(a.png) top 10px",            [P, I]),
    ("sh14OffsetTop",       f"{BG}: url(a.png) 10px top",            [P, I]),
    ("sh15EdgePair",        f"{BG}: url(a.png) left 10px top 20px",  [P, I]),
    ("sh16EdgePairRight",   f"{BG}: url(a.png) right 10px bottom 20px", [P, I]),
    ("sh17ThreePosition",   f"{BG}: url(a.png) 10% 20% 30%",         [P, I]),
    ("sh18Case",            f"{BG}: URL(a.png) FIXED NO-REPEAT CENTER TOP", [P, R, I]),
    ("sh19LayeredSizes",    f"{BG}: linear-gradient(red,blue) 10px / 30px, linear-gradient(red,blue) 20px / 40px", [S, P]),
    ("sh20LayeredSizeNoPos", f"{BG}: linear-gradient(red,blue) 10px / 30px, linear-gradient(red,blue) / 40px", [S, P]),
    ("sh21LayeredRepeat",   f"{BG}: linear-gradient(red,blue) 10px 20px repeat-x, linear-gradient(red,blue) 30% center no-repeat", [P, R]),
    ("sh22LayeredOrigin",   f"{BG}: linear-gradient(red,blue) content-box, linear-gradient(red,blue) padding-box border-box", [O, C]),
    ("sh23LayeredAttach",   f"{BG}: linear-gradient(red,blue) fixed, linear-gradient(red,blue) local", [R, I]),
    ("sh24ThreeLayers",     f"{BG}: linear-gradient(red,blue) 10px 20px, linear-gradient(red,blue) 30px 40px, linear-gradient(red,blue)", [P, S]),
    ("sh25LayeredRound",    f"{BG}: linear-gradient(red,blue) round, linear-gradient(red,blue) space repeat", [R]),
    ("sh26LayeredKeywords", f"{BG}: linear-gradient(red,blue) top, linear-gradient(red,blue) bottom, linear-gradient(red,blue) center", [P]),
]

# rows whose declaration already carries an image: give the shorthand rows 'no image' base
decls = []
for name, decl, props in rows:
    decls.append((name, decl, props))

html = []
html.append("<!DOCTYPE html>")
html.append('<html lang="en">')
html.append("<head>")
html.append('<meta charset="utf-8">')
html.append("<title>b241 background grammar, longhands and edge forms</title>")
html.append("""<!--
  The grammars of the background longhands and of the &lt;bg-position&gt;/&lt;bg-size&gt; pair
  (CSS Backgrounds 3 §4.1, CSS Position 3 §5.2), row by row, against the reference engine.

  Every box carries the base rule below, so a declaration the parser rejects is still readable:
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
""")

for name, decl, props in decls:
    rid = "r_" + name
    html.append(f'<div class="b" id="{rid}" style="{decl}"></div>\n')

html.append("""
<div id="report"></div>

<script>
const out = [];
const cs = id => getComputedStyle(document.getElementById(id));
const g = (id, prop) => cs(id).getPropertyValue(prop);
// A url() prints its resolved address, which the two engines spell differently, so the image
// is read as 'none' or 'img' — the shorthand either produced a layer or it produced none.
const img = id => g(id, 'background-image') === 'none' ? 'none' : 'img';
const ok = (name, got, want) => { out.push(`${name}=${JSON.stringify(got)} want=${JSON.stringify(want)} ok=${got === want}`); };
""")

for name, decl, props in decls:
    rid = "r_" + name
    for prop in props:
        key = f"{name}_{prop.replace('background-', '').replace('-', '')}"
        read = "img" if prop == I else "g"
        arg = "" if read == "img" else f", '{prop}'"
        html.append(f"ok('{key}', {read}('{rid}'{arg}), \"WANT\");\n")

html.append("""
const rep = document.getElementById('report');
for (const line of out) { const d = document.createElement('div'); d.textContent = line; rep.appendChild(d); }
</script>
</body></html>
""")

path = "snapshots/css-standard-verify241-background-grammar-edge.html"
open(path, "w", encoding="utf-8").write("".join(html))

# write the declarations as a style block file the baker can inline
meta = [{"name": n, "decl": d, "props": p} for n, d, p in decls]
open("/tmp/b241_rows.json", "w", encoding="utf-8").write(json.dumps(meta, indent=1))
print("wrote", path, len(decls), "boxes,", sum(len(p) for _, _, p in decls), "rows")
