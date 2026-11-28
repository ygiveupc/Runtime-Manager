using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace JdkManager;

public class DbRelease
{
    public DatabaseKind Kind { get; set; }
    public string Version { get; set; } = "";
    public string Display { get; set; } = "";
    public bool IsLts { get; set; }
}

public class DbAsset
{
    public DatabaseKind Kind { get; set; }
    public string Version { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string ChecksumUrl { get; set; } = "";
    public ChecksumType ChecksumType { get; set; }
    public long Size { get; set; }
}

public enum ChecksumType { None, Sha256, Md5 }

public static class DatabaseDownloader
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };

    // MySQL 官方 dev.mysql.com 已验证可用的 Windows zip 精选版本
    private static readonly string[] MySqlVersions =
    {
        "8.4.6", "8.4.3", "8.0.42", "8.0.36", "8.0.29", "5.7.44",
    };

    public static async Task<List<DbRelease>> GetVersionsAsync(DatabaseKind kind)
    {
        if (kind == DatabaseKind.MySQL)
        {
            return MySqlVersions.Select(v => new DbRelease
            {
                Kind = kind,
                Version = v,
                Display = v + (v.StartsWith("8.4.") || v.StartsWith("5.7.") ? "  (LTS)" : ""),
                IsLts = v.StartsWith("8.4.") || v.StartsWith("5.7."),
            }).ToList();
        }

        var releases = new List<DbRelease>();
        try
        {
            var json = await Client.GetStringAsync("https://www.postgresql.org/versions.json");
            using var doc = JsonDocument.Parse(json);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("supported", out var supported) || !supported.GetBoolean()) continue;
                var major = item.GetProperty("major").GetString() ?? "";
                var minor = item.TryGetProperty("latestMinor", out var m) ? m.GetString() ?? "0" : "0";
                var version = major + "." + minor;
                releases.Add(new DbRelease
                {
                    Kind = kind,
                    Version = version,
                    Display = version + "  (最新)",
                    IsLts = true,
                });
            }
        }
        catch
        {
            releases.AddRange(new[]
            {
                new DbRelease { Kind = kind, Version = "17.12", Display = "17.12", IsLts = true },
                new DbRelease { Kind = kind, Version = "16.16", Display = "16.16", IsLts = true },
                new DbRelease { Kind = kind, Version = "15.20", Display = "15.20", IsLts = true },
            });
        }
        return releases.OrderByDescending(r => r.Version, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static DbAsset GetAsset(DatabaseKind kind, string version, string source = "official")
    {
        if (kind == DatabaseKind.MySQL)
        {
            var parts = version.Split('.');
            var series = parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : "8.0";
            var fileName = $"mysql-{version}-winx64.zip";
            // dev.mysql.com/get/... 有 UA 检测：.NET HttpClient 默认无 User-Agent 会返回 403，
            // 且加任意 UA 仍被拦。改用 CDN 归档直连（实测各系列均返回 206）。
            var official = $"https://cdn.mysql.com/archives/mysql-{series}/{fileName}";
            var mirror = $"https://repo.huaweicloud.com/mysql/Downloads/MySQL-{series}/{fileName}";
            // CDN 归档目录提供 .md5（多数版本可用）；镜像 .md5 多数缺失，缺失时自动跳过校验
            var checksumUrl = source == "mirror"
                ? mirror + ".md5"
                : official + ".md5";
            return new DbAsset
            {
                Kind = kind,
                Version = version,
                FileName = fileName,
                Url = source == "mirror" ? mirror : official,
                ChecksumUrl = checksumUrl,
                ChecksumType = ChecksumType.Md5,
            };
        }

        var pgFile = $"postgresql-{version}-1-windows-x64-binaries.zip";
        var pgUrl = "https://get.enterprisedb.com/postgresql/" + pgFile;
        return new DbAsset
        {
            Kind = kind,
            Version = version,
            FileName = pgFile,
            Url = pgUrl,
            ChecksumUrl = pgUrl + ".sha256",
            ChecksumType = ChecksumType.Sha256,
        };
    }

    public static void ApplyMirror(DbAsset asset, string source)
    {
        if (asset.Kind != DatabaseKind.MySQL || source != "mirror") return;
        var parts = asset.Version.Split('.');
        var series = parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : "8.0";
        asset.Url = $"https://repo.huaweicloud.com/mysql/Downloads/MySQL-{series}/{asset.FileName}";
        asset.ChecksumUrl = asset.Url + ".md5";
    }

    public static async Task<string> DownloadAndInstallAsync(DbAsset asset, string installRoot,
        IProgress<(double Percent, string Message)> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(installRoot);
        var tempZip = Path.Combine(Path.GetTempPath(), $"rm_db_{Guid.NewGuid():N}.zip");
        var stage = Path.Combine(Path.GetTempPath(), $"rm_db_{Guid.NewGuid():N}");
        try
        {
            progress.Report((0, "正在连接下载服务器…"));
            using (var response = await Client.GetAsync(asset.Url,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                if (!response.IsSuccessStatusCode)
                {
                    var code = (int)response.StatusCode;
                    var hint = code switch
                    {
                        403 => "服务器拒绝了下载请求（版本可能已归档或需要校验来源），请尝试切换下载源。",
                        404 => "该版本在当前下载源上不存在，请换一个版本或切换下载源。",
                        _ => $"服务器返回 HTTP {code}。",
                    };
                    throw new Exception($"下载失败：{hint}");
                }
                asset.Size = response.Content.Headers.ContentLength ?? 0;
                using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var target = new FileStream(tempZip, FileMode.Create, FileAccess.Write,
                    FileShare.None, 81920, true);
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                {
                    await target.WriteAsync(buffer, 0, read, cancellationToken);
                    totalRead += read;
                    var percent = asset.Size > 0 ? 0.8 * (double)totalRead / asset.Size : 0;
                    progress.Report((percent,
                        $"下载中 {totalRead / 1024 / 1024} MB" +
                        (asset.Size > 0 ? $" / {asset.Size / 1024 / 1024} MB" : "")));
                }
            }

            var expected = await FetchChecksumAsync(asset);
            if (!string.IsNullOrWhiteSpace(expected))
            {
                progress.Report((1, "正在校验文件完整性…"));
                var actual = await ComputeChecksumAsync(tempZip, asset.ChecksumType);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new Exception("文件校验失败，下载内容可能不完整，已中止安装。");
            }

            progress.Report((0.82, "正在解压安装…"));
            Directory.CreateDirectory(stage);
            await ExtractWithProgressAsync(tempZip, stage, progress, cancellationToken);

            var exeName = asset.Kind == DatabaseKind.MySQL ? "mysql.exe" : "psql.exe";
            var extracted = Directory.GetDirectories(stage)
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "bin", exeName)));
            if (extracted == null)
            {
                // 兼容 zip 根目录直接是 bin 的情况
                if (File.Exists(Path.Combine(stage, "bin", exeName))) extracted = stage;
                else throw new Exception("解压后未找到数据库程序目录。");
            }

            var folder = (asset.Kind == DatabaseKind.MySQL ? "mysql-" : "postgresql-") + asset.Version;
            var destination = Path.Combine(installRoot, folder);
            if (Directory.Exists(destination))
                throw new Exception($"目标目录已存在：{destination}\n请先卸载旧版本或换一个安装位置。");

            Directory.Move(extracted, destination);
            return destination;
        }
        finally
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        }
    }

    private static async Task ExtractWithProgressAsync(string zipPath, string targetDir,
        IProgress<(double Percent, string Message)> progress, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var total = Math.Max(1, entries.Count);
        var done = 0;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
            if (!fullPath.StartsWith(Path.GetFullPath(targetDir), StringComparison.OrdinalIgnoreCase))
                throw new Exception("压缩包内包含非法路径，已中止解压。");
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            await using (var src = entry.Open())
            await using (var dst = new FileStream(fullPath, FileMode.Create, FileAccess.Write,
                             FileShare.None, 81920, true))
            {
                await src.CopyToAsync(dst, 81920, cancellationToken);
            }
            done++;
            if (done % 5 == 0 || done == total)
            {
                progress.Report((0.82 + 0.17 * (double)done / total,
                    $"解压中 {done}/{total} 个文件…"));
                await Task.Yield(); // 让 UI 有机会重绘，避免卡死
            }
        }
    }

    private static async Task<string?> FetchChecksumAsync(DbAsset asset)
    {
        if (asset.ChecksumType == ChecksumType.None || string.IsNullOrWhiteSpace(asset.ChecksumUrl))
            return null;
        try
        {
            var text = await Client.GetStringAsync(asset.ChecksumUrl);
            var first = text.Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
            var value = first.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return value?.Trim().ToLowerInvariant();
        }
        catch { return null; } // 校验文件不可用时跳过校验，不阻塞安装
    }

    private static async Task<string> ComputeChecksumAsync(string path, ChecksumType type)
    {
        using var stream = File.OpenRead(path);
        if (type == ChecksumType.Md5)
        {
            var hash = await MD5.HashDataAsync(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
        var sha = await SHA256.HashDataAsync(stream);
        return Convert.ToHexString(sha).ToLowerInvariant();
    }
}
