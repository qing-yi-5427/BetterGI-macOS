"""用真实 supervisor 和统计代码在临时目录内联调。模拟游戏和推送出口。"""
from pathlib import Path
import shutil,datetime as dt,subprocess as sp,tempfile,unittest
from unittest.mock import patch,Mock
import sys,os,json
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import client_run as clock

class Link(unittest.TestCase):
    def test_report_link(self):
        build=tempfile.TemporaryDirectory()
        self.addCleanup(build.cleanup)
        renderer=Path(build.name)/'render_report'
        sp.run(['xcrun','swiftc',str(clock.DAILY/'render_report.swift'),'-o',str(renderer)],check=True)
        for mode,issue in [('ok',None),('game','一条龙执行异常'),('push','QQ 推送回执异常')]:
            with self.subTest(mode=mode),tempfile.TemporaryDirectory() as folder:
                p=Path(folder)
                (p/'logs').mkdir()
                for f in ['supervisor.py','gi_report.py','gi_digest.py','gi_recovery.py','gi_rollup.py','report_templates.py','notify-defaults.json','flow_plan.py']:shutil.copy(clock.DAILY/f,p/f)
                shutil.copy(renderer,p/'render_report')
                shutil.copytree(clock.DAILY/'playcover_input', p/'playcover_input')
                (p/'supervisor.py').rename(p/'simulated_supervisor.py')
                entry=p/'supervisor.py'
                entry.write_text("""#!/usr/bin/python3
import simulated_supervisor as s
import gi_digest
gi_digest.RENDERER=s.tools/'render_report'
def refuse_launch(*args):
    raise AssertionError("离线检查不能启动游戏")
s.DailyGI.open=refuse_launch
def simulated(*args):
    if mode=='game': raise SystemExit('模拟中止')
    s.say('纪行任务 已领取，按钮消失')
    s.say('纪行经验 +60')
    s.say('已正常退出原神，进程已消失')
s.daily=simulated
publish=s.gi_report.publish
s.gi_report.publish=lambda *args:publish(*args,sender=lambda text:23 if mode=='push' else 0)
mode="""+repr(mode)+"""
raise SystemExit(s.run_and_report([]))
""")
                entry.chmod(0o700)
                slot=dt.datetime(2024,1,6,18,0,tzinfo=clock.ZONE)
                orig=sp.run
                options=dict(Coins=True,Friendship=True,DailyBonus=True,WaitForExpedition=True,PassPoints=True,PassRewards=True,AutoBossRunCount=0,MinResinToKeep=0)
                flow=dict(TaskOrder=['x'],TaskDefinitions={'x':'领取纪行奖励'},TaskEnabledList={'x':True},Options={'x':options},NextTaskId='',ExitGame=True,Notify=True)
                with patch.multiple(clock,PYTHON=Path(sys.executable),ENV=dict(clock.ENV,BGI_FLOW=json.dumps(flow)),DAILY=p,ROOT=p,RUNS=p,investigate=Mock(),await_ready=Mock(return_value=None),local_alert=Mock(),notice=Mock(),session=Mock(return_value={'gi':False})),patch.object(sp,'run',side_effect=lambda args,**kw:Mock(returncode=1) if args[0]=='/usr/bin/pgrep' else orig(args,**kw)):
                    clock.execute(slot)
                    record=clock.load(p/'20240106-1800.json')
                    self.assertEqual(record['issue'],issue,record)
                    output=clock.load(p/'worker/logs'/record['result'])
                    self.assertTrue(output['has_image'])
                    self.assertIn('**需要核查**' if mode=='game' else '**奖励复核**',output['markdown'])
                    if mode=='ok':
                        self.assertIn('经验 +60',output['markdown'])
                    clock.execute(slot)
                    self.assertEqual(clock.await_ready.call_count,1)
                    self.assertEqual(clock.investigate.call_count,int(bool(issue)))
                    clock.notice.assert_not_called()
if __name__=='__main__':unittest.main()
