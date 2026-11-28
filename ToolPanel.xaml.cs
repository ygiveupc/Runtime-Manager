using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JdkManager;

public partial class ToolPanel : UserControl
{
    private readonly ObservableCollection<ToolInfo> _tools = new();
    private string _installRoot;
    public event EventHandler? StatusChanged;

    private ToolKind CurrentKind =>
        MavenTab.IsChecked == true ? ToolKind.Maven :
        RedisTab.IsChecked == true ? ToolKind.Redis :
        NginxTab.IsChecked == true ? ToolKind.Nginx : ToolKind.DBeaver;

    public IReadOnlyList<ToolInfo> InstalledTools => _tools.ToList();

    public ToolPanel()
    {
        InitializeComponent();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _installRoot = Path.Combine(home, ".tools");
        InstallPathBox.Text = _installRoot;
        ToolList.ItemsSource = _tools;
        Loaded += (_, _) => RefreshList();
    }

    private void ToolTab_Checked(object sender, RoutedEventArgs e)
    {
        if (ToolList == null) return;
        var kind = CurrentKind;
        ListTitle.Text = "已安装的 " + ToolCatalog.DisplayName(kind);
        DownloadTitle.Text = "下载安装 " + ToolCatalog.DisplayName(kind);
        DownloadSubtitle.Text = kind switch
        {
            ToolKind.Maven => "来源：Apache 官方 / 清华镜像",
            ToolKind.Redis => "来源：redis-windows 发布页（代理加速）",
            ToolKind.Nginx => "来源：nginx.org 官方",
            ToolKind.DBeaver => "来源：DBeaver 官方 / 华为云镜像",
            _ => "",
        };
        TipText.Text = kind switch
        {
            ToolKind.Maven => "Maven 解压即用。切换后设置 MAVEN_HOME 与 %MAVEN_HOME%\\bin，可用 mvn -v 验证。",
            ToolKind.Redis => "Redis Windows 版解压即用。启动：双击 redis-server.exe；客户端：redis-cli.exe。",
            ToolKind.Nginx => "Nginx 解压即用。启动：双击 nginx.exe；停止：nginx -s stop；配置在 conf\\nginx.conf。",
            ToolKind.DBeaver => "DBeaver CE 便携版解压即用，双击 dbeaver.exe 启动，无需安装。",
            _ => "",
        };
        VersionCombo.ItemsSource = ToolCatalog.GetVersions(kind);
        VersionCombo.SelectedIndex = 0;
        RefreshList();
    }

    private void RefreshList()
    {
        _tools.Clear();
        foreach (var t in ToolScanner.Scan(CurrentKind)) _tools.Add(t);
        CountText.Text = $"{_tools.Count} 个";
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ToolInfo tool) return;
        var asset = ToolCatalog.GetAsset(tool.Kind, tool.Version);
        var confirm = MessageBox.Show($"确定切换到 {tool.Name}？\n\n{tool.Path}\n\n" +
            (string.IsNullOrEmpty(asset.HomeVar) ? "将更新用户 PATH。" : $"将更新 {asset.HomeVar} 与用户 PATH。"),
            "切换版本", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            EnvConfig.ApplyTool(asset, tool.Path, _tools.Select(t => t.Path));
            RefreshList();
            DownloadStatus.Text = $"已切换到 {tool.Name}";
        }
        catch (Exception ex) { MessageBox.Show("切换失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ToolInfo tool && Directory.Exists(tool.Path))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", tool.Path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "打开失败", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ToolInfo tool) return;
        var label = ToolCatalog.DisplayName(tool.Kind);
        var reason = Uninstaller.Validate(tool.Path, tool.IsActive, label);
        if (reason != null)
        {
            MessageBox.Show(reason, "无法卸载", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var confirm = MessageBox.Show($"确定卸载 {tool.Name}？\n\n{tool.Path}\n\n目录将被移入回收站（可恢复），同时清理相关环境变量。",
            "卸载工具", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            Uninstaller.UninstallTool(tool);
            RefreshList();
            DownloadStatus.Text = $"已卸载 {tool.Name}（目录已移入回收站）";
        }
        catch (Exception ex)
        {
            MessageBox.Show("卸载失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddTool_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择工具安装目录" };
        if (dialog.ShowDialog() != true) return;
        var path = dialog.FolderName.TrimEnd('\\', '/');
        var probe = ToolCatalog.GetAsset(CurrentKind, "0").ExeProbe;
        if (!File.Exists(Path.Combine(path, probe)) && !File.Exists(Path.Combine(path, "bin", probe)))
        {
            MessageBox.Show($"该目录看起来不是有效的 {ToolCatalog.DisplayName(CurrentKind)} 安装（缺少 {probe}）。",
                "无法添加", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        ToolScanner.AddCustomPath(path);
        RefreshList();
        DownloadStatus.Text = "已添加自定义工具目录。";
    }

    private void BrowseInstall_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择工具安装根目录" };
        if (dialog.ShowDialog() != true) return;
        _installRoot = dialog.FolderName.TrimEnd('\\', '/');
        InstallPathBox.Text = _installRoot;
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (VersionCombo.SelectedItem is not ToolRelease release)
        {
            MessageBox.Show("请先选择一个版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // 关键：CurrentKind 读取 WPF 控件，必须在 UI 线程先取值
        var kind = CurrentKind;
        var useMirror = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "mirror";
        var asset = ToolCatalog.GetAsset(kind, release.Version);

        DownloadBtn.IsEnabled = false;
        DownloadProgress.Value = 0;
        try
        {
            var progress = new Progress<(double Percent, string Message)>(p =>
            {
                DownloadProgress.Value = Math.Max(0, Math.Min(100, p.Percent * 100));
                DownloadStatus.Text = p.Message;
            });

            DownloadStatus.Text = $"开始下载 {asset.FileName}…";
            string installedPath;
            try
            {
                installedPath = await Task.Run(() => ToolDownloader.DownloadAndInstallAsync(
                    asset, _installRoot, useMirror, progress, CancellationToken.None));
            }
            catch (Exception first) when (useMirror && !string.IsNullOrWhiteSpace(asset.MirrorUrl))
            {
                DownloadStatus.Text = "镜像失败，切换官方源重试…（" + first.Message + "）";
                DownloadProgress.Value = 0;
                installedPath = await Task.Run(() => ToolDownloader.DownloadAndInstallAsync(
                    asset, _installRoot, false, progress, CancellationToken.None));
            }

            RefreshList();
            if (AutoSwitchCheck.IsChecked == true)
            {
                EnvConfig.ApplyTool(asset, installedPath, _tools.Select(t => t.Path));
                RefreshList();
            }
            DownloadProgress.Value = 100;
            DownloadStatus.Text = "安装完成：" + installedPath;
            MessageBox.Show($"安装完成！\n\n{installedPath}\n\n" +
                (AutoSwitchCheck.IsChecked == true ? "已自动配置环境变量。" : "可在左侧列表手动切换。") +
                "\n\n" + TipText.Text,
                "安装完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            DownloadStatus.Text = "下载失败：" + ex.Message;
            MessageBox.Show("下载安装失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { DownloadBtn.IsEnabled = true; }
    }
}
