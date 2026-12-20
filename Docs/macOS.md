# BetterGI for macOS

这个分支基于 [BetterGI](https://github.com/babalae/better-genshin-impact) 和 [Apple Silicon 移植](https://github.com/pokemc32ryan/better-genshin-impact)。包含 Avalonia 桌面客户端、原生截屏与输入、[独立任务](../BetterGenshinImpact.Mac/独立任务.md)以及可编辑的一条龙。保留上游 [GPL-3.0 许可证](../LICENSE)。

## 编译

使用 Apple Silicon Mac、Xcode Command Line Tools 和 arm64 版 .NET 10 SDK。首次构建需要从 NuGet 还原依赖。在仓库根目录运行以下命令。

```bash
./build-mac-app.sh
open dist/BetterGI.app
```

应用输出到 `dist/BetterGI.app`，运行时仍需 .NET。若需指定代码签名身份，设置 `BGI_CODESIGN_ID`。签名身份变化后可能需要重新授权。请在干净的工作区构建，不要直接分发自己使用过的应用包、日志或用户目录。

在 PlayCover 中安装游戏及兼容的键鼠插件，键盘、鼠标、滚动输入设置为 AppKit。为 BetterGI 授予录屏与辅助功能权限，重启应用。游戏内容区保持 16∶9，运行时保持前台、解锁且可见。可使用原生或虚拟显示器，运行中避免改变窗口尺寸或切换屏幕。

## 独立任务

先在游戏中进入相应场景，从客户端或菜单栏打开「独立任务」，展开任务卡片调整参数。任务失败时可查看实时日志。停止可用 F11 或菜单栏的「停止独立任务」。运行独立任务不需要 Python。

## 一条龙

当前一条龙执行器面向已登录的 PlayCover 国服简体中文客户端。首次使用前安装 Python 3 并在本机创建独立环境。此步骤不启动游戏。

```bash
config="$HOME/Library/Application Support/BetterGI-Daily"
mkdir -p "$config"
python3 -m venv "$config/venv"
"$config/venv/bin/python" -m pip install -r BetterGenshinImpact.Mac/Daily/requirements.txt
```

1. 打开「一条龙」并检查环境。QQ 配置是可选项。首次运行建议只勾选领取邮件，确认入口、截图和退出行为正常，再添加其他任务。
2. 任务可增删、排序、复制和设置单次起点。早晚时段可绑定不同方案，使用北京时间。树脂任务、定时和 QQ 通知默认关闭。
3. 一条龙会通过国服应用标识 `com.miHoYo.Yuanshen` 启动原神，遇到登录界面会停止。独立任务正在运行、游戏已打开或屏幕锁定时，调度会等待或跳过。关闭客户端窗口后菜单栏继续运行，退出应用会停止定时。
4. 勾选树脂任务前，在上面的用户目录创建 `team.json`。其中 `Slots` 是按队伍栏顺序排列的四个不同角色名，`File` 是本地策略文件名（以 `.txt` 结尾），`Strategy` 是包含四人的 BetterGI 战斗脚本文本。可选的 `MainSlot` 为主攻位的 1 至 4 号位，`DodgeMs` 为切人后侧闪的毫秒时刻数组，按升序填写。没有指定时不追加侧闪。实际队伍与配置不符时会停止。
5. 自动秘境支持按提升指南、库存目标、指定材料或秘境刷取，可设置日切、星期覆盖、达标后的备选和预算。首领与角色推荐入口需要在本机提供路线和 1920 × 1080 识别模板。路线字段见 [GuideRoute](../BetterGenshinImpact.Mac/Services/DomainPlan.cs)，在本地 `flows.json` 的方案中填写 `BossRoutes` 或 `ArtifactRoutes`，对应的 JPG 放在 `worker/templates/`。仓库不附带个人路线和游戏截图。

## 通知与数据

- 配置和运行记录位于 `~/Library/Application Support/BetterGI-Daily/`。运行过程可能在 `runs/`、`worker/ref/` 和 `worker/logs/` 保存截图、操作记录及结果。请先脱敏再分享。客户端通用配置和日志还可能保存在应用包的 `Contents/MacOS/User/` 和 `log/`。
- 如需 QQ 私聊推送，在本地用户目录创建仅本人可读的 `push.yml`，填写 `qq_bot_app_id`、`qq_bot_client_secret` 和 `qq_bot_openid`。在仓库根目录运行下面的命令，核对接收人后再在方案中开启通知。此命令只保存本地接收人校验值，不发送消息。更换接收人前需自行核对并移走旧校验文件。
- 自动诊断默认关闭。只有显式配置了环境变量 `BGI_DIAGNOSTIC_CLI` 指向兼容 Codex CLI 的本机可执行文件时，遇到异常才会将轮次编号与异常类型传给该程序。不要把密钥或接收人信息写入源代码。

```bash
config="$HOME/Library/Application Support/BetterGI-Daily"
chmod 600 "$config/push.yml"
"$config/venv/bin/python" -I BetterGenshinImpact.Mac/Daily/qq_send.py --pin-recipient
```

## 离线检查

完成构建和 Python 环境准备后，在仓库根目录运行。测试使用模拟输入和模拟推送，不需要实际登录或消耗游戏资源。

```bash
app="$PWD/dist/BetterGI.app/Contents"
config="$HOME/Library/Application Support/BetterGI-Daily"
"$app/Resources/Daily/run.sh" --self-test
"$config/venv/bin/python" -B -m unittest discover -s Test/BetterGI.Mac.Daily
dotnet build Test/BetterGI.Mac.Daily
dotnet Test/BetterGI.Mac.Daily/bin/Debug/net10.0/DailyTests.dll
dotnet build Test/BetterGI.Mac.Solo -p:BH="$app/MacOS"
DYLD_LIBRARY_PATH="$app/MacOS" dotnet Test/BetterGI.Mac.Solo/bin/Debug/net10.0/BetterGI.Mac.SoloTests.dll "$app/MacOS"
```

## 验证边界

实机验证使用的是配有本地策略和路线的环境。公开版改用了独立的 Python 环境、应用内执行器和通用资源路径，已做打包及离线测试。全新安装后的游戏启动、个人队伍与路线、定时触发及真实推送需要在使用者自己的环境核验。
