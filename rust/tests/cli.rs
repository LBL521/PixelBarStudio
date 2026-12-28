use std::process::{Command, Output};

fn sim(args: &[&str]) -> Output {
    Command::new(env!("CARGO_BIN_EXE_pixelbar-sim"))
        .current_dir(env!("CARGO_MANIFEST_DIR"))
        .args(args)
        .output()
        .unwrap()
}

#[test]
fn demo_returns_to_idle() {
    let output = sim(&["--demo"]);
    assert!(output.status.success());
    let s = String::from_utf8(output.stdout).unwrap();
    assert!(s.contains("恢复同步"));
    assert!(s.trim_end().ends_with("2 / 10"));
}

#[test]
fn translation_seek_and_overflow() {
    let output = sim(&["--lrc", "../双语分页示例.lrc", "12345", "translation"]);
    assert!(output.status.success());
    assert!(String::from_utf8(output.stdout)
        .unwrap()
        .contains("玻璃窗后的小城慢慢醒来"));
    let text = sim(&["--text", "第一段文字已经接近显示上限，第二段文字在下一页。"]);
    assert!(text.status.success());
    assert_eq!(String::from_utf8(text.stdout).unwrap().lines().count(), 2);
}

#[test]
fn reject_unknown_options_and_invalid_limits() {
    for opts in [
        &["--text", "🙂"][..],
        &["--loop", "0"],
        &["--loop", "601"],
        &["--sync"],
        &["--lrc", "../README.md", "0"],
    ] {
        assert_eq!(sim(opts).status.code(), Some(2));
    }
}
