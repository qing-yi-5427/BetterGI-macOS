"""仅跑调度函数和汇总，不加载带游戏进程入口的模块。"""
import sys
import re
import unittest
from pathlib import Path
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import flow_plan
import gi_recovery
import gi_report
import gi_rollup

class BurstTests(unittest.TestCase):
    def simulate(self, detail, *, enabled=True, failed=False, steps=('mail','resin','domain','commission','guild','pass')):
        events=[]
        def stage(name,*args,**kwargs):
            events.append(name)
            if name=='burst':return int(failed),detail
            if name=='recover' and failed:
                self.assertTrue(kwargs['options']['DomainPlan']['PrioritizeStygianBurst'])
            if name=='commission':return 0,'委托 4/4 今日奖励已领取'
            return 0,''
        scope=dict(sys=sys,re=re,stage=stage,ready=lambda:None,say=lambda msg:None,
                   finish=lambda *_:events.append('finish'),log=SimpleNamespace(name='offline'))
        src=Path(flow_plan.__file__).with_name('supervisor.py').read_text()
        exec(src[src.index('def daily('):src.index('def close_after_error(')],scope)
        tasks=[(s,dict(DomainPlan=dict(PrioritizeStygianBurst=enabled)) if s=='domain' else {}) for s in steps]
        if failed:
            with self.assertRaises(SystemExit):scope['daily'](tasks)
        else:scope['daily'](tasks)
        return events

    def test_priority(self):
        self.assertEqual(self.simulate('本轮暂停培养\n阶段完成 burst'),['mail','burst','commission','guild','pass','finish'])
        self.assertEqual(self.simulate('本轮暂停培养\n阶段完成 burst',steps=('domain','resin','domain')),['burst','finish'])

    def test_resume_and_disabled(self):
        self.assertEqual(self.simulate('非紊乱爆发期，按原计划执行\n阶段完成 burst'),
                         ['mail','burst','resin','domain','commission','guild','pass','finish'])
        self.assertEqual(self.simulate('',enabled=False),['mail','resin','domain','commission','guild','pass','finish'])
        self.assertEqual(self.simulate('',steps=('domaincheck','pass')),['domaincheck','pass','finish'])

    def test_unknown(self):
        self.assertEqual(self.simulate('STOP 未核实',failed=True),
                         ['mail','burst','recover','commission','guild','pass','finish'])
        for ambiguous in ('','阶段完成 burst','非紊乱爆发期，按原计划执行\n本轮暂停培养\n阶段完成 burst'):
            with self.assertRaises(RuntimeError):flow_plan.burst_outcome(0,ambiguous)

    def test_receipt(self):
        rows=['执行 burst','原粹树脂 90/200','秘境目标 幽境危战 · 紊乱爆发期 · 困难 · 首领 1',
              '秘境原生回执 4次 消耗 80 结算前 90','秘境树脂余额 11/200','已核实秘境 幽境危战 4次 消耗 80',
              '本轮暂停培养','阶段完成 burst',gi_recovery.EXIT]
        model={}
        text,error=gi_report.summary(rows,'演示',model=model)
        self.assertFalse(error)
        self.assertIn('幽境危战 · 困难 4 场',text)
        self.assertEqual((model['cost'],model['left'],model['rounds']),(80,11,4))
        self.assertIn(rows[5],gi_rollup.snapshot(rows))
        self.assertTrue(gi_report.summary(rows[:4]+[gi_recovery.EXIT],'演示')[1])
