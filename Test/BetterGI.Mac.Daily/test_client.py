"""只在临时目录使用模拟的一条龙，不发消息，也不调用模型。"""
import tempfile,unittest,datetime as dt,json
from pathlib import Path
from unittest.mock import patch,Mock
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'BetterGenshinImpact.Mac/Daily'))
import client_run as c

class Schedule(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.tmp=root=Path(tmp.name)
        self.slot=dt.datetime(2024,1,6,8,0,tzinfo=c.ZONE)
        (root/'logs').mkdir()
        self.patch(ROOT=root,TOOLS=root,DAILY=root,RUNS=root,local_alert=Mock(),notice=Mock(),investigate=Mock(),
                   session=Mock(return_value=dict(gi=False)),now=Mock(return_value=self.slot))
    def patch(self,**kw):
        p=patch.multiple(c,**kw)
        p.start()
        self.addCleanup(p.stop)
    def test_session(self):
        state=dict(asleep=False,unlocked=True,compatible=True,screen=True,ax=True,idle=80,gi=False)
        self.assertIsNone(c.reason(state))
        self.assertIsNone(c.reason(dict(state,ax=False,idle=0)))
        for name in ("asleep","unlocked","compatible","screen","gi"):
            self.assertTrue(c.reason(dict(state,**{name: not state[name]})))
    def test_virtual(self):
        state=dict(asleep=False,unlocked=True,physical=False,compatible=True,screen=True,ax=True,idle=80,gi=False)
        self.assertIsNone(c.reason(state))
        self.assertTrue(c.reason(dict(state,compatible=False)))
        self.assertTrue(c.reason(dict(state,physical=True,compatible=False)))
        self.assertTrue(c.reason(dict(state,screen=False)))
        self.assertTrue(c.reason(dict(state,unlocked=False)))
    def test_active_screens(self):
        import io,runpy,types
        from contextlib import redirect_stdout
        # 提供的屏幕仅有 ID。任何读取显示器名称、分辨率或缩放的策略都会使测试失败。
        def probe(*states):
            displays=[types.SimpleNamespace(deviceDescription=lambda i=i:dict(NSScreenNumber=i)) for i in range(len(states))]
            app=Mock()
            app.NSScreen.screens.return_value=displays
            app.NSWorkspace.sharedWorkspace.return_value.runningApplications.return_value=[]
            qt=Mock()
            qt.CGSessionCopyCurrentDictionary.return_value={'kCGSSessionOnConsoleKey':True}
            qt.CGPreflightScreenCaptureAccess.return_value=True
            qt.CGEventSourceSecondsSinceLastEventType.return_value=80
            qt.CGDisplayIsOnline.side_effect=lambda i:states[i]!='offline'
            qt.CGDisplayIsAsleep.side_effect=lambda i:states[i]=='asleep'
            qt.CGDisplayIsActive.side_effect=lambda i:states[i]=='active'
            stream=io.StringIO()
            with patch.dict(sys.modules,dict(Quartz=qt,AppKit=app)),patch('ctypes.CDLL'),redirect_stdout(stream):
                runpy.run_path(str(Path(c.__file__).with_name('check_session.py')))
            return c.reason(json.loads(stream.getvalue()))
        self.assertIsNone(probe('active'))
        self.assertIsNone(probe('asleep','active'))
        self.assertIsNone(probe('offline','active'))
        self.assertEqual(probe('asleep'),'显示器未唤醒')
        for args in [(),('offline',),('inactive',)]:
            self.assertEqual(probe(*args),'没有可用的活动显示区域')
    def test_normal_once(self):
        self.patch(await_ready=Mock(return_value=None),run_game=Mock(return_value={'issue':None}))
        for _ in range(2):c.execute(self.slot)
        c.run_game.assert_called_once()
        for mock in [c.investigate,c.notice,c.local_alert]:mock.assert_not_called()
    def test_blocked_once(self):
        self.patch(await_ready=Mock(return_value='需要本人解锁'),run_game=Mock())
        for _ in range(2):c.execute(self.slot)
        c.run_game.assert_not_called()
        c.notice.assert_called_once()
        c.investigate.assert_called_once()
    def test_missed(self):
        self.patch(run_game=Mock())
        c.now.return_value+=dt.timedelta(minutes=12)
        c.execute(self.slot)
        c.run_game.assert_not_called()
        c.notice.assert_called_once_with('错过启动时段')
        c.investigate.assert_called_once()
    def test_push_issue(self):
        self.patch(await_ready=Mock(return_value=None),run_game=Mock(return_value={'issue':'QQ 推送回执异常','result':'x'}))
        for _ in range(2):c.execute(self.slot)
        c.run_game.assert_called_once()
        c.investigate.assert_called_once()
        c.notice.assert_not_called()
    def test_review(self):
        ok=dict(delivery='QQ 已受理',exception=False)
        self.assertIsNone(c.inspect_result(0,ok,True))
        for params in [(5,ok,True),(0,{},True),(0,ok,False),(0,dict(ok,exception=True),True),(0,dict(ok,delivery='等待回执'),True)]:
            self.assertTrue(c.inspect_result(*params))
    def test_only_one_diagnosis(self):
        self.patch(investigate=REAL, CODEX=Path('/nonexistent'))
        (self.tmp/'exception.txt').write_text('test')
        with patch.object(c.sp,'Popen',side_effect=OSError) as call:
            c.investigate('test','test')
            c.investigate('test','test')
            call.assert_called_once()

    def test_user_stop(self):
        (self.tmp/'20240106-0800.stop').touch()
        self.patch(run_game=Mock())
        c.execute(self.slot)
        c.run_game.assert_not_called()
        c.investigate.assert_not_called()
        c.notice.assert_not_called()
    def test_manual(self):
        self.patch(MANUAL=True,check=Mock(return_value="已有原神窗口，未接管"),run_game=Mock())
        c.execute(self.slot)
        self.assertTrue((self.tmp/'20240106-080000-manual.json').exists())
        c.run_game.assert_not_called()
        c.investigate.assert_not_called()
        c.notice.assert_not_called()
    def test_manual_busy(self):
        self.patch(MANUAL=True,ATTACHED=True)
        (self.tmp/'supervisor.py').touch()
        self.assertEqual(c.check(),'客户端正在运行其他任务')
REAL=c.investigate
if __name__=='__main__':unittest.main()
