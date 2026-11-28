using System.Diagnostics;
using System.IO;

namespace JdkManager;

public static class JdkScanner
{
    private static readonly string CustomPathFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "JdkManager", "custom_paths.txt");

    private static IEnumerable<string> RootPaths()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var roots = new List<string>
        {
            Environment.GetEnvironmentVariable("JAVA_HOME", EnvironmentVariableTarget.User) ?? "",
            Environment.GetEnvironmentVariable("JAVA_HOME") ?? "",
            @"C:\Program Files\Java",
            @"C:\Program Files\Eclipse Adoptium",
            @"C:\Program Files\Microsoft",
            @"C:\Program Files\Zulu",
            @"C:\Program Files\Amazon Corretto",
            @"C:\Program Files\GraalVM",
            Path.Combine(home, ".jdks"),
            Path.Combine(local, "Programs", "Eclipse Adoptium"),
            Path.Combine(local, "Programs", "Microsoft"),
        };
        roots.AddRange(LoadCustomPaths());
        return roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static List<string> LoadCustomPaths()
    {
        try
        {
            if (!File.Exists(CustomPathFile)) return new List<string>();
            return File.ReadAllLines(CustomPathFile)
                       .Select(l => l.Trim())
                       .Where(l => l.Length > 0 && Directory.Exists(l))
                       .ToList();
        }
        catch { return new List<string>(); }
    }

    public static void AddCustomPath(string path)
    {
        var dir = Path.GetDirectoryName(CustomPathFile)!;
        Directory.CreateDirectory(dir);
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

    public static List<JdkInfo> Scan()
    {
        var result = new List<JdkInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in RootPaths())
        {
            if (!Directory.Exists(root)) continue;
            var candidates = new List<string> { root };
            try { candidates.AddRange(Directory.GetDirectories(root)); }
            catch { /* ignore access denied */ }

            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.GetFullPath(candidate).TrimEnd('\\', '/');
                    if (!seen.Add(full)) continue;
                    var javaExe = Path.Combine(full, "bin", "java.exe");
                    if (!File.Exists(javaExe)) continue;
                    var release = Path.Combine(full, "release");
                    if (!File.Exists(Path.Combine(full, "bin", "javac.exe")))
                        continue; // JRE, not JDK
                    var info = BuildInfo(full, javaExe, release);
                    if (info != null) result.Add(info);
                }
                catch { /* skip unreadable folder */ }
            }
        }

        var active = (Environment.GetEnvironmentVariable("JAVA_HOME", EnvironmentVariableTarget.User)
                      ?? Environment.GetEnvironmentVariable("JAVA_HOME") ?? "").TrimEnd('\\', '/');
        foreach (var jdk in result)
            jdk.IsActive = string.Equals(jdk.Path, active, StringComparison.OrdinalIgnoreCase);

        return result.OrderByDescending(j => j.IsActive).ThenBy(j => j.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static JdkInfo? BuildInfo(string dir, string javaExe, string releaseFile)
    {
        string version = "", vendor = "";
        if (File.Exists(releaseFile))
        {
            foreach (var line in File.ReadAllLines(releaseFile))
            {
                if (line.StartsWith("JAVA_VERSION=", StringComparison.OrdinalIgnoreCase))
                    version = CleanValue(line);
                else if (line.StartsWith("IMPLEMENTOR=", StringComparison.OrdinalIgnoreCase))
                    vendor = CleanValue(line);
            }
        }
        if (string.IsNullOrWhiteSpace(version)) version = QueryVersion(javaExe);
        if (string.IsNullOrWhiteSpace(version)) version = "未知版本";
        if (string.IsNullOrWhiteSpace(vendor)) vendor = GuessVendor(dir);
        vendor = NormalizeVendor(vendor);

        var name = version.StartsWith("jdk", StringComparison.OrdinalIgnoreCase)
            ? version
            : "JDK " + version;
        return new JdkInfo { Name = name, Version = version, Vendor = vendor, Path = dir };
    }

    private static string CleanValue(string line)
    {
        var idx = line.IndexOf('=');
        if (idx < 0) return "";
        return line.Substring(idx + 1).Trim().Trim('"');
    }

    private static string QueryVersion(string javaExe)
    {
        try
        {
            var psi = new ProcessStartInfo(javaExe, "-version")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            var output = p.StandardError.ReadToEnd() + p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } }
            var m = System.Text.RegularExpressions.Regex.Match(output, "version\\s+\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : "";
        }
        catch { return ""; }
    }

    private static string NormalizeVendor(string vendor)
    {
        var s = vendor.ToLowerInvariant();
        if (s.Contains("azul")) return "Azul Zulu";
        if (s.Contains("temurin") || s.Contains("adoptium") || s.Contains("eclipse")) return "Eclipse Temurin";
        if (s.Contains("corretto")) return "Amazon Corretto";
        if (s.Contains("microsoft")) return "Microsoft OpenJDK";
        if (s.Contains("graalvm")) return "GraalVM";
        if (s.Contains("oracle")) return "Oracle JDK";
        if (s.Contains("jetbrains")) return "JetBrains Runtime";
        if (s.Contains("openjdk")) return "OpenJDK";
        return vendor;
    }

    private static string GuessVendor(string dir)
    {
        var s = dir.ToLowerInvariant();
        if (s.Contains("azul") || s.Contains("zulu")) return "Azul Zulu";
        if (s.Contains("temurin") || s.Contains("adoptium")) return "Eclipse Temurin";
        if (s.Contains("corretto")) return "Amazon Corretto";
        if (s.Contains("microsoft")) return "Microsoft OpenJDK";
        if (s.Contains("graalvm")) return "GraalVM";
        if (s.Contains("oracle") || s.Contains("jdk1.")) return "Oracle JDK";
        if (s.Contains("jetbrains")) return "JetBrains Runtime";
        return "OpenJDK";
    }
}
