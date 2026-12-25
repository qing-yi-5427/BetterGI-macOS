"""每轮使用同一份结构化数据生成 Markdown、QQ 摘要和本机渲染的领奖图。"""
import datetime as dt
import json
import os
import re
import subprocess
from collections import Counter,defaultdict
from pathlib import Path
import gi_report as report
import gi_rollup as rollup
from report_templates import DEFAULT

HERE=Path(__file__).resolve().parent
# 签名后的辅助程序随客户端发布，不能依赖运行时安装 Swift 工具链。
RENDERER=HERE.parents[1]/'MacOS'/'render_report'
TITLE={'blessing':'空月祝福','mail':'邮件','pot':'尘歌壶','domain':'自动秘境','commission':'每日委托',
       'dispatch':'探索派遣','pass':'纪行','boss':'首领讨伐','resin':'树脂','extra':'本轮说明','route':'执行顺序'}
IMAGE=re.compile(r'([0-9]{19})-(before|eventbefore|after|wallet|coins|pot|love|blessing|progress|daily|guild|mail|dispatch|pass|passbar|level|boss|domain[123])\.jpg')
ITEM=re.compile(r'[「」·『』\u4e00-\u9fff]{1,32}')
class Message(str):
    """以字符串兼容原有回执、发送器和关闭通知选项。"""

def evidence(folder,keys):
    pictures=defaultdict(list)
    items=defaultdict(Counter)
    for key in dict.fromkeys(keys):
        if not re.fullmatch(r'[0-9]{8}-[0-9]{6}',key):continue
        path=folder/key
        if path.is_symlink() or not path.is_dir():continue
        for f in sorted(path.glob('*.jpg')):
            m=IMAGE.fullmatch(f.name)
            if not m or f.is_symlink() or not 0<f.stat().st_size<1500000:continue
            kind=m[2]
            group='domain' if kind.startswith('domain') else kind
            pictures[group].append(str(f))
            side=f.with_suffix('.json')
            if not side.exists() or side.is_symlink() or side.stat().st_size>8192:continue
            try:
                obj=json.loads(side.read_text())
                if not isinstance(obj,dict):continue
                if group=='passbar':items[group].clear()
                for name,n in obj.items():
                    if ITEM.fullmatch(name) and type(n) is int and 0<n<1000000:
                        items[group][name]+=n
            except (ValueError,OSError):continue
    return pictures,items

def format_items(counts,skip=()):
    def name(s):
        # 天赋书名称自带品级，其他物品未辨认出品质时不猜星数。
        for suffix,star in [('的教导',2),('的指引',3),('的哲学',4)]:
            if s.endswith(suffix):return f'{s}（{star}★）'
        return s
    return '、'.join(f'{name(k)} ×{v:,}' for k,v in counts.items() if k not in skip)

def timeline(key,end,start=None):
    begin=start or rollup.time_of(key)
    duration=max(0,int((end-begin).total_seconds()+.5))
    period='早间' if begin.hour<12 else '晚间' if begin.hour>=18 else '日间'
    return period,f'{begin:%m/%d %H:%M}–{end:%H:%M} · 用时 {duration//60}分{duration%60:02d}秒'

# 与绝区零的 QQ 日报一致，分组标题独占一行，空分组不输出。
SECTIONS=(
    ('需要核查', ('issue',)), ('异常复测', ('recovery',)),
    ('执行顺序', ('route',)), ('签到与月卡', ('blessing',)),
    ('体力刷本', ('boss','domain','resin')), ('日常', ('pot','dispatch')),
    ('奖励复核', ('mail','commission','pass')), ('本轮说明', ('extra',)),
)

def qq_layout(head,highlights,cards,footer,custom_order=False):
    """优先保留异常提示、时间、收益和退出状态。只按整行折叠过长的明细。"""
    heading,_,when=head.partition('】')
    lines=['## '+heading.removeprefix('【'),'',when.strip(),highlights]
    sections=SECTIONS
    if custom_order:
        rank={c['group']:i for i,c in enumerate(cards)}
        sections=sorted(SECTIONS,key=lambda pair:min(rank.get(k,len(cards)) for k in pair[1]))
    for section,keys in sections:
        bullets=[]
        for c in cards:
            if c['group'] not in keys or not c['lines']:continue
            first,*more=c['lines']
            label=c['title']
            if c['group'] in ('issue','recovery','route','extra','resin'):
                bullets.extend(c['lines'])
                continue
            if c['group']=='commission':first=first.removeprefix('委托 ')
            if c['group']=='mail':first=first.replace('邮件附件 · 本次已领取','附件已领取')
            if first.startswith(label) and first!=label:first=first[len(label):].lstrip(' ·')
            if c['group'] in ('domain','boss'):
                bullets.append(' · '.join(filter(None,[label,c['cost']])))
                bullets.extend([first,*more])
            else:
                bullets.append(' · '.join(filter(None,[label,first,c['cost']])))
                for line in more:
                    if c['group']=='commission' and not line.startswith('协会奖励'):
                        line='委托奖励 · '+line
                    if c['group']=='pass' and line.startswith('等级 '):line='纪行'+line
                    if c['group']=='mail' and line.startswith('未保存附件'):line='邮件'+line
                    bullets.append(line)
        if bullets:lines.extend(['','**'+section+'**',*['- '+b for b in bullets if b]])
    if footer:lines.extend(['',footer])
    body='\n'.join(lines)
    if len(body)<=1180:return body
    compact=[]
    for line in lines[:-2] if footer else lines:
        if len('\n'.join(compact+[line]))>1080:break
        compact.append(line)
    if compact and compact[-1].startswith('**'):compact.pop()
    return '\n'.join([*compact,'- 其余明细已折叠，请查阅本轮记录。','',footer])[:1200]

def tier_line(m):
    """只根据已核实场次与总消耗还原档位，不推断每场具体掉落。"""
    count,cost=int(m[2]),int(m[3])
    if not rollup.valid_cost(count,cost):return m[0]
    doubles=cost//20-count
    singles=count-doubles
    parts=[f'{n} 场 × {tier} 树脂' for n,tier in ((doubles,40),(singles,20)) if n]
    return m[1]+'  ·  '+' + '.join(parts)

def build(logs,key,rows,summary,error,claims=(),*,end=None,start=None,test=False):
    # 复用已通过复测核验及独占回执的历史段，不扫描其他轮次或共享 ref 目录。
    history=[(rec['incident'],item.get('events',[])) for _,_,rec,item in claims]
    prior,inferred,unknown=rollup.combine(history,key,rows)
    model={}
    form=report.Notice()
    report.summary(rows,'',error=error,previous=prior,inferred=inferred,incomplete=unknown,
                   pending=(logs/'sea-pending.json').exists(),model=model)
    events=prior+rows
    groups=model['groups']
    status='error' if error or model['status']=='error' else 'recovery' if claims else 'ok'
    period,clock=timeline(key,end or dt.datetime.now(),start)
    state=form.config['status'][status]
    title='原神一条龙 · '+period
    if test:title+='测试'
    head=form.title(status,clock)
    head=head.replace('【原神一条龙','【'+title,1) if head.startswith('【原神一条龙') else head
    if test and '测试' not in head:head=head.replace('【原神','【原神测试',1)
    imgs,items=evidence(logs/'proof',[k for k,_ in history]+[key])
    def one(kind,first=False):
        return imgs[kind][:1] if first else imgs[kind][-1:]
    def has(s):return s in events
    primos=90 if has('已确认原石结算 90') and groups['blessing'] else 0
    daily=sum(int(m[1]) for s in events if (m:=re.fullmatch(r'历练奖励 原石 \+(10|20|30|40)',s)))
    if groups['commission']:
        primos+=(daily or items['daily']['原石'])+items['guild']['原石']
    for k in ['mail','level']:
        if groups['pass' if k=='level' else k]:primos+=items[k]['原石']
    left=model['left']
    before=model['before']
    cost=model['cost']
    balance=f'{left}/200' if left is not None else '—'
    spend=('≥' if model['partial'] and cost else '')+str(cost) if not model['partial'] or cost else '待核'
    if left is None and cost==0 and (error or '树脂与材料待核实' in groups['resin']):spend='待核'
    totals=[f'+{primos}' if primos else '—',spend,balance]
    highlights=f'已确认原石 {totals[0]}  ·  消耗树脂 {spend}  ·  剩余 {balance}'
    cards=[]
    def card(group,title,lines,photos=(),cost='',pair=()):
        cards.append(dict(group=group,title=title,lines=[l for l in lines if l],pictures=list(photos),pair=list(pair),cost=cost))
    if claims:
        recovery_lines=summary.splitlines()[1:2]
        if recovery_lines:card('recovery','异常复测',recovery_lines)
    if error or status=='error':card('issue','需要核查',model['footer'][:-1] or ['流程未通过核验'])
    route=['blessing']
    for s in rows:
        if s.startswith('本轮顺序 '):
            route.extend(dict(邮件='mail',尘歌壶='pot',首领材料='boss',自动秘境='domain',每日委托='commission',派遣='dispatch',纪行='pass').get(n) for n in s[5:].split(' → '))
            break
    # 明细顺序跟随用户通知模板，秘境和树脂同卡展示。
    order=list(groups)
    custom_order=order!=json.loads(DEFAULT.read_text())['order']
    if not custom_order:
        order=list(dict.fromkeys([n for n in route if n in groups]+order))
    for group in order:
        lines=list(groups[group])
        if not lines:continue
        photos=[];pair=[]
        charge='0 树脂'
        title_=TITLE[group]
        if group=='resin' and groups['domain']:continue
        if group=='domain':
            burst=any(row.startswith('秘境目标 幽境危战 · ') for row in events)
            if burst and not any(row.startswith('秘境目标 ') and '幽境危战' not in row for row in events):
                title_='幽境危战'
            lines.extend(line for line in groups['resin'] if not re.fullmatch(r'树脂消耗 [0-9]+，剩余 [0-9]+/200',line))
            # 只精简原始默认行。用户自定义的措辞原样保留。
            if not model['partial'] and not inferred:
                lines=[re.sub(r'^(\S+秘境) (\d+) 次，消耗 (\d+) 树脂$',tier_line,line) for line in lines]
                if title_=='幽境危战' and rollup.valid_cost(model['rounds'],model['domain']):
                    doubles=model['domain']//20-model['rounds']
                    singles=model['rounds']-doubles
                    if doubles:
                        lines.append('领奖档位  '+ ' + '.join(f'{n} 场 × {tier} 树脂'
                            for n,tier in ((doubles,40),(singles,20)) if n))
            charge=f'{model["domain"]} 树脂' if not model['partial'] else '结算待核'
            if before is not None and left is not None and not model['partial']:
                delta=left-before+cost
                if 0<=delta<=20:
                    lines.append(f'树脂 {before} → {left}'+(f'，期间自然恢复 {delta} 点' if delta else ''))
                initial='eventbefore' if burst and imgs['eventbefore'] else 'before'
                if imgs[initial] and imgs['after']:
                    pair=one(initial,True)+one('after')
            photos=imgs['domain']
            if model['rounds'] or photos:
                desc=format_items(items['domain'])
                lines.append('已识别掉落  '+desc if desc else '未留存掉落明细' if not photos else '掉落数量未核实，见截图')
                if len([p for p in photos if p.endswith('-domain1.jpg')])<model['rounds'] and photos:
                    lines.append('部分场次缺少截图，掉落只统计已识别部分')
        elif group=='boss':
            charge=f'{model["boss"]} 树脂' if not model['partial'] else '结算待核'
            photos=imgs['boss']
        elif group=='commission':
            photos=imgs['daily']+imgs['guild']+one('progress')
            desc=format_items(items['daily'],['原石'] if daily else [])
            if desc:lines.append(desc)
            if items['guild']:lines.append('协会奖励  '+format_items(items['guild']))
        elif group=='blessing':photos=one('blessing')
        elif group=='mail':
            photos=imgs['mail']
            if has('邮件附件已领取，已核对奖励弹窗') and not photos:lines.append('未保存附件明细和截图')
        elif group=='pot':
            photos=one('pot')+one('love')
            if imgs['wallet'] and imgs['coins']:pair=one('wallet',True)+one('coins')
        elif group=='dispatch':photos=imgs['dispatch']
        elif group=='pass':
            photos=imgs['pass']+imgs['level']
            info=items['passbar']
            if info['等级'] and info['进度']:lines.append(f"等级 {info['等级']}  ·  经验 {info['进度']}/1,000")
            if items['level']:lines.append(format_items(items['level']))
        elif group=='resin':
            charge=''
            if left is not None:photos=one('after') or one('before')
        else:charge=''
        if group=='pot':lines=[s.removeprefix('尘歌壶 · ') for s in lines]
        if group=='blessing':lines=[s.removeprefix('空月祝福 ') for s in lines]
        if group=='dispatch':lines=[s.removeprefix('派遣 ') for s in lines]
        if group=='mail' and items['mail']:lines.append(format_items(items['mail']))
        card(group,title_,lines,photos,charge,pair)
    footer=('已切回原队伍  ·  ' if model['restored'] else '')+(model['footer'][-1] if model['footer'] else '')
    markdown=qq_layout(head,highlights,cards,footer,custom_order)
    # 旧版客户端仍可直接读无 Markdown 符号的摘要。
    plain=markdown.split('\n',3)[-1].replace('**','')
    msg=Message((head+'\n'+plain)[:1200])
    msg.markdown=markdown
    msg.picture=None
    document=dict(title=title,state=state,kind=status,clock=clock,totals=totals,cards=cards,footer=footer)
    try:
        folder=logs/'proof'/key
        folder.mkdir(mode=0o700,parents=True,exist_ok=True)
        (folder/'summary.md').write_text(msg.markdown)
        out=subprocess.run([str(RENDERER)],input=json.dumps(document,ensure_ascii=False).encode(),
                     capture_output=True,timeout=12,check=True).stdout
        if out.startswith(b'\xff\xd8') and out.endswith(b'\xff\xd9') and len(out)<4*1024*1024:
            (folder/'summary.jpg').write_bytes(out)
            msg.picture=out
    except (OSError,subprocess.SubprocessError):
        print('图表未生成，保留文字通知',flush=True)
    return msg
