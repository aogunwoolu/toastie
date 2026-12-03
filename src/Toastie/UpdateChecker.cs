using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Toastie;

public sealed record UpdateInfo(Version Version, string Url);

/// <summary>
/// Asks GitHub for the latest Toastie release. Apart from uploads you ask for, this is the only network request Toastie makes,
/// at most once a day, and it can be turned off in Settings.
/// </summary>
public static class UpdateChecker
{
    public const string Repository = "aogunwoolu/toastie";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";

    public static Version Current { get; } = Normalise(typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0));

    public static async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"Toastie/{Current}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi));
            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V');
            var url = doc.RootElement.GetProperty("html_url").GetString() ?? ReleasesPage;
            if (Version.TryParse(tag, out var latest) && Normalise(latest) > Current)
                return new UpdateInfo(Normalise(latest), url);
        }
        catch
        {
            // Offline, rate-limited, or no releases yet: try again another day.
        }
        return null;
    }

    /// <summary>
    /// True when Buffet is installed and checking for Toastie's updates. Buffet writes its own path under
    /// HKCU\Software\Buffet\Updates, named after the app, and removes it when it stops checking or is removed.
    /// </summary>
    public static bool BuffetKeepsUpdated()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Buffet\Updates");
            return key?.GetValue("Toastie") is string buffet && System.IO.File.Exists(buffet);
        }
        catch
        {
            return false;
        }
    }

    private static Version Normalise(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
