using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace FaborLens;

/// <summary>
/// Looks for a newer release on GitHub. Off unless the user turns it on, because it is the one
/// request the app would otherwise make without being asked. It sends nothing about the user.
/// </summary>
internal static class Updates
{
    public const string ReleasesPage = "https://github.com/FabienO/fabor-lens/releases";
    private const string LatestRelease = "https://api.github.com/repos/FabienO/fabor-lens/releases/latest";
    private static readonly HttpClient Http = Net.CreateClient(TimeSpan.FromSeconds(10));

    /// <summary>The newer version's number, or null when there is none or it could not be checked.</summary>
    public static async Task<string?> NewerVersionAsync()
    {
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(LatestRelease).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            string? tag = doc.RootElement.GetProperty("tag_name").GetString();
            return IsNewer(tag, AppInfo.Version) ? tag!.TrimStart('v', 'V') : null;
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is JsonException
                                   || ex is KeyNotFoundException || ex is InvalidOperationException)
        {
            return null; // not worth telling the user about
        }
    }

    internal static bool IsNewer(string? tag, string current) =>
        Version.TryParse((tag ?? "").TrimStart('v', 'V'), out Version? latest)
        && Version.TryParse(current, out Version? mine)
        && latest > mine;
}
