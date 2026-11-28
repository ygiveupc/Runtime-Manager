using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace JdkManager;

public static class ToolScanner
{
    private static readonly string CustomFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RuntimeManager", "custom_tool_paths.txt");

    public static List<ToolInfo> Scan(ToolKind kind)
    {
        var result = new List<ToolInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".tools");
        var baseDir = Path.Combine(root, ToolCatalog.RootFolder(kind));

        var home = EnvConfig.GetToolHomeRaw(ToolCatalog.GetAsset(kind, "0").HomeVar) ?? "";
        var custom = LoadCustomPaths(kind);
        var probe = ToolCatalog.GetAsset(kind, "0").ExeProbe;
        var binRelative = ToolCatalog.GetAsset(kind, "0").BinRelative;

        // 1) 汇总根目录：需要枚举一级子目录，每个子目录才是一个版本
        AddCandidates(baseDir, enumerateChildren: true);

        // 2) HOME / 自定义目录：本身就是一个精确安装路径，绝不能再往下枚举，
        //    否则会把 bin 子目录误识别成另一个版本（例如 Maven 的 apache-maven-x.y.z\bin）。
        if (!string.IsNullOrWhiteSpace(home)) AddCandidates(home, enumerateChildren: false);
        foreach (var c in custom) AddCandidates(c, enumerateChildren: false);

        void AddCandidates(string root, bool enumerateChildren)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;
            var candidates = new List<string> { root };
            if (enumerateChildren)
            {
                try { candidates.AddRange(Directory.GetDirectories(root)); } catch { }
            }

            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.GetFullPath(candidate).TrimEnd('\\', '/');
                    // 过滤 bin 目录（含自定义 BinRelative 的最后一段），避免重复条目
                    var leaf = Path.GetFileName(full);
                    if (!string.IsNullOrEmpty(binRelative) &&
                        string.Equals(leaf, Path.GetFileName(binRelative.TrimEnd('\\', '/')),
                            StringComparison.OrdinalIgnoreCase)) continue;
                    // 过滤隐藏目录与工具自身的文件目录
                    if (leaf.StartsWith(".", StringComparison.Ordinal)) continue;

                    if (!seen.Add(full)) continue;
                    var ok = string.IsNullOrEmpty(probe)
                        ? Directory.Exists(full)
                        : File.Exists(Path.Combine(full, probe)) ||
                          File.Exists(Path.Combine(full, "bin", probe));
                    if (!ok) continue;

                    var version = QueryVersion(full, kind) ?? GuessVersionFromName(Path.GetFileName(full), kind);
                    result.Add(new ToolInfo
                    {
                        Kind = kind,
                        Name = ToolCatalog.DisplayName(kind) + " " + version,
                        Version = version,
                        Vendor = kind switch
                        {
                            ToolKind.Maven => "Apache",
                            ToolKind.Redis => "redis-windows",
                            ToolKind.Nginx => "nginx.org",
                            ToolKind.DBeaver => "DBeaver Community",
                            _ => "",
                        },
                        Path = full,
                        CanStartService = kind == ToolKind.Redis || kind == ToolKind.Nginx,
                        CanConfigMaven = kind == ToolKind.Maven,
                    });
                }
                catch { }
            }
        }

        foreach (var t in result)
            t.IsActive = !string.IsNullOrWhiteSpace(home) &&
                         string.Equals(t.Path, home.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        return result.OrderByDescending(t => t.IsActive).ThenByDescending(t => t.Version).ToList();
    }

    private static string GuessVersionFromName(string name, ToolKind kind)
    {
        var prefix = kind switch
        {
            ToolKind.Maven => "apache-maven-",
            ToolKind.Redis => "redis-",
            ToolKind.Nginx => "nginx-",
            ToolKind.DBeaver => "dbeaver-",
            _ => "",
        };
        if (!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return name[prefix.Length..];
        return "?";
    }

    private static string? QueryVersion(string path, ToolKind kind)
    {
        try
        {
            var (exe, args) = kind switch
            {
                ToolKind.Maven => (Path.Combine(path, "bin", "mvn.cmd"), "-v"),
                ToolKind.Redis => (Path.Combine(path, "redis-server.exe"), "--version"),
                ToolKind.Nginx => (Path.Combine(path, "nginx.exe"), "-v"),
                ToolKind.DBeaver => (Path.Combine(path, "dbeaver.exe"), "--version"),
                _ => ("", ""),
            };
            if (!File.Exists(exe)) return null;
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return null;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } }
            var patterns = new[]
            {
                @"Apache Maven\s+(\d+\.\d+(?:\.\d+)?)",
                @"Redis server v?=(\d+\.\d+(?:\.\d+)?)",
                @"nginx version: nginx/(\d+\.\d+(?:\.\d+)?)",
                @"version\s+(\d+\.\d+(?:\.\d+)?)",
            };
            var pattern = kind switch
            {
                ToolKind.Maven => patterns[0],
                ToolKind.Redis => patterns[1],
                ToolKind.Nginx => patterns[2],
                ToolKind.DBeaver => patterns[3],
                _ => "",
            };
            var m = System.Text.RegularExpressions.Regex.Match(output, pattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }

    public static List<string> LoadCustomPaths(ToolKind kind)
    {
        try
        {
            if (!File.Exists(CustomFile)) return new List<string>();
            return File.ReadAllLines(CustomFile).Select(l => l.Trim())
                       .Where(l => l.Length > 0 && Directory.Exists(l)).ToList();
        }
        catch { return new List<string>(); }
    }

    public static void AddCustomPath(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CustomFile)!);
            var paths = LoadCustomPaths(ToolKind.Maven);
            if (!paths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
            {
                paths.Add(path);
                File.WriteAllLines(CustomFile, paths);
            }
        }
        catch { }
    }

    public static void RemoveCustomPath(string path)
    {
        try
        {
            if (!File.Exists(CustomFile)) return;
            var target = path.TrimEnd('\\', '/');
            var kept = File.ReadAllLines(CustomFile).Select(l => l.Trim())
                           .Where(l => l.Length > 0 &&
                                       !string.Equals(l.TrimEnd('\\', '/'), target, StringComparison.OrdinalIgnoreCase))
                           .ToList();
            File.WriteAllLines(CustomFile, kept);
        }
        catch { }
    }
}
