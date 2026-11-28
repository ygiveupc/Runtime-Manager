using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JdkManager;

public partial class DatabasePanel : UserControl
{
    private readonly ObservableCollection<DatabaseInfo> _dbs = new();
    private string _installRoot;
    public event EventHandler? StatusChanged;

    private DatabaseKind CurrentKind => MySqlTab.IsChecked == true ? DatabaseKind.MySQL : DatabaseKind.PostgreSQL;

    public IReadOnlyList<DatabaseInfo> InstalledDatabases => _dbs.ToList();

    public DatabasePanel()
    {
        InitializeComponent();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _installRoot = Path.Combine(home, ".databases");
        InstallPathBox.Text = _installRoot;
        DbList.ItemsSource = _dbs;
        Loaded += DatabasePanel_Loaded;
    }

    private async void DatabasePanel_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshList();
        await LoadVersionsAsync();
    }

    private void DbTab_Checked(object sender, RoutedEventArgs e)
    {
        if (DbList == null) return;
        var mysql = CurrentKind == DatabaseKind.MySQL;
        MySqlTab.Foreground = new SolidColorBrush(mysql ? System.Windows.Media.Color.FromRgb(0x00, 0x75, 0x8F)
                                                        : System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));
        PgTab.Foreground = new SolidColorBrush(!mysql ? System.Windows.Media.Color.FromRgb(0x33, 0x6B, 0x99)
                                                     : System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));
        ListTitle.Text = mysql ? "已安装的 MySQL" : "已安装的 PostgreSQL";
        DownloadTitle.Text = mysql ? "下载安装 MySQL" : "下载安装 PostgreSQL";
        DownloadSubtitle.Text = mysql ? "来源：MySQL 官方免安装 zip" : "来源：EnterpriseDB 官方 binaries zip";
        TipText.Text = mysql
            ? "免安装 zip 解压即用。MySQL 首次使用需初始化数据目录：bin\\mysqld --initialize-insecure --datadir=..\\data"
            : "免安装 binaries 解压即用。PostgreSQL 首次使用需初始化：bin\\initdb -D ..\\data -U postgres";
        SourceCombo.SelectedIndex = 0;
        if (SourceCombo.Items[1] is ComboBoxItem mirrorItem) mirrorItem.IsEnabled = mysql;
        RefreshList();
        _ = LoadVersionsAsync();
    }

    private void RefreshList()
    {
        _dbs.Clear();
        foreach (var db in DatabaseScanner.Scan(CurrentKind)) _dbs.Add(db);
        CountText.Text = $"{_dbs.Count} 个";
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadVersionsAsync()
    {
        var versions = await DatabaseDownloader.GetVersionsAsync(CurrentKind);
        VersionCombo.ItemsSource = versions;
        VersionCombo.SelectedItem = versions.FirstOrDefault();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not DatabaseInfo db) return;
        var homeName = db.Kind == DatabaseKind.MySQL ? "MYSQL_HOME" : "PG_HOME";
        var confirm = MessageBox.Show($"确定切换到 {db.Name}？\n\n{db.Path}\n\n将自动更新 {homeName} 与 PATH。",
            "切换数据库版本", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            EnvConfig.ApplyDatabase(db.Kind, db.Path, _dbs.Select(d => d.Path));
            RefreshList();
            DownloadStatus.Text = $"已切换到 {db.Name}";
        }
        catch (Exception ex) { MessageBox.Show("切换失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is DatabaseInfo db && Directory.Exists(db.Path))
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", db.Path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "打开失败", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not DatabaseInfo db) return;
        var label = db.Kind == DatabaseKind.MySQL ? "该 MySQL" : "该 PostgreSQL";
        var reason = Uninstaller.Validate(db.Path, db.IsActive, label);
        if (reason != null)
        {
            MessageBox.Show(reason, "无法卸载", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var confirm = MessageBox.Show(
            $"确定卸载 {db.Name}？\n\n{db.Path}\n\n目录将被移入回收站（可恢复），同时清理相关环境变量。\n" +
            "注意：数据目录 data 若在该目录内也会一并移入回收站，请先备份。",
            "卸载数据库", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            Uninstaller.UninstallDatabase(db);
            RefreshList();
            DownloadStatus.Text = $"已卸载 {db.Name}（目录已移入回收站）";
        }
        catch (Exception ex)
        {
            MessageBox.Show("卸载失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void InitDb_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not DatabaseInfo db) return;

        var bin = Path.Combine(db.Path, "bin");
        var data = Path.Combine(db.Path, "data");
        var initExe = db.Kind == DatabaseKind.MySQL ? "mysqld.exe" : "initdb.exe";
        if (!File.Exists(Path.Combine(bin, initExe)))
        {
            MessageBox.Show($"未找到 bin\\{initExe}，无法初始化。\n请确认这是有效的数据库安装目录。",
                "无法初始化", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var credFile = Path.Combine(db.Path, "访问信息.txt");
        var dataHasContent = Directory.Exists(data) && Directory.EnumerateFileSystemEntries(data).Any();
        if (File.Exists(credFile) && dataHasContent)
        {
            var again = MessageBox.Show("该数据库似乎已经初始化过。是否重新初始化？\n\n" +
                "⚠ 重新初始化会删除 data 目录中的全部数据（不可恢复），请确认已备份。",
                "重新初始化", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (again != MessageBoxResult.Yes) return;
        }
        else if (dataHasContent)
        {
            var clear = MessageBox.Show("检测到 data 目录已存在且有内容（可能是上次初始化失败的残留）。\n\n" +
                "需要清空 data 目录后重新初始化，是否继续？\n⚠ 其中数据将被删除且不可恢复。",
                "清理残留数据", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (clear != MessageBoxResult.Yes) return;
        }

        btn.IsEnabled = false;
        DownloadProgress.Value = 0;
        try
        {
            if (dataHasContent)
            {
                DownloadStatus.Text = "正在清理旧的 data 目录…";
                await Task.Run(() =>
                {
                    // 仅删除 data 目录本身（位于数据库安装目录内），不触碰其他文件
                    Directory.Delete(data, recursive: true);
                });
            }

            // 先取值，避免在后台 lambda 中访问任何 WPF 控件（CurrentKind 等）
            var kind = db.Kind;
            var path = db.Path;
            var version = db.Version;
            var progress = new Progress<(double Percent, string Message)>(p =>
            {
                DownloadProgress.Value = Math.Max(0, Math.Min(100, p.Percent * 100));
                DownloadStatus.Text = p.Message;
            });

            DownloadStatus.Text = "正在初始化数据目录…";
            var credentials = await Task.Run(() =>
                DatabaseInitializer.InitializeAsync(kind, path, version, progress, CancellationToken.None));
            DatabaseInitializer.SaveCredentials(credentials, path);

            RefreshList();
            DownloadProgress.Value = 100;
            DownloadStatus.Text = "初始化完成：" + path;
            MessageBox.Show("数据目录初始化完成！\n\n" + credentials.Summary +
                "\n\n已保存到安装目录的「访问信息.txt」，可在左侧卡片点「访问信息」随时查看。",
                "初始化完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            DownloadStatus.Text = "初始化失败：" + ex.Message;
            MessageBox.Show("初始化失败：\n" + ex.Message +
                "\n\n常见原因：\n" +
                "· 端口被占用或权限不足（尝试以管理员身份运行本工具）\n" +
                "· 数据库的 bin 目录缺少必要程序\n" +
                "· data 目录被其他程序占用",
                "初始化失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { btn.IsEnabled = true; }
    }

    private void ViewCredentials_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not DatabaseInfo db) return;
        var cred = DatabaseInitializer.LoadCredentials(db.Path);
        if (cred == null)
        {
            MessageBox.Show("该版本没有自动生成的访问信息。\n可能是手动添加的，或安装时未勾选初始化。",
                "暂无访问信息", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        cred.Kind = db.Kind;
        cred.Version = db.Version;
        MessageBox.Show(cred.Summary, $"{db.Name} 访问信息", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AddDb_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择数据库安装目录" };
        if (dialog.ShowDialog() != true) return;
        var path = dialog.FolderName.TrimEnd('\\', '/');
        var exe = CurrentKind == DatabaseKind.MySQL ? "mysql.exe" : "psql.exe";
        if (!File.Exists(Path.Combine(path, "bin", exe)))
        {
            MessageBox.Show($"该目录看起来不是有效安装（缺少 bin\\{exe}）。", "无法添加",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DatabaseScanner.AddCustomPath(CurrentKind, path);
        RefreshList();
        DownloadStatus.Text = "已添加自定义数据库目录。";
    }

    private void BrowseInstall_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择数据库安装根目录" };
        if (dialog.ShowDialog() != true) return;
        _installRoot = dialog.FolderName.TrimEnd('\\', '/');
        InstallPathBox.Text = _installRoot;
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (VersionCombo.SelectedItem is not DbRelease release)
        {
            MessageBox.Show("请先选择一个数据库版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var source = (SourceCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "official";
        // 关键：CurrentKind 会读取 WPF 控件（MySqlTab.IsChecked），必须在 UI 线程先取值，
        // 不能放进 Task.Run 的后台 lambda，否则抛“调用线程无法访问此对象”。
        var kind = CurrentKind;
        DownloadBtn.IsEnabled = false;
        DownloadProgress.Value = 0;
        try
        {
            DownloadStatus.Text = "正在准备下载地址…";
            var asset = DatabaseDownloader.GetAsset(kind, release.Version, source);
            if (kind == DatabaseKind.MySQL) DatabaseDownloader.ApplyMirror(asset, source);

            var progress = new Progress<(double Percent, string Message)>(p =>
            {
                DownloadProgress.Value = Math.Max(0, Math.Min(100, p.Percent * 100));
                DownloadStatus.Text = p.Message;
            });

            string installedPath;
            try
            {
                DownloadStatus.Text = $"开始下载 {asset.FileName}…";
                installedPath = await Task.Run(() => DatabaseDownloader.DownloadAndInstallAsync(
                    asset, _installRoot, progress, CancellationToken.None));
            }
            catch (Exception firstError) when (source == "mirror")
            {
                DownloadStatus.Text = "镜像失败，自动切换官方源重试…（" + firstError.Message + "）";
                asset = DatabaseDownloader.GetAsset(kind, release.Version, "official");
                DownloadProgress.Value = 0;
                installedPath = await Task.Run(() => DatabaseDownloader.DownloadAndInstallAsync(
                    asset, _installRoot, progress, CancellationToken.None));
            }

            // 初始化数据目录并生成访问账号（在后台线程执行，保持界面响应）
            DbCredentials? credentials = null;
            if (InitDbCheck.IsChecked == true)
            {
                try
                {
                    var initProgress = new Progress<(double Percent, string Message)>(p =>
                    {
                        DownloadStatus.Text = p.Message;
                    });
                    // 注意：kind / installedPath / release.Version 都是已取好的普通值，
                    // 不能在 lambda 里读任何 WPF 控件属性（如 CurrentKind）。
                    credentials = await Task.Run(() => DatabaseInitializer.InitializeAsync(
                        kind, installedPath, release.Version, initProgress, CancellationToken.None));
                    DatabaseInitializer.SaveCredentials(credentials, installedPath);
                }
                catch (Exception initEx)
                {
                    DownloadStatus.Text = "数据目录初始化失败：" + initEx.Message;
                    MessageBox.Show("程序已安装，但数据目录初始化失败：\n" + initEx.Message +
                        "\n\n可稍后切换版本后重试，或手动初始化。",
                        "初始化未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            RefreshList();
            if (AutoSwitchCheck.IsChecked == true)
            {
                EnvConfig.ApplyDatabase(kind, installedPath, _dbs.Select(d => d.Path));
                RefreshList();
            }
            DownloadProgress.Value = 100;
            DownloadStatus.Text = "安装完成：" + installedPath;
            if (credentials != null)
            {
                MessageBox.Show($"安装完成！\n\n{installedPath}\n\n" +
                    (AutoSwitchCheck.IsChecked == true ? "已自动配置环境变量。\n\n" : "") +
                    "【数据库访问信息】\n" + credentials.Summary +
                    "\n\n账号信息已保存到安装目录的「访问信息.txt」，可在左侧卡片点「访问信息」随时查看。",
                    "安装完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show($"安装完成！\n\n{installedPath}\n\n" +
                    (AutoSwitchCheck.IsChecked == true ? "已自动配置环境变量。" : "可在左侧列表手动切换。") +
                    "\n\n首次使用请按下方提示初始化数据目录。",
                    "安装完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            DownloadStatus.Text = "下载失败：" + ex.Message;
            MessageBox.Show("下载安装失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { DownloadBtn.IsEnabled = true; }
    }
}
