using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Worklog.Desktop;

static class UpdateChecks
{
    static readonly string Api = $"https://api.github.com/repos/{UpdateChecker.Repository}/";
    const string Package = "Worklog-Windows-x64.zip";
    const string Hash = "a67c8d6573eaad92fb2e9fce8bf3027ca11521a1c51a83132f2fe2d052f41914";

    // All responses are in memory. An unexpected URL cannot reach the network.
    sealed class GitHub(string? token, HttpResponseMessage latest, HttpResponseMessage list) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            string path = Calls++ == 0 ? "releases/latest" : "releases?per_page=1";
            if (Calls > 2 || request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri != Api + path ||
                request.Headers.Authorization?.Parameter != token || (Calls == 2 && latest.StatusCode != HttpStatusCode.NotFound))
                throw new Exception("Unexpected update request or authorization");
            return Task.FromResult(Calls == 1 ? latest : list);
        }
    }

    static string Release(string tag = "v1.10.0", string name = Package, string state = "uploaded",
        int size = 4200, bool draft = false, bool prerelease = false, long id = 42, string? digest = "sha256:" + Hash)
        => JsonSerializer.Serialize(new
    {
        tag_name = tag, draft, prerelease,
        assets = new[] { new { id, name, state, size, digest, browser_download_url = "https://example.invalid/unsafe.zip" } }
    });

    static void Expect(UpdateStatus status, string release = "{}", int releaseStatus = 200, int listStatus = 200,
        string releases = "[]", bool limited = false, string? token = null, string? tag = null)
    {
        using var latest = new HttpResponseMessage((HttpStatusCode)releaseStatus)
        {
            Content = new StringContent(release)
        };
        if (limited) latest.Headers.Add("X-RateLimit-Remaining", "0");
        using var list = new HttpResponseMessage((HttpStatusCode)listStatus)
        {
            Content = new StringContent(releases)
        };
        var handler = new GitHub(token, latest, list);
        using var client = new HttpClient(handler);
        var result = UpdateChecker.QueryAsync(client, token, new Version(1, 9, 0), Package, CancellationToken.None)
            .GetAwaiter().GetResult();
        if (result.Status != status || handler.Calls != (releaseStatus == 404 ? 2 : 1))
            throw new Exception($"Update check expected {status}, got {result.Status} after {handler.Calls} requests");
        if (status == UpdateStatus.Available)
        {
            if (result.ReleaseTag != tag || result.Asset != new ReleaseAsset(42, 4200, Hash))
                throw new Exception("Incorrect release asset metadata");
        }
        else if (result.Asset != null) throw new Exception("Unexpected download for " + status);
    }

    sealed class AssetHandler(Func<HttpRequestMessage, int, HttpResponseMessage> serve) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            return Task.FromResult(serve(request, ++Calls));
        }
    }

    sealed class ProgressLog : List<int>, IProgress<int>
    {
        public void Report(int value) => Add(value);
    }

    static void CheckDownloads()
    {
        byte[] bytes = new byte[180000];
        Random.Shared.NextBytes(bytes);
        var asset = new ReleaseAsset(42, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        const string cdn = "https://release-assets.githubusercontent.com/download?sig=test";
        string token = Guid.NewGuid().ToString("N");

        void Download(Type? failure = null, bool auth = false, string? redirect = null, byte[]? body = null,
            int? length = null, bool cancel = false, HttpStatusCode status = HttpStatusCode.OK)
        {
            var handler = new AssetHandler((request, call) =>
            {
                bool api = call <= (auth ? 2 : 1);
                if (request.Method != HttpMethod.Get ||
                    request.RequestUri?.AbsoluteUri != (api ? Api + "releases/assets/42" : cdn) ||
                    request.Headers.Authorization?.Parameter != (auth && api && call == 2 ? token : null) ||
                    (api && request.Headers.Accept.Single().MediaType != "application/octet-stream"))
                    throw new Exception("Unexpected asset URL, authorization or headers");
                if (auth && call == 1) return new HttpResponseMessage(HttpStatusCode.NotFound);
                if (api && redirect != null)
                    return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(redirect) } };
                // Simulate chunked transfers with no Content-Length as well as an incorrect declared size.
                var content = new ByteArrayContent(body ?? bytes);
                content.Headers.ContentLength = length;
                return new HttpResponseMessage(status) { Content = content };
            });
            using var client = new HttpClient(handler) { MaxResponseContentBufferSize = 1024 };
            using var destination = new MemoryStream();
            var progress = new ProgressLog();
            try
            {
                UpdateChecker.DownloadAssetAsync(client, _ => auth ? Task.FromResult<string?>(token) :
                    throw new Exception("Unexpected credential lookup"), asset, destination, progress,
                    new CancellationToken(cancel)).GetAwaiter().GetResult();
            }
            catch (Exception e) when (e.GetType() == failure || (cancel && e is OperationCanceledException))
            {
                if (progress.Contains(100) || destination.Length > bytes.Length)
                    throw new Exception("Incomplete or oversized asset marked complete");
                return;
            }
            if (failure != null || cancel || !bytes.SequenceEqual(destination.ToArray()) ||
                progress.Count < 2 || progress[^1] != 100 || !progress.SequenceEqual(progress.Distinct().Order()) ||
                handler.Calls != 1 + (auth ? 1 : 0) + (redirect == null ? 0 : 1))
                throw new Exception("Unexpected download result or progress");
        }

        Download();
        Download(auth: true, redirect: cdn);
        Download(cancel: true);
        Download(typeof(HttpRequestException), status: HttpStatusCode.ServiceUnavailable);
        Download(typeof(InvalidDataException), length: bytes.Length + 1);
        Download(typeof(InvalidDataException), body: bytes[..^1]);
        Download(typeof(InvalidDataException), body: [.. bytes, 0]);
        Download(typeof(InvalidDataException), body: new byte[bytes.Length]);
        foreach (var url in new[] { "https://release-assets.githubusercontent.com.example.invalid/download",
            "http://release-assets.githubusercontent.com/file", "https://user@release-assets.githubusercontent.com/file",
            "https://release-assets.githubusercontent.com:8443/file" })
            Download(typeof(HttpRequestException), auth: true, redirect: url);
    }

    public static void Check()
    {
        Expect(UpdateStatus.Current, Release("v1.9.0"));
        Expect(UpdateStatus.Current, Release("1.8.9"));
        foreach (string tag in new[] { "v1.10.0", "1.10.0" })
            Expect(UpdateStatus.Available, Release(tag), tag: tag, token: Guid.NewGuid().ToString("N"));
        Expect(UpdateStatus.MissingPackage, Release(name: "Worklog-Windows-arm64.zip"));
        Expect(UpdateStatus.MissingPackage, Release(name: Package + ".bak"));
        Expect(UpdateStatus.MissingPackage, Release(state: "new"));
        Expect(UpdateStatus.MissingPackage, Release(size: 0));
        Expect(UpdateStatus.Unverified, Release(id: 0));
        Expect(UpdateStatus.Unverified, Release(size: int.MaxValue));
        foreach (var digest in new[] { null, "", "sha256:1234", "sha256:" + Hash + "0", "md5:" + Hash, "sha256:" + new string('g', 64) })
            Expect(UpdateStatus.Unverified, Release(digest: digest));
        foreach (string tag in new[] { "v2.0", "v2.0.0.0", "v2.0.0-beta", "v2.0.0/../x" })
            Expect(UpdateStatus.Failed, Release(tag));
        Expect(UpdateStatus.Failed, Release(draft: true));
        Expect(UpdateStatus.Failed, Release(prerelease: true));
        Expect(UpdateStatus.Failed, "{}");
        Expect(UpdateStatus.Failed, releaseStatus: 503);
        foreach (int code in new[] { 401, 403 }) Expect(UpdateStatus.AccessDenied, releaseStatus: code);
        Expect(UpdateStatus.RateLimited, releaseStatus: 403, limited: true);
        Expect(UpdateStatus.RateLimited, releaseStatus: 429);

        // A private repository and a missing stable release can both return 404.
        Expect(UpdateStatus.NoRelease, releaseStatus: 404, token: Guid.NewGuid().ToString("N"));
        Expect(UpdateStatus.NoRelease, releaseStatus: 404, releases: "[" + Release(prerelease: true) + "]");
        Expect(UpdateStatus.Failed, releaseStatus: 404, releases: "{}");
        foreach (int code in new[] { 401, 403, 404 })
            Expect(UpdateStatus.AccessDenied, releaseStatus: 404, listStatus: code);
        Expect(UpdateStatus.RateLimited, releaseStatus: 404, listStatus: 429);
        Expect(UpdateStatus.Failed, releaseStatus: 404, listStatus: 503);
        CheckDownloads();
    }
}
