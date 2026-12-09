#!/usr/bin/env python3
"""Static guards for the performance work (they complement the real Windows smoke test).

The WPF app cannot run on Linux, so these checks pin down the low-risk optimizations whose
absence would silently bring back the old behaviour:

* selection used to walk every card and raise a PropertyChanged for each one,
* the settings page used to enumerate the thumbnail cache on the UI thread,
* typing in the search box used to rebuild the whole grid on each keystroke,
* the details preview used to decode the full-resolution image into a 200-DIP box,
* the theme was parsed twice at startup,
* deleting the previous quality's thumbnails ran on the UI thread.

Run: python3 tests/performance_tests.py
"""

from __future__ import annotations

from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src" / "m4xmudovv"
TESTS = ROOT / "tests"
WORKFLOWS = ROOT / ".github" / "workflows"


def read(rel: str) -> str:
    return (SRC / rel).read_text(encoding="utf-8")


def test_selection_is_constant_time() -> None:
    main = read("MainWindow.xaml.cs")
    collections = read("MainWindow.Collections.cs")
    assert "private void SetActiveWallpaper(WallpaperItem? item)" in main
    assert "SetActiveWallpaper(item);" in main, "SelectWallpaper must use the O(1) helper"
    assert "SetActiveWallpaper(null);" in collections, "ClearSelection must use the O(1) helper"
    assert "foreach (var wallpaper in _wallpapers) wallpaper.IsActive" not in main, \
        "selecting a wallpaper must not walk every library item"
    assert "foreach (var wallpaper in _wallpapers) wallpaper.IsActive" not in collections


def test_cache_stats_are_off_the_ui_thread() -> None:
    vm = read("ViewModels/SettingsViewModel.cs")
    assert "Task.Run(() => _thumbnails.GetCacheStats())" in vm
    assert "_cacheRefreshVersion" in vm, "stale asynchronous cache reads must be discarded"


def test_search_is_debounced() -> None:
    main = read("MainWindow.xaml.cs")
    assert "_searchDebounceTimer" in main
    assert "private void SearchBox_OnTextChanged(object sender, TextChangedEventArgs e)" in main
    # The old one-line handler rebuilt the grid synchronously.
    assert "=> RefreshLibraryView();" not in main.split("private void SearchBox_OnTextChanged", 1)[1][:200]


def test_details_preview_is_decode_bounded() -> None:
    main = read("MainWindow.xaml.cs")
    assert "PreviewDecodeSize = 1280" in main
    assert "DecodePixelWidth = PreviewDecodeSize" in main or "DecodePixelHeight = PreviewDecodeSize" in main
    # The exact resolution text must still come from the image header, not from the scaled decode.
    assert "ReadImagePixelSize" in main


def test_theme_is_not_parsed_twice_at_startup() -> None:
    theme = read("Services/ThemeService.cs")
    assert "_appliedLight" in theme
    assert "this exact theme is already loaded" in theme


def test_quality_purge_runs_off_the_ui_thread() -> None:
    main = read("MainWindow.xaml.cs")
    assert "Task.Run(_thumbnailService.PurgeOtherQualities)" in main


def test_startup_phases_are_logged_for_measurement() -> None:
    app = (SRC / "App.xaml.cs").read_text(encoding="utf-8")
    main = read("MainWindow.xaml.cs")
    assert "main window ready" in app
    assert "window XAML loaded in" in main
    assert "library (" in main and "loaded in" in main


def test_real_windows_harness_exists() -> None:
    script = TESTS / "windows_perf_smoke.ps1"
    workflow = WORKFLOWS / "windows-perf.yml"
    assert script.exists() and script.stat().st_size > 1000
    text = script.read_text(encoding="utf-8")
    assert "WorkingSet64" in text and "TotalProcessorTime" in text and "report.json" in text
    assert workflow.exists()
    assert "workflow_dispatch" in workflow.read_text(encoding="utf-8")


def main() -> None:
    tests = [
        test_selection_is_constant_time,
        test_cache_stats_are_off_the_ui_thread,
        test_search_is_debounced,
        test_details_preview_is_decode_bounded,
        test_theme_is_not_parsed_twice_at_startup,
        test_quality_purge_runs_off_the_ui_thread,
        test_startup_phases_are_logged_for_measurement,
        test_real_windows_harness_exists,
    ]
    for test in tests:
        test()
    print(f"performance contract tests passed ({len(tests)} checks)")


if __name__ == "__main__":
    main()
