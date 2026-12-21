"""无游戏、无桌面事件的后台会话回归。"""

import sys
from pathlib import Path
from types import SimpleNamespace
from unittest import TestCase, main
from unittest.mock import Mock, patch

import numpy as np

sys.path.insert(
    0, str(Path(__file__).resolve().parents[2] / "BetterGenshinImpact.Mac/Daily")
)
from playcover_input.bridge import dispatch
from playcover_input.capture import normalise
from playcover_input.channel import BUTTON, KEY, POS, RESET, STATUS
from playcover_input.runtime import Game


class Guards(TestCase):
    def test_disabled_input(self):
        game = Game()
        game.guard = Mock()
        game.ch = Mock()
        game.cap = Mock()
        game.cap.live.return_value = True
        game.ch.changed_at = float("inf")
        state = SimpleNamespace(width=1920, height=1080, flags=11, ticks=8)
        game.ch.call.return_value = state
        with self.assertRaises(RuntimeError):
            game.move(3, 4)
        game.ch.call.assert_called_once_with()
        state.flags = 1
        with self.assertRaises(RuntimeError):
            game.move(3, 4)
        state.flags, state.width = 7, 600
        with self.assertRaises(RuntimeError):
            game.press("m")
        state.width, game.ch.changed_at = 1920, 0
        with self.assertRaises(RuntimeError):
            game.press("m")
        self.assertTrue(all(not c.args for c in game.ch.call.call_args_list))

    def test_cleanup_does_not_take_over_foreign_process(self):
        game = Game()
        game.app = Mock()
        game.app.isTerminated.return_value = False
        game.launch_pending = True
        with patch("playcover_input.runtime.apps_for") as apps:
            with self.assertRaisesRegex(RuntimeError, "未完成进程握手"):
                game.close()
            game.app.terminate.assert_not_called()
            apps.assert_not_called()

    def test_startup_zoom(self):
        from playcover_input.runtime import StableWindow

        stable = StableWindow()
        self.assertIsNone(stable.accept({9: (954, 564)}, 0.0))
        self.assertIsNone(stable.accept({9: (960, 568)}, 0.1))
        self.assertIsNone(stable.accept({9: (960, 568)}, 1.0))
        self.assertEqual(stable.accept({9: (960, 568)}, 1.2), (9, (960, 568)))
        self.assertIsNone(stable.accept({9: (960, 568), 10: (960, 568)}, 1.3))
        self.assertIsNone(stable.accept({9: (960, 568)}, 1.4))
        self.assertIsNone(stable.accept({10: (960, 568)}, 2.6))

    def test_visibility_and_ownership(self):
        game = Game()
        game._validate_app = Mock()
        game.ch = Mock()
        game.pid, game.wid, game.bounds = 90, 110, (960, 568)
        with (
            patch("playcover_input.runtime.require_desktop"),
            patch("playcover_input.runtime.foreground", return_value=150),
            patch("playcover_input.runtime.windows") as windows,
        ):
            for value in ({}, {111: (960, 568)}, {110: (860, 510)}):
                windows.return_value = value
                with self.assertRaises(RuntimeError):
                    game.guard()
                self.assertTrue(game.suspended)
                windows.return_value = {110: (960, 568)}
                with self.assertRaisesRegex(RuntimeError, "已暂停"):
                    game.guard()
                game.suspended = False  # 下一种窗口状态模拟新会话。
            windows.return_value = {110: (960, 568)}
            game.guard()
            with patch("playcover_input.runtime.foreground", return_value=90):
                with self.assertRaises(RuntimeError):
                    game.guard()
                self.assertTrue(game.suspended)

    def test_suspended_session_can_only_release(self):
        game = Game()
        game.verified = game.suspended = True
        game.ch = Mock()
        game.press("w", False)
        game.ch.call.assert_called_once_with(KEY, ord("w"), 0)
        with self.assertRaisesRegex(RuntimeError, "已暂停"):
            game.press("w", True)
        self.assertEqual(game.ch.call.call_count, 1)

    def test_no_desktop_fallback(self):
        for im in [
            None,
            np.zeros((30, 30, 3), np.uint8),
            np.zeros((900, 1200, 3), np.uint8),
        ]:
            with self.assertRaises(RuntimeError):
                normalise(im)
        self.assertEqual(
            normalise(np.zeros((540, 960, 3), np.uint8)).shape, (1080, 1920, 3)
        )

    def test_stale_capture_no_click(self):
        from playcover_input.capture import SCKCapture

        game = Game()
        game.guard = Mock()
        game.ch = Mock()
        game.cap = Mock(spec=SCKCapture)
        game.cap.live.return_value = False
        with self.assertRaisesRegex(RuntimeError, "截图已经中断"):
            game.press("m")
        with self.assertRaisesRegex(RuntimeError, "截图已经中断"):
            game.click(960, 600)
        game.ch.call.assert_called_once_with(RESET)  # 故障后只允许松开所有按键

    def interrupted_game(self):
        from playcover_input.capture import SCKCapture

        game = Game()
        game.pid, game.wid, game.verified = 68, 83, True
        game.guard = Mock()
        game.ch = Mock()
        game.status = Mock(return_value=SimpleNamespace(held_keys=0, held_buttons=0))
        game.cap = Mock(spec=SCKCapture)
        game.cap.read.return_value = None
        game._await_frame = Mock(return_value=None)
        return game

    def test_reconnect_only_during_read(self):
        game = self.interrupted_game()
        first = game.cap
        frame = np.full((540, 960, 3), 121, dtype=np.uint8)
        game._await_frame.side_effect = [None, frame]
        second = Mock()
        second.live.return_value = True
        with (
            patch(
                "playcover_input.runtime.SCKCapture", return_value=second
            ) as reconnect,
            patch("playcover_input.runtime.emit"),
        ):
            image = game._recover_gi_frame()
            self.assertIs(image, frame)
            self.assertIs(game.cap, second)
            first.close.assert_called_once_with()
            reconnect.assert_called_once_with(83)
            self.assertFalse(game.suspended)
            self.assertGreaterEqual(game.guard.call_count, 4)
            game.ch.call.assert_not_called()

    def test_interruption_when_key_held_stops_input(self):
        for direct in (True, False):
            game = self.interrupted_game()
            game._held = direct
            if not direct:
                game.status.return_value.held_buttons = 1
            with self.assertRaises(RuntimeError):
                game.shot()
            self.assertTrue(game.suspended)
            game.ch.call.assert_called_once_with(RESET)
            game.cap.close.assert_not_called()

    def test_no_reconnect_after_window_change(self):
        game = self.interrupted_game()
        game.guard.side_effect = [None, None, RuntimeError("窗口改变")]
        with self.assertRaisesRegex(RuntimeError, "窗口改变"):
            game.shot()
        self.assertTrue(game.suspended)
        game.cap.close.assert_not_called()
        game.ch.call.assert_called_once_with(RESET)

    def test_reconnect_fails_closed(self):
        game = self.interrupted_game()
        with (
            patch("playcover_input.runtime.SCKCapture") as reconnect,
            patch("playcover_input.runtime.emit"),
        ):
            with self.assertRaisesRegex(RuntimeError, "未收到新画面"):
                game._recover_gi_frame()
            reconnect.assert_called_once_with(game.wid)
            self.assertTrue(game.suspended)
            game.ch.call.assert_called_once_with(RESET)
        game = self.interrupted_game()
        game.capture_restarts = [float("inf")] * 2
        with self.assertRaisesRegex(RuntimeError, "反复中断"):
            game.shot()
        game.cap.close.assert_not_called()
        game.ch.call.assert_called_once_with(RESET)

    def test_worker_refuses_invalid_requests(self):
        game = Game()
        game.guard = Mock()
        game.ch = Mock()
        with self.assertRaises(PermissionError):
            dispatch(game, STATUS, 0, 0)
        game.verified = True
        for request in [
            (KEY, 999, 1),
            (BUTTON, 3, 0),
            (POS, 1920, 0),
            (STATUS, 1, 0),
            (48, 0, 0),
        ]:
            with self.assertRaises(ValueError):
                dispatch(game, *request)
        game.ch.call.assert_not_called()

    def test_existing_process_never_taken_over(self):
        game = Game()
        game._launch = Mock()
        with (
            patch("playcover_input.runtime.apps_for", return_value=[Mock()]),
            patch("playcover_input.runtime.require_desktop"),
        ):
            with self.assertRaisesRegex(RuntimeError, "未接管"):
                game.start()
        game._launch.assert_not_called()
        self.assertIsNone(game.app)

    def test_published_binary_version(self):
        import tempfile

        from playcover_input.installed import supported_plugin

        with tempfile.TemporaryDirectory() as d:
            path = Path(d).resolve() / "UnideskInput.dylib"
            self.assertFalse(supported_plugin(path))
            path.write_bytes(bytes.fromhex("cffaedfe0c000001") + bytes(350000))
            self.assertFalse(supported_plugin(path))


if __name__ == "__main__":
    main()
