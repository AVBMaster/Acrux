#!/usr/bin/env bash
# Drive the running Acrux window with XTEST key/pointer events and capture what the page
# reports back. Start the app first:
#   DISPLAY=:0 dotnet run --project Acrux --no-build -- file://$PWD/tools/linux-input-probe.html
#
#   ./tools/linux-input-check.sh keys     # typing, caret and editing keys in a page input
#   ./tools/linux-input-check.sh url      # the omnibox: caret, select-all, copy, paste
#   ./tools/linux-input-check.sh ime      # pinyin letters for the Chinese input method
#
# Each step leaves a numbered PNG in $OUT (default /tmp/acrux-input) and all of them are
# stacked into montage.png at the end.
set -u
cd "$(dirname "$0")/.."

OUT=${OUT:-/tmp/acrux-input}
rm -rf "$OUT"; mkdir -p "$OUT"
X=(timeout 90 dotnet run --project tools/xtest --no-build --)
STEP=0

# The probe page puts a 34px text input at client (22..640, 168..222) and the omnibox at
# client y≈50; XTEST moves the pointer in ROOT coordinates, so the window's own origin is
# measured and added.
CLIENT_X=${CLIENT_X:-300}
CLIENT_Y=${CLIENT_Y:-158}
URL_CX=${URL_CX:-400}
URL_CY=${URL_CY:-50}
INPUT_X=0
INPUT_Y=0
URL_X=0
URL_Y=0

w() { DISPLAY=:0 wmctrl -lpG 2>/dev/null | awk '$NF == "Acrux" {print $1; exit}'; }

shot() { # shot <label>
  local name
  name="$(printf '%02d_%s' "$STEP" "$1")"
  DISPLAY=:0 gnome-screenshot -f "$OUT/$name.png"
  STEP=$((STEP + 1))
  echo "  $name"
}

key() { "${X[@]}" "$@" || echo "  ! xtest failed: $*"; sleep 0.45; }

WID=$(w)
[ -n "$WID" ] || { echo "no Acrux window running"; exit 1; }
ORIGIN=$(DISPLAY=:0 LANG=C xwininfo -id "$WID" | awk '/Absolute upper-left X/{print $NF} /Absolute upper-left Y/{print $NF}')
OX=$(echo "$ORIGIN" | sed -n 1p); OY=$(echo "$ORIGIN" | sed -n 2p)
INPUT_X=$((OX + CLIENT_X)); INPUT_Y=$((OY + CLIENT_Y))
URL_X=$((OX + URL_CX));    URL_Y=$((OY + URL_CY))
echo "window $WID at root ($OX,$OY)"
key focus "$WID"

case "${1:-keys}" in
  keys)
    key click "$INPUT_X" "$INPUT_Y"
    key type "abc";                shot type_abc
    key key BackSpace;             shot backspace
    key key Left; key type "1";    shot left_type_1
    key key Home; key type "Z";    shot home_type_Z
    key key End; key key Delete;   shot end_delete
    key key shift+Left; key type "X"; shot shiftleft_type_X
    key key ctrl+a; key type "9";  shot ctrl_a_type_9
    ;;
  url)
    key click "$URL_X" "$URL_Y"
    key key ctrl+a; key type "acrux://settings"; shot urlbar_typed
    key key Left; key key Left; key type "Q";    shot urlbar_left_left_Q
    key key Home; key key Delete;                shot urlbar_home_delete
    key key ctrl+a; key key ctrl+c;              shot urlbar_copy
    key key ctrl+a; key type "hello";            shot urlbar_replaced
    key key ctrl+v;                              shot urlbar_paste
    ;;
  ime)
    key click "$INPUT_X" "$INPUT_Y"
    key key ctrl+a; key key Delete
    key type "nihao";              shot ime_letters
    key key space;                 shot ime_space
    key key Return;                shot ime_commit
    ;;
esac

python3 - "$OUT" <<'PY'
import sys, glob
from PIL import Image, ImageDraw
crops = []
for f in sorted(glob.glob(sys.argv[1] + "/[0-9]*.png")):
    crops.append((f.split("/")[-1][3:], Image.open(f).crop((0, 30, 1024, 330))))
if not crops:
    raise SystemExit("no screenshots captured")
w = max(im.width for _, im in crops)
h = sum(im.height + 22 for _, im in crops)
out = Image.new("RGB", (w, h), "white")
d = ImageDraw.Draw(out)
y = 0
for label, im in crops:
    d.text((4, y + 5), label, fill="red")
    out.paste(im, (0, y + 22))
    y += im.height + 22
out.save(sys.argv[1] + "/montage.png")
print("wrote", sys.argv[1] + "/montage.png")
PY
