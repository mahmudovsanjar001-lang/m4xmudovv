from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src/m4xmudovv"

def test_widgets_removed():
    for rel in ["Models/WidgetModels.cs", "Services/WidgetCatalogService.cs", "Services/WidgetManager.cs", "Services/WidgetWindow.cs", "Services/GlassEffectService.cs"]:
        assert not (SRC / rel).exists(), rel
    for rel in ["MainWindow.xaml", "MainWindow.xaml.cs", "MainWindow.Collections.cs", "Services/AppSettings.cs", "ViewModels/SettingsViewModel.cs"]:
        text = (SRC / rel).read_text(encoding="utf-8")
        assert "Widget" not in text and "GlassEffect" not in text

def test_stop_resume_and_languages():
    xaml = (SRC / "MainWindow.xaml").read_text(encoding="utf-8")
    code = (SRC / "MainWindow.xaml.cs").read_text(encoding="utf-8")
    settings = (SRC / "Services/AppSettings.cs").read_text(encoding="utf-8")
    assert "StopResume_OnClick" in xaml and "StopResume_OnClick" in code
    assert "AppLanguage" in settings and "English" in xaml and "Uzbek" in xaml and "Russian" in xaml

if __name__ == "__main__":
    test_widgets_removed(); test_stop_resume_and_languages(); print("v3.3.3 contract tests passed")
