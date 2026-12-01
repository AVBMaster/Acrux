#!/usr/bin/env python3
"""Bakes the Edge-truth wants into b242 from a harvested report dump."""
import json, re, sys

truth = {}
for line in open(sys.argv[1], encoding="utf-8"):
    line = line.strip()
    if not line:
        continue
    name, rest = line.split("=", 1)
    value = rest[:rest.rindex(" want=")]
    truth[name] = json.loads(value)

path = sys.argv[2]
src = open(path, encoding="utf-8").read()
missing = []

def sub(m):
    name = m.group("name")
    if name not in truth:
        missing.append(name)
        return m.group(0)
    want = truth[name]
    literal = str(want) if isinstance(want, int) else json.dumps(want)
    return f"{m.group('head')}{literal});"

pattern = re.compile(r"(?P<head>ok\('(?P<name>[^']+)', [^\n]+?, )\"WANT\"\);")
out = pattern.sub(sub, src)
open(path, "w", encoding="utf-8").write(out)
left = len(re.findall(r'"WANT"', out))
print(f"baked={len(truth)} missing={missing} remaining WANT={left}")
