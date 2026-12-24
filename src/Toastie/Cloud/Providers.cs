using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Toastie.Cloud;

internal static class Json
{
    public static async Task<JsonNode> Read(HttpResponseMessage r, CancellationToken c)
    {
        var text = await r.Content.ReadAsStringAsync(c);
        if (!r.IsSuccessStatusCode) throw new UploadException($"The server answered {(int)r.StatusCode}. {Short(text)}");
        return JsonNode.Parse(text) ?? throw new UploadException("The server's answer wasn't understood.");
    }

    public static async Task<string> Text(HttpResponseMessage r, CancellationToken c)
    {
        var text = (await r.Content.ReadAsStringAsync(c)).Trim();
        if (!r.IsSuccessStatusCode) throw new UploadException($"The server answered {(int)r.StatusCode}. {Short(text)}");
        return text;
    }

    public static string Short(string s) => s.Length > 160 ? s[..160] + "…" : s;

    public static StringContent Body(object o) => new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");

    public static string Escape(string segment) => Uri.EscapeDataString(segment);
}

// Free, no-account hosts

internal sealed class Imgur : Provider
{
    public override string Id => "imgur";
    public override string Name => "Imgur";
    public override string About => "Needs a client ID: register an application at api.imgur.com (choose anonymous use). Uploads are public to anyone with the link.";
    public override Field[] Fields => new[] { new Field("client", "Client ID", Secret: true) };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var form = new MultipartFormDataContent { { u.File(), u.Mime.StartsWith("video") ? "video" : "image", u.FileName } };
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.imgur.com/3/upload") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Client-ID", u.Need("client", "Imgur client ID"));
        var j = await Json.Read(await u.Http.SendAsync(req, c), c);
        return j["data"]?["link"]?.GetValue<string>() ?? throw new UploadException("Imgur didn't return a link.");
    }
}

internal sealed class Catbox : Provider
{
    public override string Id => "catbox";
    public override string Name => "Catbox";
    public override string About => "Free file hosting, kept until removed. Add your user hash to keep uploads in your account.";
    public override Field[] Fields => new[] { new Field("userhash", "User hash", "Optional. From your Catbox account page.", Secret: true) };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var form = new MultipartFormDataContent { { new StringContent("fileupload"), "reqtype" }, { u.File(), "fileToUpload", u.FileName } };
        if (u.Get("userhash") is { Length: > 0 } h) form.Add(new StringContent(h), "userhash");
        return await Json.Text(await u.Http.PostAsync("https://catbox.moe/user/api.php", form, c), c);
    }
}

internal sealed class Litterbox : Provider
{
    public override string Id => "litterbox";
    public override string Name => "Litterbox (temporary)";
    public override string About => "Catbox's temporary host. Files are deleted after the time you choose.";
    public override Field[] Fields => new[] { new Field("time", "Keep for", "1h, 12h, 24h or 72h.", Default: "24h") };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("fileupload"), "reqtype" }, { new StringContent(u.Get("time", "24h")), "time" }, { u.File(), "fileToUpload", u.FileName },
        };
        return await Json.Text(await u.Http.PostAsync("https://litterbox.catbox.moe/resources/internals/api.php", form, c), c);
    }
}

internal sealed class ZeroX0 : Provider
{
    public override string Id => "0x0";
    public override string Name => "0x0.st";
    public override string About => "A no-account file host. Files are kept for 30 days to a year, depending on size.";
    public override Field[] Fields => Array.Empty<Field>();

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var form = new MultipartFormDataContent { { u.File(), "file", u.FileName } };
        return await Json.Text(await u.Http.PostAsync("https://0x0.st", form, c), c);
    }
}

internal sealed class Pixeldrain : Provider
{
    public override string Id => "pixeldrain";
    public override string Name => "Pixeldrain";
    public override Field[] Fields => new[] { new Field("key", "API key", "From pixeldrain.com, under API keys.", Secret: true) };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, "https://pixeldrain.com/api/file/" + Json.Escape(u.FileName)) { Content = u.File() };
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + u.Need("key", "Pixeldrain API key"))));
        var j = await Json.Read(await u.Http.SendAsync(req, c), c);
        return "https://pixeldrain.com/u/" + (j["id"]?.GetValue<string>() ?? throw new UploadException("Pixeldrain didn't return an ID."));
    }
}

internal sealed class Dropbox : Provider
{
    public override string Id => "dropbox";
    public override string Name => "Dropbox";
    public override string About => "Create an app at dropbox.com/developers with files.content.write and sharing.write, then generate an access token.";
    public override Field[] Fields => new[]
    {
        new Field("token", "Access token", Secret: true),
        new Field("folder", "Folder", Default: "/Toastie"),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var token = u.Need("token", "Dropbox access token");
        var path = "/" + (u.Get("folder", "/Toastie").Trim('/') + "/" + u.FileName).TrimStart('/');
        using (var req = new HttpRequestMessage(HttpMethod.Post, "https://content.dropboxapi.com/2/files/upload") { Content = u.File() })
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("Dropbox-API-Arg", JsonSerializer.Serialize(new { path, mode = "add", autorename = true }));
            req.Content!.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var j = await Json.Read(await u.Http.SendAsync(req, c), c);
            path = j["path_display"]?.GetValue<string>() ?? path;
        }
        using var share = new HttpRequestMessage(HttpMethod.Post, "https://api.dropboxapi.com/2/sharing/create_shared_link_with_settings") { Content = Json.Body(new { path }) };
        share.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var s = await Json.Read(await u.Http.SendAsync(share, c), c);
        return s["url"]?.GetValue<string>() ?? throw new UploadException("Dropbox didn't return a link.");
    }
}

// Your own storage

/// <summary>Amazon S3 and everything that speaks its API: Cloudflare R2, Backblaze B2, Wasabi, MinIO, DigitalOcean Spaces.</summary>
internal sealed class S3 : Provider
{
    public override string Id => "s3";
    public override string Name => "S3-compatible (AWS, R2, B2, MinIO, Wasabi)";
    public override string About => "Works with Amazon S3 and services that use the same API. The bucket (or the public address below) must allow public reads for links to open.";
    public override Field[] Fields => new[]
    {
        new Field("endpoint", "Endpoint", "For example https://s3.eu-west-2.amazonaws.com or your R2 or MinIO address."),
        new Field("region", "Region", "us-east-1, eu-west-2, auto for R2.", Default: "us-east-1"),
        new Field("bucket", "Bucket"),
        new Field("access", "Access key ID"),
        new Field("secret", "Secret access key", Secret: true),
        new Field("prefix", "Folder in the bucket", Default: "toastie/"),
        new Field("public", "Public address", "Optional. Links start with this instead of the endpoint, for a custom domain."),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var endpoint = new Uri(u.Server("endpoint"));
        var bucket = u.Need("bucket", "bucket");
        var key = (u.Get("prefix").Trim('/') + "/" + u.FileName).TrimStart('/');
        var path = "/" + bucket + "/" + string.Join("/", key.Split('/').Select(Json.Escape));
        var url = new Uri(endpoint, path);
        var body = await File.ReadAllBytesAsync(u.Path, c);
        using var req = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(body) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(u.Mime);
        Sign(req, body, u.Get("region", "us-east-1"), u.Need("access", "access key ID"), u.Need("secret", "secret access key"));
        await Json.Text(await u.Http.SendAsync(req, c), c);
        var pub = u.Get("public");
        return pub.Length > 0 ? pub.TrimEnd('/') + "/" + string.Join("/", key.Split('/').Select(Json.Escape)) : url.ToString();
    }

    /// <summary>AWS Signature Version 4, signed with the payload's hash.</summary>
    private static void Sign(HttpRequestMessage req, byte[] body, string region, string access, string secret)
    {
        var now = DateTime.UtcNow;
        var date = now.ToString("yyyyMMdd");
        var stamp = now.ToString("yyyyMMddTHHmmssZ");
        var hash = Hex(SHA256.HashData(body));
        var host = req.RequestUri!.IsDefaultPort ? req.RequestUri.Host : $"{req.RequestUri.Host}:{req.RequestUri.Port}";
        req.Headers.Host = host;
        req.Headers.Add("x-amz-date", stamp);
        req.Headers.Add("x-amz-content-sha256", hash);
        var canonical = $"PUT\n{req.RequestUri.AbsolutePath}\n\nhost:{host}\nx-amz-content-sha256:{hash}\nx-amz-date:{stamp}\n\nhost;x-amz-content-sha256;x-amz-date\n{hash}";
        var scope = $"{date}/{region}/s3/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{stamp}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}";
        var k = Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), date);
        k = Hmac(k, region);
        k = Hmac(k, "s3");
        k = Hmac(k, "aws4_request");
        var signature = Hex(Hmac(k, toSign));
        req.Headers.TryAddWithoutValidation("Authorization",
            $"AWS4-HMAC-SHA256 Credential={access}/{scope}, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature={signature}");
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
}

/// <summary>Nextcloud and ownCloud: uploads over WebDAV, then makes a public share link.</summary>
internal sealed class Nextcloud : Provider
{
    public override string Id => "nextcloud";
    public override string Name => "Nextcloud or ownCloud";
    public override string About => "Use an app password (Personal settings, Security, Devices and sessions), not your main password.";
    public override Field[] Fields => new[]
    {
        new Field("server", "Server address", "For example https://cloud.example.com"),
        new Field("user", "Username"),
        new Field("password", "App password", Secret: true),
        new Field("folder", "Folder", Default: "Toastie"),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var server = u.Server();
        var user = u.Need("user", "username");
        var auth = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{u.Need("password", "app password")}")));
        var folder = u.Get("folder", "Toastie").Trim('/');
        var dav = $"{server}/remote.php/dav/files/{Json.Escape(user)}";

        // Make the folder (an error just means it's already there).
        var built = "";
        foreach (var part in folder.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            built += "/" + Json.Escape(part);
            using var mk = new HttpRequestMessage(new HttpMethod("MKCOL"), dav + built);
            mk.Headers.Authorization = auth;
            using var _ = await u.Http.SendAsync(mk, c);
        }

        using (var put = new HttpRequestMessage(HttpMethod.Put, $"{dav}{built}/{Json.Escape(u.FileName)}") { Content = u.File() })
        {
            put.Headers.Authorization = auth;
            await Json.Text(await u.Http.SendAsync(put, c), c);
        }

        using var share = new HttpRequestMessage(HttpMethod.Post, $"{server}/ocs/v2.php/apps/files_sharing/api/v1/shares?format=json")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["path"] = $"/{folder}/{u.FileName}", ["shareType"] = "3" }),
        };
        share.Headers.Authorization = auth;
        share.Headers.Add("OCS-APIRequest", "true");
        var j = await Json.Read(await u.Http.SendAsync(share, c), c);
        var url = j["ocs"]?["data"]?["url"]?.GetValue<string>() ?? throw new UploadException("Uploaded, but Nextcloud didn't make a share link. Check that link sharing is allowed.");
        // Linking straight to the file lets chat apps show a preview.
        return u.Mime.StartsWith("image") ? url + "/preview" : url;
    }
}

internal sealed class WebDav : Provider
{
    public override string Id => "webdav";
    public override string Name => "WebDAV (Seafile, Synology, other servers)";
    public override Field[] Fields => new[]
    {
        new Field("server", "Folder address", "The WebDAV address of the folder to upload into."),
        new Field("user", "Username"),
        new Field("password", "Password", Secret: true),
        new Field("public", "Public address", "Optional. Links are this plus the file name. Without it, the link is the WebDAV address."),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var url = u.Server() + "/" + Json.Escape(u.FileName);
        using var put = new HttpRequestMessage(HttpMethod.Put, url) { Content = u.File() };
        if (u.Get("user").Length > 0)
            put.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{u.Get("user")}:{u.Get("password")}")));
        await Json.Text(await u.Http.SendAsync(put, c), c);
        var pub = u.Get("public");
        return pub.Length > 0 ? pub.TrimEnd('/') + "/" + Json.Escape(u.FileName) : url;
    }
}

/// <summary>Immich, the self-hosted photo library. Adds the capture to your library and, if asked, makes a share link.</summary>
internal sealed class Immich : Provider
{
    public override string Id => "immich";
    public override string Name => "Immich";
    public override string About => "Make an API key in Immich under Account settings, API keys, with permission to upload and to create shared links.";
    public override Field[] Fields => new[]
    {
        new Field("server", "Server address", "For example https://photos.example.com"),
        new Field("key", "API key", Secret: true),
        new Field("album", "Album ID", "Optional. Captures are added to this album too."),
        new Field("share", "Make a share link", "Yes or no.", Default: "Yes"),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var server = u.Server();
        var key = u.Need("key", "Immich API key");
        var created = File.GetCreationTimeUtc(u.Path).ToString("o");
        using var form = new MultipartFormDataContent
        {
            { u.File(), "assetData", u.FileName },
            { new StringContent($"toastie-{Path.GetFileNameWithoutExtension(u.Path)}"), "deviceAssetId" },
            { new StringContent("Toastie"), "deviceId" },
            { new StringContent(created), "fileCreatedAt" },
            { new StringContent(created), "fileModifiedAt" },
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{server}/api/assets") { Content = form };
        req.Headers.Add("x-api-key", key);
        var j = await Json.Read(await u.Http.SendAsync(req, c), c);
        var id = j["id"]?.GetValue<string>() ?? throw new UploadException("Immich didn't return the new item.");

        if (u.Get("album") is { Length: > 0 } album)
        {
            using var add = new HttpRequestMessage(HttpMethod.Put, $"{server}/api/albums/{album}/assets") { Content = Json.Body(new { ids = new[] { id } }) };
            add.Headers.Add("x-api-key", key);
            using var _ = await u.Http.SendAsync(add, c);
        }
        if (!u.Get("share", "Yes").StartsWith("y", StringComparison.OrdinalIgnoreCase)) return $"{server}/photos/{id}";

        using var share = new HttpRequestMessage(HttpMethod.Post, $"{server}/api/shared-links")
        {
            Content = Json.Body(new { type = "INDIVIDUAL", assetIds = new[] { id }, allowDownload = true, showMetadata = false }),
        };
        share.Headers.Add("x-api-key", key);
        var s = await Json.Read(await u.Http.SendAsync(share, c), c);
        return $"{server}/share/{s["key"]?.GetValue<string>() ?? throw new UploadException("Uploaded, but Immich didn't make a share link.")}";
    }
}

/// <summary>Zipline, a self-hosted ShareX upload server (versions 3 and 4).</summary>
internal sealed class Zipline : Provider
{
    public override string Id => "zipline";
    public override string Name => "Zipline";
    public override Field[] Fields => new[]
    {
        new Field("server", "Server address"),
        new Field("token", "Token", "From your Zipline user settings.", Secret: true),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var form = new MultipartFormDataContent { { u.File(), "file", u.FileName } };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{u.Server()}/api/upload") { Content = form };
        req.Headers.TryAddWithoutValidation("authorization", u.Need("token", "Zipline token"));
        var j = await Json.Read(await u.Http.SendAsync(req, c), c);
        var file = j["files"]?[0];
        return (file is JsonObject o ? o["url"]?.GetValue<string>() : file?.GetValue<string>())
               ?? throw new UploadException("Zipline didn't return a link.");
    }
}

/// <summary>Chibisafe (formerly lolisafe), a self-hosted file host.</summary>
internal sealed class Chibisafe : Provider
{
    public override string Id => "chibisafe";
    public override string Name => "Chibisafe";
    public override Field[] Fields => new[]
    {
        new Field("server", "Server address"),
        new Field("key", "API key", Secret: true),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        using var form = new MultipartFormDataContent { { u.File(), "file[]", u.FileName } };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{u.Server()}/api/upload") { Content = form };
        req.Headers.Add("x-api-key", u.Need("key", "Chibisafe API key"));
        var j = await Json.Read(await u.Http.SendAsync(req, c), c);
        return j["url"]?.GetValue<string>() ?? j["files"]?[0]?["url"]?.GetValue<string>() ?? throw new UploadException("Chibisafe didn't return a link.");
    }
}

#pragma warning disable SYSLIB0014 // FtpWebRequest is old but still the only FTP client in .NET.
internal sealed class Ftp : Provider
{
    public override string Id => "ftp";
    public override string Name => StorePackage.IsStoreBuild ? "FTPS" : "FTP or FTPS";
    // The Store build always encrypts, so it has no choice to offer.
    public override Field[] Fields => AllFields.Where(f => f.Key != "tls" || !StorePackage.IsStoreBuild).ToArray();
    private static readonly Field[] AllFields =
    {
        new Field("server", "Folder address", "For example ftp://example.com/public_html/shots"),
        new Field("user", "Username"),
        new Field("password", "Password", Secret: true),
        new Field("tls", "Use FTPS", "Yes or no.", Default: "Yes"),
        new Field("public", "Public address", "Links are this plus the file name, for example https://example.com/shots"),
    };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var req = (FtpWebRequest)WebRequest.Create(u.Server() + "/" + Json.Escape(u.FileName));
        req.Method = WebRequestMethods.Ftp.UploadFile;
        req.Credentials = new NetworkCredential(u.Get("user"), u.Get("password"));
        req.EnableSsl = StorePackage.IsStoreBuild || u.Get("tls", "Yes").StartsWith("y", StringComparison.OrdinalIgnoreCase);
        req.UseBinary = true;
        await using (var s = await req.GetRequestStreamAsync())
        await using (var f = File.OpenRead(u.Path))
            await f.CopyToAsync(s, c);
        using var _ = (FtpWebResponse)await req.GetResponseAsync();
        return u.Need("public", "public address").TrimEnd('/') + "/" + Json.Escape(u.FileName);
    }
}
#pragma warning restore SYSLIB0014

internal sealed class Sftp : Provider
{
    public override string Id => "sftp";
    public override string Name => "SFTP (SSH)";
    public override Field[] Fields => new[]
    {
        new Field("host", "Host"),
        new Field("port", "Port", Default: "22"),
        new Field("user", "Username"),
        new Field("password", "Password", "Or leave empty and give a key file.", Secret: true),
        new Field("keyfile", "Private key file", "Optional. A path to an OpenSSH key."),
        new Field("folder", "Folder on the server", Default: "/var/www/shots"),
        new Field("public", "Public address", "Links are this plus the file name."),
    };

    public override Task<string> Upload(Upload u, CancellationToken c) => Task.Run(() =>
    {
        var host = u.Need("host", "host");
        var port = int.TryParse(u.Get("port", "22"), out var p) ? p : 22;
        var user = u.Need("user", "username");
        Renci.SshNet.ConnectionInfo info = u.Get("keyfile") is { Length: > 0 } keyfile
            ? new Renci.SshNet.ConnectionInfo(host, port, user, new Renci.SshNet.PrivateKeyAuthenticationMethod(user, new Renci.SshNet.PrivateKeyFile(keyfile, u.Get("password"))))
            : new Renci.SshNet.ConnectionInfo(host, port, user, new Renci.SshNet.PasswordAuthenticationMethod(user, u.Get("password")));
        using var client = new Renci.SshNet.SftpClient(info);
        var changed = false;
        client.HostKeyReceived += (_, e) => { e.CanTrust = KnownHosts.Trust($"{host}:{port}", e.FingerPrintSHA256); changed = !e.CanTrust; };
        try { client.Connect(); }
        catch when (changed) { throw new UploadException($"{host} has a different key from last time, so nothing was sent. If you changed the server, delete known-hosts.json in {Settings.Folder}."); }
        var folder = u.Get("folder", ".").TrimEnd('/');
        using (var f = File.OpenRead(u.Path)) client.UploadFile(f, folder + "/" + u.FileName, true);
        client.Disconnect();
        return u.Need("public", "public address").TrimEnd('/') + "/" + Json.Escape(u.FileName);
    }, c);
}

/// <summary>
/// Any service with a ShareX custom uploader (.sxcu) file, which covers most self-hosted upload servers
/// (XBackBone, Pomf clones, Shlink and many more).
/// </summary>
internal sealed class Custom : Provider
{
    public override string Id => "custom";
    public override string Name => "Custom uploader (.sxcu)";
    public override string About => "Point this at a ShareX custom uploader file. Most self-hosted upload servers offer one to download.";
    public override Field[] Fields => new[] { new Field("file", "Uploader file", "The full path to the .sxcu file.") };

    public override async Task<string> Upload(Upload u, CancellationToken c)
    {
        var path = u.Need("file", "uploader file").Trim('"');
        if (!File.Exists(path)) throw new UploadException($"Couldn't find {path}.");
        var cfg = JsonNode.Parse(await File.ReadAllTextAsync(path, c)) as JsonObject ?? throw new UploadException("That isn't a ShareX uploader file.");
        string? S(string k) => cfg[k]?.GetValue<string>();
        var method = new HttpMethod((S("RequestMethod") ?? "POST").ToUpperInvariant());
        var url = S("RequestURL") ?? throw new UploadException("The uploader file has no RequestURL.");
        var query = cfg["Parameters"] as JsonObject;
        if (query is { Count: > 0 }) url += (url.Contains('?') ? "&" : "?") + string.Join("&", query.Select(kv => $"{Json.Escape(kv.Key)}={Json.Escape(Fill(kv.Value?.ToString() ?? "", u))}"));

        using var req = new HttpRequestMessage(method, url);
        if (cfg["Headers"] is JsonObject headers)
            foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, Fill(v?.ToString() ?? "", u));

        var body = S("Body") ?? "MultipartFormData";
        switch (body)
        {
            case "Binary":
                req.Content = u.File();
                break;
            default:
                var form = new MultipartFormDataContent { { u.File(), S("FileFormName") ?? "file", u.FileName } };
                if (cfg["Arguments"] is JsonObject args) foreach (var (k, v) in args) form.Add(new StringContent(Fill(v?.ToString() ?? "", u)), k);
                req.Content = form;
                break;
        }
        var response = await Json.Text(await u.Http.SendAsync(req, c), c);
        var template = S("URL") ?? "{response}";
        return Fill(template, u, response).Trim();
    }

    /// <summary>Fills ShareX's placeholders: {filename}, {response}, {json:path} (also the older $json:path$).</summary>
    private static string Fill(string s, Upload u, string? response = null)
    {
        s = s.Replace("{filename}", u.FileName).Replace("$filename$", u.FileName);
        if (response is null) return s;
        s = s.Replace("{response}", response).Replace("$response$", response);
        JsonNode? doc = null;
        try { doc = JsonNode.Parse(response); } catch { }
        foreach (var marker in new[] { ("{json:", "}"), ("$json:", "$") })
        {
            int start;
            while ((start = s.IndexOf(marker.Item1, StringComparison.Ordinal)) >= 0)
            {
                var end = s.IndexOf(marker.Item2, start + marker.Item1.Length, StringComparison.Ordinal);
                if (end < 0) break;
                var jpath = s[(start + marker.Item1.Length)..end];
                s = s[..start] + Walk(doc, jpath) + s[(end + 1)..];
            }
        }
        return s;
    }

    private static string Walk(JsonNode? node, string path)
    {
        foreach (var part in path.Replace("[", ".").Replace("]", "").Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (node is null) return "";
            node = int.TryParse(part, out var i) && node is JsonArray a ? (i < a.Count ? a[i] : null) : node[part];
        }
        return node?.ToString() ?? "";
    }
}

/// <summary>
/// Copies captures into a folder that OneDrive, Google Drive, Dropbox or iCloud for Windows keeps in sync.
/// There's no link; the file's path is copied instead.
/// </summary>
internal sealed class SyncedFolder : Provider
{
    public override string Id => "folder";
    public override string Name => "A synced folder (OneDrive, Google Drive, iCloud)";
    public override string About => "Copies the capture into a folder your sync app uploads. The file's path is copied, as there's no link.";
    public override Field[] Fields => new[]
    {
        new Field("folder", "Folder", Default: System.IO.Path.Combine(Environment.GetEnvironmentVariable("OneDrive") ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Toastie")),
    };

    public override Task<string> Upload(Upload u, CancellationToken c)
    {
        var folder = u.Need("folder", "folder");
        Directory.CreateDirectory(folder);
        var dest = System.IO.Path.Combine(folder, u.FileName);
        File.Copy(u.Path, dest, overwrite: true);
        return Task.FromResult(dest);
    }
}
