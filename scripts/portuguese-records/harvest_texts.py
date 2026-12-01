import csv, hashlib, sys
csv.field_size_limit(10**9)
SC = 'C:/Users/timon/AppData/Local/Temp/claude/556284bfc3d849aa/6ce57ccb-b364-495a-8563-3a5ef1bef131/scratchpad/'
R = 'C:/Users/timon/Projects/Essenthos/essenthos-core/Resources/Essenthos/records/i18n/spa/texts.tsv'
spa = set()
for l in open(R, encoding='utf8'):
    if l.startswith('#') or l.startswith('english_sha256'): continue
    spa.add(l.split('\t')[0])
found = {}
for fn in (SC + 'cand.csv', SC + 'ftr2138/cand2.csv'):
    for row in csv.reader(open(fn, encoding='utf8', newline='')):
        if len(row) < 2: continue
        h = hashlib.sha256(row[1].encode()).hexdigest()
        if h in spa: found.setdefault(h, row[1])
BS = chr(92)
with open(SC + 'ftr2138/texts-english.tsv', 'w', encoding='utf8', newline='') as f:
    for h in sorted(found):
        f.write(h + '\t' + found[h].replace(BS, BS + BS).replace('\n', BS + 'n').replace('\t', ' ') + '\n')
print(len(found), len(spa))
