"""仅用本次运行的已知事件和数值生成固定格式摘要。禁止转发 OCR 原文、日志和异常栈。"""
import json
import os
import re
import subprocess
from pathlib import Path

HERE=Path(__file__).resolve().parent
STAGES={'mail':'邮件','ready':'启动与登录','pot':'尘歌壶','guildtp':'蒙德传送','resin':'首领材料','domain':'自动秘境',
        'commission':'每日委托','guild':'派遣','guildclaim':'协会领奖及派遣','guildbonus':'协会领奖',
        'pass':'纪行','endcheck':'退出游戏','restoreparty':'恢复原队','recover':'恢复场景'}
DELIVERY={25:'已关闭 QQ 推送',0:'QQ 已受理',20:'QQ 配置不可用或收件人变更',21:'QQ 令牌获取失败',
          22:'QQ 拒绝消息',23:'QQ 回执未确认',24:'QQ 发送程序不可用'}

def summary(rows, label, error=False, resume=False, pending=False):
    # 只匹配行首是本地程序产生的事件，值严格限长。
    def values(pattern):
        return [m.groups() for row in rows if (m:=re.fullmatch(pattern,row))]
    def has(text):
        return text in rows
    parts=[]
    stages=[a for a, in values('执行 ([a-z]+)')]
    exited=has('已正常退出原神，进程已消失')
    for line in rows:
        if line.startswith('本轮顺序 ') and all(s in STAGES.values() for s in line[5:].split(' → ')):
            parts.append(line[:180])
            break
    if has('已确认原石结算 90'):
        parts.append('空月祝福 +90 原石')
    elif has('已识别今日空月祝福，领取现有奖励'):
        parts.append('空月祝福到账待核实')
    if has('邮件附件已领取，已核对奖励弹窗'):
        parts.append('邮件附件 · 本次已领取')
    elif has('邮件附件此前已全部领取'):
        parts.append('邮件附件 · 此前已领完')
    elif 'mail' in stages:
        parts.append('邮件附件 · 结果待核实')
        error=True
    label_pattern=r'([\u4e00-\u9fff·]{1,32})'
    stock=values(r'原粹树脂 (\d{1,3})/200，'+label_pattern+' · '+label_pattern+r' (\d{1,5})/(\d{1,5})')
    paid=values(r'已验证 原粹树脂 -40 '+label_pattern+r' \+(\d{1,2})，现有 \d{1,5}/\d{1,5}')
    uncertain=pending or rows.count('本次提交 40 原粹树脂，等待核对')>len(paid)
    domains=values(r'已核实秘境 (天赋|圣遗物|培养|材料|指定) ([0-9]+)次 消耗 ([0-9]+)')
    spent=sum(int(n) for _,_,n in domains)
    balances=values(r'(?:原粹树脂 |秘境树脂余额 )(\d{1,3})/200(?:，[\u4e00-\u9fff· ]{1,68} \d{1,5}/\d{1,5})?')
    targets=values(r'秘境目标 ([\u4e00-\u9fff「」、· ×0-9]{1,80})')
    for who in dict.fromkeys(who for who, in values('已核实角色无需突破 '+label_pattern)):
        parts.append(who+' · 已无需突破，跳过首领')
    if has('秘境可用树脂不足20'):parts.append('秘境可用树脂不足 20，已跳过')
    if stock:
        balance=balances[-1][0] if balances else stock[-1][0]
        for material,(who,owned,goal) in {m:(c,n,g) for _,c,m,n,g in stock}.items():
            gain=sum(int(n) for m,n in paid if m==material)
            delta=f' +{gain}' if gain else ''
            parts.append(f'{who} · {material}{delta}，{owned}/{goal}')
        if uncertain:
            parts.append(f'已核实消耗 {40*len(paid)+spent} 树脂，另有结算待查')
        else:
            parts.append(f'树脂消耗 {40*len(paid)+spent}，剩余 {balance}/200')
    elif balances and not pending:
        parts.append(f'树脂消耗 {spent}，剩余 {balances[-1][0]}/200')
    elif 'resin' in stages or pending:
        parts.append('树脂与材料待核实')
    if targets:parts.append('秘境目标 '+' → '.join(v for v, in targets)[:175])
    for kind,count,cost in domains:parts.append(f'{kind}秘境 {count} 次，消耗 {cost} 树脂')
    if has('秘境等待突破目标'):parts.append('秘境等待前置材料达标')
    if has('天赋入口或库存未完全核清'):parts.append('天赋库存未全核清，未切换备选')
    if 'domain' in stages and error and not domains:parts.append('秘境结算待核实')
    dailies=values(r'委托 ([0-4]/4|未完成或未识别) (今日奖励已领取|待协会核对)')
    if dailies:
        count,status=dailies[-1]
        if status=='今日奖励已领取':
            status='协会奖励已领' if 'guildclaim' in stages or 'guildbonus' in stages else '协会奖励此前已领'
        elif count in ('0/4','1/4','2/4','3/4'):
            status='协会奖励未解锁'
        extra=values(r'历练奖励 原石 \+(10|20|30|40)')
        parts.append('委托 '+count+('，历练 +'+extra[-1][0]+' 原石' if extra else '')+'，'+status)
    if has('派遣领取与重派已核对 5/5'):
        parts.append('派遣已收取并原队重派，5/5')
    elif has('5/5 正在探索，不召回'):
        parts.append('派遣 5/5 进行中')
    elif has('已点击全部领取，核验派遣结算'):
        parts.append('派遣结算及重派待核实')
    coins=values(r'洞天宝钱 \+(\d{1,4}) 余额 (\d{1,7})')
    pot=[]
    if coins:
        gain,total=coins[-1]
        pot.append(f'宝钱 +{gain}，余额 {total}')
    if has('好感检查已返回赠礼说明'): pot.append('好感已收')
    elif has('好感暂无可领取'): pot.append('好感暂无可领')
    if pot:parts.append('尘歌壶 · '+'，'.join(pot))
    bp=[]
    for key in ['纪行任务','等级奖励']:
        if has(key+' 已领取，按钮消失'): bp.append(key+'已领')
        elif has(key+' 无一键领取按钮'): bp.append(key+'暂无可领')
    exp=values(r'纪行经验 \+(\d{1,3})')
    if bp:parts.append('，'.join(bp)+(f'，经验 +{exp[-1][0]}' if exp else ''))
    if any('检测到复苏界面' in line for line in rows):
        parts.append('战斗曾触发复苏'+('，已恢复并结算' if paid else ''))
    kept=has('按配置保留原神，已确认大世界')
    error=bool(error or uncertain or not (exited or kept))
    if error:
        failed=values('未完成阶段 ([a-z]+)')
        failed=[STAGES[k] for k, in failed if k in STAGES]
        relevant=stages[:-1] if '流程异常，检查能否安全退出' in rows and stages[-1:]==['endcheck'] else stages
        stage=next((STAGES[x] for x in reversed(relevant) if x in STAGES),'启动')
        if uncertain: stage='树脂结算'
        elif failed:stage='、'.join(dict.fromkeys(failed))
        parts.append('待核查 · '+stage)
    parts.append('游戏已退出' if exited else '已按配置保留游戏' if kept else '未确认游戏退出')
    title=('续跑' if resume else '')+('异常' if error else '本轮结束')
    return '【原神一条龙 · '+title+'】'+label+'\n'+'\n'.join(parts),error

def deliver(text):
    python=Path.home()/'Library/Application Support/BetterGI-Daily/venv/bin/python'
    try:
        result=subprocess.run([str(python),'-I',str(HERE/'qq_send.py')],input=text,
                   stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
                   text=True,timeout=42,check=False)
        return result.returncode if result.returncode in DELIVERY else 24
    except subprocess.TimeoutExpired:
        return 23
    except OSError:
        return 24

def publish(text,error,record,sender=deliver):
    # 同一轮只投递一次。中途断电或回执不确定时保留待核实状态。
    def save(status,mode):
        with record.open(mode,encoding='utf-8') as f:
            json.dump(dict(exception=error,delivery=status,summary=text),f,ensure_ascii=False,indent=2)
            f.flush()
            os.fsync(f.fileno())
    save('等待回执','x')
    code=sender(text)
    save(DELIVERY[code],'w')
    return code
