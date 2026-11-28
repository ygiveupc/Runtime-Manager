using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace JdkManager;

public class JdkAsset
{
    public string Url { get; set; } = "";
    public string Checksum { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Version { get; set; } = "";
    public long Size { get; set; }
}

public static class JdkDownloader
{
    private const string ApiBase = "https://api.adoptium.net/v3";
    private static readonly HttpClient Client = new HttpClient
    {
        Timeout = TimeSpan.FromMinutes(15),
    };

    public static async Task<List<int>> GetVersionsAsync()
    {
        try
        {
            var json = await Client.GetStringAsync($"{ApiBase}/info/available_releases");
            using var doc = JsonDocument.Parse(json);
            var list = new List<int>();
            if (doc.RootElement.TryGetProperty("available_versions", out var arr))
            {
                foreach (var v in arr.EnumerateArray())
                    if (v.TryGetInt32(out var n) && n >= 8) list.Add(n);
            }
            if (list.Count == 0) throw new Exception("empty version list");
            return list.OrderByDescending(x => x).ToList();
        }
        catch
        {
            return new List<int> { 25, 24, 23, 22, 21, 20, 19, 18, 17, 16, 15, 14, 13, 12, 11, 10, 9, 8 };
        }
    }

    public static async Task<JdkAsset?> GetAssetAsync(int version, string arch)
    {
        var url = $"{ApiBase}/assets/latest/{version}/hotspot?vendor=eclipse&os=windows&architecture={arch}&image_type=jdk";
        var json = await Client.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) return null;

        var first = root[0];
        var pkg = first.GetProperty("binary").GetProperty("package");
        var ver = first.GetProperty("version");

        var asset = new JdkAsset
        {
            Url = GetString(pkg, "link"),
            Checksum = GetString(pkg, "checksum"),
            FileName = GetString(pkg, "name", $"jdk-{version}.zip"),
            Size = pkg.TryGetProperty("size", out var s) && s.TryGetInt64(out var size) ? size : 0,
        };
        asset.Version = GetString(ver, "openjdk_version", version.ToString());

        if (string.IsNullOrWhiteSpace(asset.Url)) return null;
        return asset;
    }

    public static void ApplyMirror(JdkAsset asset, int version, string arch, string source)
    {
        if (!source.Equals("tuna", StringComparison.OrdinalIgnoreCase)) return;
        asset.Url = $"https://mirrors.tuna.tsinghua.edu.cn/Adoptium/{version}/jdk/{arch}/windows/{asset.FileName}";
    }

    private static string GetString(JsonElement element, string name, string fallback = "")
    {
        return element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;
    }

    public static async Task<string> DownloadAndInstallAsync(
        JdkAsset asset,
        string installRoot,
        IProgress<(double Percent, string Message)> progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(installRoot);
        var tempZip = Path.Combine(Path.GetTempPath(), $"jdkmgr_{Guid.NewGuid():N}.zip");

        try
        {
        progress.Report((0, "正在连接下载服务器…"));
        using (var response = await Client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? asset.Size;
            using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var dest = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            var buffer = new byte[81920];
            long downloaded = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await dest.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                downloaded += read;
                var percent = total > 0 ? (double)downloaded / total : 0;
                progress.Report((percent,
                    $"已下载 {downloaded / 1024.0 / 1024.0:F1} MB" +
                    (total > 0 ? $" / {total / 1024.0 / 1024.0:F1} MB" : "")));
            }
        }

        progress.Report((1, "正在校验文件完整性…"));
        if (!string.IsNullOrWhiteSpace(asset.Checksum))
        {
            using var sha = SHA256.Create();
            using var fs = new FileStream(tempZip, FileMode.Open, FileAccess.Read);
            var hash = Convert.ToHexString(await sha.ComputeHashAsync(fs, cancellationToken)).ToLowerInvariant();
            if (!string.Equals(hash, asset.Checksum.Trim().ToLowerInvariant(), StringComparison.Ordinal))
                throw new Exception("SHA256 校验失败，下载文件可能已损坏，已取消安装。");
        }

        progress.Report((1, "正在解压安装…"));
        var stage = Path.Combine(installRoot, $".stage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        try
        {
            ZipFile.ExtractToDirectory(tempZip, stage, true);
            var javaExes = Directory.GetFiles(stage, "java.exe", SearchOption.AllDirectories)
                .Where(p => p.Replace('\\', '/').EndsWith("/bin/java.exe", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (javaExes.Count == 0) throw new Exception("压缩包中未找到 JDK（bin/java.exe）。");

            var sourceDir = Path.GetDirectoryName(Path.GetDirectoryName(javaExes[0]))!;
            var baseName = Sanitize($"jdk-{asset.Version}");
            var target = Path.Combine(installRoot, baseName);
            var i = 1;
            while (Directory.Exists(target)) target = Path.Combine(installRoot, $"{baseName}-{i++}");
            Directory.Move(sourceDir, target);
            return target;
        }
        finally
        {
            try { Directory.Delete(stage, true); } catch { /* ignore */ }
        }
        }
        finally
        {
            try { File.Delete(tempZip); } catch { /* ignore */ }
        }
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        return name.Replace("+", "-").Replace(" ", "");
    }
}
