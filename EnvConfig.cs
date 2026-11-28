using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JdkManager;

public static class EnvConfig
{
    private const string EnvKey = "Environment";

    public static string GetJavaHome()
    {
        return ReadUserValue("JAVA_HOME")
               ?? Environment.GetEnvironmentVariable("JAVA_HOME")
               ?? "(未设置)";
    }

    public static string? GetJavaHomeRaw() => ReadUserValue("JAVA_HOME");

    public static string GetNodeHome()
    {
        return ReadUserValue("NODE_HOME") ?? "(未设置)";
    }

    public static string? GetNodeHomeRaw() => ReadUserValue("NODE_HOME");

    public static bool IsPathConfigured() => GetJavaPathEntries().Count > 0;

    public static bool IsNodePathConfigured()
    {
        var home = GetNodeHomeRaw();
        if (string.IsNullOrWhiteSpace(home)) return false;
        var target = home.TrimEnd('\\', '/');
        return ReadUserPathEntries().Any(p =>
            string.Equals(p.TrimEnd('\\', '/'), target, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith("%NODE_HOME%", StringComparison.OrdinalIgnoreCase));
    }

    public static void Apply(string jdkPath, IEnumerable<string> knownJdkPaths)
    {
        jdkPath = jdkPath.TrimEnd('\\', '/');
        var jdkBin = Path.Combine(jdkPath, "bin");

        WriteUserValue("JAVA_HOME", jdkPath, RegistryValueKind.String);
        Environment.SetEnvironmentVariable("JAVA_HOME", jdkPath, EnvironmentVariableTarget.Process);

        var bins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in knownJdkPaths)
            bins.Add(Path.Combine(p.TrimEnd('\\', '/'), "bin"));

        var entries = ReadUserPathEntries()
                      .Where(e => !bins.Contains(e.TrimEnd('\\', '/')) && !IsJavaBin(e))
                      .ToList();
        // 使用绝对路径，避免 REG_SZ 类型下 %JAVA_HOME% 无法展开的问题
        entries.Insert(0, jdkBin);
        WriteUserValue("Path", string.Join(";", entries), RegistryValueKind.ExpandString);

        var procPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Process) ?? "";
        var procEntries = procPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                  .Where(e => !bins.Contains(e.Trim()) && !IsJavaBin(e.Trim()))
                                  .ToList();
        procEntries.Insert(0, jdkBin);
        Environment.SetEnvironmentVariable("Path", string.Join(";", procEntries), EnvironmentVariableTarget.Process);

        BroadcastEnvironmentChange();
    }

    public static void ApplyNode(string nodePath, IEnumerable<string> knownNodePaths)
    {
        nodePath = nodePath.TrimEnd('\\', '/');

        WriteUserValue("NODE_HOME", nodePath, RegistryValueKind.String);
        Environment.SetEnvironmentVariable("NODE_HOME", nodePath, EnvironmentVariableTarget.Process);

        var bins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { nodePath };
        foreach (var p in knownNodePaths)
            bins.Add(p.TrimEnd('\\', '/'));

        var entries = ReadUserPathEntries()
                      .Where(e => !bins.Contains(e.TrimEnd('\\', '/')) && !IsNodeBin(e))
                      .ToList();
        entries.Insert(0, nodePath);
        WriteUserValue("Path", string.Join(";", entries), RegistryValueKind.ExpandString);

        var procPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Process) ?? "";
        var procEntries = procPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                  .Where(e => !bins.Contains(e.Trim()) && !IsNodeBin(e.Trim()))
                                  .ToList();
        procEntries.Insert(0, nodePath);
        Environment.SetEnvironmentVariable("Path", string.Join(";", procEntries), EnvironmentVariableTarget.Process);

        BroadcastEnvironmentChange();
    }

    // ---------- 数据库（MySQL / PostgreSQL）----------

    public static string? GetMySqlHomeRaw() => ReadUserValue("MYSQL_HOME");

    public static string? GetPgHomeRaw() => ReadUserValue("PG_HOME");

    public static void ApplyDatabase(DatabaseKind kind, string path, IEnumerable<string> knownPaths)
    {
        path = path.TrimEnd('\\', '/');
        var bin = Path.Combine(path, "bin");
        var homeName = kind == DatabaseKind.MySQL ? "MYSQL_HOME" : "PG_HOME";
        Func<string, bool> matcher = kind == DatabaseKind.MySQL ? IsMySqlBin : IsPgBin;

        WriteUserValue(homeName, path, RegistryValueKind.String);
        Environment.SetEnvironmentVariable(homeName, path, EnvironmentVariableTarget.Process);

        var known = new HashSet<string>(
            knownPaths.Select(p => Path.Combine(p.TrimEnd('\\', '/'), "bin")),
            StringComparer.OrdinalIgnoreCase);

        var entries = ReadUserPathEntries()
                      .Where(e => !known.Contains(e.TrimEnd('\\', '/')) && !matcher(e))
                      .ToList();
        entries.Insert(0, bin);
        WriteUserValue("Path", string.Join(";", entries), RegistryValueKind.ExpandString);

        var procPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Process) ?? "";
        var procEntries = procPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                  .Where(e => !known.Contains(e.Trim().TrimEnd('\\', '/')) && !matcher(e.Trim()))
                                  .ToList();
        procEntries.Insert(0, bin);
        Environment.SetEnvironmentVariable("Path", string.Join(";", procEntries), EnvironmentVariableTarget.Process);
        BroadcastEnvironmentChange();
    }

    public static List<string> GetMySqlPathEntries() => ReadUserPathEntries().Where(IsMySqlBin).ToList();

    public static List<string> GetPgPathEntries() => ReadUserPathEntries().Where(IsPgBin).ToList();

    private static bool IsMySqlBin(string entry)
    {
        var e = entry.Trim().TrimEnd('\\', '/');
        if (e.Length == 0) return false;
        if (e.StartsWith("%MYSQL_HOME%", StringComparison.OrdinalIgnoreCase)) return true;
        var home = GetMySqlHomeRaw();
        if (!string.IsNullOrWhiteSpace(home) &&
            string.Equals(e, Path.Combine(home.TrimEnd('\\', '/'), "bin"), StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            if (File.Exists(Path.Combine(e, "mysql.exe")) || File.Exists(Path.Combine(e, "mysqld.exe"))) return true;
            var lower = e.ToLowerInvariant();
            return lower.Contains("mysql") && lower.EndsWith("\\bin");
        }
        catch { return false; }
    }

    private static bool IsPgBin(string entry)
    {
        var e = entry.Trim().TrimEnd('\\', '/');
        if (e.Length == 0) return false;
        if (e.StartsWith("%PG_HOME%", StringComparison.OrdinalIgnoreCase)) return true;
        var home = GetPgHomeRaw();
        if (!string.IsNullOrWhiteSpace(home) &&
            string.Equals(e, Path.Combine(home.TrimEnd('\\', '/'), "bin"), StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            if (File.Exists(Path.Combine(e, "psql.exe")) || File.Exists(Path.Combine(e, "postgres.exe"))) return true;
            var lower = e.ToLowerInvariant();
            return (lower.Contains("postgres") || lower.Contains("pgsql")) && lower.EndsWith("\\bin");
        }
        catch { return false; }
    }

    // ---------- 常用工具（Maven / Redis / Nginx / DBeaver）----------

    public static string? GetToolHomeRaw(string? homeVar)
        => string.IsNullOrWhiteSpace(homeVar) ? null : ReadUserValue(homeVar);

    /// <summary>切换工具：设置其 HOME（如有）并把 bin 目录置顶到用户 PATH。</summary>
    public static void ApplyTool(ToolAsset asset, string path, IEnumerable<string> knownPaths)
    {
        path = path.TrimEnd('\\', '/');
        var bin = Path.Combine(path, asset.BinRelative.TrimEnd('\\', '/'));
        var binEntry = string.IsNullOrEmpty(asset.BinRelative) ? path : bin;

        if (!string.IsNullOrWhiteSpace(asset.HomeVar))
        {
            WriteUserValue(asset.HomeVar, path, RegistryValueKind.String);
            Environment.SetEnvironmentVariable(asset.HomeVar, path, EnvironmentVariableTarget.Process);
        }

        var known = new HashSet<string>(
            knownPaths.Select(p => Path.Combine(p.TrimEnd('\\', '/'), asset.BinRelative)),
            StringComparer.OrdinalIgnoreCase);
        var entries = ReadUserPathEntries()
                      .Where(e => !known.Contains(e.TrimEnd('\\', '/')) &&
                                  !string.Equals(e.TrimEnd('\\', '/'), binEntry, StringComparison.OrdinalIgnoreCase))
                      .ToList();
        entries.Insert(0, binEntry);
        WriteUserValue("Path", string.Join(";", entries), RegistryValueKind.ExpandString);

        var procPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Process) ?? "";
        var procEntries = procPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(e => !known.Contains(e.Trim().TrimEnd('\\', '/')) &&
                        !string.Equals(e.Trim().TrimEnd('\\', '/'), binEntry, StringComparison.OrdinalIgnoreCase))
            .ToList();
        procEntries.Insert(0, binEntry);
        Environment.SetEnvironmentVariable("Path", string.Join(";", procEntries), EnvironmentVariableTarget.Process);
        BroadcastEnvironmentChange();
    }

    public static void RemoveToolHome(string? homeVar)
    {
        if (!string.IsNullOrWhiteSpace(homeVar)) RemoveUserValue(homeVar);
    }

    // ---------- 诊断 / 卸载 / 修复 支持 ----------

    public static List<string> ReadUserPathEntries()
    {
        var path = ReadUserValue("Path") ?? "";
        return path.Split(';', StringSplitOptions.RemoveEmptyEntries)
                   .Select(e => e.Trim())
                   .Where(e => e.Length > 0)
                   .ToList();
    }

    public static List<string> GetJavaPathEntries() => ReadUserPathEntries().Where(IsJavaBin).ToList();

    public static List<string> GetNodePathEntries() => ReadUserPathEntries().Where(IsNodeBin).ToList();

    public static string GetPathValueKind()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(EnvKey);
            return key?.GetValueKind("Path").ToString() ?? "Unknown";
        }
        catch { return "Unknown"; }
    }

    /// <summary>从用户 PATH 与当前进程 PATH 中移除指定条目，并以 REG_EXPAND_SZ 写回。</summary>
    public static void RemovePathEntries(IEnumerable<string> entries)
    {
        var remove = new HashSet<string>(
            entries.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => Normalize(e)),
            StringComparer.OrdinalIgnoreCase);
        if (remove.Count == 0) return;

        WriteUserValue("Path",
            string.Join(";", ReadUserPathEntries().Where(e => !remove.Contains(Normalize(e)))),
            RegistryValueKind.ExpandString);

        var procPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Process) ?? "";
        var procEntries = procPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                                  .Where(e => !remove.Contains(Normalize(e.Trim())))
                                  .ToList();
        Environment.SetEnvironmentVariable("Path", string.Join(";", procEntries), EnvironmentVariableTarget.Process);
        BroadcastEnvironmentChange();
    }

    /// <summary>即使没有可配置的版本，也把 PATH 的注册表类型修正为 REG_EXPAND_SZ。</summary>
    public static void EnsureExpandStringPath()
    {
        WriteUserValue("Path", string.Join(";", ReadUserPathEntries()), RegistryValueKind.ExpandString);
        BroadcastEnvironmentChange();
    }

    private static string Normalize(string entry) => entry.Trim().TrimEnd('\\', '/');

    private static bool IsJavaBin(string entry)
    {
        var e = entry.Trim().TrimEnd('\\', '/');
        if (e.Length == 0) return false;
        if (e.StartsWith("%JAVA_HOME%", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            // 目录里真的有 java.exe 就一定算（兼容 Zulu / Corretto / 自定义目录）
            if (File.Exists(Path.Combine(e, "java.exe"))) return true;
            return string.Equals(Path.GetFileName(e), "bin", StringComparison.OrdinalIgnoreCase)
                   && e.IndexOf("java", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch { return false; }
    }

    private static bool IsNodeBin(string entry)
    {
        var e = entry.Trim().TrimEnd('\\', '/');
        if (e.Length == 0) return false;
        if (e.StartsWith("%NODE_HOME%", StringComparison.OrdinalIgnoreCase)) return true;
        var home = GetNodeHomeRaw();
        if (!string.IsNullOrWhiteSpace(home)
            && string.Equals(e, home.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            if (File.Exists(Path.Combine(e, "node.exe"))) return true;
            var lower = e.ToLowerInvariant();
            return lower.Contains("\\.nodes\\") || lower.EndsWith("\\nodejs")
                   || lower.Contains("\\nvm\\") || lower.Contains("\\volta\\");
        }
        catch { return false; }
    }

    private static string? ReadUserValue(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(EnvKey);
            return key?.GetValue(name) as string;
        }
        catch { return null; }
    }

    private static void WriteUserValue(string name, string value, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.CreateSubKey(EnvKey);
        key.SetValue(name, value, kind);
    }

    public static void RemoveUserValue(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(EnvKey, true);
            key?.DeleteValue(name, false);
            Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.Process);
        }
        catch { /* ignore */ }
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam,
        string lParam, uint flags, uint timeout, out UIntPtr result);

    private static void BroadcastEnvironmentChange()
    {
        try
        {
            UIntPtr result;
            SendMessageTimeout(new IntPtr(0xffff), 0x001A, UIntPtr.Zero,
                "Environment", 0x0002, 3000, out result);
        }
        catch { /* non-critical */ }
    }
}
