"""Produce read-only, versioned knowledge at build time. Never writes to sources."""
import argparse, csv, hashlib, json, os, re, tempfile, zipfile
from collections import Counter, defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BUILD = re.search(r'SteamBuild="(\d+)"', (ROOT/'src/Core/Hosting/ReviewedHost.cs').read_text('utf-8')).group(1)
BASE = ROOT/'开发参考资料/资源解包'/BUILD/'导出/ExportedProject/Assets/DataConfigs'
KINDS = dict(Card='卡牌', Buff='状态', Relic='遗物', Blessing='祝福', Career='职业', Enemy='敌人', EnemyCard='敌人行动',EnchTag='附魔')
WIKI = ['业务与流程','百变与战斗化身','魔女投影与原生伙伴行动','哥伦比娅与归家的月亮','奥莉米娅与虚假的黄金梦','洛奈尔与晨星','游戏机制/自动战斗',
        '日耀附魔与源核','日耀进阶牌','乌娜战斗轨道火','灼焰天幕与场地牌','千面诸我','残光病兆','原生难度与战斗词条',
        '使魔祝福的实际触发与结算','精灵出战卡与换下','精灵元素攻击与原始反应','精灵个人培养与实战被动','游戏主体/卡牌使用与结算时点']
ROLES = ROOT/'src/Mods/Terrias/Roles'

def digest(value):
    return hashlib.sha256(json.dumps(value,ensure_ascii=False,sort_keys=True).encode()).hexdigest()

def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    data = text.encode()
    if path.is_file() and path.read_bytes() == data:
        return
    with tempfile.NamedTemporaryFile(dir=path.parent,delete=False) as tmp:
        tmp.write(data)
    try:
        os.replace(tmp.name,path)
    finally:
        Path(tmp.name).unlink(missing_ok=True)

def clean(s):
    s = re.sub(r'!?\[([^\]]+)\]\([^\)]*\)', r'\1', s or '')
    s = re.sub(r'<[^>]*>|\{[^}]*\}|[＊*~\x60]', '', s)
    return ' '.join(s.split())

def table(folder, kind, provider):
    for path in sorted((folder/kind).glob('*.csv')):
        with path.open('r',encoding='utf-8-sig',newline='') as f:
            reader=csv.DictReader(f)
            next(reader,None)
            for row in reader:
                raw = (row.get('Id') or '').strip().replace('*','')
                if not raw:
                    continue
                ident = f'{path.stem}_{raw}' if provider=='Game' else f'{provider}_{path.stem}_{raw}'
                yield ident, row, f'{folder.name}/{kind}/{path.name}:{reader.line_num}'

def section_blocks(path):
    title=path.stem
    parts=[]
    fenced=False
    for n,line in enumerate(path.read_text('utf-8-sig').splitlines(),1):
        if line.lstrip().startswith(chr(96)*3):
            fenced=not fenced
            continue
        if fenced:
            continue
        if line.startswith('#'):
            if parts: yield title,parts
            parts=[]
            title=clean(line.lstrip('# '))
        elif line.strip() and not re.match(r'^\s*\|?[\s:|\-]+\|?$',line):
            if not re.search(r'(?:[a-zA-Z]:[/\\]|https?://|[a-z0-9]{56,}|\.cs\b|\.dll\b|\.json\b|src/)',line):
                parts.append((n,clean(line.strip('|').replace('|',' · '))))
    if parts: yield title,parts

def substitute(description, scripts, titles, unresolved):
    # AddDescription uses one-based slot numbers. A later literal must never fill a missing slot.
    slots=defaultdict(set)
    for m in re.finditer(r'AddDescription\s*\(\s*"(\d+)"\s*,\s*"[^"]*"\s*,\s*([^)]*)\)',scripts):
        literal=re.fullmatch(r'\s*"(-?\d+(?:\.\d+)?)"\s*',m[2])
        slots[int(m[1])-1].add(literal[1] if literal else '〔动态值〕')
    def replace(m):
        value=m[1].strip()
        if value.isdecimal() and len(value)<6:
            values=slots[int(value)]
            return next(iter(values)) if len(values)==1 else '〔动态值〕'
        if len(titles.get(value,()))==1:
            return '【'+next(iter(titles[value]))+'】'
        if re.fullmatch(r'(?:stack|ThisCount)(?:\*\d+(?:\.\d+)?)?',value):
            return '〔'+value.replace('stack','当前层数').replace('ThisCount','当前计数').replace('*','×')+'〕'
        unresolved[value]+=1
        return '〔待核对〕'
    return re.sub(r'\{([^{}]+)\}',replace,description)

def publish(directory,books,provider):
    """Emit data resources for packaging. Obsolete files cannot be referenced by a newer manifest."""
    for book in books:
        path=directory/book['Id']
        entries=[]
        for item in book['Entries']:
            write(path/'Chapters'/(item['Id']+'.md'),item['Body'])
            entries.append(dict(item,Body=''))
        manifest=json.dumps(dict(book,Entries=entries),ensure_ascii=False,indent=2)
        write(path/'Knowledge.json',manifest)
        personal=dict(book,Entries=entries,Id='p'+digest([provider,book['Id']])[:32])
        if provider=='Game':personal['Version']='1.0.'+book['GameBuild']
        else:personal['Requires']=[provider]
        shared=json.dumps(personal,ensure_ascii=False,indent=2)
        target=directory/(book['Id']+'.auraknowledge')
        with tempfile.NamedTemporaryFile(dir=directory,delete=False) as f:
            with zipfile.ZipFile(f,'w') as package:
                def add(name,text):
                    package.writestr(zipfile.ZipInfo(name),text.encode(),compress_type=zipfile.ZIP_DEFLATED)
                add('Knowledge.json',shared)
                for item in book['Entries']:add('Chapters/'+item['Id']+'.md',item['Body'])
        try:
            os.replace(f.name,target)
        finally:
            Path(f.name).unlink(missing_ok=True)

def build(provider,source,output):
    data=source or (BASE if provider=='Game' else ROOT/'src/resource/Terrias')
    if not (data/'Text').is_dir():
        raise ValueError(f'Missing reviewed {provider} source tables: {data}')
    out=output or ROOT/'build/Knowledge'
    state=out/(provider+'.state.json')
    prev=json.loads(state.read_text('utf-8')) if state.exists() else {}
    version=BUILD if provider=='Game' else json.loads((ROOT/'src/Mods/Terrias/Package/Product.json').read_text('utf-8-sig'))['productVersion'] if provider=='Terrias' else '1.0.0'
    entries, facts, names, files, conflicts, missing = {},{},defaultdict(list),{},[],[]
    sources={}
    differences=[]
    def code(path):
        if not path.exists():return ''
        body=path.read_text('utf-8-sig')
        files[path.name]=digest(body)
        return body
    if provider=='Terrias':
        symbols={'sun':'Terrias_terrias_','wuna':'Terrias_wuna_wuna'}
        for key,name in [('moon','ColumbinaMoon'),('LoneerMorning.Career','Loneer/LoneerMorning'),('OlimyaGold.Career','OlimyaGold')]:
            symbols[key]=re.search(r'const string Career="([^"]+)"',code(ROLES/(name+'.cs'))).group(1)
        for m in re.finditer(r'new\(([\w.]+)\+"([^"]+)","([^"]+)","([^"]+)"',code(ROLES/'TacticalNotes.cs')):
            facts[symbols[m[1]]+m[2]]=(m[3],m[4])
        paths=sorted(ROLES.rglob('*.cs'))
        for p in paths:
            if p.name!='TacticalNotes.cs':sources[p.name]=code(p)
    if provider=='Game':
        host=ROOT/'开发参考资料/反编译'/BUILD/'游戏程序集'
        for p in sorted(host.rglob('*.cs')):
            if p.stem in ('FightManager','CardItem','BuffItem','RoleTable','BuffManager'):sources[p.name]=code(p)
        for p in sorted((ROOT/'src/Core/Simulation').rglob('*.cs')):code(p)
    def add(key,chapter,title,body,summary,origin,objects,source_hash,aliases=(),kind=3):
        title=title[:80]
        entry=dict(Id=key,Chapter=chapter[:72],Title=title,Body=body[:6000],Summary=' '.join(summary.split())[:140],
                   Evidence=origin[:280],Kind=kind,Objects=objects[:20],Aliases=list(dict.fromkeys(aliases))[:8],Related=[])
        entries[key]=(entry,source_hash)
        names[title].append(key)
    statuses=dict(re.findall(r'"(buff_\w+)"\s*=>\s*"([^"]+)"',code(ROOT/'src/Core/Combat/Tactics/VisibleKnowledge.cs'))) if provider=='Game' else {}
    matched=set()
    unresolved=Counter()
    direct=defaultdict(list)
    by_identity=defaultdict(list)
    table_text={kind:list(table(data/'Text',kind,provider)) for kind in KINDS}
    titles=defaultdict(set)
    for items in table_text.values():
        for ident,row,_ in items:
            name=clean(row.get('Name'))
            if name:titles[ident].add(name)
    if provider!='Game' and (BASE/'Text').is_dir():
        for kind in KINDS:
            for ident,row,_ in table(BASE/'Text',kind,'Game'):
                name=clean(row.get('Name'))
                if name:titles[ident].add(name)
    for kind,label in KINDS.items():
        rows={k:(v,p) for k,v,p in table(data/'Data',kind,provider)}
        for ident,row,where in table_text[kind]:
            title=clean(row.get('Name'))
            if not title or len(ident)>170 or any(c.isspace() for c in ident): continue
            base,origin=rows.get(ident,({},''))
            key=kind+'.'+digest(ident)[:20]
            if key in entries:
                conflicts.append(f'{where} 重复定义 {ident}');continue
            props=[str(v) for v in [clean(row.get('Type')), ('表内费用 '+base['Expend'] if base.get('Expend') else '')] if v]
            scripts=' '.join(v for k,v in base.items() if k and k.endswith('Script') and v)
            description=row.get('Description') or ''
            direct[key]=re.findall(r'\{([^{}]+)\}',description)
            by_identity[ident].append(key)
            description=clean(substitute(description,scripts,titles,unresolved))
            if not origin:missing.append(where+' 缺少对应数据行')
            linked=[]
            if ident in facts:
                fact_title,mechanism=facts[ident]
                if fact_title!=title:conflicts.append(where+' 名称与声明不一致')
                if description and description!=mechanism:
                    differences.append(dict(条目=key,名称=title,来源=where,牌面=description,声明=mechanism))
                matched.add(ident)
                description=mechanism
                where+=' · TacticalNotes.cs'
            if provider=='Terrias':
                tail=ident.split('_',2)[-1]
                for unit,content in sources.items():
                    if tail in content or title in content or any(v and v in content for v in re.findall(r'"([a-z_]{5,})"',scripts)):
                        linked.append(unit)
            if provider=='Game':
                linked=[x for x in sources if (kind in x or x=='FightManager.cs')]
            if kind=='Buff' and ident in statuses:
                description=statuses[ident]
                where+=' · VisibleKnowledge.cs'
            origin=' · '.join(x for x in [where,origin,', '.join(linked[:3])] if x)
            title_line=' · '.join([label,*props])[:130]
            body=title_line+'\n'+(description or '只确认了对象定义。数值和特殊结算需在当前局面核对。')
            if provider=='Game' and scripts:
                body+='\n表内说明不保证脚本的全部分支都可试算。'
            aliases=[clean(row.get(x))[:66] for x in ('Name_en','Name_zh-Hant') if clean(row.get(x))]
            add(key,label,title,body,title_line,origin,[kind+':'+ident],digest([row,base,[files[x] for x in linked]]),aliases,2 if ident in facts else 3)
    for ident in set(facts)-matched:missing.append('未关联到数据表的机制 '+ident)
    if provider=='Terrias':
        obj_names=sorted((x for x in names if len(x)>1),key=len,reverse=True)
        for path in WIKI:
            md=ROOT/'docs/Terrias内容'/(path+'.md')
            if not md.is_file():missing.append('缺少 Wiki '+path);continue
            for heading,paragraphs in section_blocks(md):
                if any(tag in heading for tag in ('验收','开发环境','验证记录','测试','调试','未确认')):continue
                blocks=[]
                for n,line in paragraphs:
                    if not line or len(line)>1800 or '仅供开发' in line:continue
                    if not blocks or len(blocks[-1][1])+len(line)>1300:blocks.append([n,line])
                    else:blocks[-1][1]+='\n'+line
                for i,(n,text) in enumerate(blocks):
                    hits=[x for x in obj_names if x in heading+text and len(names[x])==1][:12]
                    if not hits:continue
                    refs=[entries[names[x][0]][0]['Objects'][0] for x in hits]
                    key='Wiki.'+digest([path,heading,i])[:20]
                    if key in entries:conflicts.append(f'Wiki 重复标题 {path} {heading}');continue
                    add(key,'Wiki · '+md.stem,heading+(' · '+str(i+1) if len(blocks)>1 else ''),text,text[:94],
                        f'Wiki · {md.name} 第 {n} 行',refs,digest([heading,text]),kind=0)
    labels=sorted((x for x in names if len(x)>1 and len(names[x])==1),key=len,reverse=True)
    by_name=re.compile('|'.join(re.escape(x) for x in labels)) if labels else None
    stamps={}
    for key,(e,dep) in entries.items():
        for ident in direct[key]:
            matches=by_identity.get(ident,[])
            if len(matches)==1 and matches[0]!=key and matches[0] not in e['Related']:
                e['Related'].append(matches[0])
            if len(e['Related'])>=16:break
        if by_name and len(e['Related'])<16:
            for word in by_name.findall(e['Body']):
                other=names[word][0]
                if key!=other and other not in e['Related']:e['Related'].append(other)
                if len(e['Related'])>=16:break
        stamps[key]=digest([e,dep,[entries[x][1] for x in e['Related']]])
    if provider=="Terrias" and set(facts)-matched:raise ValueError("Unmatched mechanism: "+str(sorted(set(facts)-matched)))
    if not entries:raise ValueError('No publishable entries')
    books=[]
    for wiki in (False,True):
        items=[e for k,(e,_) in entries.items() if k.startswith('Wiki.')==wiki]
        if not items:continue
        who='游戏本体' if provider=='Game' else provider
        title='魔女旅途 · Wiki' if wiki else who+' · 战斗规则' if provider!='Game' else '游戏本体'
        books.append(dict(Format=1,Id='Wiki' if wiki else 'Rules',Title=title,Author=who,Version=version,GameBuild=BUILD if provider in ('Game','Terrias') else '',
                     Summary='角色玩法、技能联动和攻略' if wiki else '卡牌、状态、职业与遗物',Entries=items))
    for book in books:
        ids={e['Id'] for e in book['Entries']}
        for e in book['Entries']:e['Related']=[k for k in e['Related'] if k in ids]
    blob=json.dumps(books,ensure_ascii=False,separators=(',',':'))
    write(out/(provider+'.json'),blob)
    delta=dict(新增=sorted(stamps.keys()-prev.keys()),变化=sorted(k for k in stamps.keys()&prev.keys() if stamps[k]!=prev[k]),移除=sorted(prev.keys()-stamps.keys()))
    report=dict(来源=provider,版本=version,游戏构建=BUILD,覆盖=Counter(k.split('.')[0] for k in entries),匹配机制=len(matched),
                未解析引用=unresolved,代码依赖=files,缺失=missing,待复核=conflicts,牌面与机制对照=differences,差异=delta,复用=sum(prev.get(k)==v for k,v in stamps.items()))
    if prev!=stamps or not (out/(provider+'.changes.json')).exists():
        write(out/(provider+'.changes.json'),json.dumps(report,ensure_ascii=False,indent=2))
    write(out/(provider+'.state.json'),json.dumps(stamps,sort_keys=True))
    write(out/(provider+'.report.json'),json.dumps(report,ensure_ascii=False,indent=2))
    print(provider,len(entries),'entries,',len(matched),'mechanisms,',sum(map(len,delta.values())),'changed')
    return books

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('provider')
    parser.add_argument('--source',type=Path)
    parser.add_argument('--out',type=Path)
    parser.add_argument('--publish',type=Path,help='Directory for one declared manifest per library and shareable archives')
    args=parser.parse_args()
    if not re.fullmatch('[A-Za-z][A-Za-z0-9_.-]{0,63}',args.provider):parser.error('invalid provider')
    if args.provider in ('Personal','Unknown'):parser.error('reserved provider')
    if args.provider not in ('Terrias','Game') and not args.source:parser.error('--source is required')
    books=build(args.provider,args.source,args.out)
    if args.publish:publish(args.publish,books,args.provider)
