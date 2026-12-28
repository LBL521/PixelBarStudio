# PixelBar Rust Alpha 1

这是 PixelBar Studio 的独立离线模拟器。可以在没有 A160 的 Windows x64 电脑上预览场景切换、检查文字分页、定位本地歌词。它不会枚举或写入 USB 设备，不读取播放器或 Codex 会话，不添加启动项。日常控制音箱请继续使用 [2.2 正式版](https://github.com/LBL521/PixelBarStudio/releases/tag/v2.2.0)。

## 体验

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

Rust 2021，编译器 1.85 或更新，标准库实现，没有第三方 crate。请检出整个仓库，程序编译时会引用仓库根目录的示例 LRC。进入仓库的 `rust` 子目录运行以下命令。

```powershell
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

对照测试以 2.2 为参考，涵盖请求、回执、动画、场景和选定的歌词样本。按键逻辑另有单元测试。它们无法验证设备响应时间、断线重连、灯效恢复或固件差异。尚未接入 USB 传输、在线歌词、桌面窗口和托盘。

`dev/rust-alpha` 分支推送会触发 Windows MSVC 构建。构建产物保留 14 天，不更新正式版或发布页。代码许可及素材范围见仓库根目录的 LICENSE、NOTICE.md 和 THIRD_PARTY.txt。
