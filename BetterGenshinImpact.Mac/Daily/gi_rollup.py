"""按同一计划时段合并已确认的奖励。只用于通知，不改变任务状态或树脂预算。"""
import datetime as dt
import re

# 历史异常、退出状态、原始 OCR、任务参数以及未知字段均不可进入下一条通知。
REWARD = re.compile(
    r'已确认原石结算 90|邮件附件(?:已领取，已核对奖励弹窗|此前已全部领取)|'
    r'洞天宝钱 \+[0-9]{1,4} 余额 [0-9]{1,7}|好感检查已返回赠礼说明|好感暂无可领取|'
    r'历练奖励 原石 \+(?:10|20|30|40)|委托 [0-4]/4 (?:今日奖励已领取|待协会核对)|'
    r'派遣领取与重派已核对 5/5|5/5 正在探索，不召回|'
    r'(?:纪行任务|等级奖励) (?:已领取，按钮消失|无一键领取按钮)|纪行经验 \+[0-9]{1,3}|'
    r'已验证 原粹树脂 -40 [\u4e00-\u9fff·]{1,32} \+[0-9]{1,2}，现有 [0-9]{1,5}/[0-9]{1,5}')
BALANCE = re.compile(r'(?:原粹树脂 |秘境树脂余额 )([0-9]{1,3})/200(?:，[\u4e00-\u9fff· ]{1,68} [0-9]{1,5}/[0-9]{1,5})?')
TARGET = re.compile(r'秘境目标 [\u4e00-\u9fff「」、· ×0-9]{1,80}')
VERIFIED = re.compile(r'已核实秘境 (天赋|圣遗物|培养|材料|指定|幽境危战) ([0-9]{1,2})次 消耗 ([0-9]{1,3})')
TREE = re.compile(r'秘境交互 石化古树，本段已记账 ([0-9]{1,2}) 次')
TIER = re.compile(r'秘境领奖档位 ([0-9]{1,2})次 (20|40)点')
RECEIPT = re.compile(r'秘境原生回执 ([0-9]{1,2})次 消耗 ([0-9]{1,3}) 结算前 ([0-9]{1,3})')

def valid_cost(count,cost):
    """每场可用 20 或 40 点，不将份数当作战斗次数。"""
    return 1<=count<=10 and 20*count<=cost<=min(40*count,200) and cost%20==0

def time_of(key):
    """运行编号来自同一台机器的本地时钟。"""
    return dt.datetime.strptime(key,'%Y%m%d-%H%M%S')

def window(key,settings):
    """使用游戏日和实际设置的定时时刻切分，防止晚间恢复时加上早间收益。"""
    stamp=time_of(key)
    start=stamp.replace(hour=4,minute=0,second=0)
    if start>stamp:
        start-=dt.timedelta(days=1)
    for name in ('Morning','Evening'):
        value=settings.get(name)
        if isinstance(value,str) and re.fullmatch(r'(?:[01]\d|2[0-3]):[0-5]\d',value):
            hour,minute=map(int,value.split(':'))
            slot=stamp.replace(hour=hour,minute=minute,second=0)
            if slot>stamp:
                slot-=dt.timedelta(days=1)
            start=max(start,slot)
    return start.strftime('%Y%m%d-%H%M')

def snapshot(rows):
    """按执行顺序保留结果和交叉核验所需的最少事件，不存通知正文。"""
    return [row for row in rows if isinstance(row,str) and (
        row in ('执行 domain','执行 burst','执行 resin','本次提交 40 原粹树脂，等待核对')
        or any(rule.fullmatch(row) for rule in (REWARD,BALANCE,TARGET,VERIFIED,TREE,TIER,RECEIPT)))]

def segments(rows):
    """每个目标单独结算。已核实记录优先于同段交互计数和原生回执。"""
    result=[]
    balance=None
    active=None
    for row in rows:
        if row in ('执行 domain','执行 burst','执行 resin','本次提交 40 原粹树脂，等待核对'):
            active=None
            balance=None
        elif match:=BALANCE.fullmatch(row):
            balance=int(match[1])
        elif TARGET.fullmatch(row):
            active=dict(target=row,before=balance)
            result.append(active)
            balance=None
        elif match:=VERIFIED.fullmatch(row):
            if active is None:
                active={}
                result.append(active)
            active['verified']=match
            active=None
        elif active is not None:
            if match:=TREE.fullmatch(row):
                active['tree']=int(match[1])
                # 同时记录到达古树时已有的档位条数，防止将乱序或重复记录当作新一场。
                active.setdefault('prompts',[]).append((active['tree'],len(active.get('tiers',[]))))
            elif match:=TIER.fullmatch(row):
                active.setdefault('tiers',[]).append(tuple(map(int,match.groups())))
            elif match:=RECEIPT.fullmatch(row):
                active['receipt']=tuple(map(int,match.groups()))
    return result

def reconcile(segment,following,seconds):
    """仅对相邻同目标的中断补记，只接受唯一可解释的场次和档位组合，余额须符合自然恢复上界。"""
    before=segment.get('before')
    after=following.get('before')
    verified=following.get('verified')
    if (not 0<seconds<=3600 or not segment.get('target') or segment['target']!=following.get('target')
            or before is None or after is None or not 0<=after<before<=200 or not verified
            or not valid_cost(int(verified[2]),int(verified[3]))):
        return None
    tiers=segment.get('tiers',[])
    if any(i!=expected for expected,(i,_) in enumerate(tiers,1)):return None
    if 'receipt' in segment:
        count,cost,stock=segment['receipt']
        if stock!=before or not valid_cost(count,cost):
            return None
        choices=[(count,cost)]
        if tiers and (len(tiers)!=count or sum(t for _,t in tiers)!=cost):return None
    elif tiers:
        # 点击不等于扣费。只有相邻同目标的差额也吻合才计入推算。
        count,cost=len(tiers),sum(t for _,t in tiers)
        if not valid_cost(count,cost):return None
        choices=[(count,cost)]
        # 参考 ResinPlanRun.UpdateStock。最后一次付款可能早于档位日志落盘。
        # 仅普通秘境逐场到树、档位交替完整且又到下一棵树时，允许多核对一笔。
        # 下方仍要求同目标复测的实读差额唯一吻合，推算只用于通知。
        if (int(verified[3])<=after and verified[1]!='幽境危战'
                and not segment['target'].startswith('秘境目标 幽境危战')
                and segment.get('prompts')==[(i,i) for i in range(count+1)]):
            choices.extend((count+1,cost+extra) for extra in (20,40)
                           if valid_cost(count+1,cost+extra))
    elif 'tree' in segment:
        # 最后一次走到树下可能尚未付款，不能直接将交互次数当作领取次数。
        choices=[(n,cost) for n in (segment['tree'],segment['tree']+1)
                 for cost in range(20*n,40*n+1,20) if valid_cost(n,cost)]
    else:
        return None
    valid=[(n,cost) for n,cost in choices if cost<=before and 0<=after-before+cost<=(seconds+479)//480]
    return (verified[1],*valid[0]) if len(valid)==1 else None

def combine(history,key,rows):
    """按运行编号去重。仅返回可计入本轮的历史事件和需注明的推算数量。"""
    batches=sorted({k:snapshot(v) for k,v in history if k<key}.items())
    batches.append((key,snapshot(rows)))
    prefix=[]
    inferred=0
    unknown=False
    for (old,events),(new,later) in zip(batches,batches[1:]):
        prefix.extend(row for row in events if REWARD.fullmatch(row) or BALANCE.fullmatch(row))
        prior=segments(events)
        following=segments(later)
        for part in prior:
            if match:=part.get('verified'):
                if valid_cost(int(match[2]),int(match[3])):
                    if 'target' in part:
                        prefix.append(part['target'])
                    prefix.append(match[0])
                elif int(match[2]) or int(match[3]):
                    unknown=True
            elif 'tree' in part or 'receipt' in part or 'tiers' in part:
                seconds=int((time_of(new)-time_of(old)).total_seconds())
                result=None
                if (part is prior[-1] and following and '执行 resin' not in later
                        and '本次提交 40 原粹树脂，等待核对' not in later):
                    result=reconcile(part,following[0],seconds)
                if result:
                    kind,count,cost=result
                    inferred+=count
                    prefix.extend([part['target'],f'推算秘境 {kind} {count}次 消耗 {cost}'])
                else:
                    unknown=True
    return prefix,inferred,unknown
