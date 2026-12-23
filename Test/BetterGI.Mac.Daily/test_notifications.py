"""只在临时目录测试，禁止投递。"""
import json, tempfile, unittest
from unittest.mock import patch
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import gi_report as report
import report_templates as fmt

class TemplateTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.path = Path(tmp.name)/'local.json'
        patcher = patch.object(fmt,'CUSTOM',self.path)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.exit = '已正常退出原神，进程已消失'
        self.entrance = ['执行 domain','原粹树脂 90/200','秘境目标 测试秘境']
    def test_wrong_stale_balance(self):
        msg,err = report.summary(self.entrance+['STOP 复核失败'],'测试',True)
        self.assertTrue(err)
        self.assertIn('秘境结算待核实',msg)
        self.assertNotIn('消耗 0',msg)
        self.assertNotIn('90/200',msg)
    def test_map_transfer_stopped(self):
        rows=self.entrance+['传送异常不应外发原始错误文本','STOP 传送失败','流程异常，检查能否安全退出',
                            '执行 returnmap','阶段完成 returnmap','执行 endcheck','阶段完成 endcheck',self.exit]
        msg,err=report.summary(rows,'测试',True)
        self.assertTrue(err)
        self.assertIn('秘境传送失败',msg)
        self.assertIn('游戏已退出',msg)
        self.assertNotIn('原始错误',msg)
        self.assertNotIn('90/200',msg)
        self.assertNotIn('消耗 0',msg)
        self.path.write_text(json.dumps(dict(lines={'domain_teleport':'地图传送未成功'})))
        self.assertIn('地图传送未成功',report.summary(rows,'测试',True)[0])

    def test_retry_from_observed_balance(self):
        partial=self.entrance+['秘境交互超时 石化古树','秘境原生回执 2次 消耗 40 结算前 90',
                 '秘境树脂余额 51/200','已核实秘境 天赋 2次 消耗 40']
        msg,err=report.summary(partial+[self.exit],'测试',True)
        self.assertTrue(err)
        self.assertIn('石化古树',msg)
        self.assertIn('剩余 51/200',msg)
        msg,err=report.summary(partial+['秘境交互恢复 石化古树，已核实 2 次，剩余上限 2 次',
                 '秘境目标 测试秘境','秘境原生回执 2次 消耗 40 结算前 51','秘境树脂余额 11/200',
                 '已核实秘境 天赋 2次 消耗 40','阶段完成 domain',self.exit],'测试')
        self.assertFalse(err)
        self.assertIn('天赋秘境 4 次',msg)
        self.assertEqual(msg.count('测试秘境'),1)
        self.assertIn('消耗 80，剩余 11/200',msg)
        self.assertIn('已核实扣费并完成续跑',msg)

    def test_receipt(self):
        msg,err=report.summary(self.entrance+['秘境原生回执 4次 消耗 80 结算前 90',self.exit],'测试',True)
        self.assertTrue(err)
        self.assertIn('消耗 80 树脂，余额待复核',msg)
        self.assertNotIn('90/200',msg)
    def test_boss(self):
        rows=['本轮顺序 首领材料 → 自动秘境','已核实角色无需突破 测试一','原粹树脂 30/200，测试二 · 甲 20/20',self.exit]
        msg,err=report.summary(rows,'测试')
        self.assertFalse(err)
        self.assertFalse(any(k in msg for k in ['首领材料','测试一','测试二','已无需突破']))
        self.assertIn('测试二',report.summary(rows+['已验证 原粹树脂 -40 甲 +2，现有 20/20'],'测试')[0])
        self.assertIn('测试二',report.summary([rows[2].replace('20/20','9/20'),self.exit],'测试')[0])
    def test_user_template(self):
        self.path.write_text(json.dumps(dict(title='【原神 · {status}】{time}',status={'ok':'成功'},order=['resin','blessing'],lines={'resin_total':'余量 {balance}，共用 {cost}'},hidden=['mail_empty'])))
        msg,err=report.summary(self.entrance+['已确认原石结算 90','邮件附件此前已全部领取','秘境原生回执 4次 消耗 80 结算前 90','秘境树脂余额 11/200','已核实秘境 天赋 4次 消耗 80','阶段完成 domain',self.exit],'测试')
        self.assertFalse(err)
        self.assertTrue(msg.startswith('【原神 · 成功】测试\n余量 11，共用 80\n空月祝福'))
        self.assertNotIn('邮件',msg)
    def test_unsafe(self):
        for pattern in ['{raw}','{time.__class__}','{stage!r}']:
            self.path.write_text(json.dumps(dict(lines={'issue':pattern})))
            msg,err=report.summary(['执行 domain','STOP 私密数据'],'测试',True)
            self.assertIn('待核查 · 自动秘境',msg)
            self.assertNotIn('私密',msg)
    def test_later_failure(self):
        msg,err=report.summary(['执行 domain','秘境可用树脂不足20','阶段完成 domain','执行 guild'], '测试',True)
        self.assertNotIn('秘境结算待核实',msg)
        self.assertIn('派遣',msg)
    def test_readonly(self):
        msg,err=report.summary(['执行 domaincheck','秘境树脂余额 58/200','秘境余额实机复核通过 58 到 58 未发起挑战',self.exit],'测试',resume=True)
        self.assertFalse(err)
        self.assertIn('未追加挑战',msg)
        self.assertNotIn('消耗',msg)
