using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace JdkManager;

/// <summary>
/// 工具服务控制：Redis / Nginx 的启动与停止。
/// 只操作属于指定安装目录的进程，避免误伤系统里其他实例。
/// </summary>
public static class ToolService
{
    // 记录由本工具启动的进程 PID：某些环境下路径匹配可能因权限失败，PID 作为兜底依据
    private static readonly ConcurrentDictionary<string, HashSet<int>> StartedPids = new(StringComparer.OrdinalIgnoreCase);

    private static string[] ProcessNames(ToolKind kind) => kind switch
    {
        ToolKind.Redis => new[] { "redis-server", "redis-server-windows" },
        ToolKind.Nginx => new[] { "nginx" },
        _ => Array.Empty<string>(),
    };

    private static string MainExe(ToolKind kind, string path) => kind switch
    {
        ToolKind.Redis => Path.Combine(path, "redis-server.exe"),
        ToolKind.Nginx => Path.Combine(path, "nginx.exe"),
        _ => "",
    };

    private static int DefaultPort(ToolKind kind) => kind == ToolKind.Redis ? 6379 : 80;

    /// <summary>指定安装目录的服务进程是否在运行。</summary>
    public static bool IsRunning(ToolInfo tool)
    {
        var running = FindProcesses(tool);
        var any = running.Count > 0;
        DisposeAll(running);
        if (any) return true;

        // 兜底：本工具启动过且仍在运行的进程（避免路径读取受权限限制时误判为未运行）
        var key = Normalize(tool.Path);
        if (StartedPids.TryGetValue(key, out var pids))
        {
            foreach (var pid in pids.ToArray())
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (!p.HasExited && ProcessNames(tool.Kind).Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
            }
        }
        return false;
    }

    /// <summary>只返回主模块路径位于该安装目录内的进程。</summary>
    private static List<Process> FindProcesses(ToolInfo tool)
    {
        var result = new List<Process>();
        string root;
        try { root = Path.GetFullPath(tool.Path).TrimEnd('\\', '/') + Path.DirectorySeparatorChar; }
        catch { return result; }

        foreach (var name in ProcessNames(tool.Kind))
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (var p in processes)
            {
                // 关键修复：不能用 MainModule.FileName（64 位进程读 32 位 nginx 会抛异常）
                var exe = ProcessPathHelper.GetPath(p);
                if (!string.IsNullOrEmpty(exe) && exe.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    result.Add(p);
                else
                    try { p.Dispose(); } catch { }
            }
        }
        return result;
    }

    /// <summary>启动服务。返回说明文本；启动失败时抛出异常并附带诊断信息。</summary>
    public static async Task<string> StartAsync(ToolInfo tool)
    {
        if (IsRunning(tool)) return $"{ToolCatalog.DisplayName(tool.Kind)} 服务已在运行。";

        var exe = MainExe(tool.Kind, tool.Path);
        if (!File.Exists(exe)) throw new Exception($"未找到 {Path.GetFileName(exe)}，无法启动。\n目录：{tool.Path}");

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = tool.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (tool.Kind == ToolKind.Redis)
        {
            // 关键：redis-windows 8.x 是 msys2 构建，它把 Windows 绝对路径 C:\... 当成相对路径拼接，
            // 会出现 "can't open config file '/redis/redis-8.12.0/C:\...\redis.conf'" 的致命错误。
            // WorkingDirectory 已设为安装目录，传相对文件名即可让 msys2 正确定位。
            var conf = Path.Combine(tool.Path, "redis.conf");
            if (File.Exists(conf)) psi.ArgumentList.Add("redis.conf");
        }
        else
        {
            // nginx 需要 logs/ 与 temp/ 目录；官方 zip 里它们是空目录，常被解压器忽略，
            // 缺失会导致 "could not open error log file" / "CreateDirectory() failed" 而立即退出。
            // 这里补齐，顺便让已安装的旧版本也能自愈，无需重新安装。
            EnsureNginxDirectories(tool.Path);
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(tool.Path.TrimEnd('\\', '/') + Path.DirectorySeparatorChar);
        }

        using var p = Process.Start(psi) ?? throw new Exception("启动进程创建失败。");
        var key = Normalize(tool.Path);
        var pids = StartedPids.GetOrAdd(key, _ => new HashSet<int>());
        lock (pids) { pids.Add(p.Id); }

        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();

        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(300);
            if (IsRunning(tool)) return $"已启动 {ToolCatalog.DisplayName(tool.Kind)} 服务。";
            bool exited;
            try { exited = p.HasExited; } catch { exited = true; }
            if (exited) break;
        }

        // 未检测到服务进程：收集日志与端口占用情况，给出可操作的诊断
        var output = (await SafeReadAsync(errTask) + "\n" + await SafeReadAsync(outTask)).Trim();
        var notes = new List<string>();
        if (output.Length > 0) notes.Add("进程输出：" + Trim(output, 300));
        if (tool.Kind == ToolKind.Nginx)
        {
            var errorLog = Path.Combine(tool.Path, "logs", "error.log");
            if (File.Exists(errorLog))
            {
                var tail = ReadTail(errorLog, 6);
                if (!string.IsNullOrWhiteSpace(tail)) notes.Add("logs\\error.log：" + Trim(tail, 300));
            }
        }
        var port = DefaultPort(tool.Kind);
        if (IsPortOpen("127.0.0.1", port))
            notes.Add($"默认端口 {port} 已被占用，可能被其他程序（或其他实例）使用。");

        lock (pids) { pids.Remove(p.Id); }
        var detail = notes.Count > 0 ? "\n\n诊断信息：\n" + string.Join("\n", notes) : "";
        throw new Exception($"启动命令已执行，但未检测到服务进程。{detail}\n\n" +
            "可先点「打开目录」确认可执行文件与日志位置。");
    }

    /// <summary>停止服务：优先优雅停止，失败则结束属于该目录的进程。</summary>
    public static async Task<string> StopAsync(ToolInfo tool)
    {
        var notes = new List<string>();
        var graceful = tool.Kind == ToolKind.Redis
            ? StopRedis(tool)
            : StopNginx(tool);
        if (!string.IsNullOrWhiteSpace(graceful)) notes.Add(graceful);

        for (var i = 0; i < 10; i++)
        {
            var running = FindProcesses(tool);
            if (running.Count == 0) { DisposeAll(running); ClearPids(tool); return string.Join("；", notes); }
            DisposeAll(running);
            await Task.Delay(300);
        }

        foreach (var p in FindProcesses(tool))
        {
            try
            {
                if (!p.HasExited) p.Kill(entireProcessTree: true);
                notes.Add($"已强制结束进程 {p.ProcessName}（PID {p.Id}）");
            }
            catch (Exception ex) { notes.Add($"结束进程失败：{ex.Message}"); }
            finally { try { p.Dispose(); } catch { } }
        }
        await Task.Delay(300);

        var left = FindProcesses(tool);
        var remain = left.Count;
        DisposeAll(left);
        if (remain == 0) ClearPids(tool);
        else notes.Add($"仍有 {remain} 个进程未退出。");
        return string.Join("；", notes);
    }

    private static string StopRedis(ToolInfo tool)
    {
        var cli = Path.Combine(tool.Path, "redis-cli.exe");
        if (!File.Exists(cli)) return "未找到 redis-cli.exe，跳过优雅停止。";
        var psi = new ProcessStartInfo(cli)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = tool.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("shutdown");
        psi.ArgumentList.Add("-h"); psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-p"); psi.ArgumentList.Add("6379");

        try
        {
            using var p = Process.Start(psi);
            if (p == null) return "redis-cli 启动失败。";
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } }
            var log = (errTask.Result + outTask.Result).Trim();
            // redis-cli shutdown 成功时通常无输出且退出码为 0
            return p.ExitCode == 0 || string.IsNullOrEmpty(log)
                ? "已通过 redis-cli 优雅停止"
                : "redis-cli 停止失败（" + Trim(log, 100) + "）";
        }
        catch (Exception ex) { return "redis-cli 停止失败（" + ex.Message + "）"; }
    }

    private static string StopNginx(ToolInfo tool)
    {
        var exe = Path.Combine(tool.Path, "nginx.exe");
        if (!File.Exists(exe)) return "未找到 nginx.exe，跳过优雅停止。";
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = tool.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(tool.Path + Path.DirectorySeparatorChar);
        psi.ArgumentList.Add("-s"); psi.ArgumentList.Add("stop");

        try
        {
            using var p = Process.Start(psi);
            if (p == null) return "nginx -s stop 启动失败。";
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } }
            var log = (errTask.Result + outTask.Result).Trim();
            return p.ExitCode == 0
                ? "已通过 nginx -s stop 优雅停止"
                : "nginx 停止失败（" + Trim(log, 100) + "）";
        }
        catch (Exception ex) { return "nginx 停止失败（" + ex.Message + "）"; }
    }

    /// <summary>补齐 nginx 运行所需的目录（官方 zip 里这些是空目录，解压时容易丢失）。</summary>
    private static void EnsureNginxDirectories(string root)
    {
        var dirs = new[]
        {
            "logs",
            "temp", "temp/client_body_temp", "temp/proxy_temp",
            "temp/fastcgi_temp", "temp/uwsgi_temp", "temp/scgi_temp",
        };
        foreach (var d in dirs)
        {
            try { Directory.CreateDirectory(Path.Combine(root, d.Replace('/', Path.DirectorySeparatorChar))); }
            catch { }
        }
    }

    private static bool IsPortOpen(string host, int port)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync(host, port);
            return task.Wait(TimeSpan.FromMilliseconds(300)) && client.Connected;
        }
        catch { return false; }
    }

    private static async Task<string> SafeReadAsync(Task<string> task)
    {
        try
        {
            var done = await Task.WhenAny(task, Task.Delay(1200));
            return done == task ? await task : "";
        }
        catch { return ""; }
    }

    private static string ReadTail(string path, int lines)
    {
        try
        {
            var all = File.ReadAllLines(path);
            return string.Join("\n", all.Skip(Math.Max(0, all.Length - lines)));
        }
        catch { return ""; }
    }

    private static string Normalize(string path) => (path ?? "").TrimEnd('\\', '/');

    private static void ClearPids(ToolInfo tool)
    {
        if (StartedPids.TryRemove(Normalize(tool.Path), out _)) { }
    }

    private static void DisposeAll(IEnumerable<Process> processes)
    {
        foreach (var p in processes)
        {
            try { p.Dispose(); } catch { }
        }
    }

    private static string Trim(string text, int max) =>
        string.IsNullOrWhiteSpace(text) ? "无输出" : (text.Length <= max ? text.Trim() : text.Trim()[..max] + "…");
}
