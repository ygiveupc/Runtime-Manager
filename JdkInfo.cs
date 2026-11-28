namespace JdkManager;

public class JdkInfo
{
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Path { get; set; } = "";
    public bool IsActive { get; set; }

    public string ShortPath
    {
        get
        {
            if (string.IsNullOrEmpty(Path)) return "";
            return Path.Length > 52 ? "…" + Path.Substring(Path.Length - 51) : Path;
        }
    }
}
