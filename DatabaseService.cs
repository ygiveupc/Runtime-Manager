using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JdkManager;

/// <summary>
/// 数据库服务控制：卸载正在使用的版本前，先优雅停止（mysqladmin / pg_ctl），
/// 失败则终止属于该安装目录的进程。全程只操作目标安装目录内的进程。
/// </summary>
public static class DatabaseService
{
    /// <summary>指定数据库的服务进程是否正在运行。</summary>
    public static bool IsRunning(DatabaseInfo db)
    {
        var running = FindProcesses(db);
        var any = running.Count > 0;
        DisposeAll(running);
        return any;
    }

    /// <summary>启动指定数据库的服务。返回 (是否成功, 说明)。</summary>
    public static async Task<(bool Started, string Message)> StartAsync(DatabaseInfo db, CancellationToken ct)
    {
        var bin = Path.Combine(db.Path, "bin");
        var data = Path.Combine(db.Path, "data");
        if (!Directory.Exists(data) || !Directory.EnumerateFileSystemEntries(data).Any())
            return (false, "数据目录尚未初始化，请先点该版本的「初始化」。");

        try
        {
            if (db.Kind == DatabaseKind.MySQL)
            {
                var mysqld = Path.Combine(bin, "mysqld.exe");
                if (!File.Exists(mysqld)) return (false, "未找到 bin\\mysqld.exe，无法启动。");
                var psi = new ProcessStartInfo(mysqld)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = bin,
                    Arguments = $"--console --datadir=\"{data}\" --basedir=\"{db.Path}\"",
                };
                if (Process.Start(psi) == null) return (false, "mysqld 启动失败。");
            }
            else
            {
                var pgCtl = Path.Combine(bin, "pg_ctl.exe");
                if (!File.Exists(pgCtl)) return (false, "未找到 bin\\pg_ctl.exe，无法启动。");
                var psi = new ProcessStartInfo(pgCtl)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = bin,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                psi.ArgumentList.Add("-D"); psi.ArgumentList.Add(data);
                psi.ArgumentList.Add("-l"); psi.ArgumentList.Add(Path.Combine(db.Path, "server.log"));
                psi.ArgumentList.Add("start");
                using var p = Process.Start(psi) ?? throw new Exception("pg_ctl 启动失败。");
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(20000)) return (false, "pg_ctl 启动超时。");
                if (p.ExitCode != 0)
                {
                    var log = (errTask.Result + outTask.Result).Trim();
                    return (false, "pg_ctl 启动失败：" + Trim(log, 160));
                }
            }
        }
        catch (Exception ex) { return (false, "启动失败：" + ex.Message); }

        // 等待服务进程真正出现（最多约 5 秒）
        for (var i = 0; i < 15; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(350, ct);
            if (IsRunning(db)) return (true, "服务已启动。");
        }
        return (false, "启动命令已执行，但未检测到服务进程，请检查安装目录下的日志。");
    }

    /// <summary>停止指定数据库的服务。返回 (是否完全停止, 说明)。</summary>
    public static async Task<(bool Stopped, string Message)> StopAsync(DatabaseInfo db, CancellationToken ct)
    {
        var notes = new List<string>();
        var running = FindProcesses(db).ToList();
        if (running.Count == 0)
        {
            DisposeAll(running);
            return (true, "数据库服务当前未运行，可直接卸载。");
        }
        DisposeAll(running);

        // 1) 优雅停止（保留数据一致性）
        var graceful = db.Kind == DatabaseKind.MySQL
            ? await StopMySqlGracefulAsync(db, ct)
            : await StopPgGracefulAsync(db, ct);
        if (!string.IsNullOrWhiteSpace(graceful)) notes.Add(graceful);

        // 2) 等待进程自行退出（最多约 6 秒）
        for (var i = 0; i < 15; i++)
        {
            ct.ThrowIfCancellationRequested();
            var still = FindProcesses(db).ToList();
            if (still.Count == 0) return (true, string.Join("；", notes));
            DisposeAll(still);
            await Task.Delay(400, ct);
        }

        // 3) 兜底：终止属于该安装目录的进程
        foreach (var p in FindProcesses(db))
        {
            try
            {
                if (!p.HasExited) p.Kill(entireProcessTree: true);
                notes.Add($"已强制结束进程 {p.ProcessName}（PID {p.Id}）");
            }
            catch (Exception ex) { notes.Add($"结束进程失败：{ex.Message}"); }
            finally { try { p.Dispose(); } catch { } }
        }
        await Task.Delay(600, ct);

        var left = FindProcesses(db).ToList();
        var remain = left.Count;
        DisposeAll(left);
        var ok = remain == 0;
        if (!ok) notes.Add($"仍有 {remain} 个相关进程运行，目录可能被占用。");
        return (ok, string.Join("；", notes));
    }

    /// <summary>查找运行路径位于该数据库安装目录内的服务进程。</summary>
    private static List<Process> FindProcesses(DatabaseInfo db)
    {
        var result = new List<Process>();
        var names = db.Kind == DatabaseKind.MySQL
            ? new[] { "mysqld" }
            : new[] { "postgres", "pg_ctl" };
        string root;
        try { root = Path.GetFullPath(db.Path).TrimEnd('\\', '/') + Path.DirectorySeparatorChar; }
        catch { return result; }

        foreach (var name in names)
        {
            Process[] processes;
            try { processes = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (var p in processes)
            {
                // 用跨位数 API 读取映像路径，避免 MainModule.FileName 的权限/位数限制
                var exe = ProcessPathHelper.GetPath(p);
                if (!string.IsNullOrEmpty(exe) && exe.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    result.Add(p);
                else
                    try { p.Dispose(); } catch { }
            }
        }
        return result;
    }

    private static async Task<string> StopMySqlGracefulAsync(DatabaseInfo db, CancellationToken ct)
    {
        var bin = Path.Combine(db.Path, "bin");
        var mysqladmin = Path.Combine(bin, "mysqladmin.exe");
        if (!File.Exists(mysqladmin)) return "未找到 mysqladmin.exe，跳过优雅停止。";

        var cred = DatabaseInitializer.LoadCredentials(db.Path);
        var psi = new ProcessStartInfo(mysqladmin)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = bin,
        };
        psi.ArgumentList.Add("-h"); psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("-P"); psi.ArgumentList.Add(string.IsNullOrWhiteSpace(cred?.Port) ? "3306" : cred.Port);
        psi.ArgumentList.Add("-u"); psi.ArgumentList.Add(string.IsNullOrWhiteSpace(cred?.Username) ? "root" : cred.Username);
        if (!string.IsNullOrEmpty(cred?.Password)) psi.ArgumentList.Add("-p" + cred.Password);
        psi.ArgumentList.Add("--connect-timeout=3");
        psi.ArgumentList.Add("shutdown");

        try
        {
            using var p = Process.Start(psi);
            if (p == null) return "mysqladmin 启动失败，跳过优雅停止。";
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync(ct);
            var log = (await errTask) + (await outTask);
            return p.ExitCode == 0
                ? "已通过 mysqladmin 优雅停止服务"
                : "mysqladmin 停止失败（" + Trim(log, 120) + "），将尝试结束进程";
        }
        catch (Exception ex) { return "mysqladmin 停止失败（" + ex.Message + "），将尝试结束进程"; }
    }

    private static async Task<string> StopPgGracefulAsync(DatabaseInfo db, CancellationToken ct)
    {
        var bin = Path.Combine(db.Path, "bin");
        var pgCtl = Path.Combine(bin, "pg_ctl.exe");
        var data = Path.Combine(db.Path, "data");
        if (!File.Exists(pgCtl) || !Directory.Exists(data))
            return "未找到 pg_ctl.exe 或 data 目录，跳过优雅停止。";

        var psi = new ProcessStartInfo(pgCtl)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = bin,
        };
        psi.ArgumentList.Add("-D"); psi.ArgumentList.Add(data);
        psi.ArgumentList.Add("stop");
        psi.ArgumentList.Add("-m"); psi.ArgumentList.Add("fast");
        psi.ArgumentList.Add("-w");
        psi.ArgumentList.Add("-t"); psi.ArgumentList.Add("8");

        try
        {
            using var p = Process.Start(psi);
            if (p == null) return "pg_ctl 启动失败，跳过优雅停止。";
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync(ct);
            var log = (await errTask) + (await outTask);
            return p.ExitCode == 0
                ? "已通过 pg_ctl 优雅停止服务"
                : "pg_ctl 停止失败（" + Trim(log, 120) + "），将尝试结束进程";
        }
        catch (Exception ex) { return "pg_ctl 停止失败（" + ex.Message + "），将尝试结束进程"; }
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
