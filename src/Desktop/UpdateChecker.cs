using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Worklog.Desktop;

internal enum UpdateStatus
{
    Current, Available, NoRelease, MissingPackage, Unverified, AccessDenied, RateLimited, Failed, Timeout
}

internal sealed record ReleaseAsset(long Id, long Size, string Sha256);
internal sealed record UpdateResult(UpdateStatus Status,
    string? ReleaseTag = null, ReleaseAsset? Asset = null);

internal static class UpdateChecker
{
    static readonly Assembly App = typeof(UpdateChecker).Assembly;
    internal static readonly Version LocalVersion = Version.Parse(App.GetName().Version!.ToString(3));
    internal static readonly string Repository = App.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "ReleaseRepository").Value!;
    internal static readonly string Website = "https://github.com/" + Repository;
    internal static readonly string Package = $"Worklog-Windows-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}.zip";
    const long MaxPackageBytes = 128 * 1024 * 1024;

    static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    }) { MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    internal static async Task<UpdateResult> CheckAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            // A distributed ZIP only needs HTTPS. Use an existing sign-in as an optional fallback
            // for private releases, never an interactive login or a repository checkout.
            var result = await QueryAsync(Client, null, LocalVersion, Package, timeout.Token).ConfigureAwait(false);
            if (result.Status is not (UpdateStatus.AccessDenied or UpdateStatus.RateLimited)) return result;
            string? token = await GitHubCredentialAsync(timeout.Token).ConfigureAwait(false);
            return string.IsNullOrEmpty(token) ? result :
                await QueryAsync(Client, token, LocalVersion, Package, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return new(UpdateStatus.Timeout);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or
                                  JsonException or FormatException or Win32Exception or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new(UpdateStatus.Failed);
        }
    }

    // Resolve the optional helper independently of the launch or download directory.
    static string? FindCredentialManager()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\GitForWindows");
            if (key?.GetValue("InstallPath") is string root && Path.IsPathFullyQualified(root))
            {
                foreach (var platform in new[] { "ucrt64", "mingw64", "mingw32" })
                {
                    string path = Path.Combine(root, platform, "bin", "git-credential-manager.exe");
                    if (File.Exists(path)) return path;
                }
            }
        }
        return null;
    }

    static async Task<string?> GitHubCredentialAsync(CancellationToken cancellation)
    {
        if (Repository != "hang112/worklog") return null;
        cancellation.ThrowIfCancellationRequested();
        var helper = FindCredentialManager();
        if (helper == null) return null;
        var start = new ProcessStartInfo(helper)
        {
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "get" },
            Environment = { ["GIT_TERMINAL_PROMPT"] = "0", ["GCM_INTERACTIVE"] = "never", ["GCM_GUI_PROMPT"] = "0" }
        };
        using var process = Process.Start(start);
        if (process == null) return null;
        using var cancel = cancellation.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        });
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation);
        await process.StandardInput.WriteAsync("protocol=https\nhost=github.com\n\n").ConfigureAwait(false);
        process.StandardInput.Close();
        await Task.WhenAll(process.WaitForExitAsync(cancellation), output, errors).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) return null;
        foreach (string line in output.Result.Split('\n'))
            if (line.StartsWith("password=", StringComparison.Ordinal)) return line[9..].TrimEnd('\r');
        return null;
    }

    static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? token,
        CancellationToken cancellation, bool download = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases{path}");
        request.Headers.UserAgent.ParseAdd("Worklog-Desktop/" + LocalVersion);
        request.Headers.Accept.ParseAdd(download ? "application/octet-stream" : "application/vnd.github+json");
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        if (!string.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var completion = download ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
        return await client.SendAsync(request, completion, cancellation).ConfigureAwait(false);
    }

    static UpdateStatus Error(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.TooManyRequests => UpdateStatus.RateLimited,
        HttpStatusCode.Forbidden when response.Headers.RetryAfter != null ||
            response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0") => UpdateStatus.RateLimited,
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound => UpdateStatus.AccessDenied,
        _ => UpdateStatus.Failed
    };

    internal static async Task<UpdateResult> QueryAsync(HttpClient client, string? token, Version localVersion,
        string package, CancellationToken cancellation)
    {
        try
        {
            using var latest = await GetAsync(client, "/latest", token, cancellation).ConfigureAwait(false);
            if (latest.StatusCode == HttpStatusCode.NotFound)
            {
                // A missing latest release and a private repository both return 404.
                // An accessible releases collection distinguishes the two without querying code.
                using var releases = await GetAsync(client, "?per_page=1", token, cancellation).ConfigureAwait(false);
                if (!releases.IsSuccessStatusCode) return new(Error(releases));
                using var list = JsonDocument.Parse(await releases.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false));
                return new(list.RootElement.ValueKind == JsonValueKind.Array ? UpdateStatus.NoRelease : UpdateStatus.Failed);
            }
            if (!latest.IsSuccessStatusCode) return new(Error(latest));
            using var release = JsonDocument.Parse(await latest.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false));
            var data = release.RootElement;
            string? tag = data.GetProperty("tag_name").GetString();
            if (tag == null || !Regex.IsMatch(tag, @"\Av?[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(tag.TrimStart('v'), out var version) ||
                (data.TryGetProperty("draft", out var draft) && draft.GetBoolean()) ||
                (data.TryGetProperty("prerelease", out var preview) && preview.GetBoolean()))
                return new(UpdateStatus.Failed);
            if (version <= localVersion) return new(UpdateStatus.Current, tag);

            if (data.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var asset in assets.EnumerateArray())
                {
                    if (!asset.TryGetProperty("name", out var name) || name.GetString() != package ||
                        !asset.TryGetProperty("state", out var state) || state.GetString() != "uploaded" ||
                        !asset.TryGetProperty("size", out var size) || !size.TryGetInt64(out long bytes) || bytes <= 0)
                        continue;
                    if (bytes > MaxPackageBytes ||
                        !asset.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number ||
                        !id.TryGetInt64(out long assetId) || assetId <= 0 ||
                        !asset.TryGetProperty("digest", out var digest) || digest.ValueKind != JsonValueKind.String ||
                        digest.GetString() is not string value || !Regex.IsMatch(value, @"\Asha256:[a-fA-F0-9]{64}\z"))
                        return new(UpdateStatus.Unverified, tag);
                    return new(UpdateStatus.Available, tag, new ReleaseAsset(assetId, bytes, value[7..]));
                }
            return new(UpdateStatus.MissingPackage, tag);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new(UpdateStatus.Failed);
        }
    }

    internal static async Task DownloadAsync(UpdateResult update, Stream destination, IProgress<int> progress,
        CancellationToken cancellation)
    {
        if (update is not { Status: UpdateStatus.Available, Asset: { } asset }) throw new InvalidDataException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            await DownloadAssetAsync(Client, GitHubCredentialAsync, asset, destination, progress, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (!cancellation.IsCancellationRequested)
        {
            throw new HttpRequestException("Download timed out.", e, HttpStatusCode.RequestTimeout);
        }
    }

    internal static async Task DownloadAssetAsync(HttpClient client, Func<CancellationToken, Task<string?>> getCredential,
        ReleaseAsset asset, Stream destination, IProgress<int> progress, CancellationToken cancellation)
    {
        if (asset.Id <= 0 || asset.Size is <= 0 or > MaxPackageBytes) throw new InvalidDataException();
        string path = $"/assets/{asset.Id}";
        using var initial = await GetAsync(client, path, null, cancellation, download: true).ConfigureAwait(false);
        string? token = Error(initial) is UpdateStatus.AccessDenied or UpdateStatus.RateLimited
            ? await getCredential(cancellation).ConfigureAwait(false) : null;
        using var retry = string.IsNullOrEmpty(token) ? null :
            await GetAsync(client, path, token, cancellation, download: true).ConfigureAwait(false);
        var origin = retry ?? initial;

        // GitHub serves assets directly or issues one signed redirect. Never forward API credentials.
        using var redirected = origin.StatusCode == HttpStatusCode.Found
            ? await GetRedirectAsync(client, origin.Headers.Location, cancellation).ConfigureAwait(false) : null;
        var response = redirected ?? origin;
        if (response.StatusCode != HttpStatusCode.OK)
            throw new HttpRequestException("Asset download failed.", null, response.StatusCode);
        if (response.Content.Headers.ContentLength is long length && length != asset.Size)
            throw new InvalidDataException("Unexpected asset size.");

        using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        long total = 0;
        int lastPercent = 0;
        while (true)
        {
            int count;
            try { count = await source.ReadAsync(buffer, cancellation).ConfigureAwait(false); }
            catch (HttpIOException e) when (e.HttpRequestError == HttpRequestError.ResponseEnded)
            { throw new InvalidDataException("Incomplete asset.", e); }
            catch (IOException e) { throw new HttpRequestException("Download interrupted.", e); }
            if (count == 0) break;
            total += count;
            if (total > asset.Size) throw new InvalidDataException("Oversized asset.");
            hash.AppendData(buffer, 0, count);
            await destination.WriteAsync(buffer.AsMemory(0, count), cancellation).ConfigureAwait(false);
            int percent = (int)(100 * total / asset.Size);
            if (percent > lastPercent && percent < 100) progress.Report(lastPercent = percent);
        }
        if (total != asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Asset verification failed.");
        progress.Report(100);
    }

    static async Task<HttpResponseMessage> GetRedirectAsync(HttpClient client, Uri? target, CancellationToken cancellation)
    {
        if (target is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo: "" } ||
            target.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com" or
                                  "github-releases.githubusercontent.com"))
            throw new HttpRequestException("Unexpected GitHub asset redirect.");
        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        request.Headers.UserAgent.ParseAdd("Worklog-Desktop/" + LocalVersion);
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
    }
}
