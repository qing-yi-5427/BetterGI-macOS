"""离线运行。使用安装了 requests 和 PyYAML 的 Python，不向 QQ 发消息。"""
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import gi_report as report
import gi_recovery as recovery
import qq_send

class PushTests(unittest.TestCase):
    def test_finished_level(self):
        text,error=report.summary(['执行 resin','原粹树脂 10/200','已核实角色无需突破 测试角色',
          '执行 domain','原粹树脂 10/200','已核实角色无需突破 测试角色','秘境可用树脂不足20',
          '已正常退出原神，进程已消失'],'晚间')
        self.assertFalse(error)
        self.assertNotIn('已无需突破',text)
        self.assertIn('消耗 0，剩余 10/200',text)
        self.assertIn('不足 20',text)
    def test_mail(self):
        for event,message,error in [('邮件附件此前已全部领取','此前已领完',False),
                ('邮件附件已领取，已核对奖励弹窗','本次已领取',False),
                ('点击全部领取','结果待核实',True)]:
            text,failure=report.summary(['执行 mail',event,'已正常退出原神，进程已消失'],'早间')
            self.assertEqual(failure,error)
            self.assertIn('邮件附件 · '+message,text)
        self.assertNotIn('邮件附件',report.summary(['已正常退出原神，进程已消失'],'晚间')[0])
    def test_summary(self):
        rows=['已确认原石结算 90','洞天宝钱 +120 余额 5000','好感检查已返回赠礼说明',
              '本次提交 40 原粹树脂，等待核对','已验证 原粹树脂 -40 样本材料 +3，现有 8/12',
              '原粹树脂 80/200，测试角色 · 样本材料 8/12','委托 1/4 待协会核对',
              '历练奖励 原石 +10','派遣领取与重派已核对 5/5','纪行任务 已领取，按钮消失',
              '等级奖励 无一键领取按钮','纪行经验 +120','已正常退出原神，进程已消失']
        text,error=report.summary(rows,'早间')
        self.assertFalse(error)
        for s in ('+90 原石','宝钱 +120','好感已收','材料 +3','8/12','消耗 40','80/200',
                  '1/4','协会奖励未解锁','历练 +10','重派','纪行任务已领','经验 +120','游戏已退出'):
            self.assertIn(s,text)
    def test_unverified(self):
        rows=['执行 resin','确认 SeaEngage','本次提交 40 原粹树脂，等待核对',
              '原粹树脂 60/200，测试角色 · 样本材料 5/20','STOP private 123456789','日志有手机号']
        text,error=report.summary(rows,'晚间')
        self.assertTrue(error)
        self.assertIn('待核查 · 树脂结算',text)
        for s in ('123456789','private','手机号','消耗 40','已退出','已领'):
            self.assertNotIn(s,text)
    def test_no_claim(self):
        text,error=report.summary(['委托 4/4 今日奖励已领取','5/5 正在探索，不召回',
            '好感暂无可领取','已正常退出原神，进程已消失'],'晚间')
        self.assertFalse(error)
        self.assertIn('此前已领',text)
        self.assertIn('进行中',text)
        self.assertNotIn('重派',text)
    def test_dedup(self):
        with tempfile.TemporaryDirectory() as d:
            f=Path(d)/'report.json'
            sender=Mock(return_value=23)
            self.assertEqual(report.publish('演示',True,f,sender),23)
            with self.assertRaises(FileExistsError):report.publish('演示',True,f,sender)
            sender.assert_called_once()
            self.assertTrue(json.loads(f.read_text())['exception'])
    def test_api(self):
        keys=('app','secret','one_user')
        def response(value):
            return Mock(status_code=200,json=Mock(return_value=value))
        for answer,code in [({'id':'1'},0),({'code':40054013},22),({},23),(TimeoutError(),23)]:
            post=Mock(side_effect=[response({'access_token':'token'}),response(answer) if isinstance(answer,dict) else answer])
            self.assertEqual(qq_send.send(post,keys,'sample'),code)
            self.assertEqual(post.call_count,2)
            call=post.call_args
            self.assertTrue(call.args[0].endswith('/users/one_user/messages'))
            self.assertFalse(call.kwargs['allow_redirects'])
            self.assertEqual(call.kwargs['json'],{'msg_type':0,'content':'sample'})
    def test_recipient_mismatch(self):
        with tempfile.TemporaryDirectory() as d:
            f=Path(d)/'push.yml'
            f.write_text('qq_bot_app_id: app\nqq_bot_client_secret: key\nqq_bot_openid: different\n')
            pin=Path(d)/'recipient'
            pin.write_text('wrong')
            with self.assertRaises(ValueError): qq_send.config(f,pin)
    def test_recovery_stops_spending_but_checks_rewards(self):
        src=Path(report.__file__).with_name("supervisor.py").read_text()
        code=src[src.index("def daily("):src.index("def run_and_report(")]
        events=[]
        def stage(name,*args,**kwargs):
            events.append(name)
            return 0,{"resin":"首领未完成，已恢复并核实本次未扣费\n阶段完成 resin","commission":"委托 4/4 今日奖励已领取"}.get(name,"")
        ctx=dict(sys=sys,re=__import__("re"),stage=stage,ready=lambda:None,say=events.append,
                 finish=lambda *_:events.append("closed"))
        exec(code,ctx)
        with self.assertRaises(SystemExit):
            ctx["daily"]([(n,{}) for n in ("resin","domain","commission","guild","pass")])
        self.assertEqual(events,["resin","commission","guild","pass","closed","未完成阶段 resin","未完成阶段 domain"])
    def test_error_exit(self):
        src=Path(report.__file__).with_name('supervisor.py').read_text()
        with tempfile.TemporaryDirectory() as d:
            here=Path(d)
            (here/'logs').mkdir()
            rows=['执行 ready']
            close=Mock()
            bg=Mock(started=True,closed=False,game=Mock(suspended=False))
            ctx=dict(rows=rows,finish=close,say=rows.append,here=here,background=bg)
            exec(src[src.index('def close_after_error('):src.index('def run_and_report(')],ctx)
            cleanup=ctx['close_after_error']
            cleanup()
            close.assert_called_once_with(True)
            rows.extend(['执行 endcheck','已正常退出原神，进程已消失'])
            summary,failed=report.summary(rows,'测试',error=True)
            self.assertTrue(failed)
            self.assertIn('待核查 · 启动与登录',summary)
            self.assertIn('游戏已退出',summary)
            close.reset_mock()
            for cause in ['执行 endcheck','运行中止 按要求安全停止','运行中止 游戏被切到前台或窗口变化']:
                rows[:]=[cause]
                cleanup()
            rows[:]=['执行 ready']
            bg.game.suspended=True
            cleanup()
            bg.game.suspended=False
            rows[:]=['执行 resin']
            (here/'logs/sea-pending.json').touch()
            cleanup()
            close.assert_not_called()
    def test_supervisor(self):
        # 模拟程序退出，验证正常、异常、未决和通知失败的语义，不接触游戏和正式锁。
        src=Path(report.__file__).with_name('supervisor.py').read_text()
        code=src[src.index('def daily('):src.index("if __name__")]
        with tempfile.TemporaryDirectory() as d:
            here=Path(d)
            for broken,delivery,expected in [(False,0,0),(True,0,1),(False,22,5),(True,23,1)]:
                events=[]
                def stage(name,*args,**kwargs):
                    events.append('执行 '+name)
                    if name=='commission':return 0,'委托 1/4 待协会核对'
                    if name=='resin' and broken:return 11,'首领目标 测试'
                    return 0,''
                ctx=dict(stamp='20240101-060000',os=Mock(environ={}),json=json,here=here,sys=sys,time=__import__('time'),re=__import__('re'),pathlib=__import__('pathlib'),
                    say=events.append,rows=events,log=Mock(),ready=lambda:None,stage=stage,
                    finish=lambda *_:events.append('已正常退出原神，进程已消失'),gi_report=report,gi_recovery=recovery)
                bg=Mock(started=True,closed=False,game=Mock(suspended=False))
                ctx.update(background=None,DailyGI=Mock(return_value=bg),restore_party=Mock(),party_file=here/'party-return.json')
                ctx['flow_plan']=Mock()
                ctx['flow_plan'].current.return_value={'Notify':True,'ExitGame':True}
                ctx['flow_plan'].compile_flow.return_value=[('resin',{}),('commission',{'DailyBonus':True})]
                ctx['log'].name='sample.log'
                exec(code,ctx)
                with patch.object(report,'publish',return_value=delivery) as send:
                    self.assertEqual(ctx['run_and_report']([]),expected)
                    send.assert_called_once()
                    ctx['DailyGI'].assert_called_once()
                    bg.close.assert_called_once()
                    self.assertEqual(events.count('执行 resin'),1)
                    self.assertEqual(send.call_args.args[1],broken)
if __name__=='__main__':unittest.main()
