using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace m4xmudovv.Services;

/// <summary>
/// Real (not simulated) update check against an optional JSON feed: {"version":"1.2.0","url":"https://..."}.
/// With no feed configured it says so honestly instead of pretending to check.
/// </summary>
public static class UpdateChecker
{
    public static async Task<string> CheckAsync(string? feedUrl, Version current, CancellationToken cancellationToken = default)
    {
        var currentText = $"{current.Major}.{current.Minor}.{current.Build}";
        if (string.IsNullOrWhiteSpace(feedUrl))
            return $"No update source is configured for this build, so nothing was checked. You are running version {currentText}.";

        if (!Uri.TryCreate(feedUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "The update feed address in settings.json is not a valid https URL.";

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            // The body is attacker-controlled: never read an unbounded response into memory.
            var json = await ReadLimitedAsync(response, MaxFeedBytes, cancellationToken);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var versionText = TryGetString(root, "version");
            if (!Version.TryParse(versionText, out var latest))
                return "The update feed did not contain a valid version number.";

            if (latest > current)
            {
                var link = TryGetString(root, "url");
                return $"Version {versionText} is available (you have {currentText})." + (string.IsNullOrWhiteSpace(link) ? string.Empty : $" Download: {link}");
            }
            return $"You are up to date (version {currentText}).";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }   // cancelled by the caller
        catch (HttpRequestException ex) { return $"The update server could not be reached: {ex.Message}"; }
        catch (OperationCanceledException) { return "The update check timed out."; }
        catch (JsonException) { return "The update feed is not valid JSON."; }
    }

    private const int MaxFeedBytes = 256 * 1024;

    /// <summary>Returns the string only when the JSON value really is a string; a number or object is not.</summary>
    private static string? TryGetString(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var element) &&
        element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while (buffer.Length < limit && (read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            buffer.Write(chunk, 0, (int)Math.Min(read, limit - buffer.Length));
        buffer.Position = 0;
        using var reader = new StreamReader(buffer);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
