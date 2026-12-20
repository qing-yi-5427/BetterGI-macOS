"""组织各独立游戏阶段，任一阶段失败后仅在游戏主界面重试。"""
import fcntl
import json
import gi_report
import gi_recovery
import flow_plan
import os
import pathlib
import re
import queue
import threading
import subprocess
import sys
import time

os.umask(0o077)
tools=pathlib.Path(__file__).resolve().parent
here=pathlib.Path(os.environ.get('BGI_STATE',pathlib.Path.home()/'Library/Application Support/BetterGI-Daily/worker'))
(here/'logs').mkdir(parents=True,exist_ok=True)
os.chdir(here)
lock=open(here/'daily.lock','w')
try:
    fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
except BlockingIOError:
    sys.exit('原神一条龙正在执行')
stamp=time.strftime('%Y%m%d-%H%M%S')
log=open(here/'logs'/f'{stamp}.log','a',buffering=1)
rows=[]
def say(text):
    rows.append(text)
    print(text,flush=True)
    print(time.strftime('%H:%M:%S'),text,file=log)
def check_stop():
    ident=os.environ.get('BGI_CLIENT_RUN','')
    if re.fullmatch(r'[0-9]{8}-[0-9]{4}(?:[0-9]{2}-manual)?',ident):
        if (pathlib.Path.home()/'Library/Application Support/BetterGI-Daily/runs'/(ident+'.stop')).is_file():
            sys.exit('按要求安全停止，保留游戏现场')

def stage(name,limit=95,options=None):
    check_stop()
    if name in ("guild","guildhere","hereclaim","guildclaim","guildbonus"):limit=330
    if name in ('resin','domain'):limit=2200
    say('执行 '+name)
    proc=subprocess.Popen([tools/'run.sh','daily',name],env=flow_plan.worker_env(options) if options else None,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
    try:
        # macOS 偶发 ONNX 退出等待。仅在子任务报告完成并释放按键后缩短等待。
        lines=queue.Queue()
        def pump():
            for row in proc.stdout:
                lines.put(row.strip())
            lines.put(None)
        threading.Thread(target=pump,daemon=True).start()
        output=''
        done=False
        deadline=time.monotonic()+limit
        while time.monotonic()<deadline:
            try: row=lines.get(timeout=0.5)
            except queue.Empty: continue
            if row is None:break
            output+=row+'\n'
            if not row.startswith(('screen=','owner=')):
                say(re.sub(r'\d{8,}','[已隐藏]',row))
            if row=='阶段完成 '+name:
                done=True
                deadline=min(deadline,time.monotonic()+8)
            if row.startswith('STOP '):
                deadline=min(deadline,time.monotonic()+8)
        if proc.poll() is None:
            try: proc.wait(2)
            except subprocess.TimeoutExpired:
                proc.terminate()
                try: proc.wait(4)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait()
                if not done:say('超时，已停止本步骤')
        if 'window changed' in output:
            sys.exit('游戏失焦或窗口变化，安全停止')
        return (0 if done else proc.returncode or 1),output
    finally:
        if proc.poll() is None: proc.terminate()

def ready():
    check_stop()
    if subprocess.run(['/usr/bin/pgrep','-x','Yuanshen'],stdout=subprocess.DEVNULL).returncode:
        subprocess.run(['/usr/bin/open','-b','com.miHoYo.Yuanshen'],check=True)
        time.sleep(8)
    for _ in range(10):
        code,details=stage('ready',130)
        if not code: return
        # PlayCover 冷启动时会短暂暴露未完成布局的窗口，只重试无输入的尺寸检查。
        if code==3 or '游戏窗口分辨率不得小于' in details:
            say('等待 PlayCover 窗口尺寸稳定')
        elif code!=2:break
        time.sleep(3)
    sys.exit('未进入当前游戏，请检查前台窗口、登录状态和权限')


def finish(exit_game=True):
    if stage('endcheck',35)[0]:sys.exit('退出前场景未核实，保留现场')
    if not exit_game:
        say('按配置保留原神，已确认大世界')
        return
    script="""ObjC.import('AppKit')
    var apps=$.NSRunningApplication.runningApplicationsWithBundleIdentifier('com.miHoYo.Yuanshen')
    if(Number(apps.count)!==1) throw Error('窗口数量异常')
    var app=apps.objectAtIndex(0)
    if(!app.active || $.NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier!==app.processIdentifier)throw Error('原神不在前台')
    if(!app.terminate)throw Error('未能请求正常退出')
    """
    subprocess.run(['/usr/bin/osascript','-l','JavaScript','-e',script],check=True,timeout=8)
    for _ in range(40):
        if subprocess.run(['/usr/bin/pgrep','-x','Yuanshen'],stdout=subprocess.DEVNULL).returncode==1:
            say('已正常退出原神，进程已消失')
            return
        time.sleep(0.5)
    sys.exit('原神仍在运行，无法确认退出')


def daily(tasks,exit_game=True):
    ready()
    missed=[]
    combined=False
    def perform(action,options):
        code,detail=stage(action,options=options)
        if code and action=='domain':
            sys.exit('秘境执行未核实，保留现场，不重复提交')
        if code and action=='resin' and '首领材料已够' not in detail and ('首领目标 ' in detail or '本次提交' in detail):
            sys.exit('请核实首领与消耗记录再继续，保留现场')
        if code and '已点击全部领取' in detail:sys.exit('重派需要核对，保留结算界面')
        if code:
            if stage('recover',40)[0]:sys.exit('界面未能安全恢复，停止于 '+action)
            if action in ('guildtp','pot','pass','commission'):
                say('已返回大世界，重试一次')
                code,detail=stage(action,options=options)
            if code:
                missed.append(action)
                if stage('recover',40)[0]:sys.exit('本轮未完成 '+action)
        return code,detail

    for i,(action,options) in enumerate(tasks):
        if combined:
            combined=False
            continue
        if action=='domain' and 'resin' in missed:
            missed.append('domain')
            continue
        code,detail=perform(action,options)
        if action=='resin' and not code and '首领未完成，已恢复并核实本次未扣费' in detail.splitlines():
            missed.append(action)
        if action=='pot' and perform('guildtp',options)[0]:
            sys.exit('未能离开尘歌壶')
        if action!='commission' or code:continue
        if '今日奖励已领取' not in detail and '待协会领取' not in detail and not re.search(r'^委托 [0-3]/4 ',detail,re.M):
            missed.append('commission')
        if '待协会领取' in detail and options['DailyBonus']:
            # 仅相邻且已启用的派遣可以与领奖共用一次对话。
            combined=i+1<len(tasks) and tasks[i+1][0]=='guild'
            step='guildclaim' if combined else 'guildbonus'
            success,_=perform(step,tasks[i+1][1] if combined else options)
            if not success:
                check,result=perform('commission',options)
                if check or '今日奖励已领取' not in result:missed.append(step)
    finish(exit_game)
    for name in missed:say('未完成阶段 '+name)
    if missed:sys.exit('存在未完成项目 '+str(missed))
    say('日常流程已结束，详见 '+log.name)

def close_after_error():
    # 仍保留错误结果。仅使用只读的退出检查，绝不重试消费或领奖。
    if ('执行 endcheck' in rows or '已正常退出原神，进程已消失' in rows
            or (here/'logs/sea-pending.json').exists()
            or any('按要求安全停止' in line or '游戏失焦或窗口变化' in line for line in rows)):
        return
    try:
        say('流程异常，检查能否安全退出')
        finish(True)
    except (SystemExit,Exception):
        say('未通过安全退出核验，保留现场')

def run_and_report(args):
    if args==['--finish']:
        finish()
        return 0
    modes={():{},('--resin',):{'resume':True},('--from-resin',):{'start':'resin'},
           ('--from-commission',):{'start':'commission'}}
    if tuple(args) not in modes:
        sys.exit('未知模式')
    code=0
    notify=False
    should_close=False
    profile={}
    tasks=[]
    try:
        profile=flow_plan.current()
        os.environ['BGI_FLOW']=json.dumps(profile,ensure_ascii=False,separators=(',',':'))
        tasks=flow_plan.compile_flow(profile,**modes[tuple(args)])
        notify=profile['Notify']
        say('本轮顺序 '+' → '.join(gi_report.STAGES[name] for name,_ in tasks))
        should_close=profile['ExitGame']
        daily(tasks,should_close)
    except SystemExit as exc:
        code=1
        say('运行中止 '+str(exc))
    except (Exception,KeyboardInterrupt) as exc:
        code=1
        say('程序异常 '+type(exc).__name__)
    if code and should_close:close_after_error()
    try:
        label=time.strftime('%m月%d日 %H:%M')
        text,error=gi_report.summary(rows,label,error=bool(code),resume=bool(args),
            pending=(here/'logs/sea-pending.json').exists())
        record=pathlib.Path(log.name).with_suffix('.result.json')
        delivery=gi_recovery.publish(record,text,error,profile,tasks,rows,label,notify)
        say('结果推送 '+gi_report.DELIVERY[delivery])
        say('本轮结果文件 '+pathlib.Path(log.name).with_suffix('.result.json').name)
        # 仅推送失败单列，调度方不可因此重跑游戏。
        if error:return 1
        return 0 if delivery in (0,25) else 5
    except Exception as exc:
        say('结果推送失败 '+type(exc).__name__)
        return code or 5

if __name__=='__main__':
    sys.exit(run_and_report(sys.argv[1:]))
