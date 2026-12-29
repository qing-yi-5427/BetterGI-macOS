# BetterGI for macOS

这个分支基于 [BetterGI](https://github.com/babalae/better-genshin-impact) 和 [Apple Silicon 移植](https://github.com/pokemc32ryan/better-genshin-impact)。包含 Avalonia 桌面客户端、原生截屏与输入、[独立任务](../BetterGenshinImpact.Mac/独立任务.md)以及可编辑的一条龙。保留上游 [GPL-3.0 许可证](../LICENSE)。

## 编译

使用 Apple Silicon Mac、Xcode Command Line Tools、Python 3.11 和 arm64 版 .NET 10 SDK。在登录钥匙串中准备代码签名身份（默认名称为 `BetterGI Local Dev`），或设置 `BGI_CODESIGN_ID`。首次构建需要从 NuGet 还原依赖。在仓库根目录运行以下命令。

```bash
./build-mac-app.sh
open dist/BetterGI.app
```

应用输出到 `dist/BetterGI.app`，运行时仍需 .NET。若需指定代码签名身份，设置 `BGI_CODESIGN_ID`。签名身份变化后可能需要重新授权。请在干净的工作区构建，不要直接分发自己使用过的应用包、日志或用户目录。

## 后台键鼠

`0.67.2-mac.2` 将后台输入接入「一条龙」的立即运行与内置定时。支持 Apple Silicon、PlayCover 默认安装位置下的国服原神 `com.miHoYo.Yuanshen`。国际服、其他游戏包名和手动启动的游戏窗口不在接管范围内。

### 安装双模式插件

1. 退出游戏，在 [v1.0.6-dual.1 发布页](https://github.com/qing-yi-5427/UnideskInput/releases/tag/v1.0.6-dual.1) 下载 [UnideskInput.dylib](https://github.com/qing-yi-5427/UnideskInput/releases/download/v1.0.6-dual.1/UnideskInput.dylib)。只导入该发布附件。源码压缩包、另一款游戏包里拷出的文件和上游手动版均不适用。
2. 在 PlayCover 右键目标游戏，进入「设置 → 杂项（Misc）→ 自定义插件（Custom Plugin）」。先备份旧插件的安装文件，移除原来的键鼠插件，再添加下载的文件。每款游戏只保留一份键鼠插件。关闭 PlayCover 的「键位映射（Keymapping）」。两款游戏一起用时，各装一次同一份文件。
3. 手动从 PlayCover 启动游戏，完成登录、协议确认和资源更新。用简体中文和 16∶9 窗口，确认键鼠工作正常，再彻底退出游戏。通过 PlayCover 打开时插件保持手动模式，`Command` + `,` 可打开插件设置。

安装前可在下载目录运行 `shasum -a 256 UnideskInput.dylib`。发布文件的 SHA-256 为 `4ea7fe2cc31cc8aec0611140009ef6181cb36592ac2f6027ba99adddd684b7fa`。PlayCover 转换并签名后整份文件的摘要会变化，助手另外核对已安装文件的代码和数据、签名及本轮连接的进程。

### 从上一版更新

升级前备份旧应用和本机配置。只在一条龙空闲时更新。原版采用临时签名时，请先核对旧包的来源，首次在原安装路径运行 `BGI_MIGRATE_ADHOC=1 ./build-mac-app.sh`。之后用同一身份执行常规构建。系统有可能要求再次授权录屏和辅助功能。仅需在隔离环境中做临时构建时可显式指定 `BGI_CODESIGN_ID=-`，不要用临时签名替换正式安装。

脚本会验证新包和原签名要求，将旧包的 `Contents/MacOS/User` 和 `log` 迁移到当前用户的 Application Support 目录，再原子替换。存在同名不同内容的文件时会停止，请先备份并核对两份数据。如果旧包放在其他路径，请先将其完整复制到空的 `dist/BetterGI.app` 位置再构建，避免遗漏旧数据。不要直接修改包内文件。可用 `codesign --verify --deep --strict dist/BetterGI.app` 复核。首次运行只在用户目录不存在时复制清单中的内置范例。

退出正在运行的助手，保留本地配置。在本仓库的 `main` 分支执行 `git pull --ff-only`。先按下文更新一条龙的 Python 环境，再执行 `./build-mac-app.sh` 重新生成应用。如果原来把应用复制到了其他位置，确认打开的是新构建。新代码已经随应用打包，无需设置其他助手的路径，也无需单独启动输入服务。

### 后台与前台的区别

| 入口 | 使用方式 |
| --- | --- |
| 一条龙 | 原神先退出，直接从助手启动。按窗口获取游戏图像，按进程发送键鼠。用户可在前台继续打字、点击和滚动。 |
| 独立任务 / 手动截屏 | 先自己打开原神，使用原来的前台操作，需辅助功能和录屏权限。 |
| 手动游玩 | 等待本轮结束并退出游戏，再从 PlayCover 打开。 |

后台需要给实际运行的 BetterGI 或 Python 所属应用授予「屏幕与系统录音」权限。重新授权后重启助手。保持登录、亮屏和解锁，允许用其他窗口遮住原神。不要切入游戏、隐藏、最小化、缩放或移动到其他显示器。运行中用一条龙的「安全停止」在阶段边界停止。若游戏被切到前台、进程或窗口变更、插件断连，助手会停止输入。截图中断仅在没有按键按住时尝试重新连接原窗口，不会重放操作。

## 独立任务

使用前台模式时，在插件设置里将键盘、鼠标和滚轮输入设为 AppKit。先在游戏中进入相应场景，从客户端或菜单栏打开「独立任务」，展开任务卡片调整参数。任务失败时可查看实时日志。停止可用 F11 或菜单栏的「停止独立任务」。运行独立任务不需要 Python。

## 一条龙

当前一条龙执行器面向已登录的 PlayCover 国服简体中文客户端。建议用 arm64 Python 3.11。首次使用创建环境，已有同版本环境只需重新运行下面的依赖安装命令。此步骤不启动游戏。

```bash
config="$HOME/Library/Application Support/BetterGI-Daily"
mkdir -p "$config"
python3.11 -m venv "$config/venv"
"$config/venv/bin/python" -m pip install -r BetterGenshinImpact.Mac/Daily/requirements.txt
```

1. 打开「一条龙 → 检查环境」，确认「录屏已授权」「后台键鼠就绪」「任务就绪」。检查过程不会启动游戏、操作账号或发送通知。首次使用可只勾选「领取邮件」并点「立即运行」，这会实际领取可领邮件。确认进入游戏、截图和退出都正常后，再按需添加其他任务。
2. 任务可增删、排序、复制和设置单次起点。早晚时段可绑定不同方案，使用北京时间。树脂任务、定时和 QQ 通知默认关闭。
3. 一条龙会通过国服应用标识 `com.miHoYo.Yuanshen` 启动原神，连续两次识别到「点击进入」后点击一次，遇到重新登录、协议或验证码时停止。独立任务正在运行、游戏已打开或屏幕锁定时，调度会等待或跳过。关闭客户端窗口后菜单栏继续运行，退出应用会停止定时。
4. 勾选树脂任务前，在上面的用户目录创建 `team.json`。其中 `Slots` 是按队伍栏顺序排列的四个不同角色名，`File` 是本地策略文件名（以 `.txt` 结尾），`Strategy` 是包含四人的 BetterGI 战斗脚本文本。可选的 `MainSlot` 为主攻位的 1 至 4 号位，`DodgeMs` 为切人后侧闪的毫秒时刻数组，按升序填写。没有指定时不追加侧闪。默认在出战队伍不符时停止。要自动使用已保存阵容，请按下文启用 `SwitchSavedParty`。
5. 自动秘境支持按提升指南、库存目标、指定材料或秘境刷取，可设置日切、星期覆盖、达标后的备选和预算。首领与角色推荐入口需要在本机提供路线和 1920 × 1080 识别模板。路线字段见 [GuideRoute](../BetterGenshinImpact.Mac/Services/DomainPlan.cs)，在本地 `flows.json` 的方案中填写 `BossRoutes` 或 `ArtifactRoutes`，对应的 JPG 放在 `worker/templates/`。仓库不附带个人路线和游戏截图。

### 原粹树脂档位和幽境危战

在「一条龙 → 自动秘境 → 配置此秘境」选择领奖档位。主目标、备选和幽境危战共用这项设置。默认优先用 40 点领取双份奖励，可用树脂还剩 20 到 39 点或培养只需一份时用 20 点。选择「只用 20 点」可恢复单份领取。次数上限按实际领奖场次计算，保留树脂先从可用余额扣除。切档后重新识别原粹树脂行，无法确认档位时停止领取。

需要优先刷活动时，勾选「紊乱爆发期优先挑战」并选择首领位置。请先在游戏内设好目标奖励和战场队伍，确保本地策略目录中有完整匹配该队伍的策略。程序会在本轮首个树脂任务前核对活动，爆发期内挑战困难难度并暂停其他树脂任务，确认活动结束后按原计划执行。结算不明时不会转刷其他目标。

### 临时切队与恢复

在已有的 `team.json` 对象里加上 `"SwitchSavedParty": true`。先在游戏里保存原队和培养队，培养队四个位置的顺序必须与 `Slots` 完全一致。只做领取类日常时无需配置战斗队。

启用了首领或秘境时，助手用大世界头像核对当前队伍。需要切换时，按 `L` 进入已保存的队伍列表，复核按钮和全部四个名字后才点击「出战」。不修改编队、武器或圣遗物。结束时反向翻回原位置，确认原队并用大世界头像再次核对。识别不清、原队未保存或用户中断时可能无法恢复。`worker/logs/party-return.json` 会保留未核实的切队记录。请先手动核对游戏与配置，下一轮检测到原队已经恢复时会清除记录。不要直接删除记录后重跑。

### 与绝区零同时使用

给两款游戏分别安装同一版插件，退出已手动打开的游戏。这里运行「一条龙」，在[绝区零一条龙](https://github.com/qing-yi-5427/ZenlessZoneZero-OneDragon-mac)的后台模式运行已适配日常。两套助手不共用输入连接、游戏窗口或运行锁。两款游戏仍共享 CPU、GPU、内存、网络和扬声器，后台不会自动静音。

| 遇到的问题 | 先检查 |
| --- | --- |
| 检查双模式插件和游戏安装 | 检查游戏包名、默认路径、版本和签名，PlayCover 或游戏更新后重新导入发布文件。 |
| 任务不可用 | 更新 `requirements.txt` 中的依赖，重建应用，检查使用的 Python 环境。 |
| 已有原神窗口，未接管 | 退出已运行的原神。若选择保留游戏，连接结束后需退出重开才能切回手动模式。 |
| 画面停住或窗口改变 | 解锁 Mac，确认录屏权限和 16∶9 内容区域。先核对上轮结算和切队记录，再决定是否继续。 |

## 通知与数据

勾选方案中的 QQ 通知后，客户端手动执行和定时执行共用同一条发送流程。程序先发送带粗体分组的 Markdown 日报，平台受理后再发送一张领奖拼图。分组按实际任务显示，包含已确认的原石、树脂消耗与余额、秘境目标和实际识别到的物品。每日委托会保留领奖和进度截图。缺少掉落证据时只说明未核实，不把刷取目标计入收益。

每轮的 `summary.md`、`summary.jpg` 和局部截图保存在用户目录 `worker/logs/proof/<运行编号>/`。打包脚本使用 Swift 编译离屏排版工具，运行时无需启动终端。截图只取奖励和进度区域，邮件只保留识别到的物品卡片。图片通过已绑定的机器人直接上传给 QQ。请勿公开本机截图、配置或回执。

`qq-receipts/` 分别记录文字和图片的接口回执。平台返回消息编号表示已受理。文字未获确认时不再追加图片，附图失败时保留已发送的文字。发送结果不明时不会自动重发或重新执行游戏任务。正常首轮显示“正常”，仅同一时段内有匹配异常且复测通过时显示“已恢复”。

恢复通知会合并同一方案在同一定时时段内的补跑结果。每个运行编号只计一次，已确认的树脂消耗、秘境次数和领取数量累加，余额、委托进度及退出状态取最后一次有效记录。到下个定时时刻或游戏日 04:00 后，历史收益不带入新一轮。单独的登录复测不参与日常合计。

若原生回执中断，程序只在一小时内相邻的同目标补跑中，用领奖交互记录或原生回执对照前后树脂余额。只有按每场 20 或 40 点的档位、回执和自然恢复量能得到唯一结果时，才计入合计并注明推算次数。证据不足的结算单列待核实。推算不影响任务完成判定和树脂预算，也不会触发重新挑战。

可以在用户目录的 `notify-template.json` 覆盖通知文案、顺序和隐藏项。可用字段见 [默认模板](../BetterGenshinImpact.Mac/Daily/notify-defaults.json)。推算和未核实提示会保留。

- 配置和运行记录位于 `~/Library/Application Support/BetterGI-Daily/`。运行过程可能在 `runs/`、`worker/ref/` 和 `worker/logs/` 保存截图、操作记录及结果。请先脱敏再分享。客户端通用配置、路线与日志分别保存在 `~/Library/Application Support/BetterGI/User/` 和 `~/Library/Application Support/BetterGI/log/`，请勿提交这些目录。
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

本地适配版做过两款游戏同时在后台的无消耗检查。此次公开源码做了打包、离线识别、模拟连接和中断测试，未覆盖两款游戏并行完成整轮实战与领奖，也未验证真实通知。游戏和 PlayCover 更新可能改变识别或插件兼容性。第三方插件与自动化存在账号风险，请遵守游戏规则。

输入通道基于 [UnideskInput 的控制端示例](https://github.com/qing-yi-5427/UnideskInput/blob/v1.0.6-dual.1/integration/channel.py)，随附 [MIT 许可](../BetterGenshinImpact.Mac/Daily/playcover_input/LICENSE.UnideskInput)。
