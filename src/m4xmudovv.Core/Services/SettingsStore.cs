using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace m4xmudovv.Services;

/// <summary>
/// Reads and writes settings.json atomically. Platform-neutral: the UI shell adds debouncing
/// (<c>DispatcherTimer</c> on WPF, <c>DispatcherTimer</c> on Avalonia) on top of this store.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _file;

    public SettingsStore(string? filePath = null)
    {
        _file = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "m4xmudovv",
            "settings.json");
    }

    public string FilePath => _file;

    public AppSettings Load()
    {
        AppSettings settings;
        try { settings = File.Exists(_file) ? LoadFromDisk() : new AppSettings(); }
        catch (JsonException) { settings = new AppSettings(); }
        catch (IOException) { settings = new AppSettings(); }
        catch (UnauthorizedAccessException) { settings = new AppSettings(); }
        catch (NotSupportedException) { settings = new AppSettings(); }
        settings.Sanitize();
        return settings;
    }

    private AppSettings LoadFromDisk()
    {
        var json = File.ReadAllText(_file);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
    }

    /// <summary>Saves immediately. Returns false if the file could not be written.</summary>
    public bool Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, _file, overwrite: true);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        // A hand-edited value or a non-finite number must never crash the caller.
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        {
            AppLog.Error("settings.json could not be serialized; settings were not saved.", ex);
            return false;
        }
    }
}
