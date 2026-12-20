"""恢复通知联调。所有文件均在临时目录，所有投递均为模拟。"""
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch,Mock
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import gi_recovery as r
import gi_report as report

class Recovery(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name)
        self.patch=patch.object(r,'CONFIG',self.root)
        self.patch.start()
        self.addCleanup(self.patch.stop)
        self.profile=dict(Id='demo',Notify=True,ExitGame=True)
        (self.root/'flows.json').write_text(json.dumps(dict(Profiles=[self.profile])))
        self.tasks=[('resin',{'TaskId':'boss'}),('domain',{'TaskId':'domains'})]
        self.failed=['执行 resin','STOP BossStock private 99999999','未完成阶段 resin','未完成阶段 domain']
        self.ok=['阶段完成 ready','已核实角色无需突破 样本','原粹树脂 12/200','阶段完成 resin',
             '秘境可用树脂不足20','阶段完成 domain','阶段完成 endcheck',r.EXIT,'日常流程已结束，详见 本机']
        self.label='01月06日 19:30'
        self.seq=0
        self.record=self.root/'recovery'/'20240106-193101.receipt.json'
    def run_event(self,rows,err=False,notify=True,rc=0):
        self.seq+=1
        file=self.root/('20240106-1931%02d.result.json'%self.seq)
        text,failure=report.summary(rows,self.label,error=err)
        send=Mock(return_value=rc)
        publish=report.publish
        with patch.object(report,'publish',side_effect=lambda *args,**kw:publish(*args,sender=kw.get('sender',send))):
            r.publish(file,text,failure,dict(self.profile,Notify=notify),self.tasks,rows,self.label,notify)
        self.assertLessEqual(send.call_count,1)
        return send.call_args.args[0] if send.called else ''
    def test_normal_merge_and_no_repeat(self):
        self.run_event(self.failed,True)
        msg=self.run_event(self.ok)
        self.assertIn('已恢复',msg)
        self.assertIn('首领材料、自动秘境',msg)
        self.assertIn('不足 20',msg)
        self.assertNotIn('private',msg)
        self.assertNotIn('已恢复',self.run_event(self.ok))
        self.assertEqual(r.load(self.record)['delivery'],'QQ 已受理')
    def test_muted_retest_and_unknown_receipt(self):
        self.run_event(self.failed,True)
        self.assertIn('已恢复',self.run_event(self.ok,notify=False,rc=23))
        self.assertEqual(r.load(self.record)['delivery'],'QQ 回执未确认')
        self.assertFalse(self.run_event(self.ok,notify=False))
    def test_not_retested(self):
        self.run_event(self.failed,True)
        for row in (r.EXIT,'阶段完成 domain','阶段完成 resin','已核实角色无需突破 样本','日常流程已结束，详见 本机'):
            self.assertFalse(self.run_event([x for x in self.ok if x!=row],notify=False))
        self.assertFalse(self.run_event(self.failed,True,False))
        (self.root/'sea-pending.json').touch()
        self.assertFalse(self.run_event(self.ok,notify=False))
        self.assertFalse(self.record.exists())
    def test_wrong_profile_task_or_optout(self):
        self.run_event(self.failed,True)
        self.profile['Id']='other'
        self.assertNotIn('已恢复',self.run_event(self.ok))
        self.profile['Id']='demo'
        self.tasks[0][1]['TaskId']='otherboss'
        self.assertNotIn('已恢复',self.run_event(self.ok))
        self.tasks[0][1]['TaskId']='boss'
        (self.root/'flows.json').write_text('{"Profiles":[]}')
        self.assertFalse(self.run_event(self.ok,notify=False))
    def test_no_alert_no_recovery(self):
        self.run_event(self.failed,True,False)
        self.assertFalse(self.run_event(self.ok,notify=False))
    def test_battle_cannot_be_verified_by_skipping(self):
        self.run_event(['执行 resin','首领目标 样本','未完成阶段 resin'],True)
        self.assertNotIn('已恢复',self.run_event(self.ok))
        self.assertIn('已恢复',self.run_event(self.ok+['已验证 原粹树脂 -40 样本 +3，现有 8/12']))
    def test_skipped_launch(self):
        runs=self.root/'runs'
        runs.mkdir()
        self.record.parent.mkdir()
        r.store(self.record.parent/'enabled.json',{'since':'20240106-120000'})
        for slot in ('20240106-0800','20240106-1800'):
            r.store(runs/(slot+'.json'),dict(slot=slot,state='skipped',issue='未找到实体显示器',ended='done'))
        with patch.dict(r.os.environ,BGI_CLIENT_RUN='20240106-1930'):
            msg=self.run_event(self.ok)
            self.assertIn('18:00',msg)
            self.assertNotIn('08:00',msg)
            self.assertNotIn('已恢复',self.run_event(self.ok))
    def test_repeated_failures(self):
        self.run_event(self.failed,True)
        self.assertNotIn('已恢复',self.run_event(self.failed,True))
        self.assertIn('2 次',self.run_event(self.ok))
        self.assertFalse(self.run_event(self.ok,notify=False))
    def test_stop_and_receipt_occupied(self):
        self.run_event(['执行 resin','运行中止 按要求安全停止'],True)
        self.assertNotIn('已恢复',self.run_event(self.ok))
        self.run_event(self.failed,True)
        (self.record.parent/'20240106-193103.receipt.json').touch()
        self.assertFalse(self.run_event(self.ok,notify=False))

if __name__=='__main__':unittest.main()
