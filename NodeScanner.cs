using System.Diagnostics;
using System.IO;

namespace JdkManager;

public static class NodeScanner
{
    private static readonly string CustomPathFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RuntimeManager", "custom_node_paths.txt");

    private static IEnumerable<string> RootPaths()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var roots = new List<string>
        {
            Environment.GetEnvironmentVariable("NODE_HOME", EnvironmentVariableTarget.User) ?? "",
            @"C:\Program Files\nodejs",
            @"C:\Program Files (x86)\nodejs",
            Path.Combine(home, ".nvm"),
            Path.Combine(local, "Programs", "nodejs"),
            Path.Combine(roaming, "nvm"),
            Path.Combine(home, ".volta", "tools", "node"),
            @"C:\nvm4w\nodejs",
        };
        roots.AddRange(LoadCustomPaths());
        return roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static List<string> LoadCustomPaths()
    {
        try
        {
            if (!File.Exists(CustomPathFile)) return new List<string>();
            return File.ReadAllLines(CustomPathFile).Select(l => l.Trim())
                       .Where(l => l.Length > 0 && Directory.Exists(l)).ToList();
        }
        catch { return new List<string>(); }
    }

    public static void AddCustomPath(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CustomPathFile)!);
        var paths = LoadCustomPaths();
        if (!paths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
        {
            paths.Add(path);
            File.WriteAllLines(CustomPathFile, paths);
        }
    }

    public static void RemoveCustomPath(string path)
    {
        try
        {
            if (!File.Exists(CustomPathFile)) return;
            var target = path.TrimEnd('\\', '/');
            var kept = File.ReadAllLines(CustomPathFile)
                           .Select(l => l.Trim())
                           .Where(l => l.Length > 0 &&
                                       !string.Equals(l.TrimEnd('\\', '/'), target, StringComparison.OrdinalIgnoreCase))
                           .ToList();
            File.WriteAllLines(CustomPathFile, kept);
        }
        catch { /* ignore */ }
    }

    public static List<NodeInfo> Scan()
    {
        var result = new List<NodeInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in RootPaths())
        {
            if (!Directory.Exists(root)) continue;
            var candidates = new List<string> { root };
            try { candidates.AddRange(Directory.GetDirectories(root)); }
            catch { /* ignore */ }

            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.GetFullPath(candidate).TrimEnd('\\', '/');
                    if (!seen.Add(full)) continue;
                    var nodeExe = Path.Combine(full, "node.exe");
                    if (!File.Exists(nodeExe)) continue;

                    var version = QueryVersion(nodeExe);
                    if (string.IsNullOrWhiteSpace(version)) continue;
                    result.Add(new NodeInfo
                    {
                        Name = "Node.js " + version,
                        Version = version,
                        Vendor = GuessVendor(full),
                        Path = full,
                    });
                }
                catch { /* skip */ }
            }
        }

        var active = (Environment.GetEnvironmentVariable("NODE_HOME", EnvironmentVariableTarget.User)
                      ?? "").TrimEnd('\\', '/');
        foreach (var n in result)
            n.IsActive = string.Equals(n.Path, active, StringComparison.OrdinalIgnoreCase);

        return result.OrderByDescending(n => n.IsActive).ThenByDescending(n => n.Version, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string QueryVersion(string nodeExe)
    {
        try
        {
            var psi = new ProcessStartInfo(nodeExe, "-v")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            var output = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Trim();
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } }
            return output.StartsWith("v") ? output.Substring(1) : output;
        }
        catch { return ""; }
    }

    private static string GuessVendor(string dir)
    {
        var s = dir.ToLowerInvariant();
        if (s.Contains("nvm")) return "nvm Windows";
        if (s.Contains("volta")) return "Volta";
        if (s.Contains("deveco") || s.Contains("huawei")) return "Huawei DevEco";
        if (s.Contains("workbuddy")) return "WorkBuddy 内置";
        return "Node.js 官方";
    }
}
