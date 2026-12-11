using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace m4xmudovv.Services;

/// <summary>
/// Three-language UI (English, Uzbek, Russian) driven by one JSON catalog.
///
/// XAML text is bound as <c>{DynamicResource L.some.key}</c>. On a language change the service builds a fresh
/// <see cref="ResourceDictionary"/> with the same keys and swaps the merged dictionary instance, so every
/// DynamicResource reference updates instantly without walking the visual tree.
///
/// Code-side strings use <see cref="T"/> / <see cref="F"/> and refresh themselves in
/// <see cref="LanguageChanged"/> (status line, counts, dialog titles, ...).
/// </summary>
public static class LocalizationService
{
    private const string ResourceName = "m4xmudovv.Localization.strings.json";
    private const string KeyPrefix = "L.";
    private static readonly AppLanguage[] LanguageOrder = [AppLanguage.English, AppLanguage.Uzbek, AppLanguage.Russian];

    private static readonly Dictionary<AppLanguage, IReadOnlyDictionary<string, string>> Catalogs = LoadCatalogs();
    private static IReadOnlyDictionary<string, string> _current = Catalogs[AppLanguage.English];
    private static ResourceDictionary? _dictionary;

    /// <summary>The language currently applied to the UI.</summary>
    public static AppLanguage Current { get; private set; } = AppLanguage.English;

    /// <summary>Raised after the catalog has been swapped, so dynamic (code-side) text can be refreshed.</summary>
    public static event EventHandler? LanguageChanged;

    /// <summary>Loads the catalog and applies the saved language. Safe to call once, before the first window is created.</summary>
    public static void Initialize(AppLanguage language) => ApplyLanguage(language, notify: false);

    /// <summary>Switches the whole UI to <paramref name="language"/> and notifies dynamic text owners.</summary>
    public static void SetLanguage(AppLanguage language) => ApplyLanguage(language, notify: true);

    /// <summary>Translates a catalog key. Unknown keys fall back to English and then to the key itself.</summary>
    public static string T(string key)
    {
        if (_current.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value)) return value;
        if (Catalogs[AppLanguage.English].TryGetValue(key, out var english)) return english;
        return key;
    }

    /// <summary>Translates a key and applies <see cref="string.Format(string,object?)"/> arguments.</summary>
    public static string F(string key, params object?[] args)
    {
        var pattern = T(key);
        if (args.Length == 0) return pattern;
        try { return string.Format(CultureInfo.CurrentCulture, pattern, args); }
        catch (FormatException) { return pattern; }
    }

    /// <summary>Human-readable language name, used by the tray tooltip and diagnostics.</summary>
    public static string LanguageName(AppLanguage language) => language switch
    {
        AppLanguage.Uzbek => "O‘zbekcha",
        AppLanguage.Russian => "Русский",
        _ => "English"
    };

    private static void ApplyLanguage(AppLanguage language, bool notify)
    {
        if (!Enum.IsDefined(language)) language = AppLanguage.English;
        Current = language;
        _current = Catalogs[language];

        var application = Application.Current;
        if (application is not null)
        {
            var fresh = BuildDictionary(_current);
            var merged = application.Resources.MergedDictionaries;
            var index = _dictionary is null ? -1 : merged.IndexOf(_dictionary);
            if (index >= 0) merged[index] = fresh;
            else merged.Add(fresh);
            _dictionary = fresh;
        }

        if (notify) LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    private static ResourceDictionary BuildDictionary(IReadOnlyDictionary<string, string> catalog)
    {
        var dictionary = new ResourceDictionary();
        foreach (var pair in catalog) dictionary[KeyPrefix + pair.Key] = pair.Value;
        return dictionary;
    }

    private static Dictionary<AppLanguage, IReadOnlyDictionary<string, string>> LoadCatalogs()
    {
        var result = new Dictionary<AppLanguage, IReadOnlyDictionary<string, string>>();
        foreach (var language in LanguageOrder)
            result[language] = new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is null) return result;

            using var document = JsonDocument.Parse(stream);
            foreach (var language in LanguageOrder)
            {
                var code = language switch
                {
                    AppLanguage.Uzbek => "uz",
                    AppLanguage.Russian => "ru",
                    _ => "en"
                };
                if (!document.RootElement.TryGetProperty(code, out var section)) continue;
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in section.EnumerateObject())
                    if (property.Value.ValueKind == JsonValueKind.String)
                        map[property.Name] = property.Value.GetString() ?? string.Empty;
                result[language] = map;
            }
        }
        catch (Exception ex)
        {
            // A broken catalog must never prevent the app from starting: English keys render as-is.
            AppLog.Error("Localization catalog could not be loaded.", ex);
        }
        return result;
    }

    /// <summary>Backwards-compatible helper: applies a language to the whole app (the tree walk is no longer needed).</summary>
    [Obsolete("Use Initialize/SetLanguage; XAML uses DynamicResource and updates automatically.")]
    public static void Apply(DependencyObject root, AppLanguage language) => SetLanguage(language);
}
