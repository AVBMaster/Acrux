"""Plan the grammar work a 'bogus' sweep found.

For every property the sweep found diverging, say whether the engine has a property id for it at all,
whether <see cref="Acrux.Core.Css.CssValueGrammar"/> has an arm for that id, and whether the echo
table already owns the name — which is what decides where a grammar has to be written.

Usage: python3 snapshots/grammar_plan.py <diff-file> <reference-dump>
"""
import re
import sys

diff_path = sys.argv[1]
names = sorted(set(re.findall(r'^row \d+ key ([^ |]+) \|', open(diff_path, encoding='utf-8').read(), re.M)))

enum = open('Acrux.Core/Css/Properties/CssPropertyId.cs', encoding='utf-8').read()
members = set(re.findall(r'^\s{4}([A-Za-z][A-Za-z0-9]*)', enum, re.M))

grammar = open('Acrux.Core/Css/CssValueGrammar.cs', encoding='utf-8').read()
arms = set(re.findall(r'CssPropertyId\.([A-Za-z0-9]+)', grammar))

echo = open('Acrux.Core/Css/Resolver/EchoedProperties.cs', encoding='utf-8').read()
echoed = set(re.findall(r'Name = "([^"]+)"', echo))

applier = open('Acrux.Core/Css/Resolver/CssPropertyApplier.cs', encoding='utf-8').read()
applied = set(re.findall(r'case "([^"]+)":', applier))


def camel(name):
    parts = name.split('-')
    head = ''.join(p[:1].upper() + p[1:] for p in parts)
    if head.startswith('Webkit'):
        return 'Webkit' + head[len('Webkit'):]
    return head


buckets = {'echoed': [], 'arm': [], 'no_arm': [], 'no_id': []}
for name in names:
    member = camel(name)
    if name in echoed:
        buckets['echoed'].append(name)
    elif member not in members:
        buckets['no_id'].append(name)
    elif member in arms:
        buckets['arm'].append(name)
    else:
        buckets['no_arm'].append(name)

for key in ('no_id', 'no_arm', 'arm', 'echoed'):
    print('==', key, len(buckets[key]))
    print('   ', ' '.join(buckets[key]))
print('== names that also have an applier case (so they must NOT join the echo table)')
print('   ', ' '.join(n for n in names if n in applied))
