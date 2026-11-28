using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace JdkManager;

/// <summary>安全卸载：移入回收站（可恢复），并清理环境变量与工具记录。</summary>
public static class Uninstaller
{
    /// <summary>
    /// 前置校验。返回 null 表示可以卸载，否则返回给用户看的阻止原因。
    /// allowStopService=true 时允许卸载正在使用的数据库（调用方负责先停止服务）。
    /// </summary>
    public static string? Validate(string path, bool isActive, string label, bool allowStopService = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return "路径为空，无法卸载。";

        string full;
        try { full = Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch { return "路径格式无效，无法卸载。"; }

        if (!Directory.Exists(full)) return "目录已经不存在，无需卸载。";
        if (isActive && !allowStopService)
            return $"{label} 当前正在使用中，请先切换到其他版本再卸载它。";

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var protectedDirs = new[]
        {
            @"C:\", @"C:\Users", @"C:\Program Files", @"C:\Program Files (x86)",
            @"C:\Program Files\Java", @"C:\Program Files\Eclipse Adoptium",
            @"C:\Program Files\Zulu", @"C:\Program Files\nodejs",
            @"C:\Program Files (x86)\nodejs",
            @"C:\Program Files\MySQL", @"C:\Program Files\PostgreSQL",
            @"C:\Program Files (x86)\MySQL", @"C:\Program Files (x86)\PostgreSQL",
            Path.Combine(home, ".jdks"),
            Path.Combine(home, ".databases"),
            Path.Combine(home, ".tools"),
            Path.Combine(home, ".nodes"),
            Path.Combine(home, ".nvm"),
            Path.Combine(home, ".volta"),
        };
        if (protectedDirs.Any(p => string.Equals(full, p.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)))
            return "出于安全考虑，不允许卸载运行时根目录。";

        if (full.Count(c => c == '\\') < 2)
            return "路径层级过浅，出于安全考虑不允许卸载。";

        return null;
    }

    public static void UninstallJdk(string jdkPath)
    {
        var full = Path.GetFullPath(jdkPath).TrimEnd('\\', '/');
        JdkScanner.RemoveCustomPath(full);
        EnvConfig.RemovePathEntries(new[]
        {
            Path.Combine(full, "bin"),
            full,
        });
        SendToRecycleBin(full);
    }

    public static void UninstallNode(string nodePath)
    {
        var full = Path.GetFullPath(nodePath).TrimEnd('\\', '/');
        NodeScanner.RemoveCustomPath(full);
        EnvConfig.RemovePathEntries(new[] { full });
        SendToRecycleBin(full);
    }

    public static void UninstallDatabase(DatabaseInfo db)
    {
        var full = Path.GetFullPath(db.Path).TrimEnd('\\', '/');
        DatabaseScanner.RemoveCustomPath(db.Kind, full);
        EnvConfig.RemovePathEntries(new[] { Path.Combine(full, "bin"), full });

        if (db.Kind == DatabaseKind.MySQL)
        {
            var home = EnvConfig.GetMySqlHomeRaw();
            if (!string.IsNullOrWhiteSpace(home) &&
                string.Equals(home.TrimEnd('\\', '/'), full, StringComparison.OrdinalIgnoreCase))
                EnvConfig.RemoveUserValue("MYSQL_HOME");
        }
        else
        {
            var home = EnvConfig.GetPgHomeRaw();
            if (!string.IsNullOrWhiteSpace(home) &&
                string.Equals(home.TrimEnd('\\', '/'), full, StringComparison.OrdinalIgnoreCase))
                EnvConfig.RemoveUserValue("PG_HOME");
        }

        SendToRecycleBin(full);
    }

    public static void UninstallTool(ToolInfo tool)
    {
        var full = Path.GetFullPath(tool.Path).TrimEnd('\\', '/');
        ToolScanner.RemoveCustomPath(full);
        var asset = ToolCatalog.GetAsset(tool.Kind, tool.Version);
        var bin = string.IsNullOrEmpty(asset.BinRelative)
            ? full
            : Path.Combine(full, asset.BinRelative);
        EnvConfig.RemovePathEntries(new[] { bin, full });
        EnvConfig.RemoveToolHome(asset.HomeVar);
        SendToRecycleBin(full);
    }

    private static void SendToRecycleBin(string fullPath)
    {
        FileSystem.DeleteDirectory(fullPath, UIOption.OnlyErrorDialogs,
            RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }
}
