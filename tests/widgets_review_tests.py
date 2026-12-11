from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src/m4xmudovv"
CORE = ROOT / "src/m4xmudovv.Core"

def test_widgets_removed():
    # v3.3.3 removed the Rainmeter widget layer; the shared Core extraction moved some of those files, so
    # check both locations.
    for base in (SRC, CORE):
        for rel in ["Models/WidgetModels.cs", "Services/WidgetCatalogService.cs", "Services/WidgetManager.cs", "Services/WidgetWindow.cs", "Services/GlassEffectService.cs"]:
            assert not (base / rel).exists(), base / rel
    for rel in ["MainWindow.xaml", "MainWindow.xaml.cs", "MainWindow.Collections.cs", "ViewModels/SettingsViewModel.cs"]:
        text = (SRC / rel).read_text(encoding="utf-8")
        assert "Widget" not in text and "GlassEffect" not in text
    settings = (CORE / "Services/AppSettings.cs").read_text(encoding="utf-8")
    assert "Widget" not in settings and "GlassEffect" not in settings

def test_stop_resume_and_languages():
    xaml = (SRC / "MainWindow.xaml").read_text(encoding="utf-8")
    code = (SRC / "MainWindow.xaml.cs").read_text(encoding="utf-8")
    settings = (CORE / "Services/AppSettings.cs").read_text(encoding="utf-8")
    assert "StopResume_OnClick" in xaml and "StopResume_OnClick" in code
    # v3.3.6 replaced the hardcoded language names with the shared three-language catalog.
    assert "AppLanguage" in settings
    assert "LanguageIndex" in xaml
    for key in ("L.language.en", "L.language.uz", "L.language.ru"):
        assert key in xaml, key

if __name__ == "__main__":
    test_widgets_removed(); test_stop_resume_and_languages(); print("widget/language contract tests passed")
