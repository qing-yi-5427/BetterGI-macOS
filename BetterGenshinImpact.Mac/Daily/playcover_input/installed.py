"""正式游戏包的路径与签名校验。运行时只读访问。"""

from __future__ import annotations

import hashlib
import plistlib
import subprocess
from pathlib import Path

APPS = Path.home() / "Library/Containers/io.playcover.PlayCover/Applications"
BUNDLE = "com.miHoYo.Yuanshen"
TAG = 1
PLUGIN = Path("Frameworks/UserPlugins/UnideskInput.dylib")


# v1.0.6-dual.1 发布文件中从 __text 到 __LINKEDIT 前的代码和数据。
# PlayCover 转换平台并重新签名，文件头和签名不同。此处仅识别版本，另验应用签名和连接 PID。
BUILD_ID = "fa85b85cca8bd253eb7ebdd8d98f778b92c1c9b7f4642f9c014486b0e7c31d67"


def supported_plugin(path: Path) -> bool:
    if path.resolve() != path or not path.is_file():
        return False
    with path.open("rb") as fp:
        if fp.read(8) != bytes.fromhex("cffaedfe0c000001"):
            return False
        fp.seek(16384)
        return hashlib.sha256(fp.read(311296 - 16384)).hexdigest() == BUILD_ID


def verify(path: Path) -> None:
    subprocess.run(["/usr/bin/codesign", "--verify", "--strict", path], check=True)


def entitlements(path: Path) -> dict:
    return plistlib.loads(
        subprocess.check_output(
            ["/usr/bin/codesign", "-d", "--entitlements", "-", "--xml", path],
            stderr=subprocess.DEVNULL,
        )
    )


class Installed:
    """只允许打开对应游戏的 PlayCover 正式安装包。"""

    def __init__(self) -> None:
        self.bundle, self.tag = BUNDLE, TAG
        self.app = APPS / (BUNDLE + ".app")

    def prepare(self) -> Path:
        if not self.app.is_dir() or self.app.resolve() != self.app:
            raise RuntimeError(
                f"找不到 PlayCover 正式游戏包 {self.app.name}，请确认应用目录已就绪"
            )
        embedded = self.app / PLUGIN
        store = APPS.parent / "PlayTools/UserPlugins" / BUNDLE / PLUGIN.name
        if not supported_plugin(embedded) or (
            store.exists() and not supported_plugin(store)
        ):
            raise RuntimeError(
                "请在 PlayCover 重新导入 UnideskInput v1.0.6-dual.1 发布版，旧版、未加载或混装无法运行"
            )
        meta = plistlib.loads((self.app / "Info.plist").read_bytes())
        if meta["CFBundleIdentifier"] != BUNDLE or not entitlements(self.app).get(
            "com.apple.security.app-sandbox"
        ):
            raise RuntimeError("正式应用身份或沙盒权限发生变化")
        verify(embedded)
        verify(self.app)
        return self.app
