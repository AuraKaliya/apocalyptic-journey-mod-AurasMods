"""Generated data and incremental maintenance. Fixtures live only in the runner sandbox."""
from collections import Counter
from pathlib import Path
import json, sys, zipfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Knowledge'))
from build import build, publish, substitute
from review import prepare

out=Path(sys.argv[1])/'corpus'
base=build('Game',None,out)[0]
entries={e['Title']:e for e in base['Entries']}
for word, facts in {'聚雷术':['2层','14点'],'觉醒':['10层','8点'],'屠戮时刻':['鬼化'],
                    '战车造像':['5层','自愈'],'未寄出的回信':['腐朽','湮灭','原罪','偏爱的加护']}.items():
    assert all(x in entries[word]['Body'] for x in facts), word
assert '〔动态值〕/7'==substitute('{0}/{1}','AddDescription("2", "Amount", "7");',{},Counter())
assert '〔动态值〕'==substitute('{0}','AddDescription("1","X","4");AddDescription("1", "X", "9");',{},Counter())
books=build('Terrias',None,out)
assert len(books)==2 and books[1]['Id']=='Wiki'
rules=books[0]['Entries']
assert sum(e['Kind']==2 for e in rules)>=66
assert len({x['Id'] for x in rules if x['Title']=='日耀：授冕'})==2
assert all(set(e['Related'])<={a['Id'] for a in b['Entries']} for b in books for e in b['Entries'])
entry=next(e for e in rules if e['Title']=='圣庭墓曲')
butterfly=next(e for e in rules if e['Title']=='鎏金蝴蝶')
assert any(e['Id'] in butterfly['Related'] and 'EnchTag:Terrias_terrias_gold_dream_keyword' in e['Objects'] for e in rules)
assert '31' in entry['Body'] and '友方' in entry['Body']
assert '圣庭墓曲' in prepare(out/'Terrias.json',entry['Id'])['Input']
stamp=(out/'Terrias.json').stat().st_mtime_ns
assert build('Terrias',None,out)==books and (out/'Terrias.json').stat().st_mtime_ns==stamp
assert not any(json.loads((out/'Terrias.report.json').read_text('utf-8'))['差异'].values())
source=out/'tables'
for part in ('Data','Text'):(source/part/'Card').mkdir(parents=True)
csv=source/'Text/Card/n.csv'
csv.write_text('Id,Name,Description\n注释,,\n1,新名称,甲\n2,新名称,乙\n',encoding='utf-8')
(source/'Data/Card/n.csv').write_text('Id,Expend\n注释,\n1,1\n2,2\n',encoding='utf-8')
external=build('Moon',source,out)
assert external[0]['Entries'][1]['Objects']==['Card:Moon_n_2']
csv.write_text('Id,Name,Description\n注释,,\n1,新名称,变更\n',encoding='utf-8')
build('Moon',source,out)
changes=json.loads((out/'Moon.changes.json').read_text('utf-8'))['差异']
assert len(changes['移除'])==len(changes['变化'])==1 and not changes['新增']
ids=set()
for provider,data in [('Moon',external),('Game',[base]),('Terrias',books)]:
    directory=out/provider
    publish(directory,data,provider)
    for b in data:
        manifest=json.loads((directory/b['Id']/'Knowledge.json').read_text('utf-8'))
        assert manifest['Id']==b['Id'] and not any(e['Body'] for e in manifest['Entries'])
        with zipfile.ZipFile(directory/(b['Id']+'.auraknowledge')) as z:
            shared=json.loads(z.read('Knowledge.json'))
            assert shared['Id'] not in ids and '.' in shared['Version']
            ids.add(shared['Id'])
            for e in b['Entries']:assert z.read('Chapters/'+e['Id']+'.md').decode()==e['Body']
print('PASS knowledge generation, dependency diffs, aliases, facts, wiki, declared resources, and archive identities.')
