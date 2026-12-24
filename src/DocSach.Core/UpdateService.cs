using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace DocSach.Core;

/// <summary>GitHub did not let the app read the repository. A private one needs a valid token.</summary>
public sealed class UpdateAccessException(string message) : Exception(message);

public sealed record AppRelease(Version Version, Uri Package, string Sha256);

/// <summary>
/// Finds, checks and installs new versions from the releases of a GitHub repository.
/// Requests carry nothing about the computer or the books, only the token that a private repository needs.
/// </summary>
public sealed class UpdateService(HttpClient http, string repository, string applicationFolder, AppPaths paths)
{
    public const string PackageName = "DocSach-portable.zip";

    private const string PackageRoot = "DocSach";
    private const string MainFile = "DocSach.exe";
    private const string DigestPrefix = "sha256:";

    /// <summary>A GitHub token that may read the repository. Null works for a public one.</summary>
    public string? Token { get; set; }

    private string DownloadFile => Path.Combine(paths.UpdateFolder, "package.zip");
    private string ApiAddress => $"https://api.github.com/repos/{repository}/releases/";
    private string NewFolder => Path.Combine(paths.UpdateFolder, "new");
    private string OldFolder => Path.Combine(paths.UpdateFolder, "old");

    /// <summary>Removes the previous version, which could not be deleted while it was still running.</summary>
    public static void CleanUp(AppPaths paths)
    {
        try
        {
            if (Directory.Exists(paths.UpdateFolder))
            {
                Directory.Delete(paths.UpdateFolder, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    }

    /// <summary>Returns the latest release, or null when the running version is already the latest.</summary>
    /// <exception cref="UpdateAccessException">The repository is private, and the token is missing or not accepted.</exception>
    public async Task<AppRelease?> FindUpdateAsync(Version current, CancellationToken cancellationToken = default)
    {
        try
        {
            using HttpRequestMessage request = Request(new Uri(ApiAddress + "latest"), "application/vnd.github+json");
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            Check(response);
            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            AppRelease release = Parse(json);
            return release.Version > Normalize(current) ? release : null;
        }
        catch (Exception error) when (IsNetworkFailure(error, cancellationToken))
        {
            throw NoConnection(error);
        }
    }

    /// <summary>Downloads a release and unpacks it next to the app. The running version is not changed yet.</summary>
    public async Task DownloadAsync(AppRelease release, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        CleanUp(paths);
        Directory.CreateDirectory(paths.UpdateFolder);
        try
        {
            string hash = await DownloadPackageAsync(release.Package, progress, cancellationToken).ConfigureAwait(false);
            if (!hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new UserFacingException("Bản cập nhật tải về không khớp với bản trên GitHub nên không được cài. Hãy thử lại.");
            }

            // Extraction refuses entries that point outside the folder.
            await ZipFile.ExtractToDirectoryAsync(DownloadFile, NewFolder, cancellationToken).ConfigureAwait(false);
            string root = Path.Combine(NewFolder, PackageRoot);
            if (!File.Exists(Path.Combine(root, MainFile)) || Path.Exists(Path.Combine(root, AppPaths.DataFolderName)))
            {
                throw InvalidPackage();
            }
        }
        catch (InvalidDataException error)
        {
            CleanUp(paths);
            throw InvalidPackage(error);
        }
        catch (Exception error) when (IsNetworkFailure(error, cancellationToken))
        {
            CleanUp(paths);
            throw NoConnection(error);
        }
        catch
        {
            CleanUp(paths);
            throw;
        }
    }

    /// <summary>
    /// Swaps the downloaded files in. Windows lets a running program's files be moved but not overwritten,
    /// so the old ones are moved aside first. On any failure they are all put back.
    /// </summary>
    public void Install()
    {
        string source = Path.Combine(NewFolder, PackageRoot);
        var undo = new Stack<Action>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToList())
            {
                string name = Path.GetRelativePath(source, file);
                string target = Path.Combine(applicationFolder, name);
                string backup = Path.Combine(OldFolder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                if (File.Exists(target))
                {
                    File.Move(target, backup);
                    undo.Push(() => File.Move(backup, target));
                }

                File.Move(file, target);
                undo.Push(() => File.Move(target, file));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            while (undo.TryPop(out Action? step))
            {
                step();
            }

            throw new UserFacingException(
                "Không thay được tệp của ứng dụng, có thể do phần mềm khác đang giữ tệp. Phiên bản hiện tại vẫn được giữ nguyên.",
                error);
        }
    }

    private async Task<string> DownloadPackageAsync(Uri package, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = Request(package, "application/octet-stream");
        using HttpResponseMessage response = await http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        Check(response);
        long? size = response.Content.Headers.ContentLength;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (input.ConfigureAwait(false))
        {
            FileStream output = File.Create(DownloadFile);
            await using (output.ConfigureAwait(false))
            {
                byte[] buffer = new byte[1 << 16];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    if (size > 0)
                    {
                        progress?.Report((double)done / size.Value);
                    }
                }
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private AppRelease Parse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            foreach (JsonElement asset in root.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() == PackageName
                    && asset.GetProperty("digest").GetString() is { } digest
                    && digest.StartsWith(DigestPrefix, StringComparison.Ordinal)
                    && Version.TryParse(tag.TrimStart('v'), out Version? version)
                    && Uri.TryCreate(asset.GetProperty("url").GetString(), UriKind.Absolute, out Uri? link)
                    && link.AbsoluteUri.StartsWith(ApiAddress + "assets/", StringComparison.OrdinalIgnoreCase))
                {
                    return new AppRelease(Normalize(version), link, digest[DigestPrefix.Length..]);
                }
            }
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw InvalidPackage(error);
        }

        throw InvalidPackage();
    }

    // Versions are shown and compared as three numbers. "1.2" and "1.2.0.0" both mean 1.2.0.
    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    private void Check(HttpResponseMessage response)
    {
        bool outOfRequests = response.StatusCode == HttpStatusCode.TooManyRequests
            || (response.Headers.TryGetValues("x-ratelimit-remaining", out IEnumerable<string>? left) && left.First() == "0");
        switch (response.StatusCode)
        {
            case HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests when outOfRequests:
                throw new UserFacingException("GitHub đang giới hạn số lần kiểm tra. Hãy thử lại sau một giờ.");
            case HttpStatusCode.Unauthorized:
                throw new UpdateAccessException("Token GitHub không đúng hoặc đã hết hạn. Hãy nhập token mới.");
            // GitHub answers "not found" for a private repository that the request may not see.
            case HttpStatusCode.Forbidden or HttpStatusCode.NotFound:
                throw new UpdateAccessException(Token is null
                    ? "Kho GitHub của ứng dụng là kho riêng tư. Hãy nhập token để ứng dụng tải được bản mới."
                    : "Token này không xem được kho của ứng dụng, hoặc kho chưa có bản phát hành nào. Hãy kiểm tra lại, hoặc nhập token khác.");
        }

        response.EnsureSuccessStatusCode();
    }

    private HttpRequestMessage Request(Uri address, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        // GitHub refuses requests without a program name.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DocSach", null));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        if (Token is not null)
        {
            // Downloads are redirected to a storage server. HttpClient does not pass this header on to it.
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }

        return request;
    }

    private static bool IsNetworkFailure(Exception error, CancellationToken cancellationToken) =>
        error is HttpRequestException or HttpIOException
        || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static UserFacingException NoConnection(Exception error) =>
        new("Không kết nối được với GitHub. Hãy kiểm tra mạng rồi thử lại.", error);

    private static UserFacingException InvalidPackage(Exception? error = null)
    {
        const string Message = "Bản phát hành mới nhất trên GitHub không có gói cập nhật hợp lệ.";
        return error is null ? new UserFacingException(Message) : new UserFacingException(Message, error);
    }
}
