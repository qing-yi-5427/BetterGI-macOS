"""按进程和窗口编号截图。不会读取整个桌面。"""

from __future__ import annotations

import ctypes as C
from pathlib import Path

import cv2
import numpy as np
import Quartz as Q


def windows(pid: int, wid: int = 0) -> dict[int, tuple[int, int]]:
    option = (
        Q.kCGWindowListOptionIncludingWindow
        if wid
        else Q.kCGWindowListOptionOnScreenOnly
    )
    result = {}
    for record in Q.CGWindowListCopyWindowInfo(option, wid) or []:
        if (
            int(record[Q.kCGWindowOwnerPID]) != pid
            or int(record[Q.kCGWindowLayer]) != 0
        ):
            continue
        if (
            not record.get(Q.kCGWindowIsOnscreen, False)
            or float(record.get(Q.kCGWindowAlpha, 0)) < 0.9
        ):
            continue
        size = record[Q.kCGWindowBounds]
        w, h = int(size["Width"]), int(size["Height"])
        if w >= 480 and h >= 270 and abs(h - w * 9 / 16) <= 72:
            result[int(record[Q.kCGWindowNumber])] = (w, h)
    return result


class SCKCapture:
    def __init__(self, wid: int) -> None:
        self.lib = C.CDLL(
            str(Path(__file__).resolve().parents[3] / "MacOS/libBgiWindowOnly.dylib")
        )
        i, p = C.c_int32, C.c_void_p
        out = C.POINTER(i)

        def func(name, result, *args):
            f = getattr(self.lib, "bgi_mac_capture_" + name)
            f.argtypes, f.restype = list(args), result
            return f

        create = func("create", p, C.c_uint32, i, i)
        start = func("start", i, p)
        self.destroy = func("destroy", None, p)
        self.get = func("get_frame", i, p, p, i, out, out, out)
        self.size = func("get_frame_size", i, p, out, out)
        self.buf = np.empty(4096 * 2304 * 4, np.uint8)
        self.handle = create(wid, 20, 1)
        if not self.handle or start(self.handle) != 1:
            self.close()
            raise RuntimeError("BetterGI 单窗口捕获启动失败")

    def read(self) -> np.ndarray | None:
        if not self.handle:
            return None
        w, h, stride = C.c_int32(), C.c_int32(), C.c_int32()
        ret = self.get(
            self.handle,
            self.buf.ctypes.data,
            self.buf.nbytes,
            C.byref(w),
            C.byref(h),
            C.byref(stride),
        )
        if ret == 0:
            return None
        if ret != 1 or not (
            0 < 4 * w.value <= stride.value
            and 0 < stride.value * h.value <= self.buf.nbytes
        ):
            raise RuntimeError("单窗口帧大小异常")
        return (
            self.buf[: h.value * stride.value]
            .reshape(h.value, stride.value)[:, : w.value * 4]
            .reshape(h.value, w.value, 4)[:, :, :3]
            .copy()
        )

    def live(self) -> bool:
        w, h = C.c_int32(), C.c_int32()
        return bool(
            self.handle
            and self.size(self.handle, C.byref(w), C.byref(h)) == 1
            and w.value > 0
            and h.value > 0
        )

    def close(self) -> None:
        if self.handle:
            self.destroy(self.handle)
            self.handle = None


def normalise(img: np.ndarray | None, *, original_gi: bool = False) -> np.ndarray:
    if img is None or img.ndim != 3 or img.shape[2] != 3:
        raise RuntimeError("单窗口没有画面")
    h, w = img.shape[:2]
    if w < 480 or abs(w / h - 16 / 9) > 0.04:
        raise RuntimeError(f"单窗口内容比例异常 {w}x{h}")
    if (w, h) == (1920, 1080):
        return img
    return cv2.resize(
        img,
        (1920, 1080),
        interpolation=cv2.INTER_AREA
        if w > 1920
        else (cv2.INTER_CUBIC if original_gi else cv2.INTER_LINEAR),
    )
