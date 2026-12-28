#![forbid(unsafe_code)]
use pixelbar_core::{
    lrc,
    lyrics::{split, Language, NativeTrack},
    preview::{text_report, Channel, Preview},
    scene::{decide, KeyAction, Scene},
};
use std::{
    env,
    fs::File,
    io::Read,
    process::ExitCode,
    thread,
    time::{Duration, Instant},
};

const HELP: &str = "PixelBar Studio · Rust 离线模拟器
  pixelbar-sim --demo                           智能场景与按键示例
  pixelbar-sim --text \"今天也要开心呀\"           自定义文字分页
  pixelbar-sim --lrc <文件> <毫秒> [模式]        定位单行歌词
  pixelbar-sim --loop <秒数>                    定时模拟，1 至 600 秒
模式可选 original、translation、auto 或 both。只读本地 UTF-8 LRC。
程序不会连接音箱、修改设置或触发真实的电脑任务。";

const DEMO: &str = include_str!("../../双语分页示例.lrc");
const ENTRY: [u8; 12] = [0, 240, 180, 200, 0, 1, 2, 10, 255, 1, 0, 1];
const OTHER: [u8; 12] = [0, 240, 180, 200, 0, 1, 1, 3, 255, 1, 0, 1];

fn demo(track: &NativeTrack) -> Result<(), &'static str> {
    println!(
        "PixelBar Studio  {}  /  A160 离线模拟\n以下事件均在内存中演算，音箱保持原样。\n",
        env!("CARGO_PKG_VERSION")
    );
    let mut sim = Preview::default();
    for (now, pose, playing, observed) in [
        (0, 0, false, ENTRY),
        (1000, 1, false, ENTRY),
        (2000, 1, true, ENTRY),
        (5000, 1, true, ENTRY),
        (6000, 1, true, OTHER),
        (7500, 1, true, ENTRY),
        (7740, 1, true, ENTRY),
        (12000, 2, true, ENTRY),
        (13500, 2, false, ENTRY),
        (16000, 0, false, ENTRY),
    ] {
        print!("{:>5.2} s   ", now as f64 / 1000.);
        match sim.screen(&ENTRY, &observed, now) {
            KeyAction::Yield => {
                println!("切到月下鸟居，暂停接管");
                continue;
            }
            KeyAction::ResumeSmart => print!("确认返回 2 / 10，恢复同步  ·  "),
            KeyAction::Keep if sim.paused() => {
                println!("首次读到 2 / 10，等待二次确认");
                continue;
            }
            KeyAction::Keep => {}
        }
        match decide(0, false, false, pose, playing) {
            Scene::Wallpaper => println!("待机  ·  绫波丽  2 / 10"),
            Scene::Working => println!("Codex  ·  正在工作"),
            Scene::Done => println!("Codex  ·  任务完成"),
            Scene::Lyrics => {
                let p = track
                    .page(now as i64 - 2000, 31000, Language::Original, true)
                    .ok_or("演示歌词缺失")?;
                let Some(report) = sim.pending(p.display, now)? else {
                    println!("画面未变，跳过重复发送");
                    continue;
                };
                sim.confirmed(report, now, now);
                println!("原生换句  ·  {}  [{}/{}]", p.display, p.number, p.total);
            }
            _ => return Err("场景输入异常"),
        }
    }
    Ok(())
}

fn local_lrc(path: &str, at: &str, lang: &str) -> Result<(), &'static str> {
    let ms = at
        .parse::<i64>()
        .ok()
        .filter(|&n| n >= 0)
        .ok_or("时间应为非负整数毫秒")?;
    let mode = match lang {
        "original" => Language::Original,
        "translation" => Language::Translation,
        "auto" => Language::Auto,
        "both" => Language::Both,
        _ => return Err("不支持的语言模式"),
    };
    let mut content = String::new();
    let file = File::open(path).map_err(|_| "无法打开指定的 LRC 文件")?;
    if !file.metadata().is_ok_and(|m| m.is_file()) {
        return Err("请选择本地普通文件");
    }
    file.take(1024 * 1024 + 1)
        .read_to_string(&mut content)
        .map_err(|_| "读取失败，请检查 UTF-8 编码")?;
    let track = lrc::track(&content, 32)?;
    if let Some(page) = track.page(ms, 0, mode, true) {
        text_report(Channel::Native, page.display)?;
        println!(
            "{} ms  ·  {}  ·  {}/{}  |  {}",
            ms,
            if page.translated { "译文" } else { "原文" },
            page.number,
            page.total,
            page.display
        );
    } else {
        println!("{ms} ms  ·  尚未开始");
    }
    Ok(())
}

fn timed(track: &NativeTrack, seconds: &str) -> Result<(), &'static str> {
    let seconds = seconds
        .parse::<u64>()
        .ok()
        .filter(|n| (1..=600).contains(n))
        .ok_or("请输入 1 到 600 秒")?;
    let start = Instant::now();
    let limit = Duration::from_secs(seconds);
    let mut sim = Preview::default();
    let mut writes = 0;
    let mut ticks = 0;
    let mut cycle = 0;
    while start.elapsed() < limit {
        let now = start.elapsed().as_millis() as u64;
        if cycle != now / 31000 {
            sim.clear_lyric();
            cycle = now / 31000;
        }
        if let Some(page) = track.page((now % 31000) as i64, 31000, Language::Auto, true) {
            if let Some(report) = sim.pending(page.display, now)? {
                sim.confirmed(report, now, now);
                writes += 1;
            }
        }
        ticks += 1;
        thread::sleep(Duration::from_millis(200).min(limit.saturating_sub(start.elapsed())));
    }
    println!("离线模拟完成  ·  {ticks} 次检查  ·  {writes} 次模拟刷新  ·  0 次 USB 操作");
    Ok(())
}

fn run(args: &[String]) -> Result<(), &'static str> {
    match args {
        [] => demo(&lrc::track(DEMO, 32)?),
        [option] if option == "--demo" => demo(&lrc::track(DEMO, 32)?),
        [option] if option == "--help" || option == "-h" => {
            println!("{HELP}");
            Ok(())
        }
        [option, text] if option == "--text" => {
            let pages = split(text, 32);
            if pages.is_empty() {
                return Err("请输入可显示的文字");
            }
            for (i, page) in pages.iter().enumerate() {
                let packet = text_report(Channel::Caption, page)?;
                println!(
                    "[{}/{}]  {}  ·  {} 字节",
                    i + 1,
                    pages.len(),
                    page,
                    packet[7]
                );
            }
            Ok(())
        }
        [option, path, ms] if option == "--lrc" => local_lrc(path, ms, "original"),
        [option, path, ms, lang] if option == "--lrc" => local_lrc(path, ms, lang),
        [option, seconds] if option == "--loop" => timed(&lrc::track(DEMO, 32)?, seconds),
        _ => Err(HELP),
    }
}

fn main() -> ExitCode {
    let args: Vec<_> = env::args().skip(1).collect();
    match run(&args) {
        Ok(()) => ExitCode::SUCCESS,
        Err(message) => {
            eprintln!("{message}");
            ExitCode::from(2)
        }
    }
}
