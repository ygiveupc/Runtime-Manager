using System.IO;

namespace JdkManager;

public class EnvIssue
{
    /// <summary>ok / warn / error</summary>
    public string Level { get; set; } = "ok";
    public string Icon { get; set; } = "✓";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";

    public static EnvIssue Ok(string title, string detail) =>
        new() { Level = "ok", Icon = "✓", Title = title, Detail = detail };

    public static EnvIssue Warn(string title, string detail) =>
        new() { Level = "warn", Icon = "!", Title = title, Detail = detail };

    public static EnvIssue Error(string title, string detail) =>
        new() { Level = "error", Icon = "×", Title = title, Detail = detail };
}

public static class EnvDiagnostics
{
    public static List<EnvIssue> Diagnose(IReadOnlyList<JdkInfo> jdks, IReadOnlyList<NodeInfo> nodes,
        IReadOnlyList<DatabaseInfo>? mySqls = null, IReadOnlyList<DatabaseInfo>? pgs = null)
    {
        var issues = new List<EnvIssue>();
        var kind = EnvConfig.GetPathValueKind();

        // ---- JAVA_HOME ----
        var javaHome = EnvConfig.GetJavaHomeRaw();
        if (string.IsNullOrWhiteSpace(javaHome))
        {
            issues.Add(EnvIssue.Error("JAVA_HOME 未设置", "Java / Maven / Gradle 等工具无法定位 JDK。"));
        }
        else
        {
            var home = javaHome.TrimEnd('\\', '/');
            if (!Directory.Exists(home))
                issues.Add(EnvIssue.Error("JAVA_HOME 指向的目录不存在", home));
            else if (!File.Exists(Path.Combine(home, "bin", "java.exe")))
                issues.Add(EnvIssue.Error("JAVA_HOME 不是有效的 JDK", home + "\\bin\\java.exe 不存在"));
            else
                issues.Add(EnvIssue.Ok("JAVA_HOME 有效", home));
        }

        // ---- PATH 注册表类型 ----
        if (!string.Equals(kind, "ExpandString", StringComparison.OrdinalIgnoreCase))
            issues.Add(EnvIssue.Warn("PATH 变量类型不是 REG_EXPAND_SZ",
                $"当前为 {kind}；含 %JAVA_HOME% 这类变量引用时不会被展开。建议修复。"));
        else
            issues.Add(EnvIssue.Ok("PATH 变量类型正确", "REG_EXPAND_SZ（变量引用可正常展开）"));

        // ---- Java PATH 条目 ----
        var javaEntries = EnvConfig.GetJavaPathEntries();
        if (javaEntries.Count == 0)
        {
            issues.Add(EnvIssue.Error("PATH 中没有 Java 条目",
                "在 cmd 中执行 java -version 会提示“不是内部或外部命令”。"));
        }
        else if (javaEntries.Count > 1)
        {
            issues.Add(EnvIssue.Warn($"PATH 中有 {javaEntries.Count} 个 Java 条目",
                "多个版本共存容易互相干扰，建议只保留一个：\n" + string.Join("\n", javaEntries)));
        }
        else
        {
            var entry = javaEntries[0];
            if (entry.StartsWith("%") && !string.Equals(kind, "ExpandString", StringComparison.OrdinalIgnoreCase))
                issues.Add(EnvIssue.Error("PATH 中的变量引用无法展开",
                    $"{entry}（PATH 类型为 {kind}）"));
            else if (!entry.StartsWith("%") &&
                     !File.Exists(Path.Combine(entry.TrimEnd('\\', '/'), "java.exe")))
                issues.Add(EnvIssue.Error("PATH 中的 Java 条目指向无效目录", entry));
            else
                issues.Add(EnvIssue.Ok("PATH 中的 Java 条目有效", entry));
        }

        // ---- NODE_HOME ----
        var nodeHome = EnvConfig.GetNodeHomeRaw();
        if (string.IsNullOrWhiteSpace(nodeHome))
        {
            issues.Add(EnvIssue.Warn("NODE_HOME 未设置", "尚未配置 Node.js 运行环境。"));
        }
        else
        {
            var home = nodeHome.TrimEnd('\\', '/');
            if (!Directory.Exists(home))
                issues.Add(EnvIssue.Error("NODE_HOME 指向的目录不存在", home));
            else if (!File.Exists(Path.Combine(home, "node.exe")))
                issues.Add(EnvIssue.Error("NODE_HOME 不是有效的 Node.js", home + "\\node.exe 不存在"));
            else
                issues.Add(EnvIssue.Ok("NODE_HOME 有效", home));
        }

        // ---- Node PATH 条目 ----
        var nodeEntries = EnvConfig.GetNodePathEntries();
        if (nodeEntries.Count == 0)
        {
            issues.Add(EnvIssue.Warn("PATH 中没有 Node.js 条目", "在 cmd 中可能无法执行 node / npm。"));
        }
        else if (nodeEntries.Count > 1)
        {
            issues.Add(EnvIssue.Warn($"PATH 中有 {nodeEntries.Count} 个 Node.js 条目",
                "建议只保留一个：\n" + string.Join("\n", nodeEntries)));
        }
        else
        {
            var entry = nodeEntries[0];
            if (!entry.StartsWith("%") &&
                !File.Exists(Path.Combine(entry.TrimEnd('\\', '/'), "node.exe")))
                issues.Add(EnvIssue.Warn("PATH 中的 Node.js 条目指向无效目录", entry));
            else
                issues.Add(EnvIssue.Ok("PATH 中的 Node.js 条目有效", entry));
        }

        // ---- MySQL ----
        var mySqlHome = EnvConfig.GetMySqlHomeRaw();
        if (string.IsNullOrWhiteSpace(mySqlHome))
        {
            issues.Add(EnvIssue.Warn("MYSQL_HOME 未设置", "尚未配置 MySQL 运行环境。"));
        }
        else
        {
            var home = mySqlHome.TrimEnd('\\', '/');
            if (!Directory.Exists(home) || !File.Exists(Path.Combine(home, "bin", "mysql.exe")))
                issues.Add(EnvIssue.Error("MYSQL_HOME 不是有效的 MySQL", home));
            else
                issues.Add(EnvIssue.Ok("MYSQL_HOME 有效", home));

            var entries = EnvConfig.GetMySqlPathEntries();
            if (entries.Count == 0)
                issues.Add(EnvIssue.Warn("PATH 中没有 MySQL 条目", "在 cmd 中可能无法执行 mysql。"));
            else if (entries.Count > 1)
                issues.Add(EnvIssue.Warn($"PATH 中有 {entries.Count} 个 MySQL 条目",
                    "建议只保留一个：\n" + string.Join("\n", entries)));
        }

        // ---- PostgreSQL ----
        var pgHome = EnvConfig.GetPgHomeRaw();
        if (string.IsNullOrWhiteSpace(pgHome))
        {
            issues.Add(EnvIssue.Warn("PG_HOME 未设置", "尚未配置 PostgreSQL 运行环境。"));
        }
        else
        {
            var home = pgHome.TrimEnd('\\', '/');
            if (!Directory.Exists(home) || !File.Exists(Path.Combine(home, "bin", "psql.exe")))
                issues.Add(EnvIssue.Error("PG_HOME 不是有效的 PostgreSQL", home));
            else
                issues.Add(EnvIssue.Ok("PG_HOME 有效", home));

            var entries = EnvConfig.GetPgPathEntries();
            if (entries.Count == 0)
                issues.Add(EnvIssue.Warn("PATH 中没有 PostgreSQL 条目", "在 cmd 中可能无法执行 psql。"));
            else if (entries.Count > 1)
                issues.Add(EnvIssue.Warn($"PATH 中有 {entries.Count} 个 PostgreSQL 条目",
                    "建议只保留一个：\n" + string.Join("\n", entries)));
        }

        // ---- 扫描结果提示 ----
        if (jdks.Count == 0)
            issues.Add(EnvIssue.Warn("未扫描到任何 JDK", "可用“添加自定义 JDK 目录”或下载安装。"));
        if (nodes.Count == 0)
            issues.Add(EnvIssue.Warn("未扫描到任何 Node.js", "可用“添加自定义 Node 目录”或下载安装。"));

        return issues;
    }

    /// <summary>按指定版本重建 Java / Node 环境配置。jdkPath / nodePath 为 null 时保持不配置。</summary>
    public static string Fix(string? jdkPath, string? nodePath,
        IReadOnlyList<JdkInfo> jdks, IReadOnlyList<NodeInfo> nodes,
        string? mySqlPath = null, string? pgPath = null,
        IReadOnlyList<DatabaseInfo>? mySqls = null, IReadOnlyList<DatabaseInfo>? pgs = null)
    {
        var messages = new List<string>();

        var stale = EnvConfig.GetJavaPathEntries()
                             .Concat(EnvConfig.GetNodePathEntries())
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .ToList();
        if (stale.Count > 0)
        {
            EnvConfig.RemovePathEntries(stale);
            messages.Add($"已清理 {stale.Count} 个重复 / 失效 / 变量引用条目");
        }

        if (!string.IsNullOrWhiteSpace(jdkPath))
        {
            EnvConfig.Apply(jdkPath, jdks.Select(j => j.Path));
            messages.Add($"JAVA_HOME 与 PATH 已指向：{jdkPath}");
        }
        else
        {
            messages.Add("未指定 JDK，JAVA_HOME 保持原样");
        }

        if (!string.IsNullOrWhiteSpace(nodePath))
        {
            EnvConfig.ApplyNode(nodePath, nodes.Select(n => n.Path));
            messages.Add($"NODE_HOME 与 PATH 已指向：{nodePath}");
        }
        else
        {
            EnvConfig.EnsureExpandStringPath();
            messages.Add("未指定 Node.js，已确保 PATH 变量类型正确");
        }

        if (!string.IsNullOrWhiteSpace(mySqlPath))
        {
            EnvConfig.ApplyDatabase(DatabaseKind.MySQL, mySqlPath, (mySqls ?? Array.Empty<DatabaseInfo>()).Select(d => d.Path));
            messages.Add($"MYSQL_HOME 与 PATH 已指向：{mySqlPath}");
        }
        if (!string.IsNullOrWhiteSpace(pgPath))
        {
            EnvConfig.ApplyDatabase(DatabaseKind.PostgreSQL, pgPath, (pgs ?? Array.Empty<DatabaseInfo>()).Select(d => d.Path));
            messages.Add($"PG_HOME 与 PATH 已指向：{pgPath}");
        }

        messages.Add("提示：已打开的 cmd / IDE 需要重启才会读取新配置。");
        return string.Join("\n", messages);
    }
}
