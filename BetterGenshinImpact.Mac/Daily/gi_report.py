"""用本轮及关联补跑的已确认事件和数值生成可配置摘要。禁止转发 OCR 原文、日志和异常栈。"""
from report_templates import Notice
from gi_rollup import valid_cost
import json
import os
import re
import subprocess
from pathlib import Path

HERE=Path(__file__).resolve().parent
STAGES={'burst':'幽境危战','domaincheck':'秘境余额复核','mail':'邮件','ready':'启动与登录','partyhaven':'神像恢复与切队','pot':'尘歌壶','guildtp':'蒙德传送','resin':'首领材料','domain':'自动秘境',
        'commission':'每日委托','guild':'派遣','guildclaim':'协会领奖及派遣','guildbonus':'协会领奖',
        'pass':'纪行','endcheck':'退出游戏','recover':'恢复场景','restoreparty':'恢复原队'}
DELIVERY={25:'已关闭 QQ 推送',0:'QQ 已受理',20:'QQ 配置不可用或收件人变更',21:'QQ 令牌获取失败',
          22:'QQ 拒绝消息',23:'QQ 回执未确认',24:'QQ 发送程序不可用'}

def summary(rows, label, error=False, resume=False, pending=False, *, previous=(), inferred=0, incomplete=False, model=None):
    # 历史段只影响累计收益。异常、任务阶段、退出和待核实状态始终以当前段为准。
    current=rows
    rows=[*previous,*current]
    # 只匹配行首是本地程序产生的事件，值严格限长。
    def values(pattern):
        return [m.groups() for row in rows if (m:=re.fullmatch(pattern,row))]
    def has(text):
        return text in rows
    notice=Notice()
    if previous or incomplete:
        notice.add('extra_combined')
    if inferred:
        notice.add('extra_inferred',count=inferred)
    if incomplete:
        notice.add('extra_unconfirmed')
    add=notice.add
    stages=[a for a, in values('执行 ([a-z]+)')]
    exited=has('已正常退出原神，进程已消失')
    for line in rows:
        if line.startswith('本轮顺序 ') and all(s in STAGES.values() for s in line[5:].split(' → ')):
            add('route',tasks=line[5:180])
            break
    if has('已确认原石结算 90'):
        add('blessing',amount=90)
    elif has('已识别今日空月祝福，领取现有奖励'):
        add('blessing_pending')
    if has('邮件附件已领取，已核对奖励弹窗'):
        add('mail_claimed')
    elif has('邮件附件此前已全部领取'):
        add('mail_empty')
    elif 'mail' in stages:
        add('mail_pending')
        error=True
    label_pattern=r'([\u4e00-\u9fff·]{1,32})'
    stock=values(r'原粹树脂 (\d{1,3})/200，'+label_pattern+' · '+label_pattern+r' (\d{1,5})/(\d{1,5})')
    payment=r'已验证 原粹树脂 -40 '+label_pattern+r' \+(\d{1,2})，现有 \d{1,5}/\d{1,5}'
    paid=values(payment)
    uncertain=pending or current.count('本次提交 40 原粹树脂，等待核对')>sum(
        bool(re.fullmatch(payment,row)) for row in current)
    domain_result=r'(天赋|圣遗物|培养|材料|指定|幽境危战) ([0-9]+)次 消耗 ([0-9]+)'
    domains=values('已核实秘境 '+domain_result)
    # 推算结果只供合计展示，不能作为复测通过、继续挑战或再次扣费的依据。
    domains.extend(m.groups() for row in previous if (m:=re.fullmatch('推算秘境 '+domain_result,row)))
    accepted=[row for row in domains if row[1:]==('0','0') or valid_cost(int(row[1]),int(row[2]))]
    invalid_cost=len(accepted)!=len(domains)
    domains=accepted
    spent=sum(int(n) for _,_,n in domains)
    balances=values(r'(?:原粹树脂 |秘境树脂余额 )(\d{1,3})/200(?:，[\u4e00-\u9fff· ]{1,68} \d{1,5}/\d{1,5})?')
    targets=values(r'秘境目标 ([\u4e00-\u9fff「」、· ×0-9]{1,80})')
    for who in dict.fromkeys(who for who, in values('已核实角色无需突破 '+label_pattern)):
        add('boss_complete',character=who)
    if has('秘境可用树脂不足20'):add('domain_short')
    for material,(who,owned,goal) in {m:(c,n,g) for _,c,m,n,g in stock}.items():
        gain=sum(int(n) for m,n in paid if m==material)
        if not gain and int(owned)>=int(goal):add('boss_satisfied',character=who,material=material)
        else:add('boss_stock',character=who,material=material,delta=f' +{gain}' if gain else '',owned=owned,goal=goal)
    # 原生结算与余额交叉检查分开记录；未核实的目标不能拿进本前的数字当成当前余额。
    receipt=values(r'秘境原生回执 (\d{1,2})次 消耗 (\d{1,3}) 结算前 (\d{1,3})')
    verified_now=sum(bool(re.fullmatch('已核实秘境 '+domain_result,r)) for r in current)
    in_flight=sum(r.startswith('秘境目标 ') for r in current)>verified_now or len(receipt)>verified_now
    current_domain='domain' in stages and '阶段完成 domain' not in rows
    unresolved=invalid_cost or in_flight or (current_domain and error and not verified_now and not has('秘境可用树脂不足20') and not has('秘境等待突破目标'))
    total=40*len(paid)+spent
    reviews=values(r'秘境余额实机复核通过 (\d{1,3}) 到 (\d{1,3}) 未发起挑战')
    confirmed_cost=total
    if unresolved:
        error=True
        if len(receipt)>verified_now:
            count,cost,before=map(int,receipt[-1])
            if 0<=cost<=before<=200 and valid_cost(count,cost):
                add('domain_receipt',count=count,cost=cost)
            else:add('domain_unknown')
        elif current_domain and has('STOP 传送失败'):
            # 只报告已知的失败步骤。不能从传送失败推断本轮一定没有扣费。
            add('domain_teleport')
        else:add('domain_unknown')
        if total:add('resin_partial',cost=total)
    elif uncertain:
        if total:add('resin_partial',cost=total)
        else:add('resin_unknown')
    elif incomplete:
        if total:add('resin_partial',cost=total)
    elif balances and not reviews:add('resin_total',cost=total,balance=balances[-1][0])
    elif 'resin' in stages and not balances:add('resin_unknown')
    if targets:add('domain_target',target=' → '.join(dict.fromkeys(v for v, in targets))[:175])
    totals={}
    for kind,count,cost in domains:
        pair=totals.setdefault(kind,[0,0])
        pair[0]+=int(count)
        pair[1]+=int(cost)
    for kind,(count,cost) in totals.items():
        if kind=='幽境危战':add('domain_burst',count=count,cost=cost)
        elif count or not spent:add('domain_verified',kind=kind,count=count,cost=cost)
    if '未完成阶段 burst' in current:add('domain_burst_failed')
    timeouts=values('秘境交互超时 (挑战机关|石化古树)')
    if timeouts:
        after=rows[len(rows)-1-rows[::-1].index('秘境交互超时 '+timeouts[-1][0])+1:]
        event='domain_resumed' if '阶段完成 domain' in after and any(s.startswith('秘境交互恢复 ') for s in after) else 'domain_timeout'
        add(event,point=timeouts[-1][0])
    if has('秘境等待突破目标'):add('domain_wait')
    if has('天赋入口或库存未完全核清'):add('domain_no_fallback')
    if reviews:add('extra_review',balance=reviews[-1][1])
    dailies=values(r'委托 ([0-4]/4|未完成或未识别) (今日奖励已领取|待协会核对)')
    if dailies:
        count,status=dailies[-1]
        if status=='今日奖励已领取':
            state='commission_claimed' if 'guildclaim' in stages or 'guildbonus' in stages else 'commission_old'
        else:state='commission_locked' if count in ('0/4','1/4','2/4','3/4') else 'commission_pending'
        extra=values(r'历练奖励 原石 \+(10|20|30|40)')
        add('commission',count=count,status=notice.line(state),extra=notice.line('commission_extra',amount=sum(int(n) for n, in extra)) if extra else '')
    if has('派遣领取与重派已核对 5/5'):
        add('dispatch_claimed')
    elif has('5/5 正在探索，不召回'):
        add('dispatch_busy')
    elif has('已点击全部领取，核验派遣结算'):
        add('dispatch_pending')
    coins=values(r'洞天宝钱 \+(\d{1,4}) 余额 (\d{1,7})')
    pot=[]
    if coins:
        gain=sum(int(n) for n,_ in coins)
        total=coins[-1][1]
        pot.append(notice.line('pot_coins',gain=gain,total=total))
    if has('好感检查已返回赠礼说明'):pot.append(notice.line('pot_love'))
    elif has('好感暂无可领取'):pot.append(notice.line('pot_empty'))
    if any(pot):add('pot',details='，'.join(filter(None,pot)))
    bp=[]
    for key in ['纪行任务','等级奖励']:
        if has(key+' 已领取，按钮消失'):bp.append(notice.line('pass_claimed',item=key))
        elif has(key+' 无一键领取按钮'):bp.append(notice.line('pass_empty',item=key))
    exp=values(r'纪行经验 \+(\d{1,3})')
    if exp:bp.append(notice.line('pass_xp',amount=sum(int(n) for n, in exp)))
    if any(bp):add('pass',details='，'.join(filter(None,bp)))
    if any('检测到复苏界面' in line for line in rows):
        add('extra_recovered' if paid else 'extra_revive')
    kept=has('按配置保留原神，已确认大世界')
    pending_party=has('原队恢复尚未核实，已保留切队记录')
    error=bool(error or pending_party or uncertain or not (exited or kept))
    if error:
        failed=values('未完成阶段 ([a-z]+)')
        failed=[STAGES[k] for k, in failed if k in STAGES]
        relevant=stages[:-1] if '流程异常，检查能否安全退出' in rows and stages[-1:]==['endcheck'] else stages
        stage=next((STAGES[x] for x in reversed(relevant) if x in STAGES),'启动')
        if uncertain: stage='树脂结算'
        elif failed:stage='、'.join(dict.fromkeys(failed))
        if unresolved and not failed:stage=STAGES['domain']
        if pending_party:
            stage='恢复原队' if stage in ('退出游戏','恢复原队') else stage+'、恢复原队'
        add('issue',stage=stage)
    add('exit_ok' if exited else 'exit_keep' if kept else 'exit_pending')
    status=('resume_error' if error else 'resume') if resume else ('error' if error else 'ok')
    if model is not None:
        valid=not (unresolved or uncertain or incomplete)
        remaining=int(reviews[-1][1]) if reviews else int(balances[-1][0]) if balances and valid else None
        model.update(groups=notice.items,footer=notice.footer,status=status,hidden=set(notice.config['hidden']),
                     cost=confirmed_cost,before=int(balances[0][0]) if balances else None,left=remaining,
                     partial=not valid,domain=spent,boss=40*len(paid),rounds=sum(int(n) for _,n,_ in domains),
                     inferred=inferred,restored=any(s in current for s in ('已核实恢复原队','已通过大世界四个头像核实恢复原队')))
    return notice.render(status,label),error

def deliver(text):
    python=Path.home()/'Library/Application Support/BetterGI-Daily/venv/bin/python'
    try:
        args=[str(python),'-I',str(HERE/'qq_send.py')]
        if getattr(text,'markdown',None):
            import base64
            args.append('--report')
            text=json.dumps(dict(caption=str(text),markdown=text.markdown,
                picture=base64.b64encode(text.picture).decode('ascii') if text.picture else None),ensure_ascii=False)
        result=subprocess.run(args,input=text,
                   stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
                   text=True,timeout=75,check=False)
        return result.returncode if result.returncode in DELIVERY else 24
    except subprocess.TimeoutExpired:
        return 23
    except OSError:
        return 24

def publish(text,error,record,sender=deliver):
    # 同一轮只发一份文字和一张可选拼图。中途断电或回执不确定时保留待核实状态。
    def save(status,mode):
        with record.open(mode,encoding='utf-8') as f:
            data=dict(exception=error,delivery=status,summary=str(text))
            if hasattr(text,'markdown'):data.update(markdown=text.markdown,has_image=bool(text.picture))
            json.dump(data,f,ensure_ascii=False,indent=2)
            f.flush()
            os.fsync(f.fileno())
    save('等待回执','x')
    code=sender(text)
    save(DELIVERY[code],'w')
    return code
