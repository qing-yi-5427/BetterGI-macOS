"""离线验证补跑通知。临时文件、模拟记录，不连接游戏或 QQ。"""
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import gi_report as report
import gi_recovery as recovery
import gi_rollup as rollup
import report_templates

class RollupTest(unittest.TestCase):
    """覆盖多次失败、相邻补跑和不应计入的历史记录。"""
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root=Path(tmp.name)
        self.folder=root/'recovery'
        for obj,key,value in [(recovery,'CONFIG',root),(report_templates,'CUSTOM',root/'template.json')]:
            p=patch.object(obj,key,value)
            p.start()
            self.addCleanup(p.stop)
        (root/'client.json').write_text(json.dumps(dict(Morning='07:00',Evening='19:00')))
        self.profile=dict(Id='demo',Notify=True,ExitGame=True)
        self.tasks=[('domain',dict(TaskId='domain-test'))]
        self.before=['执行 domain','原粹树脂 90/200','秘境目标 测试秘境',
                     '秘境交互 石化古树，本段已记账 0 次']
        self.after=['阶段完成 ready','执行 domain','原粹树脂 71/200','秘境目标 测试秘境',
                    '秘境原生回执 3次 消耗 60 结算前 71','秘境树脂余额 12/200',
                    '已核实秘境 天赋 3次 消耗 60','阶段完成 domain',
                    '阶段完成 endcheck',recovery.EXIT,'日常流程已结束，详见 本机']
    def incident(self,key,rows):
        recovery.track(self.folder,key,self.profile,self.tasks,rows,'01月06日 08:00',0,True)

    def recover(self,key='20240106-080620'):
        summary,error=report.summary(self.after,'测试')
        self.assertFalse(error)
        return recovery.prepare(self.folder,key,self.profile,self.tasks,self.after,summary,True)

    def test_replay(self):
        self.incident('20240106-072000',['执行 ready','已确认原石结算 90','STOP private payload'])
        self.incident('20240106-075000',['邮件附件已领取，已核对奖励弹窗','洞天宝钱 +120 余额 320',
                                   '好感检查已返回赠礼说明','执行 domain','秘境目标 测试秘境','未确认游戏退出'])
        self.incident('20240106-080000',self.before)
        self.after.insert(0,'邮件附件此前已全部领取')
        self.assertNotIn('private',(self.folder/'20240106-072000.pending.json').read_text())
        msg,claims=self.recover()
        self.assertEqual(len(claims),3)
        for s in ('天赋秘境 4 次','消耗 80，剩余 12/200','其中 1 次','推算','+90 原石',
                  '宝钱 +120','好感已收','本次已领取','游戏已退出','测试秘境'):
            self.assertEqual(msg.count(s),1,msg)
        for s in ('private','未确认','待核查','此前已全部领取'):
            self.assertNotIn(s,msg)
        self.assertFalse(self.recover()[1])
        recovery.finish(claims,0)
        self.assertNotIn('宝钱',self.recover()[0])

    def test_verified_beats_receipt_and_tree(self):
        self.incident('20240106-080000',self.before+['秘境原生回执 1次 消耗 20 结算前 90',
                  '秘境树脂余额 71/200','已核实秘境 天赋 1次 消耗 20'])
        msg,_=self.recover()
        self.assertIn('天赋秘境 4 次',msg)
        self.assertNotIn('推算',msg)
        self.assertNotIn('待核实',msg)

    def test_no_inference_from_balance_alone(self):
        self.incident('20240106-080000',self.before[:-1])
        msg,_=self.recover()
        self.assertIn('天赋秘境 3 次',msg)
        self.assertNotIn('推算',msg)

    def test_unsafe_or_unrelated_delta(self):
        for later in (['执行 resin']+self.after,
                      [s.replace('71/200','62/200') for s in self.after],
                      [s.replace('测试秘境','其他秘境') for s in self.after]):
            with self.subTest(later=later):
                _,n,unknown=rollup.combine([('20240106-080000',self.before)],'20240106-080620',later)
                self.assertEqual(n,0)
                self.assertTrue(unknown)

    def test_mixed_rollup(self):
        for n,cost in [(1,40),(2,60),(3,100)]:
            old=['执行 domain',f'原粹树脂 {70+cost}/200','秘境目标 测试秘境',
                 f'秘境原生回执 {n}次 消耗 {cost} 结算前 {70+cost}']
            prior,inferred,unknown=rollup.combine([('20240106-080000',old)],'20240106-080620',self.after)
            self.assertFalse(unknown)
            self.assertEqual(inferred,n)
            self.assertIn(f'推算秘境 天赋 {n}次 消耗 {cost}',prior)
            prior,inferred,unknown=rollup.combine([('20240106-080000',old+[f'已核实秘境 天赋 {n}次 消耗 {cost}'])],
                                                  '20240106-080620',self.after)
            self.assertFalse(unknown)
            self.assertEqual(inferred,0)
            model={}
            report.summary(self.after,'测试',previous=prior,model=model)
            self.assertEqual((model['cost'],model['rounds']),(cost+60,n+3))

    def test_ambiguous_tree(self):
        old=['执行 domain','原粹树脂 110/200','秘境目标 测试秘境','秘境交互 石化古树，本段已记账 1 次']
        _,n,unknown=rollup.combine([('20240106-080000',old)],'20240106-080620',self.after)
        self.assertEqual(n,0)
        self.assertTrue(unknown)

    def test_invalid_cost(self):
        for n,cost in [(1,60),(2,20),(2,50),(0,40),(10,400)]:
            self.assertFalse(rollup.valid_cost(n,cost))
            model={}
            _,bad=report.summary([f'已核实秘境 天赋 {n}次 消耗 {cost}',recovery.EXIT],'测试',model=model)
            self.assertTrue(bad)
            self.assertEqual(model['cost'],0)

    def test_tier_only_needs_corroboration(self):
        old=['执行 domain','原粹树脂 110/200','秘境目标 测试秘境','秘境领奖档位 1次 40点']
        prior,n,unknown=rollup.combine([('20240106-080000',old)],'20240106-080620',self.after)
        self.assertEqual(n,1)
        self.assertIn('推算秘境 天赋 1次 消耗 40',prior)
        for case in [old+['秘境原生回执 2次 消耗 40 结算前 110'],old+['秘境领奖档位 1次 20点'],old[:-1]+['秘境领奖档位 1次 20点']]:
            _,n,unknown=rollup.combine([('20240106-080000',case)],'20240106-080620',self.after)
            self.assertTrue(unknown)
            self.assertEqual(n,0)

    def test_interrupted_after_another_tree(self):
        """首场已记账，第二场在付款和档位日志之间中断；只按余额支持的唯一结果补记。"""
        for cost,n in [(40,1),(60,2),(80,2)]:
            old=['执行 domain',f'原粹树脂 {70+cost}/200','秘境目标 测试秘境',
                 '秘境交互 石化古树，本段已记账 0 次','秘境领奖档位 1次 40点',
                 '秘境交互 石化古树，本段已记账 1 次']
            item=('20240106-080000',old)
            prior,inferred,unknown=rollup.combine([item,item],'20240106-080620',self.after)
            self.assertFalse(unknown)
            self.assertEqual(inferred,n)
            self.assertEqual(prior.count(f'推算秘境 天赋 {n}次 消耗 {cost}'),1)
            model={}
            report.summary(self.after,'测试',previous=prior,inferred=inferred,model=model)
            self.assertEqual((model['cost'],model['rounds']),(cost+60,n+3))

    def test_recovery_includes_interrupted_claim_once(self):
        """恢复通知合并中断和复测两段，推算只作注明，不生成新的领奖回执。"""
        old=['执行 domain','原粹树脂 150/200','秘境目标 测试秘境',
             '秘境交互 石化古树，本段已记账 0 次','秘境领奖档位 1次 40点',
             '秘境交互 石化古树，本段已记账 1 次']
        self.incident('20240106-080000',old)
        msg,claims=self.recover()
        self.assertEqual(len(claims),1)
        for text in ('天赋秘境 5 次','消耗 140，剩余 12/200','其中 2 次','推算'):
            self.assertEqual(msg.count(text),1,msg)
        self.assertFalse(self.recover()[1])

    def test_interrupted_tree_requires_consistent_history(self):
        """不凭余额推断额外场次，不覆盖原生回执，不跨目标或超过自然恢复上界。"""
        old=['执行 domain','原粹树脂 150/200','秘境目标 测试秘境',
             '秘境交互 石化古树，本段已记账 0 次','秘境领奖档位 1次 40点',
             '秘境交互 石化古树，本段已记账 1 次']
        for case in (old[:-1],old+[old[-1]],old[:-2]+old[-2:][::-1],old[:3]+old[4:],
                     old+['秘境原生回执 1次 消耗 40 结算前 150']):
            _,n,unknown=rollup.combine([('20240106-080000',case)],'20240106-080620',self.after)
            self.assertEqual((n,unknown),(0,True))
        for later in (['执行 resin']+self.after, [s.replace('71/200','73/200') for s in self.after],
                      [s.replace('测试秘境','其他秘境') for s in self.after],self.after[:3]):
            _,n,unknown=rollup.combine([('20240106-080000',old)],'20240106-080620',later)
            self.assertEqual((n,unknown),(0,True))

    def test_bad_receipt(self):
        self.incident('20240106-080000',self.before+['秘境原生回执 1次 消耗 40 结算前 90'])
        msg,_=self.recover()
        self.assertIn('未计入合计',msg)
        self.assertNotIn('天赋秘境 4 次',msg)

    def test_schedule_and_reset(self):
        self.incident('20240106-080000',self.before+['洞天宝钱 +120 余额 320'])
        for key in ('20240106-190000','20240107-040000'):
            msg,claims=self.recover(key)
            self.assertNotIn('宝钱',msg)
            self.assertNotIn('推算',msg)
            self.assertIn('天赋秘境 3 次',msg)
            for _,receipt,_,_ in claims:
                receipt.unlink()

    def test_retry_moves_to_later_stage(self):
        self.incident('20240106-080000',['邮件附件已领取，已核对奖励弹窗']+self.before)
        self.tasks.append(('guild',dict(TaskId='dispatch')))
        self.incident('20240106-080620',self.after[:-3]+['执行 guild','未完成阶段 guild',
                      '阶段完成 endcheck',recovery.EXIT])
        self.tasks=self.tasks[1:]
        self.after=['执行 guild','派遣领取与重派已核对 5/5','阶段完成 guild']+self.after[-3:]
        msg,claims=self.recover('20240106-081900')
        self.assertEqual(len(claims),2)
        self.assertIn('本次已领取',msg)
        self.assertIn('天赋秘境 4 次',msg)
        self.assertIn('消耗 80，剩余 12/200',msg)
        self.assertIn('重派',msg)

    def test_same_key_is_not_two_runs(self):
        old=['已核实秘境 天赋 2次 消耗 40','纪行经验 +120','洞天宝钱 +120 余额 320',
             '历练奖励 原石 +10','委托 1/4 待协会核对','纪行任务 已领取，按钮消失']
        item=('20240106-080000',old)
        previous,n,unknown=rollup.combine([item,item],'20240106-080620',self.after)
        self.assertFalse(unknown or n)
        msg,_=report.summary(self.after+['纪行经验 +60','洞天宝钱 +20 余额 340',
                 '历练奖励 原石 +20','委托 3/4 待协会核对','纪行任务 无一键领取按钮'],
                 '测试',previous=previous)
        for value in ('天赋秘境 5 次','经验 +180','宝钱 +140，余额 340','历练 +30','3/4','纪行任务已领'):
            self.assertIn(value,msg)
        self.assertNotIn('1/4',msg)

if __name__=='__main__':
    unittest.main()
