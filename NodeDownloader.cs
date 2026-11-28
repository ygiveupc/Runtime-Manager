using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace JdkManager;

public class NodeRelease
{
    public string Version { get; set; } = "";
    public bool IsLts { get; set; }
    public string Date { get; set; } = "";
    public string Display => IsLts ? $"v{Version}  (LTS)" : $"v{Version}";
}

public class NodeAsset
{
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    public string Checksum { get; set; } = "";
    public string FileName { get; set; } = "";
    public long Size { get; set; }
}

public static class NodeDownloader
{
    private const string DistBase = "https://nodejs.org/dist";
    private const string MirrorBase = "https://registry.npmmirror.com/-/binary/node";
    private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };

    public static async Task<List<NodeRelease>> GetVersionsAsync()
    {
        try
        {
            var json = await Client.GetStringAsync($"{DistBase}/index.json");
            using var doc = JsonDocument.Parse(json);
            var list = new List<NodeRelease>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var version = item.TryGetProperty("version", out var v) ? (v.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(version) || version.Contains('-')) continue; // skip prerelease
                if (!version.StartsWith("v")) continue;
                var numeric = version.Substring(1);
                if (!int.TryParse(numeric.Split('.')[0], out var major) || major < 14) continue;

                var files = item.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array
                    ? f.EnumerateArray().Select(x => x.GetString()).ToList()
                    : new List<string?>();
                if (!files.Any(x => x == "win-x64-zip")) continue;

                var lts = item.TryGetProperty("lts", out var l) && l.ValueKind == JsonValueKind.String;
                list.Add(new NodeRelease
                {
                    Version = numeric,
                    IsLts = lts,
                    Date = item.TryGetProperty("date", out var d) ? (d.GetString() ?? "") : "",
                });
            }
            return list.Take(40).ToList();
        }
        catch
        {
            return new List<NodeRelease>
            {
                new NodeRelease { Version = "22.22.0", IsLts = true },
                new NodeRelease { Version = "20.19.0", IsLts = true },
                new NodeRelease { Version = "18.20.8", IsLts = true },
            };
        }
    }

    public static async Task<NodeAsset?> GetAssetAsync(string version)
    {
        var fileName = $"node-v{version}-win-x64.zip";
        var asset = new NodeAsset
        {
            Version = version,
            FileName = fileName,
            Url = $"{DistBase}/v{version}/{fileName}",
        };
        try
        {
            var sums = await Client.GetStringAsync($"{DistBase}/v{version}/SHASUMS256.txt");
            foreach (var line in sums.Split('\n'))
            {
                var parts = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && parts[1].TrimStart('*') == fileName)
                    asset.Checksum = parts[0].ToLowerInvariant();
            }
        }
        catch { /* checksum optional but verification skipped if missing */ }
        return asset;
    }

    public static void ApplyMirror(NodeAsset asset, string source)
    {
        if (!source.Equals("mirror", StringComparison.OrdinalIgnoreCase)) return;
        asset.Url = $"{MirrorBase}/v{asset.Version}/{asset.FileName}";
    }

    public static async Task<string> DownloadAndInstallAsync(
        NodeAsset asset,
        string installRoot,
        IProgress<(double Percent, string Message)> progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(installRoot);
        var tempZip = Path.Combine(Path.GetTempPath(), $"nodemgr_{Guid.NewGuid():N}.zip");
        try
        {
            progress.Report((0, "正在连接下载服务器…"));
            using (var response = await Client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? 0;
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
                    progress.Report((percent, $"已下载 {downloaded / 1024.0 / 1024.0:F1} MB" +
                        (total > 0 ? $" / {total / 1024.0 / 1024.0:F1} MB" : "")));
                }
            }

            progress.Report((1, "正在校验文件完整性…"));
            if (!string.IsNullOrWhiteSpace(asset.Checksum))
            {
                using var sha = SHA256.Create();
                using var fs = new FileStream(tempZip, FileMode.Open, FileAccess.Read);
                var hash = Convert.ToHexString(await sha.ComputeHashAsync(fs, cancellationToken)).ToLowerInvariant();
                if (!string.Equals(hash, asset.Checksum, StringComparison.Ordinal))
                    throw new Exception("SHA256 校验失败，下载文件可能已损坏，已取消安装。");
            }

            progress.Report((1, "正在解压安装…"));
            var stage = Path.Combine(installRoot, $".stage_{Guid.NewGuid():N}");
            Directory.CreateDirectory(stage);
            try
            {
                ZipFile.ExtractToDirectory(tempZip, stage, true);
                var nodeExes = Directory.GetFiles(stage, "node.exe", SearchOption.AllDirectories);
                if (nodeExes.Length == 0) throw new Exception("压缩包中未找到 node.exe。");
                var sourceDir = Path.GetDirectoryName(nodeExes[0])!;
                var target = Path.Combine(installRoot, $"node-v{asset.Version}-win-x64");
                var i = 1;
                while (Directory.Exists(target)) target = Path.Combine(installRoot, $"node-v{asset.Version}-win-x64-{i++}");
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
}
