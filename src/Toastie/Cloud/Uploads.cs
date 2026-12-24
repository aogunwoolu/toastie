using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Toastie.Cloud;

/// <summary>A setting a provider needs, shown as a row in Settings.</summary>
public sealed record Field(string Key, string Label, string? Hint = null, bool Secret = false, string? Default = null);

/// <summary>Somewhere captures can be uploaded to. Returns a link to the uploaded file.</summary>
public abstract class Provider
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public virtual string About => "";
    public abstract Field[] Fields { get; }
    public abstract Task<string> Upload(Upload u, CancellationToken cancel);
}

/// <summary>One upload: the file, its name and type, and the provider's settings (secrets already unlocked).</summary>
public sealed class Upload
{
    public required string Path { get; init; }
    public required string FileName { get; init; }
    public required string Mime { get; init; }
    public required Dictionary<string, string> Config { get; init; }
    public required HttpClient Http { get; init; }

    public string Get(string key, string fallback = "") =>
        Config.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

    public string Need(string key, string label) =>
        Get(key) is { Length: > 0 } v ? v : throw new UploadException($"Add your {label} in Settings, under Uploads.");

    public StreamContent File()
    {
        var c = new StreamContent(System.IO.File.OpenRead(Path));
        c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(Mime);
        return c;
    }

    public string Server(string key = "server") => Need(key, "server address").TrimEnd('/');
}

public sealed class UploadException(string message) : Exception(message);

/// <summary>Passwords and keys are stored encrypted for your Windows account, so the settings file doesn't hold them in plain text.</summary>
public static class Secrets
{
    public static string Hide(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
        return "dpapi:" + Convert.ToBase64String(bytes);
    }

    public static string Reveal(string stored)
    {
        if (!stored.StartsWith("dpapi:")) return stored;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored[6..]), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
}

/// <summary>The Store build only uploads over https, so captures and keys are never sent in the clear.</summary>
internal sealed class EncryptedOnly() : DelegatingHandler(new HttpClientHandler())
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) =>
        StorePackage.IsStoreBuild && r.RequestUri?.Scheme != Uri.UriSchemeHttps
            ? throw new UploadException("Toastie only uploads over an encrypted connection. Use an address that starts with https.")
            : base.SendAsync(r, c);
}

/// <summary>Remembers each SFTP server's key the first time, and refuses to connect if it changes.</summary>
internal static class KnownHosts
{
    private static string FilePath => System.IO.Path.Combine(Settings.Folder, "known-hosts.json");

    public static bool Trust(string host, string fingerprint)
    {
        var known = File.Exists(FilePath)
            ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new()
            : new Dictionary<string, string>();
        if (known.TryGetValue(host, out var before)) return before == fingerprint;
        known[host] = fingerprint;
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(known));
        return true;
    }
}

/// <summary>Uploads captures to the provider chosen in Settings. Nothing is uploaded unless you ask.</summary>
public sealed class Uploads
{
    private readonly App _app;
    private static readonly HttpClient Http = MakeClient();

    public static IReadOnlyList<Provider> Providers { get; } = new Provider[]
    {
        new Imgur(), new Catbox(), new Litterbox(), new ZeroX0(), new Pixeldrain(), new Dropbox(),
        new S3(), new Nextcloud(), new WebDav(), new Immich(), new Zipline(), new Chibisafe(),
        new Ftp(), new Sftp(), new Custom(), new SyncedFolder(),
    };

    public Uploads(App app) => _app = app;

    public Provider? Current => Providers.FirstOrDefault(p => p.Id == _app.Settings.UploadProvider);
    public bool Configured => Current is not null;
    public string ProviderName => Current?.Name ?? "";
    public string? LastError { get; private set; }

    private static HttpClient MakeClient()
    {
        var h = new HttpClient(new EncryptedOnly()) { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"Toastie/{UpdateChecker.Current}");
        return h;
    }

    private Dictionary<string, string> ConfigFor(Provider p)
    {
        var stored = _app.Settings.UploadSettings.TryGetValue(p.Id, out var v) ? v : new();
        var config = new Dictionary<string, string>();
        foreach (var f in p.Fields)
        {
            var value = stored.TryGetValue(f.Key, out var s) ? s : f.Default ?? "";
            config[f.Key] = f.Secret ? Secrets.Reveal(value) : value;
        }
        return config;
    }

    /// <summary>Uploads a capture and (if Settings says so) copies the link. Returns the link, or null with LastError set.</summary>
    public async Task<string?> Upload(CaptureItem item, CancellationToken cancel = default)
    {
        LastError = null;
        if (Current is not { } p) { LastError = "Choose where to upload in Settings, under Uploads."; return null; }
        var path = item.SavedTo is { } s && File.Exists(s) ? s : item.File;
        var name = item.SavedTo is not null ? Path.GetFileName(item.SavedTo) : (item.IsVideo ? "Recording " : "Screenshot ") + item.Created.ToString("yyyy-MM-dd HH.mm.ss") + Path.GetExtension(path);
        try
        {
            var link = await p.Upload(new Upload { Path = path, FileName = name, Mime = Mime(path), Config = ConfigFor(p), Http = Http }, cancel);
            item.Link = link;
            _app.History.Update(item);
            if (_app.Settings.CopyLinkAfterUpload) Capture.Captures.SetClipboardText(link);
            Announcer.Say(_app.Settings.CopyLinkAfterUpload ? "Uploaded. Link copied to the clipboard." : "Uploaded.");
            return link;
        }
        catch (UploadException ex) { LastError = ex.Message; }
        catch (HttpRequestException ex) { LastError = $"Couldn't upload to {p.Name}. {(ex.StatusCode is { } code ? $"The server answered {(int)code}." : ex.Message)}"; App.Log(ex); }
        catch (TaskCanceledException) { LastError = $"Couldn't reach {p.Name} in time. Check your connection and try again."; }
        catch (Exception ex) { LastError = $"Couldn't upload to {p.Name}. {ex.Message}"; App.Log(ex); }
        return null;
    }

    /// <summary>Uploads a tiny picture to check the settings work.</summary>
    public async Task<string> Test()
    {
        if (Current is not { } p) return "Choose a service first.";
        var path = Path.Combine(StorePackage.TempFolder, "toastie-test.png");
        var px = new Pixels(64, 32);
        for (var i = 0; i < px.Data.Length; i += 4) { px.Data[i] = 0x11; px.Data[i + 1] = 0x11; px.Data[i + 2] = 0x11; px.Data[i + 3] = 255; }
        Pixels.Save(px.ToBitmap(), path, "PNG");
        try
        {
            var link = await p.Upload(new Upload { Path = path, FileName = "toastie-test.png", Mime = "image/png", Config = ConfigFor(p), Http = Http }, default);
            return $"It works. The test picture is at {link}";
        }
        catch (UploadException ex) { return ex.Message; }
        catch (HttpRequestException ex) { return ex.StatusCode is { } code ? $"The server answered {(int)code}. Check the address and key." : ex.Message; }
        catch (Exception ex) { return ex.Message; }
    }

    public static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".mp4" => "video/mp4",
        _ => "application/octet-stream",
    };
}
