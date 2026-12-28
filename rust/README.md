# PixelBar Rust Alpha 2

Windows x64 的 A160 状态监视器。它通过 USB 读取音箱当前的屏幕模式、原生歌词开关、氛围灯和硬件音量。可以保留原来的 2.2 控制台。Alpha 2 不接管屏幕，不设置音量、灯光、图案或启动项。日常控制仍使用 [2.2 正式版](https://github.com/LBL521/PixelBarStudio/releases/tag/v2.2.0)。

## 使用监视器

1. 完整解压便携包，连接一台 A160，双击 `pixelbar-tray.exe`。在 Windows 通知区域或其折叠菜单里找到五条竖线的图标。蓝绿色表示最近一次读取成功，橙色表示等待或暂时无法读取。
2. 单击查看状态快照，右击可立即刷新或退出。再次运行会打开原有实例的状态。对话框显示打开时的读数，关闭后重新打开可查看最新值。
3. 只想查询一次时，双击 `status.cmd`。也可从终端运行 `pixelbar-probe.exe`，成功返回 0，未读到完整状态返回 1。

图案编号表示底层屏幕位置，歌词通道可以覆盖其上。开关状态不代表当前一定有歌词。氛围灯只在呼吸或常亮模式显示可配置的 RGB 值。硬件音量以 16 为满格，独立于系统音量。

### 通信与恢复

- 每次读取重新枚举和核对 A160 的接口、产品、用途与 64 字节报告规格。检测到多台匹配设备时停止查询，保留自动检测。
- 只发送三个无参数查询（0xEE、0x6A、0x66）。完成后释放设备句柄。不会请求屏幕文字、歌词内容或会话文件，不保存采样日志。
- 正常每 5 秒读取一次，找不到设备时每 3 秒重试。接口忙、超时或异常数据会从 2 秒逐步退避至 30 秒。多设备或规格不符时每 10 秒重试。任一字段失败就隐藏上一轮的读数。
- 读取在独立线程进行，三条查询共用 1.5 秒的等待预算。超时后请求取消，等待 Windows 完成清理。遇到其他控制程序占用时，可以稍后右击刷新。监视器与命令行查询之间有互斥保护。
- `pixelbar-tray.exe --for-seconds 90` 可临时运行 90 秒后退出，支持 1 至 3600 秒。已有实例时不会替它安排退出。定时模式结束后可通过重定向标准输出获取最后一轮摘要。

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

Rust 2021，编译器 1.85 或更新，Windows 绑定使用 windows-sys，许可见 [WINDOWS-LICENSE.md](WINDOWS-LICENSE.md)。请检出整个仓库，程序编译时会引用仓库根目录的示例 LRC。进入仓库的 `rust` 子目录运行以下命令。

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

本阶段没有移植控制面板、在线歌词、Codex 事件读取及设备写入。

`dev/rust-alpha` 分支推送会触发 Windows MSVC 构建。构建产物保留 14 天，不更新正式版或发布页。代码许可及素材范围见仓库根目录的 LICENSE、NOTICE.md 和 THIRD_PARTY.txt。
