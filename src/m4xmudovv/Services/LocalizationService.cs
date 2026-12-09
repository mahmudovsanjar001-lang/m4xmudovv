using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace m4xmudovv.Services;

public static class LocalizationService
{
    private static readonly Dictionary<AppLanguage, IReadOnlyDictionary<string, string>> Catalogs = new()
    {
        [AppLanguage.English] = new Dictionary<string, string>(StringComparer.Ordinal),
        [AppLanguage.Uzbek] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Wallpapers"]="Fon rasmlari", ["Favorites"]="Sevimlilar", ["Playlists"]="Pleylistlar", ["Settings"]="Sozlamalar", ["About"]="Ilova haqida",
            ["Set as Wallpaper"]="Fon rasmi sifatida o‘rnatish", ["Stop"]="To‘xtatish", ["Resume"]="Davom ettirish", ["Language"]="Til", ["Appearance"]="Ko‘rinish",
            ["General"]="Umumiy", ["Performance"]="Unumdorlik", ["Snow effect"]="Qor effekti", ["Ready to preview"]="Ko‘rish uchun tayyor",
            ["Changes are applied immediately and saved automatically."]="O‘zgarishlar darhol qo‘llanadi va avtomatik saqlanadi.", ["English (ENG)"]="Ingliz tili (ENG)", ["Uzbek (UZB)"]="O‘zbek tili (UZB)", ["Russian (RUSS)"]="Rus tili (RUSS)"
        },
        [AppLanguage.Russian] = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Wallpapers"]="Обои", ["Favorites"]="Избранное", ["Playlists"]="Плейлисты", ["Settings"]="Настройки", ["About"]="О приложении",
            ["Set as Wallpaper"]="Установить как обои", ["Stop"]="Остановить", ["Resume"]="Продолжить", ["Language"]="Язык", ["Appearance"]="Внешний вид",
            ["General"]="Общие", ["Performance"]="Производительность", ["Snow effect"]="Снегопад", ["Ready to preview"]="Готово к просмотру",
            ["Changes are applied immediately and saved automatically."]="Изменения применяются сразу и сохраняются автоматически.", ["English (ENG)"]="Английский (ENG)", ["Uzbek (UZB)"]="Узбекский (UZB)", ["Russian (RUSS)"]="Русский (RUSS)"
        }
    };

    public static void Apply(DependencyObject root, AppLanguage language)
    {
        var reverse = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var catalog in Catalogs.Values)
            foreach (var pair in catalog) reverse[pair.Value] = pair.Key;
        TranslateTree(root, Catalogs[language], reverse);
    }

    private static void TranslateTree(DependencyObject node, IReadOnlyDictionary<string, string> target, IReadOnlyDictionary<string, string> reverse)
    {
        string? Translate(string value)
        {
            var english = reverse.TryGetValue(value, out var original) ? original : value;
            return target.TryGetValue(english, out var translated) ? translated : (english == value ? null : english);
        }
        if (node is TextBlock text && Translate(text.Text) is { } textValue) text.Text = textValue;
        if (node is Button button && button.Content is string content && Translate(content) is { } buttonValue) button.Content = buttonValue;
        if (node is HeaderedContentControl header && header.Header is string headerText && Translate(headerText) is { } headerValue) header.Header = headerValue;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) TranslateTree(VisualTreeHelper.GetChild(node, i), target, reverse);
    }
}
