#!/usr/bin/env python3
"""Static checks for the cross-platform split.

The Windows app cannot be *run* on Linux in CI (WPF needs a Windows desktop), and the Avalonia
shell needs a display server, so these tests assert the structural guarantees that make the split
safe: the core library is UI-framework neutral, the Linux shell only depends on the core, and the
packaging files stay valid.

Run: python3 tests/linux_shell_tests.py
"""

from __future__ import annotations

import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CORE = ROOT / "src" / "m4xmudovv.Core"
LINUX = ROOT / "src" / "m4xmudovv.Linux"
PACKAGING = ROOT / "packaging" / "linux"

failures: list[str] = []


def check(condition: bool, message: str) -> None:
    if not condition:
        failures.append(message)


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def core_sources() -> list[Path]:
    return [path for path in CORE.rglob("*.cs") if "obj" not in path.parts and "bin" not in path.parts]


def test_core_is_ui_neutral() -> None:
    check(CORE.is_dir(), "src/m4xmudovv.Core is missing")

    project = ET.parse(CORE / "m4xmudovv.Core.csproj").getroot()
    frameworks = [
        element.text
        for element in project.iter()
        if element.tag.endswith("TargetFramework") and element.text
    ]
    check(frameworks == ["net8.0"], f"core must target plain net8.0, found {frameworks!r}")
    check(
        all("-windows" not in (framework or "") for framework in frameworks),
        "core must not target a Windows-specific framework",
    )

    forbidden = (
        r"\busing\s+System\.Windows\b",
        r"\busing\s+System\.Windows\.Media\b",
        r"\busing\s+Microsoft\.Web\.WebView2\b",
        r"\busing\s+LibVLCSharp\b",
        r"\busing\s+System\.Windows\.Forms\b",
        r"\bDllImport\b",
    )
    for source in core_sources():
        text = read(source)
        for pattern in forbidden:
            check(
                re.search(pattern, text) is None,
                f"{source.relative_to(ROOT)} contains {pattern!r}; the core must stay UI-neutral",
            )


def test_core_keeps_shared_models() -> None:
    expected = [
        "Models/WallpaperItem.cs",
        "Models/Playlist.cs",
        "Models/WidgetModels.cs",
        "Services/AppSettings.cs",
        "Services/AppPaths.cs",
        "Services/IWallpaperHost.cs",
        "Services/SettingsStore.cs",
        "Services/WallpaperApplyModels.cs",
        "Services/WallpaperImportService.cs",
        "Services/WallpaperLibraryStore.cs",
        "Services/WidgetCatalogService.cs",
        "ViewModels/ObservableObject.cs",
    ]
    for relative in expected:
        check((CORE / relative).is_file(), f"core file moved or deleted: {relative}")

    # Thumbnails must stay UI-neutral so both shells can bind to them.
    for relative in ("Models/WallpaperItem.cs", "Models/Playlist.cs"):
        text = read(CORE / relative)
        check("ImageSource" not in text, f"{relative} must not reference WPF's ImageSource")


def test_app_data_path() -> None:
    # On Unix, Environment.GetFolderPath(LocalApplicationData) is empty until the directory exists;
    # resolving it directly would make the app write into the current working directory.
    app_paths = CORE / "Services" / "AppPaths.cs"
    check(app_paths.is_file(), "core AppPaths helper is missing")
    for source in core_sources():
        if source.name == "AppPaths.cs":
            continue
        check(
            "SpecialFolder.LocalApplicationData" not in read(source),
            f"{source.relative_to(ROOT)} must resolve data through AppPaths",
        )
    for source in LINUX.rglob("*.cs"):
        if "obj" in source.parts or "bin" in source.parts:
            continue
        check(
            "SpecialFolder.LocalApplicationData" not in read(source),
            f"{source.relative_to(ROOT)} must resolve data through AppPaths",
        )


def test_linux_shell() -> None:
    check((LINUX / "m4xmudovv.Linux.csproj").is_file(), "Linux shell project is missing")
    check((LINUX / "Program.cs").is_file(), "Linux shell entry point is missing")
    check((LINUX / "App.axaml").is_file(), "Linux shell App.axaml is missing")
    check((LINUX / "Views" / "MainWindow.axaml").is_file(), "Linux shell main window is missing")
    check(
        (LINUX / "Services" / "LinuxWallpaperHost.cs").is_file(),
        "Linux wallpaper host is missing",
    )
    check(
        (LINUX / "Services" / "LinuxThumbnailService.cs").is_file(),
        "Linux thumbnail service is missing",
    )

    platform_files = [
        "IWallpaperBackend.cs",
        "LinuxBackendFactory.cs",
        "WallpaperBackendBase.cs",
        "GnomeWallpaperBackend.cs",
        "KdeWallpaperBackend.cs",
        "HyprlandWallpaperBackend.cs",
        "SwayWallpaperBackend.cs",
        "X11WallpaperBackend.cs",
        "UnsupportedWallpaperBackend.cs",
    ]
    for name in platform_files:
        check(
            (LINUX / "Services" / "Platform" / name).is_file(),
            f"Linux platform backend file is missing: {name}",
        )

    project = ET.parse(LINUX / "m4xmudovv.Linux.csproj").getroot()
    text = ET.tostring(project, encoding="unicode")

    check(
        "m4xmudovv.Core.csproj" in text,
        "the Linux shell must reference src/m4xmudovv.Core",
    )
    check(
        "m4xmudovv\\m4xmudovv.csproj" not in text and "m4xmudovv/m4xmudovv.csproj" not in text,
        "the Linux shell must not reference the WPF project",
    )
    check(
        "-windows" not in text,
        "the Linux shell must not target a Windows-specific framework",
    )

    host = read(LINUX / "Services" / "LinuxWallpaperHost.cs")
    check("ILinuxWallpaperHost" in host, "LinuxWallpaperHost must implement ILinuxWallpaperHost")

    # The shell must never shell out through a command string: ArgumentList only.
    for source in LINUX.rglob("*.cs"):
        if "obj" in source.parts or "bin" in source.parts:
            continue
        body = read(source)
        check(
            "ProcessStartInfo(" not in body or "ArgumentList" in body or "FileName =" in body,
            f"{source.relative_to(ROOT)} starts a process without ArgumentList/FileName",
        )


def test_packaging() -> None:
    desktop = PACKAGING / "m4xmudovv.desktop"
    check(desktop.is_file(), "packaging/linux/m4xmudovv.desktop is missing")
    if desktop.is_file():
        text = read(desktop)
        for key in ("Type=Application", "Name=m4xmudovv", "Exec=m4xmudovv", "Icon=m4xmudovv", "Terminal=false"):
            check(key in text, f"desktop entry is missing {key!r}")

    installer = PACKAGING / "install.sh"
    check(installer.is_file(), "packaging/linux/install.sh is missing")
    if installer.is_file():
        check(installer.stat().st_mode & 0o111 != 0, "install.sh must be executable")
        syntax = subprocess.run(
            ["bash", "-n", str(installer)],
            capture_output=True,
            text=True,
            check=False,
        )
        check(syntax.returncode == 0, f"install.sh has a syntax error: {syntax.stderr.strip()}")
        text = read(installer)
        for flag in ("--publish-only", "--uninstall", "--help"):
            check(flag in text, f"install.sh does not document {flag}")

    workflow = ROOT / ".github" / "workflows" / "linux-build.yml"
    check(workflow.is_file(), "Linux CI workflow is missing")


def main() -> int:
    test_core_is_ui_neutral()
    test_core_keeps_shared_models()
    test_app_data_path()
    test_linux_shell()
    test_packaging()

    if failures:
        print("Linux shell structure tests: FAIL")
        for failure in failures:
            print(f"  - {failure}")
        return 1

    print("Linux shell structure tests: PASS")
    return 0


if __name__ == "__main__":
    sys.exit(main())
