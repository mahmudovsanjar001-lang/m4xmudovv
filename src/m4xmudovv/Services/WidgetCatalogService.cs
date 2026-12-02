using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using m4xmudovv.Models;

namespace m4xmudovv.Services;

internal sealed class WidgetCatalogService
{
    private const long MaxArchiveBytes = 50L * 1024 * 1024;
    private const long MaxUncompressedBytes = 200L * 1024 * 1024;
    private const int MaxEntries = 500;
    private static readonly string[] ForbiddenExtensions = [".exe", ".dll", ".bat", ".cmd", ".ps1", ".com", ".scr", ".msi"];
    private static readonly HashSet<string> RainmeterBlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".ocx", ".cpl", ".msi", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jse", ".wsf", ".wsh", ".lua", ".py" };
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "m4xmudovv", "Widgets");

    public IReadOnlyList<WidgetDefinition> BuiltIns { get; } =
    [
        new() { Id = "builtin.clock", Name = "Digital Clock", Description = "A lightweight digital clock with date and 12/24-hour display.", Author = "m4xmudovv", Kind = WidgetKind.DigitalClock, BuiltIn = true, DefaultWidth = 300, DefaultHeight = 150 },
        new() { Id = "builtin.weather", Name = "Weather", Description = "Current weather from Open-Meteo after you choose a location.", Author = "m4xmudovv", Kind = WidgetKind.Weather, BuiltIn = true, DefaultWidth = 320, DefaultHeight = 190 },
        new() { Id = "builtin.calendar", Name = "Calendar", Description = "A compact monthly calendar with the current day highlighted.", Author = "m4xmudovv", Kind = WidgetKind.Calendar, BuiltIn = true, DefaultWidth = 300, DefaultHeight = 250 },
        new() { Id = "builtin.system", Name = "System Monitor", Description = "Live CPU and memory usage with low-frequency updates.", Author = "m4xmudovv", Kind = WidgetKind.SystemMonitor, BuiltIn = true, DefaultWidth = 300, DefaultHeight = 180 },
        new() { Id = "builtin.music", Name = "Music Player", Description = "A safe shell for Windows media controls when a media session is available.", Author = "m4xmudovv", Kind = WidgetKind.MusicPlayer, BuiltIn = true, DefaultWidth = 320, DefaultHeight = 150 }
    ];

    public WidgetCatalogService() => Directory.CreateDirectory(_root);

    public IReadOnlyList<WidgetDefinition> DiscoverImported()
    {
        var result = new List<WidgetDefinition>();
        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            try
            {
                var manifestPath = Path.Combine(directory, "manifest.json");
                if (!File.Exists(manifestPath)) continue;
                var manifest = JsonSerializer.Deserialize<WidgetManifest>(File.ReadAllText(manifestPath));
                if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Name) || !IsSafeId(manifest.Id) || !string.Equals(manifest.EntryPoint, "index.html", StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(directory, "index.html"))) continue;
                result.Add(ToDefinition(manifest, directory));
            }
            catch (Exception ex) { AppLog.Warn($"Skipping invalid widget package '{directory}'.", ex); }
        }
        return result;
    }

    public (WidgetDefinition? Definition, string Message) ImportZip(string archivePath)
    {
        try
        {
            var info = new FileInfo(archivePath);
            if (!info.Exists) return (null, "The selected ZIP file does not exist.");
            if (info.Length > MaxArchiveBytes) return (null, "Widget ZIP files must be 50 MB or smaller.");
            using var archive = ZipFile.OpenRead(archivePath);
            if (archive.Entries.Count > MaxEntries) return (null, "The widget contains too many files.");
            if (archive.Entries.Sum(entry => Math.Max(0, entry.Length)) > MaxUncompressedBytes) return (null, "The widget expands beyond the 200 MB safety limit.");
            var manifestEntry = archive.GetEntry("manifest.json");
            if (manifestEntry is null) return (null, "The ZIP must contain a root manifest.json file.");
            var manifest = JsonSerializer.Deserialize<WidgetManifest>(ReadEntry(manifestEntry));
            if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Name)) return (null, "manifest.json is missing id or name.");
            if (!string.Equals(manifest.EntryPoint, "index.html", StringComparison.OrdinalIgnoreCase)) return (null, "Only index.html entry points are supported.");
            if (archive.GetEntry("index.html") is null) return (null, "The ZIP must contain index.html at its root.");
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                var normalized = entry.FullName.Replace('\\', '/');
                if (normalized.StartsWith("/", StringComparison.Ordinal) || normalized.Split('/').Any(part => part == "..")) return (null, "The ZIP contains an unsafe path.");
                if (!paths.Add(normalized)) return (null, "The ZIP contains duplicate paths.");
                if (ForbiddenExtensions.Contains(Path.GetExtension(normalized), StringComparer.OrdinalIgnoreCase)) return (null, "Executable files are not allowed in widget packages.");
            }
            var safeId = manifest.Id;
            if (!IsSafeId(safeId)) return (null, "The widget id contains unsupported characters.");
            var destination = Path.Combine(_root, safeId);
            if (Directory.Exists(destination)) return (null, "A widget with this id is already installed. Remove it before importing a replacement.");
            var temporary = Path.Combine(_root, "." + safeId + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var output = Path.GetFullPath(Path.Combine(temporary, entry.FullName));
                    if (!output.StartsWith(Path.GetFullPath(temporary) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return (null, "The ZIP contains an unsafe destination path.");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using var input = entry.Open();
                    using var outputStream = File.Create(output);
                    input.CopyTo(outputStream);
                }
                Directory.Move(temporary, destination);
            }
            finally
            {
                if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
            }
            return (ToDefinition(manifest, destination), "Widget imported successfully.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Widget ZIP import failed.", ex);
            return (null, "The widget could not be imported. Check the package and try again.");
        }
    }

    public (WidgetDefinition? Definition, string Message) ImportPackage(string packagePath) =>
        string.Equals(Path.GetExtension(packagePath), ".rmskin", StringComparison.OrdinalIgnoreCase)
            ? ImportRainmeterSkin(packagePath)
            : ImportZip(packagePath);

    private (WidgetDefinition? Definition, string Message) ImportRainmeterSkin(string packagePath)
    {
        try
        {
            var info = new FileInfo(packagePath);
            if (!info.Exists) return (null, "The selected RMSKIN file does not exist.");
            if (info.Length > MaxArchiveBytes) return (null, "Rainmeter skin packages must be 50 MB or smaller.");

            using var archive = ZipFile.OpenRead(packagePath);
            if (archive.Entries.Count > MaxEntries) return (null, "The Rainmeter package contains too many files.");
            if (archive.Entries.Sum(entry => Math.Max(0, entry.Length)) > MaxUncompressedBytes) return (null, "The Rainmeter package expands beyond the 200 MB safety limit.");

            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var blocked = new List<string>();
            var iniEntries = new List<ZipArchiveEntry>();
            var assets = new List<string>();
            var hasSkinIni = false;
            foreach (var entry in archive.Entries)
            {
                var normalized = entry.FullName.Replace('\\', '/');
                if (normalized.StartsWith("/", StringComparison.Ordinal) || normalized.Split('/').Any(part => part == "..")) return (null, "The RMSKIN contains an unsafe path.");
                if (!paths.Add(normalized)) return (null, "The RMSKIN contains duplicate paths.");
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var extension = Path.GetExtension(normalized);
                if (RainmeterBlockedExtensions.Contains(extension)) { blocked.Add(normalized); continue; }
                if (string.Equals(extension, ".ini", StringComparison.OrdinalIgnoreCase))
                {
                    iniEntries.Add(entry);
                    if (!string.Equals(normalized, "package.ini", StringComparison.OrdinalIgnoreCase)) hasSkinIni = true;
                }
                else assets.Add(normalized);
            }
            if (!hasSkinIni) return (null, "This RMSKIN contains no Rainmeter skin .ini file (package metadata alone is not a skin).");

            var baseName = Path.GetFileNameWithoutExtension(info.Name);
            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(packagePath)))[..10].ToLowerInvariant();
            var safeId = "rmskin." + SanitizeId(baseName) + "." + hash;
            var destination = Path.Combine(_root, safeId);
            if (Directory.Exists(destination)) return (null, "This Rainmeter skin package is already installed.");
            var temporary = Path.Combine(_root, "." + safeId + "-" + Guid.NewGuid().ToString("N"));
            RainmeterConversion conversion;
            Directory.CreateDirectory(temporary);
            try
            {
                foreach (var entry in archive.Entries)
                {
                    var normalized = entry.FullName.Replace('\\', '/');
                    if (string.IsNullOrEmpty(entry.Name) || RainmeterBlockedExtensions.Contains(Path.GetExtension(normalized))) continue;
                    var output = Path.GetFullPath(Path.Combine(temporary, normalized.Replace('/', Path.DirectorySeparatorChar)));
                    if (!output.StartsWith(Path.GetFullPath(temporary) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return (null, "The RMSKIN contains an unsafe destination path.");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using var input = entry.Open();
                    using var outputStream = File.Create(output);
                    input.CopyTo(outputStream);
                }
                conversion = BuildRainmeterWidgetHtml(info.Name, iniEntries, assets, blocked);
                File.WriteAllText(Path.Combine(temporary, "index.html"), conversion.Html, Encoding.UTF8);
                var manifest = new WidgetManifest { Id = safeId, Name = string.IsNullOrWhiteSpace(baseName) ? "Rainmeter Skin" : baseName, Version = "Converted", Author = "Rainmeter package", Description = $"Safe compatibility conversion: {conversion.SupportedCount} element(s) rendered, {conversion.Unsupported.Count} unsupported feature(s).", Kind = "RainmeterSkin", Width = conversion.Width, Height = conversion.Height };
                File.WriteAllText(Path.Combine(temporary, "manifest.json"), JsonSerializer.Serialize(manifest), Encoding.UTF8);
                Directory.Move(temporary, destination);
            }
            finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }

            var definition = ToDefinition(new WidgetManifest { Id = safeId, Name = string.IsNullOrWhiteSpace(baseName) ? "Rainmeter Skin" : baseName, Version = "Converted", Author = "Rainmeter package", Description = "Safe Rainmeter compatibility conversion; native Rainmeter code is not executed.", Kind = "RainmeterSkin", Width = conversion.Width, Height = conversion.Height }, destination);
            return (definition, $"Rainmeter skin converted safely: {conversion.SupportedCount} element(s) rendered, {conversion.Unsupported.Count} unsupported feature(s), {blocked.Count} blocked executable/script/plugin file(s). Native Rainmeter code was not executed.");
        }
        catch (InvalidDataException) { return (null, "The selected RMSKIN is not a valid ZIP/Rainmeter package."); }
        catch (Exception ex) { AppLog.Error("Rainmeter skin import failed.", ex); return (null, "The Rainmeter package could not be imported. Check the package and try again."); }
    }

    private static RainmeterConversion BuildRainmeterWidgetHtml(string packageName, IReadOnlyList<ZipArchiveEntry> iniEntries, IReadOnlyList<string> assets, IReadOnlyList<string> blocked)
    {
        var skinEntries = iniEntries.Where(entry => !string.Equals(entry.FullName.Replace('\\', '/'), "package.ini", StringComparison.OrdinalIgnoreCase)).ToList();
        var parsedFiles = skinEntries.Select(entry => (Entry: entry, Sections: ParseIni(ReadEntry(entry)))).ToList();
        var selected = parsedFiles.OrderByDescending(item => item.Sections.Count(section => section.Values.ContainsKey("Meter"))).FirstOrDefault();
        var sections = selected.Sections ?? new List<IniSection>();
        var measures = sections.Where(section => section.Values.TryGetValue("Measure", out _)).ToDictionary(section => section.Name, section => section.Values, StringComparer.OrdinalIgnoreCase);
        var unsupported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var elements = new List<string>();
        var width = 360;
        var height = 220;
        var supported = 0;
        foreach (var section in sections)
        {
            if (!section.Values.TryGetValue("Meter", out var meterType))
            {
                if (section.Values.TryGetValue("Measure", out var measureType) && !string.Equals(measureType, "Time", StringComparison.OrdinalIgnoreCase)) unsupported.Add($"Measure type '{measureType}' in [{section.Name}] is not converted.");
                continue;
            }
            var x = Math.Clamp(ParseInt(section.Values, "X", 0), 0, 2000);
            var y = Math.Clamp(ParseInt(section.Values, "Y", 0), 0, 2000);
            var w = Math.Clamp(ParseInt(section.Values, "W", 140), 20, 2000);
            var h = Math.Clamp(ParseInt(section.Values, "H", meterType.Equals("String", StringComparison.OrdinalIgnoreCase) ? 34 : 100), 20, 2000);
            width = Math.Max(width, x + w + 20); height = Math.Max(height, y + h + 20);
            var style = $"left:{x}px;top:{y}px;width:{w}px;height:{h}px;{CssColor(section.Values, "FontColor", "color")}{CssColor(section.Values, "SolidColor", "background-color")}";
            if (section.Values.TryGetValue("FontSize", out var fontSize) && int.TryParse(fontSize, out var parsedSize)) style += $"font-size:{Math.Clamp(parsedSize, 8, 160)}px;";
            if (section.Values.TryGetValue("StringAlign", out var align)) style += $"text-align:{(align.Equals("Right", StringComparison.OrdinalIgnoreCase) ? "right" : align.Equals("Center", StringComparison.OrdinalIgnoreCase) ? "center" : "left")};";
            var type = meterType.Trim();
            if (type.Equals("String", StringComparison.OrdinalIgnoreCase))
            {
                var text = section.Values.TryGetValue("Text", out var value) ? value : section.Name;
                var timeAttribute = "";
                if (section.Values.TryGetValue("MeasureName", out var measureName) && measures.TryGetValue(measureName, out var measure) && measure.TryGetValue("Measure", out var measureKind) && measureKind.Equals("Time", StringComparison.OrdinalIgnoreCase))
                {
                    timeAttribute = $" data-time-format=\"{WebUtility.HtmlEncode(measure.GetValueOrDefault("Format", "%H:%M:%S"))}\"";
                }
                elements.Add($"<div class='meter string'{timeAttribute} style='{style}'>{WebUtility.HtmlEncode(text)}</div>"); supported++;
            }
            else if (type.Equals("Image", StringComparison.OrdinalIgnoreCase))
            {
                if (!section.Values.TryGetValue("ImageName", out var imageName) || ResolveAsset(imageName, assets) is not { } asset)
                {
                    unsupported.Add($"Image meter [{section.Name}] has no safe local asset.");
                    continue;
                }
                elements.Add($"<img class='meter image' src='{HtmlAttribute(SafeAssetUri(asset))}' style='{style}object-fit:contain;' alt='{HtmlAttribute(section.Name)}'>"); supported++;
            }
            else if (type.Equals("Shape", StringComparison.OrdinalIgnoreCase))
            {
                var shape = section.Values.GetValueOrDefault("Shape", "Rectangle");
                var radius = shape.Contains("Ellipse", StringComparison.OrdinalIgnoreCase) ? "border-radius:50%;" : "";
                elements.Add($"<div class='meter shape' style='{style}{radius}' aria-label='{HtmlAttribute(section.Name)}'></div>"); supported++;
            }
            else if (type.Equals("Bar", StringComparison.OrdinalIgnoreCase))
            {
                var value = Math.Clamp(ParseInt(section.Values, "Value", 60), 0, 100);
                elements.Add($"<div class='meter bar' style='{style}background:rgba(255,255,255,.16);'><span style='display:block;width:{value}%;height:100%;{CssColor(section.Values, "BarColor", "background-color")}'></span></div>");
                if (section.Values.ContainsKey("MeasureName")) unsupported.Add($"Dynamic measure for bar [{section.Name}] is shown as a static value.");
                supported++;
            }
            else
            {
                unsupported.Add($"Meter type '{type}' in [{section.Name}] is not converted.");
            }
            foreach (var key in section.Values.Keys.Where(key => key.Contains("Action", StringComparison.OrdinalIgnoreCase) || key.Contains("Command", StringComparison.OrdinalIgnoreCase) || key.Equals("LuaScript", StringComparison.OrdinalIgnoreCase))) unsupported.Add($"Action/script in [{section.Name}] was not executed.");
            if (section.Values.ContainsKey("Plugin")) unsupported.Add($"Plugin in [{section.Name}] was not loaded.");
        }
        foreach (var file in parsedFiles) if (!ReferenceEquals(file.Sections, sections)) unsupported.Add($"Additional configuration '{file.Entry.FullName}' was inspected but not rendered as a separate widget.");
        if (blocked.Count > 0) foreach (var path in blocked.Take(100)) unsupported.Add($"Blocked executable/native/script/plugin: {path}");
        if (selected.Entry is null) unsupported.Add("No skin INI could be selected for conversion.");
        var warnings = unsupported.Select(item => $"<li>{WebUtility.HtmlEncode(item)}</li>");
        var files = parsedFiles.Select(file => $"<li>{WebUtility.HtmlEncode(file.Entry.FullName)} ({file.Sections.Count} section(s))</li>");
        var assetItems = assets.Take(100).Select(asset => $"<li>{WebUtility.HtmlEncode(asset)}</li>");
        var script = "<script>function pad(n){return String(n).padStart(2,'0')}function fmt(f,d){return f.replaceAll('%H',pad(d.getHours())).replaceAll('%M',pad(d.getMinutes())).replaceAll('%S',pad(d.getSeconds())).replaceAll('%d',pad(d.getDate())).replaceAll('%Y',String(d.getFullYear())).replaceAll('%p',d.getHours()<12?'AM':'PM')}function tick(){document.querySelectorAll('[data-time-format]').forEach(function(e){e.textContent=fmt(e.dataset.timeFormat,new Date())})}tick();setInterval(tick,1000);</script>";
        var html = $"<!doctype html><html><head><meta charset='utf-8'><style>html,body{{margin:0;width:100%;height:100%;overflow:hidden}}body{{font-family:Segoe UI,sans-serif;background:#111318;color:#e8edf7;position:relative;line-height:1.2}}.meter{{position:absolute;box-sizing:border-box;overflow:hidden}}.string{{padding:4px;white-space:pre-wrap}}.shape{{border:1px solid rgba(255,255,255,.7)}}.bar{{border-radius:5px;overflow:hidden}}.info{{position:absolute;left:12px;right:12px;bottom:8px;padding:5px 7px;background:rgba(20,24,35,.92);border:1px solid #53698f;border-radius:6px;font-size:11px;color:#cbd5e8;z-index:1000}}.info summary{{cursor:pointer;color:#a9c7ff}}.info ul{{margin:5px 0 0 18px;padding:0;max-height:130px;overflow:auto}}</style></head><body>{string.Join("", elements)}<details class='info'><summary>m4xmudovv compatible Rainmeter conversion: {supported} rendered element(s)</summary><div>Only safe visual features are converted. Imported scripts, plugins, executables, DLLs and commands are never executed.</div><ul>{string.Join("", warnings)}{(unsupported.Count == 0 ? "<li>No additional unsupported feature was detected.</li>" : "")}</ul><details><summary>Configuration files</summary><ul>{string.Join("", files)}</ul></details><details><summary>Assets ({assets.Count})</summary><ul>{string.Join("", assetItems)}</ul></details></details>{script}</body></html>";
        return new RainmeterConversion(html, supported, unsupported, Math.Clamp(width, 280, 1200), Math.Clamp(height, 180, 900));
    }

    private static List<IniSection> ParseIni(string text)
    {
        var result = new List<IniSection>();
        IniSection? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().Trim('\r');
            if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal) || line.StartsWith("#", StringComparison.Ordinal)) continue;
            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                current = new IniSection(line[1..^1].Trim()); result.Add(current); continue;
            }
            var separator = line.IndexOf('=');
            if (current is not null && separator > 0) current.Values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }
        return result;
    }

    private static int ParseInt(IReadOnlyDictionary<string, string> values, string key, int fallback) => values.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;
    private static string CssColor(IReadOnlyDictionary<string, string> values, string key, string property) => values.TryGetValue(key, out var value) && TryColor(value, out var color) ? $"{property}:{color};" : string.Empty;
    private static bool TryColor(string value, out string css)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is < 3 or > 4 || !parts.Take(3).All(part => int.TryParse(part, out _))) { css = string.Empty; return false; }
        var r = Math.Clamp(int.Parse(parts[0]), 0, 255); var g = Math.Clamp(int.Parse(parts[1]), 0, 255); var b = Math.Clamp(int.Parse(parts[2]), 0, 255); var a = parts.Length == 4 && int.TryParse(parts[3], out var alpha) ? Math.Clamp(alpha, 0, 255) / 255d : 1d;
        css = $"rgba({r},{g},{b},{a:0.###})"; return true;
    }
    private static string? ResolveAsset(string requested, IReadOnlyList<string> assets)
    {
        var candidate = requested.Replace('\\', '/').Trim().TrimStart('/').Replace("#@#", "", StringComparison.OrdinalIgnoreCase).TrimStart('/');
        return assets.FirstOrDefault(asset => string.Equals(asset, candidate, StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(asset => asset.EndsWith("/" + candidate, StringComparison.OrdinalIgnoreCase));
    }
    private static string SafeAssetUri(string path) => string.Join("/", path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
    private static string HtmlAttribute(string value) => WebUtility.HtmlEncode(value).Replace("&quot;", "&quot;", StringComparison.Ordinal);
    private sealed class IniSection(string name) { public string Name { get; } = name; public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase); }
    private sealed record RainmeterConversion(string Html, int SupportedCount, HashSet<string> Unsupported, int Width, int Height);

    private static string SanitizeId(string value)
    {
        var result = new string(value.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray()).Trim('-');
        return string.IsNullOrWhiteSpace(result) ? "skin" : result[..Math.Min(result.Length, 40)];
    }

    public void Remove(WidgetDefinition widget)
    {
        if (widget.BuiltIn || string.IsNullOrWhiteSpace(widget.PackageDirectory)) return;
        try { if (Directory.Exists(widget.PackageDirectory)) Directory.Delete(widget.PackageDirectory, true); }
        catch (Exception ex) { AppLog.Warn($"Could not remove widget '{widget.Id}'.", ex); }
    }

    private static string ReadEntry(ZipArchiveEntry entry) { using var reader = new StreamReader(entry.Open()); return reader.ReadToEnd(); }
    private static bool IsSafeId(string id)
    {
        return id.Length >= 3 && id.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_') && !id.Contains("..", StringComparison.Ordinal);
    }
    private static WidgetDefinition ToDefinition(WidgetManifest m, string directory) => new() { Id = m.Id, Name = m.Name, Version = m.Version ?? "1.0.0", Author = m.Author ?? "Unknown", Description = m.Description ?? "Imported HTML widget.", Kind = string.Equals(m.Kind, "RainmeterSkin", StringComparison.OrdinalIgnoreCase) ? WidgetKind.RainmeterSkin : WidgetKind.Html, BuiltIn = false, PackageDirectory = directory, EntryPoint = m.EntryPoint, SourceFormat = m.Kind, DefaultWidth = Math.Clamp(m.Width ?? 420, 160, 1200), DefaultHeight = Math.Clamp(m.Height ?? 420, 100, 900) };

    private sealed class WidgetManifest
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Version { get; set; }
        public string? Author { get; set; }
        public string? Description { get; set; }
        public string? Kind { get; set; }
        public string EntryPoint { get; set; } = "index.html";
        public int? Width { get; set; }
        public int? Height { get; set; }
    }
}
