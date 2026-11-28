using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace JdkManager;

/// <summary>通用工具下载器：优先镜像，失败回退官方源；带进度与防 ZipSlip 的异步解压。</summary>
public static class ToolDownloader
{
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromMinutes(10),
    };

    static ToolDownloader()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("RuntimeManager/4.0 (Yxx)");
    }

    /// <summary>
    /// 进度三元组：百分比、说明、是否处于「可取消的下载阶段」。
    /// 进入解压安装后 CanCancel 恒为 false，且不再响应取消令牌。
    /// </summary>
    public static async Task<string> DownloadAndInstallAsync(ToolAsset asset, string installRoot,
        bool useMirror, IProgress<(double Percent, string Message, bool CanCancel)> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(installRoot);
        var tempZip = Path.Combine(Path.GetTempPath(), $"rm_tool_{Guid.NewGuid():N}.zip");
        var stage = Path.Combine(Path.GetTempPath(), $"rm_tool_{Guid.NewGuid():N}");
        try
        {
            var url = useMirror && !string.IsNullOrWhiteSpace(asset.MirrorUrl) ? asset.MirrorUrl : asset.Url;
            progress.Report((0, "正在连接下载服务器…", true));
            using (var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                if (!response.IsSuccessStatusCode)
                {
                    var code = (int)response.StatusCode;
                    var hint = code switch
                    {
                        403 => "服务器拒绝了下载请求，请尝试切换下载源。",
                        404 => "该版本在当前下载源上不存在，请换一个版本或切换下载源。",
                        _ => $"服务器返回 HTTP {code}。",
                    };
                    throw new Exception($"下载失败：{hint}");
                }
                var size = response.Content.Headers.ContentLength ?? 0;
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
                    var percent = size > 0 ? 0.8 * (double)totalRead / size : 0;
                    progress.Report((percent,
                        $"下载中 {totalRead / 1024 / 1024} MB" +
                        (size > 0 ? $" / {size / 1024 / 1024} MB" : "") + "（可停止）", true));
                }
            }

            // 下载完成：从这一刻起不可再取消。后续解压与落盘使用 CancellationToken.None，
            // 避免中途取消留下半成品目录。
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report((0.82, "下载完成，正在解压安装（此阶段不可停止）…", false));
            Directory.CreateDirectory(stage);
            await ExtractWithProgressAsync(tempZip, stage, progress, CancellationToken.None);

            // 定位含探针文件的顶层目录：DBeaver 等 zip 通常根目录已含程序
            string? extracted = null;
            var probe = asset.ExeProbe;
            if (File.Exists(Path.Combine(stage, probe)) ||
                File.Exists(Path.Combine(stage, "bin", probe)))
            {
                extracted = stage;
            }
            else
            {
                extracted = Directory.GetDirectories(stage).FirstOrDefault(d =>
                    File.Exists(Path.Combine(d, probe)) ||
                    File.Exists(Path.Combine(d, "bin", probe)));
            }
            if (extracted == null) throw new Exception("解压后未找到程序目录。");

            var folder = Path.Combine(installRoot, ToolCatalog.RootFolder(asset.Kind),
                ToolCatalog.InstalledName(asset.Kind, asset.Version));
            if (Directory.Exists(folder))
                throw new Exception($"目标目录已存在：{folder}\n请先卸载旧版本或换一个安装位置。");

            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            Directory.Move(extracted, folder);
            return folder;
        }
        finally
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        }
    }

    private static async Task ExtractWithProgressAsync(string zipPath, string targetDir,
        IProgress<(double Percent, string Message, bool CanCancel)> progress, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        // 保留目录条目：nginx 的 logs/、temp/ 等是空目录，若被过滤掉会导致 nginx 启动失败
        var entries = archive.Entries.ToList();
        var total = Math.Max(1, entries.Count);
        var done = 0;
        var root = Path.GetFullPath(targetDir);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = Path.GetFullPath(Path.Combine(targetDir, entry.FullName));
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new Exception("压缩包内包含非法路径，已中止解压。");

            // 目录条目（Name 为空，FullName 以 / 结尾）：只创建目录，不写入文件
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(fullPath);
                done++;
                continue;
            }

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
                progress.Report((0.82 + 0.17 * (double)done / total, $"解压中 {done}/{total} 个文件…（不可停止）", false));
                await Task.Yield();
            }
        }
    }

    /// <summary>验证下载源是否可用（自检用）。使用独立客户端，避免静态实例的连接复用干扰。</summary>
    public static async Task<(int Code, long Size)> ProbeAsync(ToolAsset asset, bool useMirror)
    {
        var url = useMirror && !string.IsNullOrWhiteSpace(asset.MirrorUrl) ? asset.MirrorUrl : asset.Url;
        using var probeClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        probeClient.DefaultRequestHeaders.UserAgent.ParseAdd("RuntimeManager/4.0 (Yxx)");
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 255);
        using var resp = await probeClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        var size = 0L;
        try { size = (await resp.Content.ReadAsByteArrayAsync()).Length; } catch { }
        return ((int)resp.StatusCode, size);
    }
}
