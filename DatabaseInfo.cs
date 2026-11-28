namespace JdkManager;

public enum DatabaseKind
{
    MySQL,
    PostgreSQL,
}

public class DatabaseInfo
{
    public DatabaseKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Path { get; set; } = "";
    public bool IsActive { get; set; }

    /// <summary>服务进程是否正在运行。</summary>
    public bool IsRunning { get; set; }

    public string ServiceButtonText => IsRunning ? "⏹ 停止服务" : "▶ 启动服务";

    public string ShortPath =>
        string.IsNullOrEmpty(Path) ? "" : (Path.Length > 52 ? "…" + Path.Substring(Path.Length - 51) : Path);
}
