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

        var roots = new List<string> { baseDir, EnvConfig.GetToolHomeRaw(ToolCatalog.GetAsset(kind, "0").HomeVar) ?? "" };
        roots.AddRange(LoadCustomPaths(kind));

        foreach (var r in roots)
        {
            if (string.IsNullOrWhiteSpace(r) || !Directory.Exists(r)) continue;
            var candidates = new List<string> { r };
            try { candidates.AddRange(Directory.GetDirectories(r)); } catch { }

            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.GetFullPath(candidate).TrimEnd('\\', '/');
                    if (!seen.Add(full)) continue;
                    var probe = ToolCatalog.GetAsset(kind, "0").ExeProbe;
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
                    });
                }
                catch { }
            }
        }

        var home = EnvConfig.GetToolHomeRaw(ToolCatalog.GetAsset(kind, "0").HomeVar);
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
