using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace m4xmudovv.Services;

/// <summary>Outcome of an update check. The shells translate it; the core never returns user-facing prose.</summary>
public enum UpdateCheckStatus
{
    NoSource,
    InvalidUrl,
    UpToDate,
    Available,
    InvalidVersion,
    ServerUnreachable,
    Timeout,
    InvalidJson
}

/// <summary>Structured update-check result: a status plus the versions/link/detail needed to render a message.</summary>
public readonly record struct UpdateCheckResult(
    UpdateCheckStatus Status,
    string Version,
    string? Link = null,
    string? Detail = null)
{
    public bool HasUpdate => Status == UpdateCheckStatus.Available;
}

/// <summary>
/// Real (not simulated) update check against an optional JSON feed: {"version":"1.2.0","url":"https://..."}.
/// With no feed configured it says so honestly instead of pretending to check.
/// </summary>
public static class UpdateChecker
{
    /// <summary>English description used by shells without localization (the Linux build).</summary>
    public static string Describe(UpdateCheckResult result) => result.Status switch
    {
        UpdateCheckStatus.NoSource => $"No update source is configured for this build, so nothing was checked. You are running version {result.Version}.",
        UpdateCheckStatus.InvalidUrl => "The update feed address in settings.json is not a valid https URL.",
        UpdateCheckStatus.UpToDate => $"You are up to date (version {result.Version}).",
        UpdateCheckStatus.Available => $"Version {result.Version} is available (you have {result.Detail})." +
                                        (string.IsNullOrWhiteSpace(result.Link) ? string.Empty : $" Download: {result.Link}"),
        UpdateCheckStatus.InvalidVersion => "The update feed did not contain a valid version number.",
        UpdateCheckStatus.ServerUnreachable => $"The update server could not be reached: {result.Detail}",
        UpdateCheckStatus.Timeout => "The update check timed out.",
        UpdateCheckStatus.InvalidJson => "The update feed is not valid JSON.",
        _ => $"You are up to date (version {result.Version})."
    };

    public static async Task<UpdateCheckResult> CheckAsync(string? feedUrl, Version current, CancellationToken cancellationToken = default)
    {
        var currentText = $"{current.Major}.{current.Minor}.{current.Build}";
        if (string.IsNullOrWhiteSpace(feedUrl))
            return new UpdateCheckResult(UpdateCheckStatus.NoSource, currentText);

        if (!Uri.TryCreate(feedUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return new UpdateCheckResult(UpdateCheckStatus.InvalidUrl, currentText);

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
                return new UpdateCheckResult(UpdateCheckStatus.InvalidVersion, currentText);

            if (latest > current)
                return new UpdateCheckResult(UpdateCheckStatus.Available, versionText!, currentText, TryGetString(root, "url"));

            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentText);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }   // cancelled by the caller
        catch (HttpRequestException ex) { return new UpdateCheckResult(UpdateCheckStatus.ServerUnreachable, currentText, null, ex.Message); }
        catch (OperationCanceledException) { return new UpdateCheckResult(UpdateCheckStatus.Timeout, currentText); }
        catch (JsonException) { return new UpdateCheckResult(UpdateCheckStatus.InvalidJson, currentText); }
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
