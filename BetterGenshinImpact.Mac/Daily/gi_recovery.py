"""只根据真实运行事件确认恢复。诊断文本、构建和离线测试均不能触发 QQ。"""
import datetime as dt
import json
import os
import re
from pathlib import Path
import gi_report as report
import gi_rollup as rollup

CONFIG = Path.home()/'Library/Application Support/BetterGI-Daily'
EXIT = '已正常退出原神，进程已消失'
KEEP = '按配置保留原神，已确认大世界'
KEY = re.compile(r'[0-9]{8}-[0-9]{6}')
NAMES = dict(report.STAGES, push='QQ 推送')
AUX = {'burst':'domain','guildclaim':'guild','guildbonus':'commission','guildtp':'pot'}

def load(path):
    try:
        value=json.loads(path.read_text())
        return value if isinstance(value,dict) else {}
    except (OSError,ValueError):
        return {}

def store(path,value,exclusive=False):
    with path.open('x' if exclusive else 'w',encoding='utf-8') as f:
        json.dump(value,f,ensure_ascii=False,indent=2)
        f.flush()
        os.fsync(f.fileno())

def events(rows,prefix):
    return [s[len(prefix):] for s in rows if s.startswith(prefix) and s[len(prefix):] in report.STAGES]

def failures(rows):
    missed=events(rows,'未完成阶段 ')
    if missed:
        return list(dict.fromkeys(missed))
    for i,row in enumerate(rows):
        if row.startswith('流程异常，检查能否安全退出'):
            rows=rows[:i]
            break
    steps=[s for s in events(rows,'执行 ') if s!='recover']
    return steps[-1:]

def track(folder,key,profile,tasks,rows,label,delivery,error):
    if not profile.get('Id') or not profile.get('Notify') or not KEY.fullmatch(key):
        return
    if any('按要求安全停止' in row for row in rows):
        return
    failed=failures(rows) if error else []
    if '原队恢复尚未核实，已保留切队记录' in rows and 'restoreparty' not in failed:
        failed.append('restoreparty')
    if delivery not in (0,25):
        failed.append('push')
    if not failed:
        return
    relevant={AUX.get(stage,stage) for stage in failed}
    ids={opt['TaskId']:stage for stage,opt in tasks if stage in relevant}
    # 有些阶段完成仅表示因预算或前置条件跳过，不能由此宣布战斗或结算已恢复。
    kind='normal'
    if any(r.startswith('STOP BossStock ') for r in rows):
        kind='stock'
    elif '本次提交 40 原粹树脂，等待核对' in rows and 'resin' in failed:
        kind='payment'
    elif any(r.startswith('首领目标 ') for r in rows) and 'resin' in failed:
        kind='fight'
    elif 'burst' in failed:
        kind='burst'
    elif 'domain' in failed:
        kind='domain'
    folder.mkdir(mode=0o700,parents=True,exist_ok=True)
    path=folder/(key+'.pending.json')
    if not path.exists() and not (folder/(key+'.receipt.json')).exists():
        slot=rollup.window(key,load(CONFIG/'client.json'))
        # 本次可能修复了上一阶段、却又在后续任务中断。记录已实测的关联，
        # 等本次故障也被成功复测后，再一起结清，不提前发送恢复通知。
        covered=[]
        if error and '阶段完成 endcheck' in rows and (EXIT in rows or KEEP in rows):
            for old_path in folder.glob('*.pending.json'):
                old=old_path.name.split('.')[0]
                if not KEY.fullmatch(old) or old>=key or (folder/(old+'.receipt.json')).exists():
                    continue
                item=load(old_path)
                try:
                    if (item.get('window')==slot and not set(failed).intersection(item['stages'])
                            and matches(item,profile,tasks,rows,False)):
                        covered.append(old)
                except (TypeError,KeyError,ValueError):
                    continue
        store(path,dict(profile=profile['Id'],stages=failed,ids=ids,kind=kind,label=label,
                        window=slot,covered=covered,events=rollup.snapshot(rows),
                        exit=bool(profile.get('ExitGame'))),True)

def matches(item,profile,tasks,rows,notify):
    if not item or item.get('profile')!=profile.get('Id') or not item.get('stages'):
        return False
    if item.get('exit') and EXIT not in rows:
        return False
    current={opt['TaskId']:stage for stage,opt in tasks}
    if any(current.get(t)!=stage for t,stage in item['ids'].items()):
        return False
    done=events(rows,'阶段完成 ')
    if notify:done.append('push')
    if not set(item['stages'])<=set(done):
        return False
    if any(done.count(s)<list(item['ids'].values()).count(s) for s in item['stages']):
        return False
    kind=item.get('kind')
    if kind=='stock':
        return any(r.startswith('已核实角色无需突破 ') or
                   re.fullmatch(r'原粹树脂 \d+/200，.+ · .+ \d+/\d+',r) for r in rows)
    if kind in ('payment','fight'):
        return any(r.startswith(('已验证 原粹树脂 -40 ','已从最新库存核实上次中断的首领结算')) for r in rows)
    if kind=='burst':
        return any(rollup.valid_cost(int(m[1]),int(m[2])) for row in rows
                   if (m:=re.fullmatch(r'已核实秘境 幽境危战 (\d{1,2})次 消耗 (\d{1,3})',row)))
    if kind=='domain':
        # 只读复核、跳过、零次或没有实际结算的回执不能代替一次真实复测。
        return any(rollup.valid_cost(int(m[1]),int(m[2])) for row in rows
                   if (m:=re.fullmatch(r'已核实秘境 (?:天赋|圣遗物|培养|材料|指定) (\d{1,2})次 消耗 (\d{1,3})',row)))
    return kind=='normal'

def saved_notify(profile):
    saved=load(CONFIG/'flows.json')
    return any(p.get('Id')==profile.get('Id') and p.get('Notify') is True for p in saved.get('Profiles',[]))

def skipped_launches(folder,key,profile):
    # 客户端预检受阻时没有 supervisor 进程。只在后续正式客户端启动成功时核对。
    marker=load(folder/'enabled.json').get('since')
    if not marker or not os.environ.get('BGI_CLIENT_RUN'):return
    for path in (CONFIG/'runs').glob('????????-????.json'):
        slot=path.stem
        if not re.fullmatch(r'[0-9]{8}-[0-9]{4}',slot):continue
        orig=slot+'00'
        if not marker<=orig<key or (folder/(orig+'.receipt.json')).exists():continue
        run=load(path)
        if run.get('slot')!=slot or run.get('state')!='skipped' or not run.get('ended'):continue
        if run.get('issue') not in ('显示器未唤醒','需要本人解锁','系统仍报告会话锁定，未能确认桌面可用','没有可用的本机登录会话',
                '没有可用的活动显示区域','未找到实体显示器','未找到可容纳游戏窗口的 2 倍缩放显示器',
                'BetterGI 缺少辅助功能或录屏权限','BetterGI 缺少录屏权限','执行器或 Python 运行环境不可用','无法确认会话或其他游戏状态'):
            continue
        try:label=dt.datetime.strptime(slot,'%Y%m%d-%H%M').strftime('%m月%d日 %H:%M')
        except ValueError:continue
        track(folder,orig,profile,[],['未完成阶段 ready'],label,0,True)

def prepare(folder,key,profile,tasks,rows,summary,notify,label=None):
    # 维护复测可静默普通日报。只有原方案仍允许 QQ 才可单独发送恢复回执。
    if not KEY.fullmatch(key) or not folder.is_dir() or not profile.get('Id'):
        return summary,[]
    if not notify and (os.environ.get('BGI_CLIENT_RUN') or not saved_notify(profile)):
        return summary,[]
    if (folder.parent/'sea-pending.json').exists() or (folder.parent/'party-return.json').exists() or not (EXIT in rows or KEEP in rows):
        return summary,[]
    if '阶段完成 endcheck' not in rows or not any(r.startswith('日常流程已结束，') for r in rows) or events(rows,'未完成阶段 '):
        return summary,[]
    if notify and '阶段完成 ready' in rows:skipped_launches(folder,key,profile)
    claims=[]
    # 从最后一个成功复测的中断往前追溯，已占用的回执不能用于继续追溯。
    covered=set()
    slot=rollup.window(key,load(CONFIG/'client.json'))
    for path in sorted(folder.glob('*.pending.json'),reverse=True):
        old=path.name.split('.')[0]
        if not KEY.fullmatch(old) or old>=key:continue
        item=load(path)
        try:
            linked=(old in covered and item.get('window')==slot and item.get('profile')==profile['Id']
                    and (not item.get('exit') or EXIT in rows))
            if not linked and not matches(item,profile,tasks,rows,notify):continue
            # 跨时段的故障只在本机归档，不改变新一轮标题，也不占用新一轮的推送。
            if (item.get('window')!=slot or rollup.window(old,load(CONFIG/'client.json'))!=slot):
                store(folder/(old+'.receipt.json'),dict(incident=old,retest=key,
                      delivery='已归档，跨时段不通知',stages=item['stages']),True)
                path.unlink(missing_ok=True)
                continue
            if not re.fullmatch(r'\d{2}月\d{2}日 \d{2}:\d{2}',item['label']):continue
            receipt=folder/(old+'.receipt.json')
            record=dict(incident=old,retest=key,delivery='等待回执',stages=item['stages'])
            store(receipt,record,True)
        except (OSError,ValueError,TypeError,KeyError):
            continue
        claims.append((path,receipt,record,item))
        links=item.get('covered')
        if item.get('window')==slot and isinstance(links,list):
            covered.update(k for k in links if isinstance(k,str) and KEY.fullmatch(k) and k<old)
    claims.reverse()
    if not claims:return summary,[]
    # 只有已经通过原复测门槛、独占回执的事件才能计入。只读复测不会消费日常奖励。
    try:
        history=[(record['incident'],item['events']) for _,_,record,item in claims
                 if item.get('window')==slot and isinstance(item.get('events'),list)]
        previous,inferred,incomplete=rollup.combine(history,key,rows)
        if previous or incomplete:
            summary,_=report.summary(rows,label or summary.split('】',1)[-1].splitlines()[0],
                                     previous=previous,inferred=inferred,incomplete=incomplete)
    except (TypeError,ValueError,KeyError,IndexError):
        print('历史统计无法核对，保留本次结果',flush=True)
    stages=list(dict.fromkeys(stage for _,_,record,_ in claims for stage in record['stages']))
    labels='、'.join(NAMES[k] for k in stages)
    first=claims[0][3]['label']
    form=report.Notice()
    when=first if len(claims)==1 else form.line('recovery_many',since=first,count=len(claims))
    headline=form.title('recovery',label or summary.split('】',1)[-1].splitlines()[0])
    details=[form.line('recovery',when=when,tasks=labels)]
    if any(item['kind']=='stock' for _,_,_,item in claims):
        details.append(form.line('recovery_stock'))
    if 'domain' in stages and '秘境可用树脂不足20' in rows:
        details.append(form.line('recovery_short'))
    return '\n'.join([headline,*details,*summary.splitlines()[1:]]),claims

def finish(claims,delivery):
    for pending,receipt,record,_ in claims:
        record['delivery']=report.DELIVERY[delivery]
        store(receipt,record)
        pending.unlink(missing_ok=True)

def publish(record,text,error,profile,tasks,rows,label,notify):
    folder=record.parent/'recovery'
    key=record.name.split('.')[0]
    claims=[]
    try:
        if not error:
            text,claims=prepare(folder,key,profile,tasks,rows,text,notify,label)
    except Exception:
        print('恢复记录读取失败，保留常规推送',flush=True)
    if (notify or claims) and os.environ.get('BGI_REPORT_KEY')==key:
        try:
            from gi_digest import build
            text=build(record.parent,key,rows,text,error,claims)
        except Exception as exc:
            print('图文生成失败，保留文字通知 '+type(exc).__name__,flush=True)
    delivery=(report.publish(text,error,record) if notify or claims else
              report.publish(text,error,record,sender=lambda _:25))
    try:
        if claims:
            finish(claims,delivery)
            print('恢复通知 '+report.DELIVERY[delivery],flush=True)
        if error or delivery not in (0,25):
            track(folder,key,profile,tasks,rows,label,delivery,error)
    except Exception:
        print('恢复记录写入失败，请核对本轮回执',flush=True)
    return delivery
