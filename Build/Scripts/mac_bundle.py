"""打包只读客户端，验证签名后在同一卷更新。旧数据仅向用户目录迁移。"""
import ctypes
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

IDENTIFIER = "com.bettergi.macos.playcover"


def prepare(build, app):
    """逐项选取运行文件，排除构建目录内遗留的日志和用户数据。"""
    mac = app / "Contents/MacOS"
    resources = app / "Contents/Resources"
    for path in build.iterdir():
        if path.name in ("GameTask", "Assets", "dicts"):
            shutil.copytree(path, resources / path.name)
            (mac / path.name).symlink_to("../Resources/" + path.name)
        elif path.suffix in (".dll", ".dylib") or path.name in (
            "BetterGI.Mac", "BetterGI.Mac.deps.json", "BetterGI.Mac.runtimeconfig.json"
        ):
            shutil.copy2(path, mac / path.name)
    manifest = Path(__file__).with_name("mac_defaults.json")
    for name, digest in json.loads(manifest.read_text(encoding="utf-8")).items():
        src = build / "User" / name
        if hashlib.sha256(src.read_bytes()).hexdigest() != digest:
            raise ValueError(f"范例文件发生变更，打包前请核对来源和清单：{name}")
        target = resources / "Defaults/User" / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, target)


def verify(app, *extra):
    """对嵌套代码和资源执行严格检查。"""
    subprocess.run(["/usr/bin/codesign", "--verify", "--deep", "--strict",
                    *extra, str(app)], check=True)


def sign(app):
    """先签本地库及独立可执行文件，再封装整个应用。禁止签名失败后自动降级。"""
    identity = os.getenv("BGI_CODESIGN_ID") or "BetterGI Local Dev"
    mac = app / "Contents/MacOS"
    # 将托管程序集作为资源封存，避免把签名写在容易丢失的文件扩展属性中。
    managed = app / "Contents/Resources"
    for item in list(mac.iterdir()):
        if item.suffix in (".dll", ".json"):
            item.rename(managed / item.name)
            item.symlink_to("../Resources/" + item.name)
        elif item.suffix == ".dylib":
            # .NET 解析主程序集的真实路径，在同一目录查找 P/Invoke 依赖。
            (managed / item.name).symlink_to("../MacOS/" + item.name)
    command = ["/usr/bin/codesign", "--force", "--timestamp=none", "--sign", identity]
    for item in sorted(mac.iterdir()):
        if item.suffix == ".dylib" or item.name == "render_report":
            subprocess.run([*command, str(item)], check=True)
    subprocess.run([*command, "--identifier", IDENTIFIER, str(app)], check=True)
    verify(app)


def requirement(app):
    """读取原安装的指定要求，升级时用它校验新版本。"""
    output = subprocess.check_output(["/usr/bin/codesign", "-d", "-r-", str(app)],
                                     text=True, stderr=subprocess.STDOUT)
    return next(line.split("=> ", 1)[1] for line in output.splitlines()
                if line.lstrip("# ").startswith("designated => "))


def migrate(old, data):
    """校验旧目录和已有文件，拒绝覆盖不一致的数据或跟随链接。"""
    folders = [old / "Contents/MacOS" / name for name in ("User", "log")]
    files = []
    directories = []
    for folder in folders:
        if not os.path.lexists(folder):
            continue
        if not folder.is_dir():
            raise ValueError("旧数据目录无效")
        for src in [folder, *folder.rglob("*")]:
            dst = data / src.relative_to(folder.parent)
            if src.is_symlink() or dst.is_symlink() or data.is_symlink():
                raise ValueError("请先核对用户数据中的符号链接")
            if src.is_dir():
                if dst.exists() and not dst.is_dir():
                    raise FileExistsError(dst)
                directories.append(dst)
            elif not src.is_file() or (dst.exists() and (
                    not dst.is_file() or src.read_bytes() != dst.read_bytes())):
                raise FileExistsError("迁移冲突，已保留两份数据：" + str(dst))
            elif not dst.exists():
                files.append((src, dst))
    if not directories:
        return
    data.mkdir(mode=0o700, parents=True, exist_ok=True)
    for directory in directories:
        directory.mkdir(mode=0o700, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=data) as tmp:
        # 在目标卷上写完并核对，原子创建文件，重试时跳过完全一致的内容。
        for index, (src, dst) in enumerate(files):
            staged = Path(tmp) / str(index)
            shutil.copy2(src, staged)
            if staged.read_bytes() != src.read_bytes():
                raise IOError("迁移数据核对失败")
            os.link(staged, dst)


def swap(first, second):
    """同卷原子交换。系统不支持时保留原安装，绝不退回到先删除再复制。"""
    rename = ctypes.CDLL(None, use_errno=True).renamex_np
    rename.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.c_uint]
    if rename(os.fsencode(first), os.fsencode(second), 2) != 0:  # RENAME_SWAP
        raise OSError(ctypes.get_errno(), "应用交换失败")


def install(candidate, dest, data=None):
    """拒绝运行中替换。更新后再验一次，失败则交换回旧包。"""
    if dest.is_symlink() or candidate.is_symlink() or candidate.resolve() == dest.resolve():
        raise ValueError("请使用独立的应用包真实路径")
    verify(candidate, f'-R=identifier "{IDENTIFIER}"')
    if not dest.exists():
        candidate.rename(dest)
        return
    processes = subprocess.check_output(["/bin/ps", "-axo", "command="], text=True)
    if str(dest.resolve() / "Contents/MacOS") + "/" in processes:
        raise RuntimeError("请先退出正在运行的 BetterGI 和一条龙")
    old = requirement(dest)
    if old.startswith("cdhash "):
        if os.getenv("BGI_MIGRATE_ADHOC") != "1":
            raise ValueError("旧版为临时签名，核实来源并备份后用 BGI_MIGRATE_ADHOC=1 迁移")
    else:
        verify(candidate, "-R=" + old)
    migrate(dest, data or Path.home() / "Library/Application Support/BetterGI")
    swap(candidate, dest)
    try:
        verify(dest)
    except BaseException:
        swap(candidate, dest)
        raise


if __name__ == "__main__":
    {"prepare": prepare, "sign": sign, "install": install}[sys.argv[1]](
        *map(Path, sys.argv[2:]))
