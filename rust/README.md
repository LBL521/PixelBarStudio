# PixelBar Studio 3.0 · Rust Alpha 3

Windows x64 便携托盘版，支持花再 Halo PixelBar A160。首次运行无需安装服务。保留 [2.2 正式版](https://github.com/LBL521/PixelBarStudio/releases/tag/v2.2.0) 便于切回。Rust 版不会修改 Windows 自启项、写入图案文件或调整音量、均衡器和电源。

## 开始使用

1. 解压到本地，连接一台 A160。双击 `pixelbar-tray.exe` 默认只读监视，可以与 2.2 同时查看状态。单击托盘图标查看当前模式、灯光与最近一次读数。蓝绿色表示读取成功，橙色表示正在等待或未能读取。只想查看一次可以运行 `status.cmd`。
2. 想接管显示时，先在 2.2 点击「停止同步并恢复」，再点「退出程序」。在 Rust 图标上右击，选择「智能场景」。如果 Rust 还没启动，也可以双击 `smart.cmd`。2.2 还在运行时，Rust 会提示控制权被占用并退回只读模式。退出 2.2 后需要重新选一次模式。
3. 「编辑文字与 Codex 状态」可修改自定义短句和待命、工作中、已完成、已中止四种文字。保存后选择「自定义文字」或「Codex 联动」。长句按语义分页，每 3 秒换页。仅编辑设置不会自动接管设备。
4. 要切回 2.2，选择「恢复并退出 Rust」，等托盘图标消失后再启动 2.2。只想停止联动，可以选择「停止并恢复 · 只读监视」。USB 断开时先重新接入并等待恢复，避免在断开时直接退出。

### 智能场景

- 默认播放音乐优先，然后显示 Codex 任务状态，空闲选中图案 **2 / 10**。已有图案会保留，画面取决于你存入的内容。通过音箱实体键切到别的图案，程序会让出显示。切回 2 / 10 并停留片刻，两次读数确认后恢复智能场景。没有接管时按键不会主动启动同步。
- 右键「网易云歌词」可单独跟随播放器。依赖网易云音乐向 Windows 媒体会话报告曲名、播放状态和进度。缺少时间线时，根据本地最近记录和采样时间估算，拖动进度和不同客户端可能造成偏差。没有可用歌词时显示曲名。没有播放时回到待机图案。
- 使用音箱的单行原生歌词通道，优先原文，可勾选「优先显示译文」。缺译文时回退原文。按句长和播放进度换页，并定时续显。明确不支持原生通道的设备尝试普通文字。状态里的底层图案和歌词开关是两项独立读数，开关开启不代表当前有歌词。
- 「氛围灯与亮度」提供 20% 至 100% 五档固定亮度。只调整已开启的常亮或呼吸效果，保留速度和效果类型。切歌先换色，约 5 秒后可跟随歌词关键词变色。手动调灯后优先保留手动值，重新开关联动可以再接管。此处亮度仅指氛围灯。
- 读取 2.2 的文字、优先级与固定亮度作为初始值。托盘中修改的设置单独保存在 `%LOCALAPPDATA%\PixelBarPocket\rust-alpha3.json`。模式不会自动保存，命令行临时指定的参数也不会自动写回。单实例运行，重复启动只打开原实例的状态窗口。

### 数据来源

- 默认只查本地歌词，按顺序匹配 `%LOCALAPPDATA%\PixelBarPocket\lyrics\歌曲ID.lrc` 和 `歌手 - 歌名.lrc`，单文件 UTF-8，最多 1 MiB。网易云的本机播放记录仅用于匹配歌曲 ID 和辅助校时。勾选「允许按歌曲 ID 联网匹配歌词」后，缺少本地歌词时按正整数 ID 请求网易云歌词接口。接口或本地库格式可能变化。程序不下载音频，不控制播放。
- Codex 联动只读本机 Codex 索引和近期主会话的事件标记。最多跟随 8 个会话，每次每份文件最多扫描 4 MiB。不会在音箱上显示对话、路径、命令或任务标题，也不会将会话发到网络。启动时若任务开始标记已超出读取范围，可能要等下一次任务事件。完成和中止提示保留约 18 秒。
- 只读监视不启动媒体轮询，不查询会话文件。USB 完整状态每 5 秒读取一次，控制时额外检查按键。设备缺失每 3 秒重试，通信异常逐步退避。多台设备或接口不匹配时暂停操作。只对同一接口上仍能确认归属的设置执行恢复。强制结束或设备离线时无法保证恢复，备份只存在当前进程内。

### 托盘命令行

```powershell
.\pixelbar-tray.exe --smart --offline
.\pixelbar-tray.exe --music --online --translation
.\pixelbar-tray.exe --codex --brightness 100
.\pixelbar-tray.exe --text "今天也要好好休息" --no-lights --for-seconds 15
.\pixelbar-tray.exe --lrc ".\双语分页示例.lrc" --for-seconds 30
```

一次只选一种模式。`--lrc` 从启动时刻起按文件时间戳演示，末句保持，不播放音频。`--for-seconds` 取 1 至 3600 秒，时间到后尝试恢复并关闭托盘进程，可重定向标准输出查看摘要。它不会让电脑关机。

## 离线演示

解压便携包，双击 `demo.cmd` 查看演示。模拟时间从空闲壁纸走到 Codex 工作、播放音乐、手动切图、重新确认 2 / 10 和回到待机。屏幕上的时间是模拟时间，演示会直接输出结果。

也可以在解压目录里打开 PowerShell。

```powershell
.\pixelbar-sim.exe --demo
.\pixelbar-sim.exe --text "今天来试试点阵屏，把一行长文字分成几个易读的短句。"
.\pixelbar-sim.exe --lrc ".\双语分页示例.lrc" 12345 translation
.\pixelbar-sim.exe --loop 60
```

- `--text` 按最多 32 个半角或 16 个全角字符分页，显示 UTF-8 字节数。
- `--lrc` 接收单个 UTF-8 文件（最大 1 MiB）、毫秒及可选语言模式。支持原文 `original`、优先译文 `translation`、按时长决定是否轮播 `auto`、双语轮播 `both`。音箱原生显示为单行。没有译文时回到原文。
- `--loop` 用内置测试文本每 200 毫秒模拟一次定位和刷新决策，到时自行退出，可选 1 到 600 秒。该模式不含实际 USB、联网、音频、图形界面或后台服务开销。

## 开发与回归

Rust 2021，编译器 1.85 或更新，Windows 接口使用 windows 和 windows-sys，依赖许可见 [DEPENDENCY-LICENSES.txt](DEPENDENCY-LICENSES.txt)。请检出整个仓库，程序编译时会引用仓库根目录的示例 LRC。进入仓库的 `rust` 子目录运行以下命令。

```powershell
cargo fetch --locked --target ((rustc -vV | Select-String "^host: ").Line.Substring(6))
cargo fmt --check
cargo clippy --offline --locked --all-targets -- -D warnings
cargo test --offline --locked
.\check.ps1
cargo build --offline --locked --release
```

`check.ps1` 需要 Windows 和 .NET Framework 4.x 自带的 x64 C# 编译器。脚本编译 2.2 的原始函数生成临时测试数据，单独执行默认忽略的 `matches_csharp` 测试，并清理临时文件。不会创建音箱连接，也不会运行托盘程序。

| 模块 | 本阶段验证范围 |
| --- | --- |
| protocol | 64 字节 HID 报文、回执校验、7 个位置的 56 帧图案编码 |
| scene | 5 种优先级、任务状态、灯效编号、手动切换和两次确认 |
| lyrics、lrc | 单文件时间戳、同一时刻的译文、偏移量、长句分段和原生模式换页 |
| preview | 生成 E8 文字请求，确认后跳过重复帧，恢复时使用当前页 |
| monitor、worker | 设备状态解析、刷新合并、等待与错误恢复 |

默认测试和 GitHub 构建均不访问 USB。需要额外验证真机时，在只连接一台 A160 的情况下运行 `cargo test --offline --locked --bin pixelbar-tray live_queries_around_injected_disconnect -- --ignored`。测试读取一次硬件状态，在软件中插入一次设备缺失事件，然后等待自动重试并重新打开真实接口。不模拟实际的 USB 总线重新枚举。实体拔插、固件差异和长期运行仍需单独验证。

另可运行 `cargo test --offline --locked --bin pixelbar-tray five_edit_controls_round_trip -- --ignored` 在 Windows 桌面验证文字编辑器。当前采用托盘菜单，完整图案编辑和上传、定时关机面板仍由 2.2 提供。

`dev/rust-alpha` 分支推送会触发 Windows MSVC 构建。构建产物保留 14 天，不更新正式版或发布页。代码许可及素材范围见仓库根目录的 LICENSE、NOTICE.md 和 THIRD_PARTY.txt。
