"""由 BetterGI 客户端按需启动一轮，完成后退出。没有守护进程或独立时间表。"""
import datetime as dt
import fcntl
import json
import os
from pathlib import Path
import signal
import subprocess as sp
import sys
import time

os.umask(0o077)
HOME=Path.home()
TOOLS=Path(__file__).resolve().parent
ROOT=HOME/'Library/Application Support/BetterGI-Daily'
RUNS=ROOT/'runs'
DAILY=TOOLS
PYTHON=ROOT/'venv/bin/python'
# 仅在用户指定本地诊断程序时启用，不自动发现或授权其他应用。
CODEX=os.environ.get('BGI_DIAGNOSTIC_CLI','')
ZONE=dt.timezone(dt.timedelta(hours=8))
MANUAL=False
ATTACHED=False
GRACE=dt.timedelta(minutes=10)
ENV=dict(os.environ,PYTHONDONTWRITEBYTECODE='1',PATH='/usr/local/share/dotnet:/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin',LANG='en_US.UTF-8',PYTHONNOUSERSITE='1')
for k in ('PYTHONPATH','PYTHONHOME','VIRTUAL_ENV','DYLD_LIBRARY_PATH'):
    ENV.pop(k,None)

def now():return dt.datetime.now(ZONE)

def key(start):return start.strftime('%Y%m%d-%H%M%S-manual' if MANUAL else '%Y%m%d-%H%M')

def save(path,contents):
    tmp=path.with_suffix('.tmp.'+str(os.getpid()))
    tmp.write_text(json.dumps(contents,ensure_ascii=False,indent=2)+'\n')
    tmp.replace(path)

def load(path):
    try:return json.loads(path.read_text())
    except (ValueError,OSError):return {}

def log(message):
    with (ROOT/'calendar.log').open('a') as f:print(now().isoformat(timespec='seconds'),message,file=f)

def claim(path):
    try:path.touch(exist_ok=False);return True
    except FileExistsError:return False

def capture(args,sec=12):
    return sp.check_output(args,timeout=sec,env=ENV,stderr=sp.DEVNULL,text=True)

def busy(path):
    if not path.exists():return False
    with path.open('rb') as f:
        try:fcntl.flock(f,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except BlockingIOError:return True
        return False

def session():
    return json.loads(capture([PYTHON,'-I',TOOLS/'check_session.py']))

def reason(state):
    if state['asleep']:return '显示器未唤醒'
    if not state['unlocked']:return '需要本人解锁'
    if not state.get('compatible'):return '没有可用的活动显示区域'
    if not state['screen']:return 'BetterGI 缺少录屏权限'
    if state['gi']:return '已有原神窗口，未接管'
    return None

def check():
    if ATTACHED:return '客户端正在运行其他任务'
    if not (DAILY/'supervisor.py').is_file() or not PYTHON.is_file():return '执行器或 Python 运行环境不可用'
    if busy(ROOT/'worker/daily.lock'):return '已有原神日常正在执行'
    why=reason(session())
    if why:return why
    return None

def await_ready(slot):
    wake=False
    last='错过启动时段'
    while slot<=now()<slot+GRACE:
        if (RUNS/(key(slot)+'.stop')).exists():return '已按要求停止'
        try:why=check()
        except Exception:why='无法确认会话或其他游戏状态'
        if why is None:
            return None if slot<=now()<slot+GRACE else '错过启动时段'
        if why!=last:log(key(slot)+' '+why)
        last=why
        if why=='显示器未唤醒' and not wake:
            wake=True
            sp.run(['/usr/bin/caffeinate','-du','-t','4'],timeout=10)
            time.sleep(3)
            continue
        if why in ('需要本人解锁','BetterGI 缺少录屏权限'):
            break
        if MANUAL or ATTACHED:break
        time.sleep(8)
    return last

def setting(key):
    if 'BGI_FLOW' not in ENV:return True
    return json.loads(ENV['BGI_FLOW'])[key]

def inspect_result(returncode,record,closed):
    if not setting('Notify'):
        if not record or record.get('delivery')!='已关闭 QQ 推送':return '未取得本轮结果'
    elif record.get('delivery')!='QQ 已受理':
        if record:return 'QQ 推送回执异常' if not record.get('exception') else '任务与 QQ 推送均异常'
        return '未取得本轮结果'
    if setting('ExitGame') and not closed:return '原神未确认退出'
    if returncode or record.get('exception') is not False:return '一条龙执行异常'
    return None

def run_game(slot):
    ident=key(slot)
    # 本轮仅关注该进程打印的结果文件名，不从历史记录猜测成功状态。
    work=ROOT/'worker'
    work.mkdir(exist_ok=True)
    output=RUNS/(ident+'.log')
    with output.open('x') as f:
        rc=sp.run(['/usr/bin/caffeinate','-di',PYTHON,'-B','-u',DAILY/'supervisor.py'],
                  cwd=work,env=dict(ENV,BGI_CLIENT_RUN=ident,BGI_STATE=str(work)),
                  stdin=sp.DEVNULL,stdout=f,stderr=sp.STDOUT).returncode
    import re
    names=re.findall(r'^本轮结果文件 ([0-9]{8}-[0-9]{6}\.result\.json)$',output.read_text(errors='replace'),re.M)
    result=load(work/'logs'/names[0]) if len(names)==1 else {}
    closed=sp.run(['/usr/bin/pgrep','-x','Yuanshen'],stdout=sp.DEVNULL).returncode==1
    if closed:
        try:closed=not session()['gi']
        except Exception:closed=False
    return dict(code=rc,result=names[0] if len(names)==1 else None,
                receipt=result.get('delivery'),closed=closed,issue=inspect_result(rc,result,closed))

def notice(msg):
    # 仅用于一条龙未能生成结果的情况。任何已尝试的 QQ 投递不重发。
    try:
        rc=sp.run([PYTHON,'-I',DAILY/'qq_send.py'],input='【原神定时异常】'+msg,
                  text=True,env=ENV,stdout=sp.DEVNULL,stderr=sp.DEVNULL,timeout=45).returncode
        if rc==0:return
    except Exception:pass
    try:
        sp.run(['/usr/bin/osascript','-e','on run argv','-e','display notification (item 1 of argv) with title "原神定时异常"','-e','end run',msg],
               timeout=10,stderr=sp.DEVNULL)
    except Exception:pass

def investigate(ident,issue):
    # 只有确实异常时才创建一次有范围限制的本地 Codex 诊断任务。
    if not CODEX or not Path(CODEX).is_absolute():return
    if not claim(RUNS/(ident+'.called')):return
    answer=RUNS/(ident+'.diagnosis.txt')
    spec=(TOOLS/'exception.txt').read_text()
    prompt=spec+'\n本轮编号 '+ident+'。异常类别为'+issue+'。'
    # 不提供用户目录、截图、原始日志或配置，只传递运行号和固定的异常类别。
    diagnostic=RUNS/(ident+'.diagnostic')
    diagnostic.mkdir(mode=0o700,exist_ok=True)
    cmd=[CODEX,'exec','--skip-git-repo-check','--sandbox','read-only',
         '-C',str(diagnostic),'--output-last-message',str(answer),'-']
    try:
        proc=sp.Popen(cmd,env=ENV,cwd=diagnostic,stdin=sp.PIPE,stdout=sp.DEVNULL,stderr=sp.DEVNULL,
                      text=True,start_new_session=True)
        try:proc.communicate(prompt,timeout=900)
        except sp.TimeoutExpired:
            os.killpg(proc.pid,signal.SIGTERM)
            proc.wait(timeout=10)
        ok=proc.returncode==0 and answer.is_file() and answer.stat().st_size>0
    except Exception:ok=False
    log(ident+(' 异常诊断已写入本机' if ok else '异常诊断未能完成'))
    if not ok:local_alert('异常诊断未完成，请检查 Codex 登录和本机记录')
    else:local_alert(issue+'，诊断结果已保存到本机 '+ident+'.diagnosis.txt')

def local_alert(text):
    try:sp.run(['/usr/bin/osascript','-e','on run argv','-e','display notification (item 1 of argv) with title "原神一条龙"','-e','end run',text],timeout=8,stderr=sp.DEVNULL)
    except Exception:pass

def execute(slot):
    ident=key(slot)
    journal=RUNS/(ident+'.json')
    if not claim(journal):return
    result={'slot':ident,'started':now().isoformat(),'state':'checking'}
    save(journal,result)
    try:
        blocked=await_ready(slot)
        if blocked:
            result.update(issue=blocked,state='skipped')
        else:
            result.update(state='running')
            save(journal,result)
            result.update(run_game(slot))
            result.update(state='ended')
    except Exception as exc:result.update(issue='本机调度异常',state='failed',error=type(exc).__name__)
    result['ended']=now().isoformat()
    save(journal,result)
    issue=result.get('issue')
    log(ident+' '+(issue or '正常结束，'+str(result.get('receipt'))))
    if issue and (RUNS/(ident+'.stop')).exists():
        log(ident+' 已按要求停止')
    elif issue and MANUAL and result['state']=='skipped':
        log(ident+' 手动启动未通过检查')
    elif issue:
        if result['state']=='skipped' and setting('Notify'):notice(issue)
        elif not result.get('result'):local_alert(issue)
        investigate(ident,issue)


def probe():
    # 从与正式运行相同的应用上下文检查权限和配置，只读，不发送消息。
    try:
        state=session()
        ready=all(path.is_file() for path in (DAILY/'supervisor.py',DAILY/'run.sh',DAILY.parents[1]/'MacOS/Daily.dll'))
        # 在实际运行环境加载依赖并检查插件和签名，不打开游戏、不发消息。
        lib=DAILY.parents[1]/'MacOS/libBgiWindowOnly.dylib'
        ready=ready and lib.is_file() and sp.run(
            [PYTHON,'-B','-c','from playcover_input.bridge import DailyGI; import ctypes,sys; ctypes.CDLL(sys.argv[1])',lib],
            env=ENV,cwd=DAILY,stdout=sp.DEVNULL,stderr=sp.DEVNULL,timeout=40).returncode==0
        plugin=ready and sp.run(
            [PYTHON,'-B','-c','from playcover_input.installed import Installed; Installed().prepare()'],
            env=ENV,cwd=DAILY,stdout=sp.DEVNULL,stderr=sp.DEVNULL,timeout=60).returncode==0
        test='import os,qq_send as q,gi_digest as d; q.config(q.CONFIG,q.PIN); raise SystemExit(0 if os.access(d.RENDERER,os.X_OK) else 1)'
        qq=sp.run([PYTHON,'-B','-c',test],env=ENV,cwd=DAILY,stdout=sp.DEVNULL,
                  stderr=sp.DEVNULL,timeout=12).returncode==0
        result=dict(at=now().isoformat(),screen=state['screen'],plugin=plugin,runner=ready,qq=qq,
                    unlocked=state['unlocked'],compatible=state['compatible'],mode='background')
    except Exception as exc:result=dict(error=type(exc).__name__)
    save(ROOT/'client-check.json',result)
    print(json.dumps(result),flush=True)

if __name__=='__main__':
    RUNS.mkdir(parents=True,exist_ok=True)
    args=sys.argv[1:]
    if args==['--check']:
        probe()
    elif len(args)==2 and args[0] in ('--scheduled','--attached','--manual'):
        MANUAL=args[0]=='--manual'
        ATTACHED=args[0]=='--attached'
        slot=dt.datetime.strptime(args[1],'%Y%m%d-%H%M%S-manual' if MANUAL else '%Y%m%d-%H%M').replace(tzinfo=ZONE)
        if key(slot)!=args[1] or slot>now():sys.exit(2)
        execute(slot)
        record=load(RUNS/(key(slot)+'.json'))
        sys.exit(1 if record.get('issue') or not record.get('ended') else 0)
    else:sys.exit(2)
