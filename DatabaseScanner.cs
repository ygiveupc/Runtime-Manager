using System.Diagnostics;
using System.IO;

namespace JdkManager;

public static class DatabaseScanner
{
    private static readonly string MySqlCustomFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RuntimeManager", "custom_mysql_paths.txt");

    private static readonly string PgCustomFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RuntimeManager", "custom_pg_paths.txt");

    public static List<DatabaseInfo> Scan(DatabaseKind kind)
    {
        var roots = kind == DatabaseKind.MySQL ? MySqlRoots() : PgRoots();
        var result = new List<DatabaseInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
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

                    string exe = kind == DatabaseKind.MySQL
                        ? Path.Combine(full, "bin", "mysql.exe")
                        : Path.Combine(full, "bin", "psql.exe");
                    if (!File.Exists(exe)) continue;

                    var version = QueryVersion(exe, kind);
                    if (string.IsNullOrWhiteSpace(version)) continue;

                    result.Add(new DatabaseInfo
                    {
                        Kind = kind,
                        Name = (kind == DatabaseKind.MySQL ? "MySQL " : "PostgreSQL ") + version,
                        Version = version,
                        Vendor = kind == DatabaseKind.MySQL ? "MySQL Community" : "PostgreSQL",
                        Path = full,
                    });
                }
                catch { /* skip */ }
            }
        }

        var home = (kind == DatabaseKind.MySQL
            ? EnvConfig.GetMySqlHomeRaw()
            : EnvConfig.GetPgHomeRaw())?.TrimEnd('\\', '/') ?? "";
        foreach (var db in result)
            db.IsActive = string.Equals(db.Path, home, StringComparison.OrdinalIgnoreCase);

        return result.OrderByDescending(d => d.IsActive).ThenByDescending(d => d.Version).ToList();
    }

    private static IEnumerable<string> MySqlRoots()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<string>
        {
            EnvConfig.GetMySqlHomeRaw() ?? "",
            @"C:\Program Files\MySQL",
            @"C:\Program Files (x86)\MySQL",
            Path.Combine(local, "Programs", "MySQL"),
        };
        roots.AddRange(LoadCustomPaths(DatabaseKind.MySQL));
        return roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> PgRoots()
    {
        var roots = new List<string>
        {
            EnvConfig.GetPgHomeRaw() ?? "",
            @"C:\Program Files\PostgreSQL",
            @"C:\Program Files (x86)\PostgreSQL",
        };
        roots.AddRange(LoadCustomPaths(DatabaseKind.PostgreSQL));
        return roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static List<string> LoadCustomPaths(DatabaseKind kind)
    {
        var file = kind == DatabaseKind.MySQL ? MySqlCustomFile : PgCustomFile;
        try
        {
            if (!File.Exists(file)) return new List<string>();
            return File.ReadAllLines(file).Select(l => l.Trim())
                       .Where(l => l.Length > 0 && Directory.Exists(l)).ToList();
        }
        catch { return new List<string>(); }
    }

    public static void AddCustomPath(DatabaseKind kind, string path)
    {
        var file = kind == DatabaseKind.MySQL ? MySqlCustomFile : PgCustomFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var paths = LoadCustomPaths(kind);
        if (!paths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
        {
            paths.Add(path);
            File.WriteAllLines(file, paths);
        }
    }

    public static void RemoveCustomPath(DatabaseKind kind, string path)
    {
        var file = kind == DatabaseKind.MySQL ? MySqlCustomFile : PgCustomFile;
        try
        {
            if (!File.Exists(file)) return;
            var target = path.TrimEnd('\\', '/');
            var kept = File.ReadAllLines(file).Select(l => l.Trim())
                           .Where(l => l.Length > 0 &&
                                       !string.Equals(l.TrimEnd('\\', '/'), target, StringComparison.OrdinalIgnoreCase))
                           .ToList();
            File.WriteAllLines(file, kept);
        }
        catch { /* ignore */ }
    }

    private static string QueryVersion(string exe, DatabaseKind kind)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } }
            var pattern = kind == DatabaseKind.MySQL
                ? @"Ver\s+(\d+\.\d+\.\d+)"
                : @"\)?\s*(\d+\.\d+(?:\.\d+)?)\s*$";
            var m = System.Text.RegularExpressions.Regex.Match(output, pattern,
                System.Text.RegularExpressions.RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value : "";
        }
        catch { return ""; }
    }
}
