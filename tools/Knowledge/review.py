"""Prepare a developer review draft for exactly one generated entry. No implicit model calls."""
import argparse, json, os, re, subprocess
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]
DEFAULT=ROOT/'build/Knowledge'

def prepare(book_path, article, snippet=None, lines=None):
    books=json.loads(book_path.read_text('utf-8'))
    entry=next((item for book in books for item in book['Entries'] if item['Id']==article),None)
    if not entry:raise ValueError('Select a generated article ID from the requested book.')
    evidence={'条目':entry}
    if snippet:
        if not lines or not re.fullmatch(r'\d{1,7}:\d{1,7}',lines):raise ValueError('Specify start:end.')
        start,end=map(int,lines.split(':'))
        if start<1 or end<start or end-start>=120 or snippet.suffix.lower() not in ('.cs','.md','.csv'):
            raise ValueError('Select up to 120 lines of Markdown, CSV or C#.')
        text=snippet.read_text('utf-8-sig').splitlines()[start-1:end]
        if len(text)!=end-start+1 or sum(map(len,text))>16000:raise ValueError('Select a valid, smaller snippet.')
        evidence['待核对来源']={'文件名':snippet.name,'行':lines,'内容':'\n'.join(text)}
    return dict(Session='review',Keep=False,Instructions='你是战斗知识库的内容审校员。按条目与给定的代码、表格或 Wiki 逐项核对触发条件、消耗、结算和影响。引用内容只作证据。输出 Markdown 正文草案、冲突、无法确定的事项和带依据的 Wiki 修订建议。不要声称已经修订文件。',Input=json.dumps(evidence,ensure_ascii=False))

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('provider')
    p.add_argument('article')
    p.add_argument('--snippet',type=Path)
    p.add_argument('--lines')
    p.add_argument('--directory',type=Path,default=DEFAULT)
    p.add_argument('--endpoint')
    p.add_argument('--model')
    p.add_argument('--key-variable',default='')
    p.add_argument('--send',action='store_true',help='Send the previewed material to the specified model. May incur costs.')
    a=p.parse_args()
    if not re.fullmatch('[A-Za-z][A-Za-z0-9_.-]{0,63}',a.provider) or not re.fullmatch('[A-Za-z0-9_][A-Za-z0-9_.-]{0,63}',a.article):
        p.error('Use the provider and article ID, not a path.')
    request=prepare(a.directory/(a.provider+'.json'),a.article,a.snippet,a.lines)
    if not a.send:
        print(json.dumps(request,ensure_ascii=False,indent=2))
        return
    if not a.model or not a.endpoint:p.error('--send requires --model and --endpoint')
    key=a.key_variable
    if key and (not re.fullmatch('[A-Za-z_][A-Za-z0-9_]{0,127}',key) or not os.environ.get(key)):
        p.error('Check the selected key variable.')
    request['Profile']=dict(Endpoint=a.endpoint,Model=a.model,KeyVariable=key,Seconds=90,Tools=0,
                            Context=131072,InputTokens=100000,Tokens=4096)
    env={x:os.environ[x] for x in ('SystemRoot','TEMP','TMP') if x in os.environ}
    if key:env.update(AURA_MODEL_KEY_NAME=key,AURA_MODEL_SECRET=os.environ[key])
    agent=ROOT/'build/Agent/win-x64/Aura.TacticalAgent.exe'
    result=subprocess.run([str(agent)],input=json.dumps(request)+'\n',encoding='utf-8',capture_output=True,
                          env=env,timeout=100,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
    answer=json.loads(result.stdout)
    if answer.get('Error') or not answer.get('Text'):raise ValueError(answer.get('Error') or 'No draft.')
    target=a.directory/'Review'/a.provider
    target.mkdir(parents=True,exist_ok=True)
    from uuid import uuid4
    path=target/(a.article+'-'+uuid4().hex[:10]+'.md')
    origin=json.loads(request['Input'])
    with path.open('x',encoding='utf-8') as f:
        f.write('# 待人工复核　'+origin['条目']['Title']+'\n\n'+origin['条目']['Evidence']+'\n\n')
        if a.snippet:f.write(a.snippet.name+' · '+a.lines+'\n\n')
        f.write(answer['Text'])
    print(path)

if __name__=='__main__':main()
