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

    public string ShortPath =>
        string.IsNullOrEmpty(Path) ? "" : (Path.Length > 52 ? "…" + Path.Substring(Path.Length - 51) : Path);
}
