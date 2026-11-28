using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JdkManager;

public partial class JdkPanel : UserControl
{
    private readonly ObservableCollection<JdkInfo> _jdks = new();
    private string _installRoot;
    public event EventHandler? StatusChanged;

    public IReadOnlyList<JdkInfo> InstalledJdks => _jdks.ToList();

    public JdkPanel()
    {
        InitializeComponent();
        _installRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".jdks");
        InstallPathBox.Text = _installRoot;
        JdkList.ItemsSource = _jdks;
        Loaded += JdkPanel_Loaded;
    }

    private async void JdkPanel_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshList();
        await LoadVersionsAsync();
    }

    private void RefreshList()
    {
        _jdks.Clear();
        foreach (var jdk in JdkScanner.Scan()) _jdks.Add(jdk);
        CountText.Text = $"{_jdks.Count} 个";
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadVersionsAsync()
    {
        var versions = await JdkDownloader.GetVersionsAsync();
        VersionCombo.ItemsSource = versions;
        VersionCombo.SelectedItem = versions.Contains(21) ? 21 : versions.FirstOrDefault();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not JdkInfo jdk) return;
        var confirm = MessageBox.Show($"确定切换到 {jdk.Name}？\n\n{jdk.Path}\n\n将自动更新 JAVA_HOME 与 PATH。",
            "切换 JDK 版本", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            EnvConfig.Apply(jdk.Path, _jdks.Select(j => j.Path));
            RefreshList();
            DownloadStatus.Text = $"已切换到 {jdk.Name}";
        }
        catch (Exception ex) { MessageBox.Show("切换失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is JdkInfo jdk && Directory.Exists(jdk.Path))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", jdk.Path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "打开失败", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not JdkInfo jdk) return;

        var reason = Uninstaller.Validate(jdk.Path, jdk.IsActive, "该 JDK");
        if (reason != null)
        {
            MessageBox.Show(reason, "无法卸载", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"确定卸载 {jdk.Name}？\n\n{jdk.Path}\n\n" +
            "目录将被移入回收站（可恢复），同时清理它在 PATH 与工具记录中的残留。\n" +
            "其他 JDK 不会受到影响。",
            "卸载 JDK", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            Uninstaller.UninstallJdk(jdk.Path);
            RefreshList();
            DownloadStatus.Text = $"已卸载 {jdk.Name}（目录已移入回收站）";
        }
        catch (Exception ex)
        {
            MessageBox.Show("卸载失败：\n" + ex.Message +
                "\n\n若目录正被占用，请关闭使用它的程序后重试；也可以手动删除该目录。",
                "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddJdk_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择 JDK 安装目录" };
        if (dialog.ShowDialog() != true) return;
        var path = dialog.FolderName.TrimEnd('\\', '/');
        if (!File.Exists(Path.Combine(path, "bin", "java.exe")))
        {
            MessageBox.Show("该目录看起来不是 JDK（缺少 bin\\java.exe）。", "无法添加", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        JdkScanner.AddCustomPath(path);
        RefreshList();
        DownloadStatus.Text = "已添加自定义 JDK 目录。";
    }

    private void BrowseInstall_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择 JDK 安装根目录" };
        if (dialog.ShowDialog() != true) return;
        _installRoot = dialog.FolderName.TrimEnd('\\', '/');
        InstallPathBox.Text = _installRoot;
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (VersionCombo.SelectedItem is not int version)
        {
            MessageBox.Show("请先选择一个 JDK 版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var arch = (ArchCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "x64";
        var source = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "tuna";

        DownloadBtn.IsEnabled = false;
        DownloadProgress.Value = 0;
        try
        {
            DownloadStatus.Text = "正在查询下载地址…";
            var asset = await JdkDownloader.GetAssetAsync(version, arch);
            if (asset == null) throw new Exception($"未找到 JDK {version} / {arch} 的 Windows 安装包。");

            var officialUrl = asset.Url;
            JdkDownloader.ApplyMirror(asset, version, arch, source);

            var progress = new Progress<(double Percent, string Message)>(p =>
            {
                DownloadProgress.Value = Math.Max(0, Math.Min(100, p.Percent * 100));
                DownloadStatus.Text = p.Message;
            });

            string installedPath;
            try
            {
                DownloadStatus.Text = $"开始从{(source == "tuna" ? "清华镜像" : "官方源")}下载 JDK {asset.Version}…";
                installedPath = await JdkDownloader.DownloadAndInstallAsync(asset, _installRoot, progress, CancellationToken.None);
            }
            catch (Exception firstError) when (source == "tuna")
            {
                DownloadStatus.Text = "镜像下载失败，自动切换官方源重试…（" + firstError.Message + "）";
                asset.Url = officialUrl;
                DownloadProgress.Value = 0;
                installedPath = await JdkDownloader.DownloadAndInstallAsync(asset, _installRoot, progress, CancellationToken.None);
            }

            RefreshList();
            if (AutoSwitchCheck.IsChecked == true)
            {
                EnvConfig.Apply(installedPath, _jdks.Select(j => j.Path));
                RefreshList();
            }
            DownloadProgress.Value = 100;
            DownloadStatus.Text = "安装完成：" + installedPath;
            MessageBox.Show($"JDK {asset.Version} 安装完成！\n\n{installedPath}\n\n" +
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
