"""验证客户端的任务 ID、参数和顺序。仅允许已实现的本地任务。"""
import json
import os
from pathlib import Path

ACTIONS={'领取邮件':'mail','领取尘歌壶奖励':'pot','自动首领讨伐':'resin','自动秘境':'domain','领取每日奖励':'commission','探索派遣':'guild','领取纪行奖励':'pass'}
FLAGS=('Coins','Friendship','DailyBonus','WaitForExpedition','PassPoints','PassRewards')

def current():
    if 'BGI_FLOW' in os.environ:
        return json.loads(os.environ['BGI_FLOW'])
    if os.environ.get('BGI_CLIENT_RUN'):
        raise ValueError('缺少客户端运行快照')
    saved=json.loads((Path.home()/'Library/Application Support/BetterGI-Daily/flows.json').read_text())
    profile,=[p for p in saved['Profiles'] if p['Id']==saved['Selected']]
    profile['NextTaskId']=''  # 维护入口不消费客户端的一次性起点
    return profile

def compile_flow(profile,start=None,resume=False):
    order=profile['TaskOrder']
    enabled=profile['TaskEnabledList']
    defs=profile['TaskDefinitions']
    settings=profile['Options']
    first=profile['NextTaskId']
    if (not isinstance(order,list) or not 1<=len(order)<=32 or len(set(order))!=len(order)
        or any(set(d)!=set(order) for d in (defs,settings,enabled))
        or any(type(profile[k]) is not bool for k in ('Notify','ExitGame'))):
        raise ValueError('任务列表无效')
    if first and not enabled[first]:raise ValueError('起点未启用')
    tasks=[]
    for uid in order:
        op=settings[uid]
        stage=ACTIONS[defs[uid]]
        if type(enabled[uid]) is not bool or any(type(op[k]) is not bool for k in FLAGS):
            raise ValueError('开关无效')
        if not (op['Coins'] or op['Friendship']) or not (op['PassPoints'] or op['PassRewards']):
            raise ValueError('子项为空')
        for k,limit in [('AutoBossRunCount',5),('MinResinToKeep',200)]:
            if type(op[k]) is not int or not 0<=op[k]<=limit:raise ValueError('参数越界')
        if first and first!=uid:continue
        first=''
        if enabled[uid]:tasks.append((stage,dict(op,TaskId=uid)))
    if first or not tasks:raise ValueError('没有可执行任务')
    if start or resume:
        selected='resin' if resume else start
        tasks=tasks[[x[0] for x in tasks].index(selected):]
        if resume:tasks=tasks[:1]
    return tasks

def worker_env(options):
    env=os.environ.copy()
    env['BGI_TASK_ID']=options['TaskId']
    for name in (*FLAGS,'AutoBossRunCount','MinResinToKeep'):
        env['BGI_'+name]=str(int(options[name]))
    return env


def priority_task(tasks):
    """按已选起点和启用状态查找首个活动配置。只读复核、仅首领补跑不会擅自增加任务。"""
    for action,options in tasks:
        if action!='domain':continue
        plan=options.get('DomainPlan') or {}
        if plan.get('PrioritizeStygianBurst') is True:
            return options
    return None

def burst_outcome(code,detail):
    """活动只跑一次。缺回执或出现互相矛盾的信号时禁止消费其他树脂。"""
    rows=detail.splitlines()
    pause='本轮暂停培养' in rows
    resume='非紊乱爆发期，按原计划执行' in rows
    if code or '阶段完成 burst' not in rows or pause==resume:
        raise RuntimeError('幽境危战状态或结算未核实')
    return pause
