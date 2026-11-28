using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace JdkManager;

/// <summary>
/// 工具服务控制：Redis / Nginx 的启动与停止。
/// 只操作属于指定安装目录的进程，避免误伤系统里其他实例。
/// </summary>
public static class ToolService
{
    private static string[] ProcessNames(ToolKind kind) => kind switch
    {
        ToolKind.Redis => new[] { "redis-server" },
        ToolKind.Nginx => new[] { "nginx" },
        _ => Array.Empty<string>(),
    };

    private static string MainExe(ToolKind kind, string path) => kind switch
    {
        ToolKind.Redis => Path.Combine(path, "redis-server.exe"),
        ToolKind.Nginx => Path.Combine(path, "nginx.exe"),
        _ => "",
    };

    /// <summary>指定安装目录的服务进程是否在运行。</summary>
    public static bool IsRunning(ToolInfo tool)
    {
        var running = FindProcesses(tool);
        var any = running.Count > 0;
        DisposeAll(running);
        return any;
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
                string? exe = null;
                try { exe = p.MainModule?.FileName; } catch { }
                if (!string.IsNullOrEmpty(exe) && exe.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    result.Add(p);
                else
                    try { p.Dispose(); } catch { }
            }
        }
        return result;
    }

    /// <summary>启动服务。返回说明文本。</summary>
    public static async Task<string> StartAsync(ToolInfo tool)
    {
        var exe = MainExe(tool.Kind, tool.Path);
        if (!File.Exists(exe)) throw new Exception($"未找到 {Path.GetFileName(exe)}，无法启动。");

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = tool.Path,
        };
        if (tool.Kind == ToolKind.Redis)
        {
            // 配置文件存在才传，避免新版 msys2 包无 redis.conf 导致启动失败
            var conf = Path.Combine(tool.Path, "redis.conf");
            if (File.Exists(conf)) psi.ArgumentList.Add(conf);
        }

        var p = Process.Start(psi);
        if (p == null) throw new Exception("启动进程创建失败。");
        try { p.Dispose(); } catch { }

        for (var i = 0; i < 10; i++)
        {
            await Task.Delay(300);
            if (IsRunning(tool)) return $"已启动 {ToolCatalog.DisplayName(tool.Kind)} 服务。";
        }
        return "启动命令已执行，但未检测到服务进程，请检查日志或手动启动。";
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
            if (running.Count == 0) { DisposeAll(running); return string.Join("；", notes); }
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
        if (remain > 0) notes.Add($"仍有 {remain} 个进程未退出。");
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
