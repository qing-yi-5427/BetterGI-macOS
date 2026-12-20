"""只读检查BetterGI 客户端所处图形会话，不截图、不发送任何键鼠事件。"""
import json,ctypes
import Quartz as q
from AppKit import NSWorkspace,NSScreen
s=q.CGSessionCopyCurrentDictionary() or {}
apps={str(x.bundleIdentifier()) for x in NSWorkspace.sharedWorkspace().runningApplications()}
# 启动只检查图形会话可用性。游戏启动后按实际内容区域和捕获帧验证输入。
ids=[x.deviceDescription()['NSScreenNumber'] for x in NSScreen.screens()]
online=[i for i in ids if q.CGDisplayIsOnline(i)]
awake=[i for i in online if not q.CGDisplayIsAsleep(i)]
compatible=any(q.CGDisplayIsActive(i) for i in awake)
state=dict(unlocked=bool(s.get('kCGSSessionOnConsoleKey') and not s.get('CGSSessionScreenIsLocked',False)),
           asleep=bool(online) and not awake,compatible=compatible,
           screen=bool(q.CGPreflightScreenCaptureAccess()),ax=bool(ctypes.CDLL("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices").AXIsProcessTrusted()),
           idle=int(q.CGEventSourceSecondsSinceLastEventType(q.kCGEventSourceStateCombinedSessionState,q.kCGAnyInputEventType)),
           gi='com.miHoYo.Yuanshen' in apps)
print(json.dumps(state))
