"""在同一 macOS 登录会话中管理互相独立的游戏后台输入和图像。"""

from __future__ import annotations

import threading
import time
from pathlib import Path
from typing import Any

import AppKit as A
import Foundation as F
import numpy as np
import Quartz as Q

from playcover_input.capture import SCKCapture, normalise, windows
from playcover_input.channel import (
    BUTTON,
    BUTTONS,
    DELTA,
    KEY,
    KEYS,
    POS,
    RESET,
    SCROLL,
    LocalChannel,
    Status,
)
from playcover_input.installed import Installed

cancel_request = threading.Event()


def request_cancel(*_: object) -> None:
    # LaunchServices 的回调可能还没返回，此时须先拿到本轮启动的进程标识。
    cancel_request.set()


def checkpoint() -> None:
    if cancel_request.is_set():
        raise KeyboardInterrupt()


def emit(*args: object) -> None:
    print(time.strftime("%H:%M:%S"), *args, flush=True)


def pump(delay: float = 0.02) -> None:
    if threading.current_thread() is not threading.main_thread():
        time.sleep(delay)
        return
    with __import__("objc").autorelease_pool():
        F.NSRunLoop.currentRunLoop().runUntilDate_(
            F.NSDate.dateWithTimeIntervalSinceNow_(delay)
        )


def foreground() -> int:
    app = A.NSWorkspace.sharedWorkspace().frontmostApplication()
    return int(app.processIdentifier()) if app else 0


def display_ready() -> bool:
    d = Q.CGSessionCopyCurrentDictionary()
    return bool(
        d
        and d.get("kCGSSessionOnConsoleKey")
        and not d.get("CGSSessionScreenIsLocked")
        and not Q.CGDisplayIsAsleep(Q.CGMainDisplayID())
    )


def require_desktop() -> None:
    checkpoint()
    if not display_ready() or not Q.CGPreflightScreenCaptureAccess():
        raise RuntimeError("需要亮屏、登录会话已解锁且能读取游戏窗口")


def apps_for(bundle: str) -> list[Any]:
    return list(A.NSRunningApplication.runningApplicationsWithBundleIdentifier_(bundle))


class StableWindow:
    """启动时窗口有缩放动画，等同一游戏窗口的大小连续稳定后才绑定。"""

    def __init__(self) -> None:
        self.candidate: tuple[int, tuple[int, int]] | None = None
        self.since = 0.0

    def accept(
        self, visible: dict[int, tuple[int, int]], now: float
    ) -> tuple[int, tuple[int, int]] | None:
        latest = next(iter(visible.items())) if len(visible) == 1 else None
        if latest != self.candidate or latest is None:
            self.candidate = latest
            self.since = now
            return None
        if now - self.since >= 1.0:
            return latest
        return None


class Game:
    def __init__(self) -> None:
        self.name = "gi"
        self.verified = False
        self.package = Installed()
        self.ch = LocalChannel(self.package.bundle, self.package.tag)
        self.app: Any = None
        self.cap: SCKCapture | None = None
        self.pid = self.wid = 0
        self.bounds: tuple[int, int] | None = None
        self.suspended = False
        self.cancelled: threading.Event | None = None
        self.launch_pending = False
        self.intent = threading.RLock()
        self.stop = threading.Event()
        self.beat: threading.Thread | None = None
        self.capture_restarts: list[float] = []
        self._held = False

    def _validate_app(self) -> None:
        app = self.app
        if (
            not app
            or app.isTerminated()
            or not app.bundleURL()
            or int(app.processIdentifier()) != self.pid
            or str(app.bundleIdentifier()) != self.package.bundle
            or Path(str(app.bundleURL().path())) != self.package.app
        ):
            raise RuntimeError(f"{self.name} 进程归属改变或进程已经退出")

    def _launch(self, dst: Path, env: dict[str, str]) -> None:
        if apps_for(self.package.bundle):
            raise RuntimeError("已有同名进程")
        cfg = A.NSWorkspaceOpenConfiguration.configuration()
        cfg.setActivates_(False)
        cfg.setAddsToRecentItems_(False)
        cfg.setEnvironment_(env)
        cfg.setPromptsUserIfNeeded_(False)
        result: list[tuple[Any, Any]] = []
        url = F.NSURL.fileURLWithPath_isDirectory_(str(dst), True)
        self.launch_pending = True
        A.NSWorkspace.sharedWorkspace().openApplicationAtURL_configuration_completionHandler_(
            url, cfg, lambda app, error: result.append((app, error))
        )
        end = time.monotonic() + 45
        while not result and time.monotonic() < end:
            pump(0.04)
        if not result:
            raise TimeoutError("系统未确认游戏启动")
        self.launch_pending = False
        app, err = result[0]
        if err or not app:
            raise RuntimeError(f"启动未成功 {err}")
        self.app = app
        self.pid = int(app.processIdentifier())
        self._validate_app()
        emit(self.name, "started", self.pid, "front-game", self.pid == foreground())

    def _timing(self) -> None:
        if self.cancelled is not None and self.cancelled.is_set():
            raise RuntimeError("用户或本机任务请求停止")
        checkpoint()

    def start(self) -> None:
        require_desktop()
        if apps_for(self.package.bundle):
            raise RuntimeError("同款游戏已经运行，未接管")
        dst = self.package.prepare()
        require_desktop()
        self._timing()
        self._launch(dst, self.ch.listen())
        checkpoint()
        ready = False
        stable = StableWindow()
        end = time.monotonic() + 90
        last_log = 0
        while time.monotonic() < end:
            self._validate_app()
            require_desktop()
            self._timing()
            if not ready:
                ready = self.ch.accept(self.pid)
                if ready:
                    self.verified = True
                    emit(self.name, "verified peer", self.pid)
            visible = windows(self.pid)
            choice = stable.accept(visible, time.monotonic()) if ready else None
            if choice:
                self.wid, self.bounds = choice
                break
            if time.monotonic() - last_log >= 6:
                last_log = time.monotonic()
                emit("等待游戏窗口稳定" if ready else "等待双模式插件连接")
            pump(0.1)
        else:
            raise TimeoutError("没有找到唯一匹配的游戏窗口和输入连接")
        self.cap = SCKCapture(self.wid)
        self.guard()
        self.status()
        self.beat = threading.Thread(target=self._heartbeat, daemon=True)
        self.beat.start()

    def _heartbeat(self) -> None:
        import objc

        # 加载期间只在按住按键时发送心跳，避免阻塞渲染线程。
        with objc.autorelease_pool():
            while not self.stop.wait(0.25):
                with objc.autorelease_pool():
                    try:
                        if self.ch.peer is None:
                            self.suspended = True
                            return
                        held = self._held
                        if (
                            self.suspended
                            or not display_ready()
                            or self.pid == foreground()
                            or (
                                held
                                and windows(self.pid, self.wid)
                                != {self.wid: self.bounds}
                            )
                            or (held and (self.cap is None or not self.cap.live()))
                        ):
                            self.suspended = True
                            self.reset()
                            emit(
                                self.name,
                                "停止输入，用户接管、窗口或采集发生变化，或本轮已中断",
                            )
                            return
                        if held:
                            self.ch.call()
                    except Exception as ex:
                        emit(self.name, "输入心跳停止", ex)
                        self.suspended = True
                        self.ch.close()
                        return

    def guard(self) -> None:
        if self.suspended or self.stop.is_set() or self.ch.peer is None:
            raise RuntimeError(f"{self.name} 已暂停")
        self._timing()
        require_desktop()
        self._validate_app()
        if foreground() == self.pid:
            self.suspended = True
            raise RuntimeError(f"{self.name} 位于前台，停止控制")
        if windows(self.pid, self.wid) != {self.wid: self.bounds}:
            self.suspended = True
            raise RuntimeError(f"{self.name} 窗口已隐藏、最小化、调整大小或变更归属")

    def status(self) -> Status:
        self._validate_app()
        return self.ch.call()

    def _send(self, op: int, a: int = 0, b: int = 0) -> Status:
        # 窗口失效后只允许在已经验证的同一连接上松开按键。连接断开由插件释放。
        if op in (KEY, BUTTON) and not b and self.verified:
            state = self.ch.call(op, int(a), 0)
            self._held = bool(state.held_buttons or state.held_keys)
            return state
        self.guard()
        if self.cap is None or not self.cap.live():
            raise RuntimeError("原神截图已经中断或超过 1.5 秒没有新画面")
        now = self.ch.call()
        if now.ticks <= 0 or time.monotonic() - self.ch.changed_at > 1.0:
            raise RuntimeError("未检测到近期渲染回调")
        if now.height < 64 or abs(now.width / now.height - 16 / 9) > 0.045:
            raise RuntimeError(f"游戏渲染尺寸异常 {now.width}x{now.height}")
        if not (now.flags & (1 if op == KEY else 2)):
            raise RuntimeError("游戏当前没有开放对应输入")
        if op == POS and now.flags & 8:
            raise RuntimeError("当前为视角锁定模式，拒绝绝对坐标点击")
        state = self.ch.call(op, int(a), int(b))
        self._held = bool(state.held_buttons or state.held_keys)
        return state

    def reset(self) -> Status:
        self._held = False
        return self.ch.call(RESET)

    def press(self, key: str, down: bool = True) -> Status:
        with self.intent:
            return self._send(KEY, KEYS[key.lower()], int(down))

    def button(self, button: str = "left", down: bool = True) -> Status:
        with self.intent:
            return self._send(BUTTON, BUTTONS[button], int(down))

    def move(self, x: int, y: int) -> Status:
        with self.intent:
            return self._send(POS, int(x), int(y))

    def delta(self, dx: int, dy: int) -> Status:
        with self.intent:
            return self._send(DELTA, int(dx), int(dy))

    def scroll(self, y: int, x: int = 0) -> Status:
        with self.intent:
            return self._send(SCROLL, int(x), int(y))

    def tap(self, key: str, seconds: float = 0.13) -> Status:
        with self.intent:
            try:
                self.press(key)
                pump(seconds)
                return self.press(key, False)
            except BaseException:
                if self.ch.peer:
                    self.reset()
                raise

    def click(
        self, x: int, y: int, button: str = "left", duration: float = 0.12
    ) -> Status:
        with self.intent:
            try:
                self.move(x, y)
                pump(0.08)
                position = self.status()
                if position.x != x or position.y != y or position.flags & 8:
                    raise RuntimeError("独立指针位置或视角模式发生变化，取消点击")
                self.button(button)
                pump(duration)
                return self.button(button, False)
            except BaseException:
                if self.ch.peer:
                    self.reset()
                raise

    def drag(
        self,
        x: int,
        y: int,
        x2: int,
        y2: int,
        duration: float = 0.5,
        press_wait: float = 0.08,
        release_wait: float = 0.08,
    ) -> Status:
        with self.intent:
            try:
                self.move(x, y)
                pump(0.06)
                self.button()
                pump(press_wait)
                n = max(3, int(duration * 30))
                for i in range(1, n + 1):
                    pump(duration / n)
                    self.move(round(x + (x2 - x) * i / n), round(y + (y2 - y) * i / n))
                pump(release_wait)
                return self.button(down=False)
            except BaseException:
                if self.ch.peer:
                    self.reset()
                raise

    def _await_frame(self, timeout: float) -> np.ndarray | None:
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            pump(0.05)
            self.guard()
            image = self.cap.read()
            if image is not None:
                return image
        return None

    def _recover_gi_frame(self) -> np.ndarray:
        """只在读取图像时重建原流。绝不重新投递按键，也不寻找其他窗口。"""
        try:
            self.guard()
            if not self.verified or not self.wid or self._held:
                raise RuntimeError("截图中断且有操作未完成或窗口归属不明")
            state = self.status()
            if state.held_keys or state.held_buttons:
                raise RuntimeError("截图中断时检测到按键，停止本轮")
            # 首帧尚未送达或短时间卡顿时，先给原流一次自行恢复的机会。
            image = self._await_frame(0.25)
            if image is not None:
                return image
            now = time.monotonic()
            if len(self.capture_restarts) >= 6 or (
                len(self.capture_restarts) >= 2 and now - self.capture_restarts[-2] < 60
            ):
                raise RuntimeError("原神单窗口截图反复中断，停止本轮")
            self.capture_restarts.append(now)
            self.guard()
            emit("原神截图中断，仅重新连接本轮窗口", self.wid)
            self.cap.close()
            self.guard()
            self.cap = SCKCapture(self.wid)
            self.guard()
            image = self._await_frame(2.0)
            if image is None or not self.cap.live():
                raise RuntimeError("重新连接原神窗口后未收到新画面")
            self.guard()
            emit("原神截图已恢复，窗口及进程未变", self.wid, self.pid)
            return image
        except BaseException:
            self.suspended = True
            if self.verified and self.ch.peer:
                self.reset()
            raise

    def shot(self) -> np.ndarray:
        # 整轮复用同一条窗口流，读帧时中断才允许重建。
        with self.intent:
            self.guard()
            image = self.cap.read()
            if image is None:
                image = self._recover_gi_frame()
            self.guard()
            return normalise(image, original_gi=True)

    def close(self, *, retain: bool = False) -> None:
        self.stop.set()
        # LaunchServices 可能返回刚由用户启动的同一应用。只有收到本轮专用连接才拥有退出权。
        if self.app is not None and self.ch.listener and not self.verified:
            end = time.monotonic() + 15
            try:
                while time.monotonic() < end and not self.app.isTerminated():
                    if self.ch.accept(self.pid):
                        self.verified = True
                        break
                    pump(0.1)
            except (OSError, ValueError):
                pass
        if self.beat:
            self.beat.join(2.2)
        if self.ch.peer:
            try:
                self.reset()
            except Exception as exc:
                emit(self.name, "release", exc)
        self.ch.close()
        if self.cap:
            self.cap.close()
            self.cap = None
        if not self.verified:
            if (
                self.app is not None and not self.app.isTerminated()
            ) or self.launch_pending:
                raise RuntimeError("未完成进程握手，已保留未确认归属的游戏")
            return
        if retain:
            emit(self.name, "已松开输入并保留游戏。手动游玩请先退出再打开。")
            return
        if self.app is not None and not self.app.isTerminated():
            self._validate_app()
            if self.suspended and foreground() == self.pid:
                emit("已停止输入，仅退出本轮由助手启动的游戏。手动游戏请使用正常入口。")
            self.app.terminate()
            end = time.monotonic() + 15
            while not self.app.isTerminated() and time.monotonic() < end:
                pump(0.1)
            if not self.app.isTerminated():
                raise RuntimeError(f"未能核实本轮游戏退出，已保留 {self.package.app}")
            emit(self.name, "exited", self.pid)
        if self.launch_pending or any(
            app.bundleURL() and Path(str(app.bundleURL().path())) == self.package.app
            for app in apps_for(self.package.bundle)
        ):
            raise RuntimeError(f"本轮进程未确认退出，已保留 {self.package.app}")
