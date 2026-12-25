"""临时目录和模拟 QQ 接口测试，不连接游戏或网络。"""
import datetime as dt
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch,Mock
import sys
import subprocess
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import gi_recovery as rec
import gi_digest as dig
import gi_report as rep
import qq_send as qq
import report_templates

class Digest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp=tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        exe=Path(temp.name)/'render_report'
        subprocess.run(['xcrun','swiftc',str(dig.HERE/'render_report.swift'),'-o',str(exe)],check=True)
        renderer=patch.object(dig,'RENDERER',exe)
        renderer.start()
        cls.addClassCleanup(renderer.stop)

    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name)
        for obj,attr,path in [(rec,'CONFIG',self.root),(report_templates,'CUSTOM',self.root/'tpl')]:
            p=patch.object(obj,attr,path)
            p.start()
            self.addCleanup(p.stop)
        (self.root/'client.json').write_text('{"Morning":"05:30","Evening":"20:45"}')
        self.key='20260103-053008'
        self.profile=dict(Id='demo',Notify=True,ExitGame=True)
        self.ok=['阶段完成 ready','阶段完成 endcheck',rec.EXIT,'日常流程已结束，详见 本地']
        self.rows=['已确认原石结算 90','执行 domain','原粹树脂 95/200','秘境目标 测试秘境',
          '秘境原生回执 4次 消耗 80 结算前 95','秘境树脂余额 16/200','已核实秘境 天赋 4次 消耗 80','阶段完成 domain',
          '委托 2/4 待协会核对','历练奖励 原石 +20',*self.ok]
    def build(self,rows=None):
        rows=rows or self.rows
        text,error=rep.summary(rows,'演示')
        return dig.build(self.root,self.key,rows,text,error,end=dt.datetime(2026,1,3,5,40))
    def test_burst_markdown(self):
        text=self.build(['执行 burst','原粹树脂 90/200','秘境目标 幽境危战 · 紊乱爆发期 · 困难 · 首领 1',
            '秘境原生回执 4次 消耗 80 结算前 90','秘境树脂余额 11/200','已核实秘境 幽境危战 4次 消耗 80',
            '本轮暂停培养','阶段完成 burst',*self.ok])
        self.assertTrue(text.picture)
        for item in ['**体力刷本**','幽境危战 · 困难 4 场','90 → 11','暂停培养','80 树脂']:
            self.assertIn(item,text.markdown)
        self.assertNotIn('天赋秘境',text.markdown)

    def test_double_and_mixed_resin(self):
        for count,cost,breakdown in [(3,120,'3 场 × 40 树脂'),(3,100,'2 场 × 40 树脂 + 1 场 × 20 树脂')]:
            for kind in ('幽境危战','指定'):
                mode='burst' if kind=='幽境危战' else 'domain'
                text=self.build(['执行 '+mode,f'原粹树脂 {cost+9}/200',f'秘境目标 {kind} · 测试',
                    f'秘境原生回执 {count}次 消耗 {cost} 结算前 {cost+9}','秘境树脂余额 10/200',
                    f'已核实秘境 {kind} {count}次 消耗 {cost}','阶段完成 '+mode,*self.ok])
                self.assertTrue(text.picture.startswith(b'\xff\xd8'))
                for item in [breakdown,'自然恢复 1 点','10/200','正常']:self.assertIn(item,text.markdown)

    def test_image_markdown(self):
        text=self.build()
        self.assertTrue(text.picture.startswith(b'\xff\xd8'))
        for value in ('正常','+110','16/200','自然恢复 1 点','未留存掉落明细','每日委托','2/4','80'):
            self.assertIn(value,text)
        self.assertTrue(text.markdown.startswith('## 原神一条龙 · 早间 · 正常\n\n'))
        for section in ('签到与月卡','体力刷本','奖励复核'):
            self.assertIn('\n\n**'+section+'**\n- ',text.markdown)
        self.assertNotIn('| 步骤 |',text.markdown)
        self.assertNotIn('首领',text)
    def test_stale_and_same_window(self):
        folder=self.root/'recovery'
        for key in ['20260101-053000','20260102-204500']:
            rec.track(folder,key,self.profile,[],['未完成阶段 ready'],'01月01日 05:30',0,True)
        text,_=rep.summary(self.rows,'演示')
        msg,claims=rec.prepare(folder,self.key,self.profile,[],self.rows,text,True,'演示')
        self.assertFalse(claims)
        self.assertNotIn('已恢复',msg)
        self.assertIn('正常',msg)
        self.assertEqual(len(list(folder.glob('*.receipt.json'))),2)
        rec.track(folder,'20260103-053000',self.profile,[],['未完成阶段 ready'],'01月03日 05:30',0,True)
        msg,claims=rec.prepare(folder,self.key,self.profile,[],self.rows,text,True,'演示')
        self.assertIn('已恢复',msg)
        self.assertEqual(len(claims),1)
    def test_evidence_isolation_and_merge(self):
        for key,n in [(self.key,2),('20260101-053000',9)]:
            folder=self.root/'proof'/key
            folder.mkdir(parents=True)
            for i in [1,2]:
                f=folder/f'{i:019d}-domain1.jpg'
                f.write_bytes(b'jpeg')
                f.with_suffix('.json').write_text(json.dumps({'「示例」的指引':n,'123456789':5,'无效':-1}))
            (folder/'full.jpg').write_bytes(b'jpeg')
            (folder/'0000000000000000033-mail.jpg').symlink_to(folder/'full.jpg')
        pictures,items=dig.evidence(self.root/'proof',[self.key,self.key])
        self.assertEqual(len(pictures['domain']),2)
        self.assertFalse(pictures['mail'])
        self.assertEqual(dig.format_items(items['domain']),'「示例」的指引（3★） ×4')
    def test_no_stale_balance_or_private_text(self):
        text=self.build(['执行 domain','原粹树脂 123/200','秘境目标 测试秘境','OCR UID99999999',rec.EXIT])
        for bad in ('123/200','UID','消耗树脂 0'):self.assertNotIn(bad,text)
        self.assertIn('异常',text)
    def test_renderer_failure(self):
        with patch.object(dig.subprocess,'run',side_effect=OSError):
            msg=self.build()
        self.assertIsNone(msg.picture)
        self.assertIn('正常',msg)
    def test_markdown_before_image(self):
        msg=self.build()
        def response(body):return Mock(status_code=200,json=lambda:body)
        for answer in [{'file_info':'uploaded'},{'code':7}]:
            call=Mock(side_effect=[response({'access_token':'test'}),response({'id':'report'}),
                                   response(answer),response({'id':'image'})])
            record=Mock()
            self.assertEqual(qq.send(call,('x','y','t'),msg,picture=msg.picture,markdown=msg.markdown,record=record),0)
            payloads=[c.kwargs['json'] for c in call.call_args_list if c.args[0].endswith('/messages')]
            self.assertEqual(payloads[0],{'msg_type':2,'markdown':{'content':msg.markdown}})
            self.assertIs(call.call_args_list[2].kwargs['json']['srv_send_msg'],False)
            self.assertEqual([c.kwargs['mode'] for c in record.call_args_list],['markdown','media'])
            if 'file_info' in answer:
                self.assertEqual(payloads[1],{'msg_type':7,'content':' ','media':{'file_info':'uploaded'}})
                self.assertEqual(record.call_args.args[2],0)
            else:
                self.assertEqual(len(payloads),1)
                self.assertEqual(record.call_args.args[2],22)
    def test_ambiguous_message_not_retried(self):
        token=Mock(status_code=200,json=lambda:dict(access_token='t'))
        uploaded=Mock(status_code=200,json=lambda:dict(file_info='uploaded'))
        received=Mock(status_code=200,json=lambda:dict(id='confirmed'))
        for answer in [TimeoutError(),Mock(status_code=400,json=lambda:dict(code=40034105))]:
            post=Mock(side_effect=[token,answer])
            self.assertIn(qq.send(post,('a','b','c'),'演示',picture=b'jpg',markdown='## 原神'),(22,23))
            self.assertEqual(post.call_count,2)
        post=Mock(side_effect=[token,received,uploaded,TimeoutError()])
        receipt=Mock()
        self.assertEqual(qq.send(post,('a','b','c'),'演示',picture=b'jpg',markdown='## 原神',record=receipt),0)
        self.assertEqual(post.call_count,4)
        self.assertEqual(receipt.call_args.args[2],23)
    def test_native_markdown_stdin_with_and_without_image(self):
        import io
        from types import SimpleNamespace
        msg=self.build()
        for picture in [msg.picture,None]:
            msg.picture=picture
            with patch.object(rep.subprocess,'run',return_value=SimpleNamespace(returncode=0)) as run:
                self.assertEqual(rep.deliver(msg),0)
                args=run.call_args.args[0]
                self.assertEqual(args[-1],'--report')
                data=run.call_args.kwargs['input']
            with patch.object(qq.sys,'argv',args[-2:]),patch.object(qq.sys,'stdin',io.StringIO(data)), \
                 patch.object(qq,'config',return_value=('x','y','z')),patch.object(qq,'send',return_value=0) as send:
                self.assertEqual(qq.main(),0)
                self.assertEqual(send.call_args.kwargs['markdown'],msg.markdown)
                self.assertEqual(send.call_args.kwargs['picture'],picture)
    def test_omit_empty_sections(self):
        text=self.build(['邮件附件此前已全部领取',rec.EXIT]).markdown
        self.assertIn('**奖励复核**',text)
        for group in ['**体力刷本**','**签到与月卡**','**日常**','**需要核查**']:
            self.assertNotIn(group,text)
    def test_sections_when_incomplete(self):
        text=self.build(['执行 domain','秘境目标 测试秘境',rec.EXIT]).markdown
        self.assertIn('**需要核查**',text)
        self.assertIn('秘境结算待核实',text)
        self.assertIn('游戏已退出',text)
    def test_long_markdown(self):
        text=dig.qq_layout('【原神一条龙 · 早间 · 异常】12/24 05:30','待复核',
           [dict(group='issue',title='需要核查',lines=['未核实']),dict(group='domain',title='秘境',cost='20 树脂',lines=['明细'*50]*30)],'游戏已退出')
        self.assertLessEqual(len(text),1200)
        self.assertIn('未核实',text)
        self.assertIn('已折叠',text)
        self.assertTrue(text.endswith('游戏已退出'))
    def test_supervisor_report_integration(self):
        record=self.root/(self.key+'.result.json')
        text,error=rep.summary(self.rows,'演示')
        with patch.dict(rec.os.environ,BGI_REPORT_KEY=self.key),patch.object(rep,'publish',return_value=0) as sender:
            rec.publish(record,text,error,self.profile,[],self.rows,'演示',True)
            sender.assert_called_once()
            self.assertTrue(sender.call_args.args[0].picture)
