"""离线测试旧包迁移和安装保护，不读取登录钥匙串或真实的用户目录。"""
from pathlib import Path
from tempfile import TemporaryDirectory
import importlib.util
import os
import subprocess
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location(
    "mac_bundle", Path(__file__).resolve().parents[2] / "Build/Scripts/mac_bundle.py")
bundle = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bundle)


class BundleTests(unittest.TestCase):
    """使用临时数据覆盖迁移、冲突与异常回滚。"""

    def setUp(self):
        """创建两份最小模拟应用。"""
        scratch = TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        root = Path(scratch.name)
        self.old, self.new, self.data = root / "old", root / "new", root / "data"
        self.mac = self.old / "Contents/MacOS"
        self.new.mkdir()
        for name in ("User/config.json", "User/AutoPathing/route.json", "log/client.log"):
            file = self.mac / name
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text(name)

    def test_repeated_migration(self):
        """迁移覆盖全部旧目录，可重复且不会改变旧包。"""
        for _ in range(2):
            bundle.migrate(self.old, self.data)
        for file in self.mac.rglob("*"):
            if file.is_file():
                self.assertEqual(file.read_bytes(), (self.data / file.relative_to(self.mac)).read_bytes())

    def test_conflict(self):
        """遇到同名不同内容时保留双方。"""
        config = self.data / "User/config.json"
        config.parent.mkdir(parents=True)
        config.write_text("existing")
        with self.assertRaises(FileExistsError):
            bundle.migrate(self.old, self.data)
        self.assertEqual(config.read_text(), "existing")
        self.assertFalse((self.data / "log").exists())

    def test_link(self):
        """外部链接不应被用作写入目标。"""
        self.data.mkdir()
        (self.data / "User").symlink_to(self.new)
        with self.assertRaises(ValueError):
            bundle.migrate(self.old, self.data)
        self.assertFalse(list(self.new.iterdir()))

    @patch.object(bundle, "requirement", return_value='cdhash H"00"')
    @patch.object(bundle, "verify")
    def test_legacy_opt_in(self, verify, requirement):
        """临时签名升级需要明确确认。"""
        with patch.dict(os.environ, {"BGI_MIGRATE_ADHOC": "0"}), self.assertRaises(ValueError):
            bundle.install(self.new, self.old, self.data)
        self.assertFalse(self.data.exists())

    @patch.object(bundle, "requirement", return_value="old requirement")
    @patch.object(bundle, "verify")
    @patch.object(bundle, "swap")
    def test_signer_change(self, swap, verify, requirement):
        """旧签名要求不匹配时，在迁移前拒绝替换。"""
        verify.side_effect = [None, subprocess.CalledProcessError(1, "codesign")]
        with self.assertRaises(subprocess.CalledProcessError):
            bundle.install(self.new, self.old, self.data)
        verify.assert_called_with(self.new, "-R=old requirement")
        swap.assert_not_called()
        self.assertFalse(self.data.exists())

    @patch.object(bundle, "requirement", return_value="old requirement")
    @patch.object(bundle, "verify")
    @patch.object(bundle, "swap")
    def test_rollback(self, swap, verify, requirement):
        """更新后的严格校验失败时交换回旧包。"""
        verify.side_effect = [None, None, subprocess.CalledProcessError(1, "codesign")]
        with self.assertRaises(subprocess.CalledProcessError):
            bundle.install(self.new, self.old, self.data)
        self.assertEqual(swap.call_count, 2)
