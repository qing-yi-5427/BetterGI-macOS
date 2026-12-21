"""使用两个本地端点测试进程、标签、回执及断流保护。"""

import os
import socket
import sys
import tempfile
import threading
import unittest
from pathlib import Path

sys.path.insert(
    0, str(Path(__file__).resolve().parents[2] / "BetterGenshinImpact.Mac/Daily")
)
from playcover_input.channel import KEY, POS, REPLY, REQUEST, LocalChannel


class ChannelTest(unittest.TestCase):
    def opened(self):
        tmp = tempfile.TemporaryDirectory(dir="/tmp")
        self.addCleanup(tmp.cleanup)
        ch = LocalChannel("unittest", 1)
        ch.directory = Path(tmp.name).resolve() / "test"
        ch.path = ch.directory / "in"
        ch.listen()
        self.addCleanup(ch.close)
        self.assertEqual(ch.directory.stat().st_mode & 0o777, 0o700)
        self.assertEqual(ch.path.stat().st_mode & 0o777, 0o600)
        other = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.addCleanup(other.close)
        other.connect(str(ch.path))
        return ch, other

    def test_other_pid(self):
        ch, other = self.opened()
        with self.assertRaises(PermissionError):
            ch.accept(os.getpid() + 1)
        self.assertIsNone(ch.peer)

    def test_live(self):
        ch, peer = self.opened()
        self.assertTrue(ch.accept(os.getpid()))
        self.assertFalse(ch.directory.exists())

        def server():
            for i in range(2):
                data = peer.recv(REQUEST.size, socket.MSG_WAITALL)
                magic, tag, seq, op, a, b, stamp = REQUEST.unpack(data)
                reply = REPLY.pack(
                    magic, tag + i, seq, 0, 1920, 1080, 3, 10, 0, 0, a, b
                )
                peer.sendall(reply[:8])
                peer.sendall(reply[8:])

        t = threading.Thread(target=server)
        t.start()
        self.assertEqual(ch.call(POS, 680, 207).x, 680)
        with self.assertRaises(ValueError):
            ch.call(KEY, 119, 1)
        t.join(1)
        self.assertIsNone(ch.peer)

    def test_disconnect(self):
        ch, peer = self.opened()
        self.assertTrue(ch.accept(os.getpid()))
        peer.close()
        with self.assertRaises(OSError):
            ch.call()
        self.assertIsNone(ch.peer)


if __name__ == "__main__":
    unittest.main()
