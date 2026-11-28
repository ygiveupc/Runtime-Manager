using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace JdkManager;

public enum ToolKind
{
    Maven,
    Redis,
    Nginx,
    DBeaver,
}

public class ToolInfo : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public ToolKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Path { get; set; } = "";
    public bool IsActive { get; set; }

    /// <summary>该工具是否有可启动/停止的后台服务（Redis、Nginx）。</summary>
    public bool CanStartService { get; set; }

    /// <summary>是否提供「配置镜像」入口（Maven）。</summary>
    public bool CanConfigMaven { get; set; }

    private bool _isRunning;
    /// <summary>服务进程是否正在运行。</summary>
    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning == value) return;
            _isRunning = value;
            Notify();
            Notify(nameof(ServiceButtonText));
        }
    }

    public string ServiceButtonText => IsRunning ? "⏹ 停止" : "▶ 启动";

    public string ShortPath =>
        string.IsNullOrEmpty(Path) ? "" : (Path.Length > 52 ? "…" + Path.Substring(Path.Length - 51) : Path);
}

public class ToolRelease
{
    public ToolKind Kind { get; set; }
    public string Version { get; set; } = "";
    public string Label { get; set; } = "";
    public override string ToString() => Label;
}

/// <summary>某个工具某一版本的下载资产与环境变量规则。</summary>
public class ToolAsset
{
    public ToolKind Kind { get; set; }
    public string Version { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string MirrorUrl { get; set; } = "";
    public string HomeVar { get; set; } = "";      // 如 MAVEN_HOME，为空表示不设 HOME
    public string BinRelative { get; set; } = "bin";
    public string ExeProbe { get; set; } = "";     // 用于识别解压后顶层目录的可执行文件
    public bool AddToPath { get; set; } = true;
}
