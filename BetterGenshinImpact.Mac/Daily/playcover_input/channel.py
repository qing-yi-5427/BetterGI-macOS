# 来自 qing-yi-5427/UnideskInput v1.0.6-dual.1 integration/channel.py，见 LICENSE.UnideskInput。
"""独占一款游戏的输入流。无全局键鼠依赖，任何通信错误都直接关停本通道。"""

from __future__ import annotations

import os
import secrets
import socket
import struct
import threading
import time
from dataclasses import dataclass
from pathlib import Path

TAG = 0x3149504D
REQUEST = struct.Struct("<6iq")
REPLY = struct.Struct("<12i")
STATUS, KEY, BUTTON, POS, DELTA, SCROLL, RESET = range(7)
KEYS = {c: ord(c) for c in "abcdefghijklmnopqrstuvwxyz0123456789-=[]\\;',./\x60"}
KEYS.update(
    {
        "esc": 27,
        "escape": 27,
        "space": 32,
        "enter": 13,
        "return": 13,
        "backspace": 8,
        "tab": 9,
        "up": 273,
        "down": 274,
        "right": 275,
        "left": 276,
        "alt": 308,
        "ctrl": 306,
        "shift": 304,
        "lshift": 304,
        "lctrl": 306,
        "lalt": 308,
        "rshift": 303,
        "rctrl": 305,
        "ralt": 307,
        "delete": 127,
    }
)
KEYS.update({f"f{i}": 281 + i for i in range(1, 13)})
BUTTONS = {"left": 0, "right": 1, "middle": 2}


@dataclass(frozen=True)
class Status:
    width: int
    height: int
    flags: int
    ticks: int
    held_keys: int
    held_buttons: int
    x: int
    y: int


class LocalChannel:
    def __init__(self, bundle: str, tag: int) -> None:
        self.tag = tag
        self.directory = (
            Path.home()
            / "Library/Containers"
            / bundle
            / "Data/tmp"
            / ("pi-" + secrets.token_hex(12))
        )
        self.path = self.directory / "in"
        self.peer: socket.socket | None = None
        self.listener: socket.socket | None = None
        self.lock = threading.RLock()
        self.seq = 0
        self.owns_dir = False
        self.last_tick = -1
        self.changed_at = 0.0

    def listen(self) -> dict[str, str]:
        if (
            len(os.fsencode(self.path)) >= 104
            or self.directory.parent.resolve() != self.directory.parent
            or not self.directory.parent.is_dir()
        ):
            raise RuntimeError(
                "请先手动运行游戏一次，检查游戏临时目录及 macOS 用户目录长度"
            )
        self.directory.mkdir(0o700)
        self.owns_dir = True
        self.listener = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.listener.bind(str(self.path))
        os.chmod(self.path, 0o600)
        self.listener.listen(1)
        self.listener.setblocking(False)
        return {"MHY_LOCAL_SOCKET": str(self.path), "MHY_LOCAL_OWNER": str(os.getpid())}

    def accept(self, pid: int) -> bool:
        try:
            peer, _ = self.listener.accept()
        except BlockingIOError:
            return False
        try:
            # Darwin <sys/un.h> SOL_LOCAL and LOCAL_PEERPID.
            if peer.getsockopt(0, 2) != pid:
                raise PermissionError("拒绝非本次游戏进程的连接")
            peer.settimeout(2)
            self.peer = peer
            self.clear_endpoint()
            return True
        except BaseException:
            peer.close()
            raise

    def clear_endpoint(self) -> None:
        if self.listener is not None:
            self.listener.close()
            self.listener = None
        if self.owns_dir:
            self.path.unlink(missing_ok=True)
            self.directory.rmdir()
            self.owns_dir = False

    def call(self, op: int = STATUS, a: int = 0, b: int = 0) -> Status:
        with self.lock:
            peer = self.peer
            if peer is None:
                raise ConnectionError("输入通道已断开")
            self.seq += 1
            try:
                deadline = time.monotonic_ns() // 1_000_000 + (
                    1500 if op in (STATUS, RESET) else 500
                )
                peer.sendall(REQUEST.pack(TAG, self.tag, self.seq, op, a, b, deadline))
                data = b""
                while len(data) < REPLY.size:
                    chunk = peer.recv(REPLY.size - len(data))
                    if not chunk:
                        raise ConnectionError("游戏端已退出输入通道")
                    data += chunk
                magic, target, seq, code, *values = REPLY.unpack(data)
                if (magic, target, seq) != (TAG, self.tag, self.seq) or code:
                    raise ValueError(f"输入未确认 seq={seq} tag={target} code={code}")
                state = Status(*values)
                if state.ticks != self.last_tick:
                    self.last_tick = state.ticks
                    self.changed_at = time.monotonic()
                return state
            except BaseException:
                self.close()
                raise

    def close(self) -> None:
        with self.lock:
            if self.peer is not None:
                self.peer.close()
                self.peer = None
            self.clear_endpoint()
