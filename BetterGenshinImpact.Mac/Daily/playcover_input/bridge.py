"""由 BetterGI 自带的一条龙监督程序管理，不接收桌面输入，不建立任何常驻服务。"""

from __future__ import annotations

import socket
import struct
import subprocess
import threading
from contextlib import contextmanager
from pathlib import Path

import objc

from playcover_input.channel import BUTTON, DELTA, KEY, KEYS, POS, RESET, SCROLL, STATUS
from playcover_input.runtime import Game, emit, pump

CALL = struct.Struct("<iii")
ACK = struct.Struct("<iiii")
FRAME = 10
HERE = Path(__file__).resolve().parents[1]


def dispatch(game: Game, op: int, a: int, b: int):
    if game.name != "gi" or not game.verified:
        raise PermissionError("原神进程未完成验证")
    if op in (STATUS, FRAME) and not (a or b):
        game.guard()
        return game.status()
    if op == RESET and not (a or b):
        return game.reset()
    if op == KEY and a in KEYS.values() and b in (0, 1):
        return game._send(op, a, b)
    if op == BUTTON and a in (0, 1, 2) and b in (0, 1):
        return game._send(op, a, b)
    if op == POS and 0 <= a < 1920 and 0 <= b < 1080:
        return game.move(a, b)
    if op in (DELTA, SCROLL) and max(abs(a), abs(b)) <= 4096:
        return game._send(op, a, b)
    raise ValueError("拒绝不支持的助手操作")


def serve(conn: socket.socket, game: Game, failures: list[str]) -> None:
    try:
        with conn:
            while True:
                data = conn.recv(CALL.size, socket.MSG_WAITALL)
                if not data:
                    return
                if len(data) != CALL.size:
                    raise ConnectionError("原神助手指令被截断")
                with objc.autorelease_pool():
                    op, a, b = CALL.unpack(data)
                    with game.intent:
                        state = dispatch(game, op, a, b)
                    frame = game.shot() if op == FRAME else None
                    if frame is not None and (
                        frame.shape != (1080, 1920, 3)
                        or frame.dtype.name != "uint8"
                        or not frame.flags.c_contiguous
                    ):
                        raise ValueError("原神帧异常")
                    conn.sendall(ACK.pack(0, state.flags, state.x, state.y))
                    if frame is not None:
                        conn.sendall(memoryview(frame).cast("B"))
    except Exception as exc:
        failures.append(f"{type(exc).__name__} {exc}")
    finally:
        try:
            if game.ch.peer:
                game.reset()
        except Exception as exc:
            failures.append(f"松键失败 {exc}")


class DailyGI:
    def __init__(self):
        self.game = Game()
        self.started = False
        self.closed = False

    def open(self):
        self.game.start()
        self.started = True
        emit("原神已绑定后台输入和窗口截图", self.game.pid, self.game.wid)

    def close(self, retain=False):
        if self.closed:
            return
        self.closed = True
        self.game.close(retain=retain and self.started)

    def poll(self):
        pump(0.004)
        if self.started and not self.closed:
            self.game.guard()
            if self.game.ch.peer is None:
                raise RuntimeError("原神连接已断开")

    @contextmanager
    def worker(self, name: str, env: dict[str, str]):
        self.poll()
        parent, child = socket.socketpair()
        errors = []
        fd = child.fileno()
        command = [HERE / "run.sh", "daily", name]
        env = dict(
            env,
            MHY_GI_FD=str(fd),
            MHY_GI_WINDOW=str(self.game.wid),
            MHY_GI_PID=str(self.game.pid),
        )
        with parent, child:
            proc = subprocess.Popen(
                command,
                env=env,
                pass_fds=(fd,),
                stdin=subprocess.DEVNULL,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
            )
            child.close()
            thread = threading.Thread(
                target=serve, args=(parent, self.game, errors), daemon=True
            )
            thread.start()
            try:
                yield proc
            finally:
                if proc.poll() is None:
                    proc.terminate()
                    try:
                        proc.wait(timeout=4)
                    except subprocess.TimeoutExpired:
                        proc.kill()
                        proc.wait()
                if proc.stdout is not None:
                    proc.stdout.close()
                thread.join(3)
                if thread.is_alive():
                    parent.shutdown(socket.SHUT_RDWR)
                    thread.join(3)
                if thread.is_alive() or errors:
                    raise RuntimeError("原神后台输入已停止 " + " ".join(errors))
