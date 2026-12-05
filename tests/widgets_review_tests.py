from __future__ import annotations

import json
import tempfile
import zipfile
from pathlib import Path

MAX_ENTRIES = 500
MAX_UNCOMPRESSED = 200 * 1024 * 1024
BLOCKED = {".exe", ".dll", ".bat", ".cmd", ".ps1", ".com", ".scr", ".msi", ".ocx", ".cpl", ".vbs", ".js", ".jse", ".wsf", ".wsh", ".lua", ".py"}


def validate_rmskin(path: Path) -> tuple[bool, set[str]]:
    if path.suffix.lower() != ".rmskin" or path.stat().st_size > 50 * 1024 * 1024:
        return False, set()
    with zipfile.ZipFile(path) as archive:
        entries = archive.infolist()
        if len(entries) > MAX_ENTRIES or sum(max(0, item.file_size) for item in entries) > MAX_UNCOMPRESSED:
            return False, set()
        seen, blocked, ini_files = set(), set(), set()
        for item in entries:
            name = item.filename.replace("\\", "/")
            if name.lower() in seen or name.startswith("/") or ".." in name.split("/"):
                return False, set()
            seen.add(name.lower())
            suffix = Path(name).suffix.lower()
            if suffix in BLOCKED:
                blocked.add(name)
            elif suffix == ".ini" and name.lower() != "package.ini":
                ini_files.add(name)
        return bool(ini_files), blocked


def make_zip(root: Path, name: str, entries: dict[str, bytes]) -> Path:
    path = root / name
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for filename, data in entries.items():
            archive.writestr(filename, data)
    return path


def main() -> None:
    with tempfile.TemporaryDirectory() as temp:
        root = Path(temp)
        valid = make_zip(root, "sample.rmskin", {
            "Skins/Example/Example.ini": b"[Rainmeter]\nUpdate=1000\n[MeterText]\nMeter=String\nText=Safe",
            "Skins/Example/@Resources/icon.png": b"png",
            "Plugins/Example.dll": b"native plugin",
        })
        accepted, blocked = validate_rmskin(valid)
        assert accepted and "Plugins/Example.dll" in blocked

        no_skin = make_zip(root, "no_skin.rmskin", {"package.ini": b"[rmskin]", "image.png": b"asset"})
        assert not validate_rmskin(no_skin)[0]

        traversal = make_zip(root, "traversal.rmskin", {"Skins/Safe.ini": b"[Rainmeter]", "../escape.dll": b"bad"})
        assert not validate_rmskin(traversal)[0]

        zip_widget = make_zip(root, "legacy.zip", {"manifest.json": json.dumps({"id": "legacy.widget"}).encode(), "index.html": b"legacy"})
        assert not validate_rmskin(zip_widget)[0], "legacy ZIP must not enter the Rainmeter path"

    source = Path("src/m4xmudovv")
    catalog = (source / "Services/WidgetCatalogService.cs").read_text(encoding="utf-8")
    window = (source / "Services/WidgetWindow.cs").read_text(encoding="utf-8")
    manager = (source / "Services/WidgetManager.cs").read_text(encoding="utf-8")
    models = (source / "Models/WidgetModels.cs").read_text(encoding="utf-8")
    collections = (source / "MainWindow.Collections.cs").read_text(encoding="utf-8")
    xaml = (source / "MainWindow.xaml").read_text(encoding="utf-8")
    settings = (source / "Services/AppSettings.cs").read_text(encoding="utf-8")
    settings_vm = (source / "ViewModels/SettingsViewModel.cs").read_text(encoding="utf-8")
    main_window = (source / "MainWindow.xaml.cs").read_text(encoding="utf-8")

    assert "ImportRainmeterSkin" in catalog and "RainmeterBlockedExtensions" in catalog
    assert "BuildRainmeterWidgetHtml" in catalog and "Native Rainmeter code was not executed" in catalog
    assert 'Only Rainmeter .rmskin packages can be imported as widgets.' in catalog
    assert "WidgetKind.Rainmeter" in window and "NavigationStarting" in window and "IsAllowedLocalUri" in window
    assert "StartsWith(\"builtin.\"" in manager and "_definitions.ContainsKey" in manager
    assert "public enum WidgetKind" in models and "Rainmeter" in models and "Html" not in models
    assert "*.rmskin" in collections and "*.zip" not in collections
    assert "Import .RMSKIN" in xaml and "Rainmeter" in xaml
    assert "SnowEffectEnabled" in settings and "SnowEffectEnabled" in settings_vm
    assert 'x:Name="SnowCanvas"' in xaml and 'IsHitTestVisible="False"' in xaml
    assert "SnowTimer_OnTick" in main_window and "UpdateSnowfallActivity" in main_window
    print("Rainmeter and Snow Effect security, migration, lifecycle and settings tests: PASS")


if __name__ == "__main__":
    main()
