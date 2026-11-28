using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JdkManager;

public partial class NodePanel : UserControl
{
    private readonly ObservableCollection<NodeInfo> _nodes = new();
    private string _installRoot;
    public event EventHandler? StatusChanged;

    public IReadOnlyList<NodeInfo> InstalledNodes => _nodes.ToList();

    public NodePanel()
    {
        InitializeComponent();
        _installRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nodes");
        InstallPathBox.Text = _installRoot;
        NodeList.ItemsSource = _nodes;
        Loaded += NodePanel_Loaded;
    }

    private async void NodePanel_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshList();
        await LoadVersionsAsync();
    }

    private void RefreshList()
    {
        _nodes.Clear();
        foreach (var node in NodeScanner.Scan()) _nodes.Add(node);
        CountText.Text = $"{_nodes.Count} 个";
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadVersionsAsync()
    {
        var versions = await NodeDownloader.GetVersionsAsync();
        VersionCombo.ItemsSource = versions;
        VersionCombo.DisplayMemberPath = "Display";
        VersionCombo.SelectedItem = versions.FirstOrDefault(v => v.IsLts) ?? versions.FirstOrDefault();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not NodeInfo node) return;
        var confirm = MessageBox.Show($"确定切换到 {node.Name}？\n\n{node.Path}\n\n将自动更新 NODE_HOME 与 PATH。",
            "切换 Node.js 版本", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            EnvConfig.ApplyNode(node.Path, _nodes.Select(n => n.Path));
            RefreshList();
            DownloadStatus.Text = $"已切换到 {node.Name}";
        }
        catch (Exception ex) { MessageBox.Show("切换失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is NodeInfo node && Directory.Exists(node.Path))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", node.Path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "打开失败", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not NodeInfo node) return;

        var reason = Uninstaller.Validate(node.Path, node.IsActive, "该 Node.js");
        if (reason != null)
        {
            MessageBox.Show(reason, "无法卸载", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"确定卸载 {node.Name}？\n\n{node.Path}\n\n" +
            "目录将被移入回收站（可恢复），同时清理它在 PATH 与工具记录中的残留。\n" +
            "其他 Node.js 版本不会受到影响。",
            "卸载 Node.js", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            Uninstaller.UninstallNode(node.Path);
            RefreshList();
            DownloadStatus.Text = $"已卸载 {node.Name}（目录已移入回收站）";
        }
        catch (Exception ex)
        {
            MessageBox.Show("卸载失败：\n" + ex.Message +
                "\n\n若目录正被占用，请关闭使用它的程序后重试；也可以手动删除该目录。",
                "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddNode_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择 Node.js 安装目录" };
        if (dialog.ShowDialog() != true) return;
        var path = dialog.FolderName.TrimEnd('\\', '/');
        if (!File.Exists(Path.Combine(path, "node.exe")))
        {
            MessageBox.Show("该目录看起来不是 Node.js（缺少 node.exe）。", "无法添加", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        NodeScanner.AddCustomPath(path);
        RefreshList();
        DownloadStatus.Text = "已添加自定义 Node 目录。";
    }

    private void BrowseInstall_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择 Node.js 安装根目录" };
        if (dialog.ShowDialog() != true) return;
        _installRoot = dialog.FolderName.TrimEnd('\\', '/');
        InstallPathBox.Text = _installRoot;
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (VersionCombo.SelectedItem is not NodeRelease release)
        {
            MessageBox.Show("请先选择一个 Node.js 版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var source = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "mirror";

        DownloadBtn.IsEnabled = false;
        DownloadProgress.Value = 0;
        try
        {
            DownloadStatus.Text = "正在查询下载地址与校验值…";
            var asset = await NodeDownloader.GetAssetAsync(release.Version);
            if (asset == null) throw new Exception("未找到对应的 Node.js 安装包。");
            var officialUrl = asset.Url;
            NodeDownloader.ApplyMirror(asset, source);

            var progress = new Progress<(double Percent, string Message)>(p =>
            {
                DownloadProgress.Value = Math.Max(0, Math.Min(100, p.Percent * 100));
                DownloadStatus.Text = p.Message;
            });

            string installedPath;
            try
            {
                DownloadStatus.Text = $"开始从{(source == "mirror" ? "淘宝镜像" : "官方源")}下载 Node.js v{release.Version}…";
                installedPath = await NodeDownloader.DownloadAndInstallAsync(asset, _installRoot, progress, CancellationToken.None);
            }
            catch (Exception firstError) when (source == "mirror")
            {
                DownloadStatus.Text = "镜像下载失败，自动切换官方源重试…（" + firstError.Message + "）";
                asset.Url = officialUrl;
                DownloadProgress.Value = 0;
                installedPath = await NodeDownloader.DownloadAndInstallAsync(asset, _installRoot, progress, CancellationToken.None);
            }

            RefreshList();
            if (AutoSwitchCheck.IsChecked == true)
            {
                EnvConfig.ApplyNode(installedPath, _nodes.Select(n => n.Path));
                RefreshList();
            }
            DownloadProgress.Value = 100;
            DownloadStatus.Text = "安装完成：" + installedPath;
            MessageBox.Show($"Node.js v{release.Version} 安装完成！\n\n{installedPath}\n\n" +
                (AutoSwitchCheck.IsChecked == true ? "已自动切换为当前版本。" : "可在左侧列表手动切换。"),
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
