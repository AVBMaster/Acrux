"""Generate the b317 sweep probe: the longhand seats no probe has ever written a row for.

Every name below was taken from the engine's own property table minus the names that appear as a
row field in any captured reference table: the four physical border sides' width/style/colour, the
logical border components, the border-image parts, the text-decoration parts, the flex parts, the
grid line and track seats, the SVG stroke parts, the physical scroll-margin/-padding edges, the
mask and background positions and blend modes, the font longhands, the animation and transition
parts, and the odd single seats (isolation, pointer-events, vertical-align, word-wrap,
forced-color-adjust, field-sizing, initial-letter, text-indent, the spacing pair, transform-style,
place-self, align-items, outline-width, the column parts). One fresh element per row, four columns:
what the grammar answers, how many longhands the CSSOM counts, what the style attribute echoes and
what the computed surface answers.
"""
import json
import os

CASES = [
    # CSS Borders 3 §4.1/§4.2: one edge's width, style and colour as their own seats.
    ("border-top-width", "3px"), ("border-top-width", "thin"),
    ("border-top-width", "medium"), ("border-top-width", "thick"),
    ("border-top-width", "auto"), ("border-top-width", "0"),
    ("border-top-width", "1.5px"), ("border-top-width", "calc(1px + 2px)"),
    ("border-top-width", "3"), ("border-top-width", "-1px"),
    ("border-right-width", "2px"), ("border-right-width", "bogus"),
    ("border-bottom-width", "-2px"), ("border-bottom-width", "4pt"),
    ("border-left-width", "5%"), ("border-left-width", "thick"),
    ("border-top-style", "solid"), ("border-top-style", "none"),
    ("border-top-style", "hidden"), ("border-top-style", "dotted"),
    ("border-top-style", "bogus"), ("border-top-style", "solid solid"),
    ("border-top-style", "auto"), ("border-top-style", "SOLID"),
    ("border-right-style", "double"), ("border-right-style", "groove"),
    ("border-bottom-style", "inset"), ("border-bottom-style", "outset"),
    ("border-bottom-style", "ridge"), ("border-bottom-style", "dashed"),
    ("border-left-style", "solid"), ("border-left-style", "wavy"),
    ("border-top-color", "red"), ("border-top-color", "#abc"),
    ("border-top-color", "currentcolor"), ("border-top-color", "bogus"),
    ("border-top-color", "rgb(1,2,3)"), ("border-top-color", "rgb(0 0 0 / 50%)"),
    ("border-right-color", "transparent"), ("border-right-color", "hsl(120,50%,50%)"),
    ("border-bottom-color", "blue red"), ("border-bottom-color", "red, blue"),
    ("border-left-color", "currentColor"), ("border-left-color", "#ABCDEF"),
    # CSS Logical 1 §4: the logical components' own arity.
    ("border-block-width", "1px 2px"), ("border-block-width", "1px 2px 3px"),
    ("border-block-style", "solid"), ("border-block-color", "red"),
    ("border-inline-width", "2px"), ("border-inline-style", "solid dashed"),
    ("border-block-start-width", "3px"), ("border-block-start-width", "1px 2px"),
    ("border-block-start-color", "red blue"),
    ("border-inline-end-style", "dotted"),
    # CSS Borders 3 §6: the nine-patch image and its parts.
    ("border-image-source", "none"), ("border-image-source", "url(a.png)"),
    ("border-image-source", "linear-gradient(red, blue)"),
    ("border-image-source", "bogus"), ("border-image-source", "red"),
    ("border-image-slice", "10"), ("border-image-slice", "10 fill"),
    ("border-image-slice", "10 20"), ("border-image-slice", "10 / 20"),
    ("border-image-slice", "0"), ("border-image-slice", "33.3%"),
    ("border-image-slice", "-1"), ("border-image-slice", "10px"),
    ("border-image-width", "1"), ("border-image-width", "auto"),
    ("border-image-width", "10px"), ("border-image-width", "2"),
    ("border-image-width", "1 2 3 4"), ("border-image-width", "0"),
    ("border-image-outset", "10px"), ("border-image-outset", "0"),
    ("border-image-outset", "-1px"), ("border-image-outset", "1 2"),
    ("border-image-outset", "2"), ("border-image-repeat", "stretch"),
    ("border-image-repeat", "round"), ("border-image-repeat", "repeat space"),
    ("border-image-repeat", "repeat-x"), ("border-image-repeat", "bogus"),
    ("border-image", "none"), ("border-image", "url(a.png) 10 / 1 / 0 stretch"),
    ("border-image", "10 fill / 2"),
    # CSS Text Decoration 3/4: the line list, its style, its thickness and its colour.
    ("text-decoration-line", "none"), ("text-decoration-line", "underline"),
    ("text-decoration-line", "underline overline"),
    ("text-decoration-line", "line-through"), ("text-decoration-line", "blink"),
    ("text-decoration-line", "underline red"), ("text-decoration-line", "bogus"),
    ("text-decoration-style", "solid"), ("text-decoration-style", "wavy"),
    ("text-decoration-style", "solid solid"), ("text-decoration-style", "dotted"),
    ("text-decoration-style", "bogus"),
    ("text-decoration-thickness", "auto"), ("text-decoration-thickness", "from-font"),
    ("text-decoration-thickness", "2px"), ("text-decoration-thickness", "50%"),
    ("text-decoration-thickness", "-2px"), ("text-decoration-thickness", "0.1em"),
    ("text-decoration-color", "red"), ("text-decoration-color", "transparent"),
    ("text-decoration-color", "rgb(1,2)"),
    ("text-decoration", "underline"), ("text-decoration", "underline wavy red"),
    ("text-decoration", "red underline"), ("text-decoration", "none"),
    # CSS Flexbox 1: the four parts and the shorthand's shapes.
    ("flex-direction", "row"), ("flex-direction", "column-reverse"),
    ("flex-direction", "bogus"), ("flex-direction", "row row"),
    ("flex-grow", "1"), ("flex-grow", "2.5"), ("flex-grow", "-1"),
    ("flex-grow", "50%"), ("flex-grow", "calc(1 + 1)"), ("flex-grow", "bogus"),
    ("flex-shrink", "1"), ("flex-shrink", "0"), ("flex-shrink", "-1"),
    ("flex-shrink", "50%"),
    ("flex-wrap", "nowrap"), ("flex-wrap", "wrap-reverse"), ("flex-wrap", "wrap wrap"),
    ("flex-wrap", "bogus"),
    ("flex", "1 1 0"), ("flex", "auto"), ("flex", "initial"), ("flex", "none"),
    ("flex", "1 1"), ("flex", "100px"), ("flex", "fit-content"),
    ("flex", "1 1 100px"), ("flex", "0 1 auto"),
    # CSS Grid 1 §7.1-§7.3: the line seats, the gap pair and the implicit tracks.
    ("grid-row-start", "auto"), ("grid-row-start", "1"), ("grid-row-start", "-1"),
    ("grid-row-start", "span 2"), ("grid-row-start", "span"),
    ("grid-row-start", "a"), ("grid-row-start", "a 2"), ("grid-row-start", "bogus 1"),
    ("grid-column-end", "3"), ("grid-column-end", "span a"),
    ("grid-row", "1 / 3"), ("grid-row", "auto"), ("grid-row", "1"),
    ("grid-column", "span 2"), ("grid-column", "1 / span 2"),
    ("grid-auto-rows", "auto"), ("grid-auto-rows", "1fr"),
    ("grid-auto-rows", "min-content"), ("grid-auto-rows", "auto auto"),
    ("grid-auto-rows", "10px 1fr"), ("grid-auto-rows", "subgrid"),
    ("grid-gap", "10px"), ("grid-gap", "10px 20px"), ("grid-gap", "normal"),
    ("grid-gap", "-1px"), ("grid-column-gap", "5px"), ("grid-row-gap", "auto"),
    ("grid", "none"), ("grid", "1fr"), ("grid", "row"), ("grid", "none / auto"),
    # SVG 2 §11-§14: the stroke and fill seats this engine reads.
    ("stroke", "red"), ("stroke", "none"), ("stroke", "url(#p)"),
    ("stroke", "rgb(1,2,3)"), ("stroke", "bogus"),
    ("stroke-width", "2"), ("stroke-width", "50%"), ("stroke-width", "2px"),
    ("stroke-width", "-1"), ("stroke-linecap", "butt"), ("stroke-linecap", "round"),
    ("stroke-linecap", "square"), ("stroke-linecap", "bogus"),
    ("stroke-linejoin", "miter"), ("stroke-linejoin", "bevel"),
    ("stroke-linejoin", "bogus"), ("stroke-miterlimit", "4"),
    ("stroke-miterlimit", "1"), ("stroke-miterlimit", "-1"),
    ("stroke-miterlimit", "1000"), ("stroke-dasharray", "none"),
    ("stroke-dasharray", "5 5"), ("stroke-dasharray", "5px"),
    ("stroke-dashoffset", "5"), ("stroke-dashoffset", "5px"),
    ("stroke-dashoffset", "-5"), ("stroke-opacity", "0.5"),
    ("stroke-opacity", "50%"), ("stroke-opacity", "2"),
    ("fill-opacity", "0"), ("fill-opacity", "1"), ("fill-opacity", "2"),
    ("fill", "red"), ("fill", "none"), ("fill-rule", "evenodd"),
    # CSS Overflow 3 §4/§5 and CSS Scroll Snap 1: the physical edges and the snap pair.
    ("scroll-margin-top", "10px"), ("scroll-margin-top", "auto"),
    ("scroll-margin-top", "-10px"), ("scroll-margin-left", "1em"),
    ("scroll-padding-right", "10px"), ("scroll-padding-right", "auto"),
    ("scroll-padding-block-start", "10px"), ("scroll-padding-inline-end", "5%"),
    ("scroll-margin-block-start", "4px"), ("scroll-margin-inline-end", "4px"),
    ("scroll-snap-align", "none"), ("scroll-snap-align", "start"),
    ("scroll-snap-align", "center end"), ("scroll-snap-align", "start start"),
    ("scroll-snap-align", "bogus"), ("overscroll-behavior-x", "contain"),
    ("overscroll-behavior-x", "auto"), ("overscroll-behavior-x", "none"),
    ("overscroll-behavior-x", "contain contain"),
    ("overflow-x", "visible"), ("overflow-x", "clip"), ("overflow-x", "overlay"),
    ("overflow-x", "hidden auto"),
    # CSS Masking 1 §9 and CSS Backgrounds 3 §4.1: the boxes, the positions, the blends.
    ("mask-clip", "border-box"), ("mask-clip", "content-box"),
    ("mask-clip", "padding-box border-box"), ("mask-clip", "no-clip"),
    ("mask-clip", "fill-box"), ("mask-origin", "border-box"),
    ("mask-origin", "content-box"), ("mask-origin", "margin-box"),
    ("mask-position", "50%"), ("mask-position", "left top"),
    ("mask-position", "10px 20px 30px"), ("mask-position", "right 10px bottom"),
    ("background-position", "10px"), ("background-position", "left"),
    ("background-position", "50% 50%"), ("background-position", "right 10px bottom"),
    ("background-position", "top left"), ("background-position", "bogus"),
    ("background-blend-mode", "multiply"), ("background-blend-mode", "normal darken"),
    ("background-blend-mode", "bogus"), ("mix-blend-mode", "multiply"),
    ("mix-blend-mode", "plus-lighter"), ("mix-blend-mode", "bogus"),
    ("isolation", "auto"), ("isolation", "isolate"), ("isolation", "bogus"),
    # CSS Fonts 4/5: the style, stretch, synthesis and variant seats.
    ("font-style", "normal"), ("font-style", "italic"), ("font-style", "oblique"),
    ("font-style", "oblique 20deg"), ("font-style", "italic oblique"),
    ("font-style", "bogus"), ("font-stretch", "normal"), ("font-stretch", "condensed"),
    ("font-stretch", "50%"), ("font-stretch", "wider"), ("font-stretch", "bogus"),
    ("font-synthesis", "weight"), ("font-synthesis", "style small-caps"),
    ("font-synthesis", "weight weight"), ("font-synthesis", "none"),
    ("font-synthesis", "auto"), ("font-synthesis-small-caps", "auto"),
    ("font-synthesis-small-caps", "none"),
    ("font-variant", "normal"), ("font-variant", "small-caps"),
    ("font-variant", "tabular-nums"), ("font-variant", "none"),
    ("font-variant-caps", "all-small-caps"), ("font-variant-caps", "petite-caps"),
    ("font-variant-caps", "bogus"), ("font-weight", "100"), ("font-weight", "bolder"),
    ("font-weight", "lighter"), ("font-weight", "900"), ("font-weight", "0"),
    ("font-weight", "1000"), ("font", "bold 12px serif"), ("font", "12px"),
    ("font", "italic bold small-caps 12px/1.5 serif"),
    # CSS Animations 1 §3 and CSS Transitions 1 §2: the list seats and their commas.
    ("animation-name", "none"), ("animation-name", "ident"),
    ("animation-name", "a, b"), ("animation-name", "auto"),
    ("animation-name", "initial"), ("animation-name", "inherit"),
    ("animation-delay", "0s"), ("animation-delay", "-1s"), ("animation-delay", "2min"),
    ("animation-delay", "1s 2s"), ("animation-delay", "bogus"),
    ("animation-duration", "0s"), ("animation-duration", "auto"),
    ("animation-duration", "-1s"),
    ("animation-iteration-count", "2"), ("animation-iteration-count", "infinite"),
    ("animation-iteration-count", "-1"), ("animation-iteration-count", "1.5"),
    ("animation-direction", "alternate-reverse"), ("animation-direction", "normal reverse"),
    ("animation-fill-mode", "forwards"), ("animation-fill-mode", "both"),
    ("animation-fill-mode", "none forwards"),
    ("animation-play-state", "paused"), ("animation-play-state", "running paused"),
    ("animation-timeline", "auto"), ("animation-timeline", "none"),
    ("animation-timeline", "a"), ("animation-timeline", "--t"),
    ("transition-property", "all"), ("transition-property", "none"),
    ("transition-property", "opacity"), ("transition-property", "a, b"),
    ("transition-property", "all, none"),
    ("transition-duration", "0s"), ("transition-duration", "1s 2s"),
    ("transition-duration", "-1s"), ("transition-delay", "-1s"),
    ("transition-delay", "1s, 2s"),
    # The single seats the last six rounds never asked about.
    ("pointer-events", "auto"), ("pointer-events", "none"),
    ("pointer-events", "visiblePainted"), ("pointer-events", "bbox"),
    ("pointer-events", "fill bogus"), ("vertical-align", "baseline"),
    ("vertical-align", "top"), ("vertical-align", "middle"),
    ("vertical-align", "bottom"), ("vertical-align", "10px"),
    ("vertical-align", "50%"), ("vertical-align", "sub"),
    ("vertical-align", "super"), ("vertical-align", "text-top"),
    ("vertical-align", "bogus"), ("word-wrap", "normal"),
    ("word-wrap", "break-word"), ("word-wrap", "anywhere"), ("word-wrap", "break-all"),
    ("word-break", "normal"), ("word-break", "keep-all"),
    ("forced-color-adjust", "auto"), ("forced-color-adjust", "none"),
    ("forced-color-adjust", "bogus"), ("field-sizing", "content"),
    ("field-sizing", "size"), ("field-sizing", "content size"),
    ("initial-letter", "2"), ("initial-letter", "2 drop"),
    ("initial-letter", "drop 2"), ("initial-letter", "2.5 raise"),
    ("initial-letter", "bogus"), ("text-indent", "10px"),
    ("text-indent", "50%"), ("text-indent", "empty"), ("text-indent", "hanging"),
    ("text-indent", "10px each-line"), ("text-indent", "10px hanging"),
    ("text-indent", "auto"), ("letter-spacing", "normal"),
    ("letter-spacing", "1px"), ("letter-spacing", "0.5em"),
    ("letter-spacing", "calc(1px + 2px)"), ("letter-spacing", "50%"),
    ("word-spacing", "normal"), ("word-spacing", "2px"), ("word-spacing", "0"),
    ("text-wrap-mode", "auto"), ("text-wrap-mode", "wrap"),
    ("text-wrap-mode", "nowrap"), ("text-wrap-style", "auto"),
    ("text-wrap-style", "stable"), ("text-wrap-style", "balanced"),
    ("text-wrap-style", "bogus"), ("transform-style", "flat"),
    ("transform-style", "preserve-3d"), ("transform-style", "preserve-flat"),
    ("place-self", "auto"), ("place-self", "center"), ("place-self", "center start"),
    ("place-self", "safe center"), ("align-items", "center"),
    ("align-items", "safe center"), ("align-items", "legacy right"),
    ("align-items", "flex-start"), ("align-items", "anchor-center"),
    ("outline-width", "2px"), ("outline-width", "thin"), ("outline-width", "auto"),
    ("outline-width", "50%"), ("outline-offset", "2px"), ("outline-offset", "-2px"),
    ("contain-intrinsic-block-size", "auto"), ("contain-intrinsic-block-size", "100px"),
    ("contain-intrinsic-block-size", "auto 100px"),
    ("contain-intrinsic-inline-size", "10px"),
    ("box-shadow", "none"), ("box-shadow", "inset"), ("box-shadow", "0 0 0 0"),
    ("box-shadow", "1px 2px"), ("box-shadow", "0 0 0 0 red, 0 0 0 0 blue"),
    ("column-width", "100px"), ("column-width", "auto"), ("column-width", "0"),
    ("column-width", "-1px"), ("column-rule-style", "solid"),
    ("column-rule-width", "2px"), ("column-rule-color", "red"),
    ("columns", "2"), ("columns", "100px"), ("columns", "2 100px"),
    ("columns", "auto"), ("caption-side", "top"), ("caption-side", "block-end"),
    ("border-spacing", "2px 4px"), ("border-spacing", "0"), ("border-spacing", "1px"),
    ("empty-cells", "show"), ("empty-cells", "hide"),
    ("caret-color", "auto"), ("caret-color", "transparent"),
    ("resize", "both"), ("resize", "inline-size"), ("resize", "block"),
    ("user-select", "auto"), ("user-select", "contain"), ("user-select", "all"),
    ("caret-animation", "auto"), ("caret-animation", "manual"),
    ("interactivity", "auto"), ("interactivity", "inert"),
    ("text-orientation", "mixed"), ("text-orientation", "upright"),
    ("text-orientation", "sideways"), ("text-orientation", "vertical-rl"),
    ("writing-mode", "horizontal-tb"), ("writing-mode", "sideways-lr"),
    ("writing-mode", "vertical-rl sideways"),
    # The rows that write nothing: what each seat answers from the UA default alone.
    ("border-top-width", "~"), ("border-top-style", "~"), ("border-top-color", "~"),
    ("border-image-slice", "~"), ("border-image-width", "~"),
    ("text-decoration-line", "~"), ("text-decoration-style", "~"),
    ("text-decoration-thickness", "~"), ("flex-grow", "~"), ("flex-shrink", "~"),
    ("flex-direction", "~"), ("flex-wrap", "~"), ("grid-row-start", "~"),
    ("grid-auto-rows", "~"), ("stroke", "~"), ("stroke-width", "~"),
    ("stroke-linecap", "~"), ("scroll-margin-top", "~"), ("scroll-snap-align", "~"),
    ("background-position", "~"), ("mask-clip", "~"), ("mix-blend-mode", "~"),
    ("font-style", "~"), ("font-stretch", "~"), ("font-synthesis", "~"),
    ("animation-name", "~"), ("animation-delay", "~"), ("transition-property", "~"),
    ("pointer-events", "~"), ("vertical-align", "~"), ("outline-width", "~"),
    ("box-shadow", "~"), ("column-width", "~"), ("border-spacing", "~"),
    ("caret-color", "~"), ("resize", "~"), ("user-select", "~"),
    ("writing-mode", "~"), ("text-orientation", "~"), ("isolation", "~"),
]


def page():
    literal = "[" + ",".join(f'[{json.dumps(p)},{json.dumps(v)}]' for p, v in CASES) + "]"
    read = """  if (cases[i][1] !== '~') el.style.setProperty(cases[i][0], cases[i][1]);
  rows.push(i + '|' + cases[i][0] + '|' + cases[i][1]
      + '|sup=' + (cases[i][1] === '~' ? '-' : (CSS.supports(cases[i][0], cases[i][1]) ? 1 : 0))
      + '|n=' + el.style.length
      + '|echo=' + el.style.getPropertyValue(cases[i][0])
      + '|comp=' + getComputedStyle(el).getPropertyValue(cases[i][0]));"""
    template = """<!doctype html>
<html><head><meta charset="utf-8"><title>b317 sweep</title></head>
<body>
<div id="host"></div>
<script>
// sweep
function build() {{
const host = document.createElement('div');
document.body.appendChild(host);
const rows = [];
const cases = {cases};
for (let i = 0; i < cases.length; i++) {{
const el = document.createElement('div');
host.appendChild(el);
{read}
    el.remove();
}}
document.body.insertAdjacentHTML('beforeend',
    '<pre id="record" style="font:10px/1.35 monospace;white-space:pre-wrap"></pre>');
// textContent, not HTML: a value carrying '<' is read as a start tag and vanishes.
document.getElementById('record').textContent = rows.join('\\n');
console.log(rows.join('\\n'));
host.remove();
}}
build();
</script>
</body></html>
"""
    return template.format(cases=literal, read=read)


HERE = os.path.dirname(os.path.abspath(__file__))
with open(os.path.join(HERE, "_probe_b317_sweep.html"), "w", encoding="utf-8") as handle:
    handle.write(page())
print("cases:", len(CASES))
