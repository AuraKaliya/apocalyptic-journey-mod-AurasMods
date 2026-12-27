"""Exercise the packaged Pi Agent process against an isolated loopback provider."""
import http.server
import json
import os
from pathlib import Path
import queue
import re
import subprocess
import sys
import threading
import time

root = Path(__file__).resolve().parents[2]
exe = root / 'build/Agent/win-x64/Aura.TacticalAgent.exe'
requests = queue.Queue()

class LocalModel(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_POST(self):
        assert self.path == '/v1/chat/completions'
        request = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        assert not self.headers.get('OpenAI-Organization') and not self.headers.get('OpenAI-Project')
        requests.put((request, self.headers.get('Authorization')))
        contents = request['messages']
        end = contents[-1]
        msg = {'role': 'assistant', 'content': '建议留手'}
        if '投影专用手牌' in str(end['content']):
            msg['content'] = '[0,2]'
        if '模拟超时' in str(end['content']):
            time.sleep(2)
            return
        reason = 'length' if '长度不足' in str(end['content']) else 'stop'
        start=max((i for i,m in enumerate(contents) if m['role']=='user'), default=0)
        manual_plan='手动确认这一轮' in str(contents[start]['content'])
        user_text=contents[start]['content']
        if isinstance(user_text,list):
            user_text=''.join(piece.get('text','') for piece in user_text)
        question = json.loads(user_text).get('提问','') if user_text.startswith('{') else ''
        if question=='这张聚炎护盾留给我，别碰它':
            msg['content']=json.dumps(dict(strategy='保留聚炎护盾',reason='先打不耗魔能的牌',risk='留意生命',
                detail='可在对话中确认或撤回。',preference={'kind':'hand','direction':'hold','ref':'H2'}),ensure_ascii=False)
        if question in ('普通服务独有问题','最终回复前变局','四次无进展'):
            count=sum(m['role']=='tool' for m in contents[start:])
            stall=question=='四次无进展'
            if count<(4 if stall else 1):
                args=dict(route=('H'+str(990+count)) if stall else '',
                          strategy='变局前的方针' if question=='最终回复前变局' else '普通服务独有战略',marks='')
                msg.update(content=None,tool_calls=[{'id':f'consultCheck{count}','type':'function',
                    'function':{'name':'recommend_plan','arguments':json.dumps(args,ensure_ascii=False)}}])
                reason='tool_calls'
            else:
                assert not request.get('tools')
        if manual_plan or '结合本场策略' in str(contents[start]['content']):
            count=sum(m['role']=='tool' for m in contents[start:])
            if count<2:
                tools={u['function']['name'] for u in request['tools']}
                assert {'battle_read','battle_candidates','battle_card_history','recommend_plan'}<=tools
                name,args=[('battle_read',dict(section='hand',page=0)),
                           ('recommend_plan',dict(route='' if manual_plan else 'H1@U2,H2',strategy='先稳住本场节奏',marks='' if manual_plan else 'keep:H3'))][count]
                msg.update(content=None,tool_calls=[{'id':f'consultAuto{count}','type':'function',
                    'function':{'name':name,'arguments':json.dumps(args,ensure_ascii=False)}}])
                reason='tool_calls'
            else:
                assert (manual_plan or not request.get('tools')) and '已记录建议' in str(end)
                if '解释截断测试' in str(contents):
                    reason='length'
                time.sleep(.30)
        if '清空后的新问题' in str(contents[start]['content']):
            seen=[m['content'] for m in contents[start:] if m['role']=='tool']
            result=' '.join(seen)
            ref=re.search(r'(\d+/\d+) · 复合物甲',result)
            key=ref[1] if ref else ''
            plan=[('list_knowledge',dict(ref='',page=0)),('search_knowledge',dict(query='试验别名',page=0)),
                  ('read_knowledge',dict(ref=key,page=0)),('related_knowledge',dict(ref=key,page=0)),
                  ('observe_battle',dict(section='actions',page=0)),('simulate_battle',dict(route='0|1'))]
            n=len(seen)
            if n< len(plan):
                name,args=plan[n]
                msg.update(content=None,tool_calls=[{'id':f'consult{n}','type':'function',
                    'function':{'name':name,'arguments':json.dumps(args,ensure_ascii=False)}}])
                reason='tool_calls'
        series = any(m['role']=='user' and '逐项核对' in str(m['content']) for m in contents)
        if series and request.get('tools'):
            index = sum(m['role']=='tool' for m in contents)
            assert index < 16, 'The configured last tool round did not close the tool list'
            msg.update(content=None, tool_calls=[{'id':f'step{index}', 'type':'function',
                'function':{'name':'read_rule', 'arguments':json.dumps({'index':index})}}])
            reason = 'tool_calls'
        if end['role'] == 'user' and '查规则' in str(end['content']):
            assert {tool['function']['name'] for tool in request['tools']} == {'read_rule', 'read_trial'}
            msg.update(content=None, tool_calls=[{'id':'ref1', 'type':'function',
                'function':{'name':'read_rule', 'arguments':'{"index":0}'}}])
            reason = 'tool_calls'
        if end['role'] == 'user' and '查试算' in str(end['content']):
            trial=next(tool['function'] for tool in request['tools'] if tool['function']['name']=='read_trial')
            assert '牌面估算' in trial['description'] and '随机假设' in trial['description']
            msg.update(content=None, tool_calls=[{'id':'ref2', 'type':'function',
                'function':{'name':'read_trial', 'arguments':'{"index":0}'}}])
            reason='tool_calls'
        if end['role']=='tool' and end.get('tool_call_id','').startswith('consult'):
            if question=='四次无进展':
                assert '建议未通过核实' in end['content']
            else:
                assert '只读证据' in end['content'],end['content']
        elif end['role'] == 'tool':
            assert ('牌面估算' if end.get('tool_call_id')=='ref2' else '余烬') in end['content']
        assert request["stream"] is True, "The Pi worker must use streaming chat completions"
        for i, call in enumerate(msg.get("tool_calls", [])):
            call["index"] = i
        def event(delta, stop=None):
            chunk = {'id':'trial', 'created':1, 'object':'chat.completion.chunk', 'model':'local',
                     'choices':[{'index':0, 'delta':delta, 'finish_reason':stop}]}
            if stop:
                chunk['usage'] = {'prompt_tokens':7,'completion_tokens':3,'total_tokens':10}
            return 'data: ' + json.dumps(chunk) + '\n\n'
        body = (event(msg) + event({}, reason) + 'data: [DONE]\n\n').encode()
        self.send_response(200)
        self.send_header('Content-Type','text/event-stream')
        self.send_header('Content-Length',str(len(body)))
        self.end_headers()
        if '中途换局' in str(end['content']) or question=='最终回复前变局' and end['role']=='tool':
            # Require a real delta before the response finishes. A changed state must abort the pending request.
            self.wfile.write(event(msg).encode())
            self.wfile.flush()
            time.sleep(2)
            return
        self.wfile.write(body)

def verify():
    server=http.server.ThreadingHTTPServer(('127.0.0.1',0),LocalModel)
    thread=threading.Thread(target=server.serve_forever,daemon=True)
    thread.start()
    class Secondary(LocalModel):
        def do_POST(self):
            self.server.received += 1
            super().do_POST()
    secondary=http.server.ThreadingHTTPServer(('127.0.0.1',0),Secondary)
    secondary.received=0
    threading.Thread(target=secondary.serve_forever,daemon=True).start()
    env=dict(os.environ,AURA_TEST_SECOND_MODEL=f'http://127.0.0.1:{secondary.server_port}/v1',AURA_TACTICS_TEST='isolated-key',AURA_MODEL_KEY_NAME='AURA_TACTICS_TEST',AURA_MODEL_SECRET='isolated-key')
    p=subprocess.Popen([str(exe)],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,
        env=env,encoding='utf-8',creationflags=subprocess.CREATE_NO_WINDOW)
    profile=dict(Endpoint=f'http://127.0.0.1:{server.server_port}/v1', Model='local', KeyVariable='AURA_TACTICS_TEST',
        Seconds=10, Tools=2, Tokens=128, Context=8192)
    def ask(prompt,session='own',keep=True):
        q=dict(Profile=profile,Session=session,Keep=keep,Instructions='根据当前战局回答',Input=prompt,
            Knowledge=([f'余烬第{i}项' for i in range(16)] if prompt=='逐项核对' else
                       ['消耗余烬'+('超长'*3000 if '预算不足' in prompt else '')]),
            Forecasts=['手牌 2 · 牌面估算 · 自己护盾+13。未计移除后的联动。'])
        p.stdin.write(json.dumps(q,ensure_ascii=False)+'\n')
        p.stdin.flush()
        result=p.stdout.readline()
        assert result and 'isolated-key' not in result, 'Worker protocol or secret handling failed'
        return json.loads(result)

    try:
        answer=ask('查规则')
        assert answer['Text']=='建议留手' and answer['Used']>=10,answer
        assert requests.get_nowait()[1]=='Bearer isolated-key'
        assert requests.get_nowait()[0]['messages'][-1]['role']=='tool'
        assert ask('追问')['Text']=='建议留手'
        assert '查规则' in json.dumps(requests.get_nowait()[0],ensure_ascii=False)
        assert ask('投影',session='seat',keep=False)['Text']=='建议留手'
        assert '查规则' not in json.dumps(requests.get_nowait()[0],ensure_ascii=False)
        assert ask('查试算',session='trial',keep=False)['Text']=='建议留手'
        assert '自己护盾' not in json.dumps(requests.get_nowait()[0],ensure_ascii=False)
        assert '未计移除后的联动' in requests.get_nowait()[0]['messages'][-1]['content']
        limited=ask('长度不足',keep=False)
        assert limited['Error'] and limited['Used']==10,limited
        requests.get_nowait()
        profile['InputTokens']=2048
        short=ask('查规则预算不足',keep=False)
        assert short['Error'] and short['Used']==10,short
        requests.get_nowait()
        del profile['InputTokens']
        assert ask('超长'*6000)['Error']
        profile['Seconds']=1
        assert '超时' in ask('模拟超时',session='timeout',keep=False)['Error']
        assert '模拟超时' in json.dumps(requests.get_nowait()[0],ensure_ascii=False)
        profile.update(Seconds=30, Context=196608, InputTokens=131072, Tokens=65536, Tools=16)
        full=ask('逐项核对',session='full',keep=False)
        assert full['Text']=='建议留手' and full['Used']==170,full
        for turn in range(17):
            sent=requests.get_nowait()[0]
            assert bool(sent.get('tools'))==(turn<16) and sent['max_tokens']==65536
            if turn:
                assert f'余烬第{turn-1}项' in sent['messages'][-1]['content']
        def write_frame(obj):
            p.stdin.write(json.dumps(obj,ensure_ascii=False)+'\n')
            p.stdin.flush()
        for action in ('StateChanged','Cancel'):
            write_frame(dict(Request=action,Profile=profile,Session='guidance',Speed='quick',Keep=False,
                Instructions='建议',Input='中途换局',Investigate=True))
            delta=json.loads(p.stdout.readline())
            assert delta['Request']==action and delta['Delta']=='建议留手',delta
            outgoing=requests.get_nowait()[0]
            assert outgoing['max_tokens']==640 and 'thinking' not in outgoing
            start=time.monotonic()
            write_frame({'Request':action,action:True})
            done=json.loads(p.stdout.readline())
            assert done['Request']==action and done['Error'] and not done['Text'] and time.monotonic()-start<1.8,done
        profile['Tools']=0
        assert ask('逐项核对',session='no-tools',keep=False)['Used']==10
        assert not requests.get_nowait()[0].get('tools') and requests.empty()
        profile['KeyVariable']='NO_CONFIG_FOR_TEST'
        assert ask('凭据错误')['Error']
        profile['Endpoint']='http://example.invalid'
        assert ask('禁用外发')['Error']
        assert requests.empty()
        p.stdin.close()
        assert p.wait(10)==0
        if len(sys.argv)>1:
            sandbox,config=sys.argv[1:3]
            evidence=Path(sandbox)/'proposal'
            evidence.mkdir()
            entry=dict(Id='New',Title='新编条目',Body='只允许这一句',Evidence='表格资料')
            (evidence/'Sample.json').write_text(json.dumps([dict(Entries=[entry])]),'utf-8')
            command=[sys.executable,'-B','-X','utf8',str(root/'tools/Knowledge/review.py'),'Sample','New',
                     '--directory',str(evidence),'--endpoint',f'http://127.0.0.1:{server.server_port}/v1','--model','local',
                     '--key-variable','AURA_TACTICS_TEST']
            preview=subprocess.run(command,env=env,capture_output=True,check=True,timeout=10)
            assert requests.empty() and '只允许这一句' in preview.stdout.decode()
            subprocess.run([*command,'--send'],env=env,capture_output=True,check=True,timeout=20)
            request,auth=requests.get_nowait()
            assert auth=='Bearer isolated-key' and '只允许这一句' in str(request) and 'tools' not in request
            assert '建议留手' in next((evidence/'Review/Sample').glob('*.md')).read_text('utf-8')
            assembly=root/f'build/bin/Aura.Combat.Tests/{config}/netstandard2.1/Aura.Combat.Tests.dll'
            command=['pwsh','-NoProfile','-File',str(root/'tools/Verification/Invoke-UnityMono.ps1'),
                     '--bdwgc',str(assembly),'tactical-agent',sandbox,f'http://127.0.0.1:{server.server_port}/v1',str(exe)]
            env.update(OPENAI_ORG_ID="private-org",OPENAI_PROJECT_ID="private-project",OPENAI_LOG="debug")
            result=subprocess.run(command,env=env,creationflags=subprocess.CREATE_NO_WINDOW,timeout=65,
                                  capture_output=True)
            raw=result.stdout+result.stderr
            try:
                raw.decode('utf-8')
            except UnicodeDecodeError:
                raw=raw.decode('gbk',errors='replace').encode('utf-8')
            sys.stdout.buffer.write(raw)
            sys.stdout.buffer.flush()
            if result.returncode:
                print('Loopback requests before interruption',requests.qsize(),'exit',result.returncode,flush=True)
            assert result.returncode==0, 'The Unity Mono to Agent protocol check failed'
            # The bridge has exited. Inspect the complete trace, including any unexpected retries.
            messages=[]
            while not requests.empty():
                messages.append(json.dumps(requests.get_nowait()[0],ensure_ascii=False))
            second=[m for m in messages if '深度服务本次问题' in m]
            assert secondary.received==1 and len(second)==1 and '普通服务独有' not in second[0]
            assert not any('本地预算拒绝' in m for m in messages)
            probes=[m for m in messages if 'Reply OK.' in m]
            assert len(probes)==1 and all(x not in probes[0] for x in ['手牌','希望保全队伍','本人专用问题','read_rule','isolated-key'])
            writing=[m for m in messages if '只整理这一条原文' in m]
            assert len(writing)==1 and all(x not in writing[0] for x in ['真实队友','星火','希望保全队伍','本人专用问题','read_rule','关联机制乙'])
            messages=[m for m in messages if m not in probes+writing]
            comment=next(m for m in messages if '针对本次提醒' in m)
            fresh=next(m for m in messages if '清空后的新问题' in m)
            resume=next(m for m in messages if '回到刚才的讨论' in m)
            assert '本人专用问题' in resume and '希望保全队伍' in resume
            assert '本人专用问题' not in fresh and '回到刚才的讨论' not in fresh
            assert all(all(token not in msg for token in ('表达参考','顾问信息','玩家主动移交','交接摘要','人格','同一顾问')) for msg in messages)
            assert not any('未授权秘密' in m or '没有许可的正文' in m or '不应提前送出全文' in m for m in messages)
            assert all('已选研究' not in m for m in messages if '投影专用手牌' in m)
            assert '查阅以后才出现的正文' not in fresh
            assert any('查阅以后才出现的正文' in m and '关联机制乙' in m for m in messages)
            assert '职业' in fresh and '当前行动者' in fresh and '希望保全队伍' in fresh
            assert '本人专用问题' not in comment and '希望保全队伍' in comment
            assert not any('希望保全队伍' in m for m in messages if '投影专用手牌' in m)
            own=next(m for m in messages if '本人专用问题' in m)
            seat=next(m for m in messages if '投影专用手牌' in m)
            assert all(s in own and s not in seat for s in ('神选','回旋','冷却 3 回合'))
            assert 'UseSkill' in own
            auto=[m for m in messages if '结合本场策略' in m]
            assert len(auto)==9 and sum('解释截断测试' in m for m in auto)==3 and 'H1 · 星火' in auto[-1]
            assert sum('手动确认这一轮' in m for m in messages)==3
            assert 'recommend_plan' not in seat and 'battle_read' not in seat
            assert own!=seat and '星火' in own and '星火' not in seat and '精灵球' not in seat
            assert sum('投影专用手牌' in m for m in messages)==3  # stale target, turn plan, cancelled without retry
            assert not any('本人专用问题' in m for m in messages if '投影专用手牌' in m)
            assert all('友方' in m and '真实队友' not in m and '私有姓名' not in m for m in messages)
        print('PASS tactical-agent')
    finally:
        secondary.shutdown()
        secondary.server_close()
        server.shutdown()
        server.server_close()
        if p.poll() is None:
            p.kill()
            p.wait()
if __name__ == '__main__':
    verify()
