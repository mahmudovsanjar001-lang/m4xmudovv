#!/usr/bin/env python3
"""Static checks for the v3.3.6 three-language UI and the first-run defaults.

The WPF shell cannot run in CI on Linux, so these tests assert the invariants that make the
catalog and its usage safe: every referenced key exists in every language, the XAML parses,
and no Glass Effect / untranslated settings surface survived.

Run: python3 tests/localization_tests.py
"""

from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src/m4xmudovv"
CORE = ROOT / "src" / "m4xmudovv.Core"
CATALOG = SRC / "Localization" / "strings.json"
LANGUAGES = ("en", "uz", "ru")

failures: list[str] = []


def check(condition: bool, message: str) -> None:
    if not condition:
        failures.append(message)


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def sources() -> list[Path]:
    files = []
    for pattern in ("*.xaml", "*.cs"):
        files.extend(
            path
            for path in SRC.rglob(pattern)
            if "obj" not in path.parts and "bin" not in path.parts
        )
    return sorted(files)


def test_catalog_is_complete() -> None:
    check(CATALOG.is_file(), "Localization/strings.json is missing")
    if not CATALOG.is_file():
        return
    catalog = json.loads(read(CATALOG))
    check(set(catalog) == set(LANGUAGES), f"catalog languages are {sorted(catalog)}")
    english = set(catalog.get("en", {}))
    check(len(english) >= 400, f"catalog looks too small: {len(english)} keys")
    for language in LANGUAGES:
        values = catalog.get(language, {})
        check(set(values) == english, f"{language} has a different key set")
        empty = [key for key, value in values.items() if not str(value).strip()]
        check(not empty, f"{language} has empty values: {empty[:5]}")
    for key, value in catalog["en"].items():
        placeholders = sorted(re.findall(r"\{\d+\}", value))
        for language in LANGUAGES[1:]:
            check(
                sorted(re.findall(r"\{\d+\}", catalog[language][key])) == placeholders,
                f"{key}: {language} placeholders differ from English",
            )


def test_referenced_keys_exist() -> None:
    if not CATALOG.is_file():
        return
    catalog = json.loads(read(CATALOG))
    english = set(catalog["en"])
    missing: dict[str, set[str]] = {}
    for path in sources():
        text = read(path)
        used = set()
        used.update(re.findall(r"L\.([A-Za-z0-9_.]+)", text))
        used.update(
            re.findall(
                r"\b(?:LocalizationService\.)?(?:T|F)\(\s*\"([A-Za-z0-9_.]+)\"", text
            )
        )
        for key in used:
            if key == "some.key":  # documentation example in LocalizationService.cs
                continue
            if key not in english:
                missing.setdefault(key, set()).add(path.name)
    check(not missing, f"keys used but missing from the catalog: {sorted(missing)}")


def test_catalog_is_embedded_and_swappable() -> None:
    project = read(SRC / "m4xmudovv.csproj")
    check("Localization\\strings.json" in project or "Localization/strings.json" in project,
          "strings.json is not embedded in the WPF project")
    service = read(SRC / "Services" / "LocalizationService.cs")
    check("EmbeddedResource" not in service, "service must read the embedded catalog, not define it")
    check("MergedDictionaries" in service and "SetLanguage" in service,
          "language changes must swap the merged resource dictionary")
    check("LanguageChanged" in service, "code-side strings need a LanguageChanged event")
    app = read(SRC / "App.xaml.cs")
    check("LocalizationService.Initialize" in app, "localization must be initialized before windows")


def test_xaml_parses() -> None:
    for path in SRC.rglob("*.xaml"):
        if "obj" in path.parts or "bin" in path.parts:
            continue
        try:
            ET.parse(path)
        except ET.ParseError as error:
            check(False, f"{path.relative_to(ROOT)} is not valid XML: {error}")


def test_language_switch_refreshes_code_strings() -> None:
    main = read(SRC / "MainWindow.xaml.cs")
    settings_vm = read(SRC / "ViewModels" / "SettingsViewModel.cs")
    tray = read(SRC / "Views" / "TrayMenuWindow.xaml.cs")
    check("LocalizationService.LanguageChanged += OnLanguageChanged" in main,
          "MainWindow must refresh code-side text on language change")
    check("RefreshLocalization" in main and "_settingsVm.RefreshLocalization()" in main,
          "MainWindow must ask SettingsViewModel to refresh its text on language change")
    check("ApplyLanguage" in tray, "tray menu must re-render its status line on language change")


def test_glass_effect_is_gone() -> None:
    forbidden = ("GlassEffect", "Glass Effect", "glass effect")
    for path in sources():
        if "strings.json" in str(path):
            continue
        text = read(path)
        for needle in forbidden:
            check(needle not in text, f"{path.relative_to(ROOT)} still mentions {needle!r}")
    check("Glass" not in read(CORE / "Services" / "AppSettings.cs"),
          "AppSettings still contains a Glass setting")


def test_first_run_defaults_are_safe() -> None:
    settings = read(CORE / "Services" / "AppSettings.cs")
    store = read(CORE / "Services" / "SettingsStore.cs")
    service = read(SRC / "Services" / "SettingsService.cs")
    check("ApplyFirstRunDefaults" in settings, "AppSettings must define the first-run defaults")
    for toggle in (
        "StartMinimizedToTray",
        "MinimizeToTrayOnClose",
        "RememberWindowBounds",
        "RestoreAppState",
        "SnowEffectEnabled",
    ):
        check(toggle in settings, f"first-run defaults are missing {toggle}")
    check("ApplyToLockScreen" not in settings.split("ApplyFirstRunDefaults")[1][:1200],
          "ApplyToLockScreen must not be enabled automatically (it changes the sign-in screen)")
    check("IsFirstRun" in store, "SettingsStore must report whether settings.json already existed")
    check("ApplyFirstRunDefaults" in service and "IsFirstRun" in service,
          "SettingsService must apply defaults only on a real first run")
    app = read(SRC / "App.xaml.cs")
    check("IsFirstRun" in app, "the first launch must stay visible even with Start minimized enabled")


def test_update_checker_returns_structured_statuses() -> None:
    core = read(CORE / "Services" / "UpdateChecker.cs")
    for status in ("NoSource", "InvalidUrl", "UpToDate", "Available",
                   "InvalidVersion", "ServerUnreachable", "Timeout", "InvalidJson"):
        check(status in core, f"UpdateCheckStatus is missing {status}")
    vm = read(SRC / "ViewModels" / "SettingsViewModel.cs")
    check("UpdateCheckStatus" in vm, "SettingsViewModel must translate update statuses")
    linux = read(ROOT / "src" / "m4xmudovv.Linux" / "ViewModels" / "MainViewModel.cs")
    check("UpdateChecker.Describe" in linux, "the Linux shell must use the English description")


def test_intel_optimizations_are_present() -> None:
    host = read(SRC / "Services" / "DesktopWallpaperHost.cs")
    main = read(SRC / "MainWindow.xaml.cs")
    html_host = read(SRC / "Services" / "HtmlWallpaperHost.cs")
    html_window = read(SRC / "Services" / "HtmlWallpaperWindow.cs")
    check("PauseVideoForSessionLock" in host and "ResumeVideoForSessionUnlock" in host,
          "session lock must pause the video wallpaper")
    check("PauseVideoForSessionLock" in main and "_videoPausedForSessionLock" in main,
          "MainWindow must pause decoding while the session is locked")
    check("CoreWebView2Environment.CreateAsync" in html_host and "_environment = null" in html_host,
          "the HTML host must own one shared environment and release it on stop")
    check("EnsureCoreWebView2Async(await _environment)" in html_window,
          "HTML windows must reuse the host's environment instead of creating one each")


if __name__ == "__main__":
    test_catalog_is_complete()
    test_referenced_keys_exist()
    test_catalog_is_embedded_and_swappable()
    test_xaml_parses()
    test_language_switch_refreshes_code_strings()
    test_glass_effect_is_gone()
    test_first_run_defaults_are_safe()
    test_update_checker_returns_structured_statuses()
    test_intel_optimizations_are_present()
    if failures:
        print("localization tests FAILED")
        for failure in failures:
            print(" -", failure)
        sys.exit(1)
    print("localization / first-run tests passed")
