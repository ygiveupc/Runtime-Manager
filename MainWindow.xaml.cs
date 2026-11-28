using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JdkManager;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        JdkView.StatusChanged += (_, _) => UpdateFooter();
        NodeView.StatusChanged += (_, _) => UpdateFooter();
        DbView.StatusChanged += (_, _) => UpdateFooter();
        Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // 让右侧下载面板的内容初始就完整可见；小屏时贴合可用高度，避免窗口超出屏幕
        var workHeight = SystemParameters.WorkArea.Height;
        var desired = 810d;
        Height = Math.Max(MinHeight, Math.Min(desired, workHeight - 24));
        UpdateFooter();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (JdkView == null || NodeView == null || DbView == null) return;
        var nodeTab = sender == NodeTab;
        var dbTab = sender == DbTab;
        JdkView.Visibility = nodeTab || dbTab ? Visibility.Collapsed : Visibility.Visible;
        NodeView.Visibility = nodeTab ? Visibility.Visible : Visibility.Collapsed;
        DbView.Visibility = dbTab ? Visibility.Visible : Visibility.Collapsed;
        JdkTab.Foreground = nodeTab || dbTab ? new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)) : new SolidColorBrush(Color.FromRgb(0x4F, 0x46, 0xE5));
        NodeTab.Foreground = nodeTab ? new SolidColorBrush(Color.FromRgb(0x05, 0x96, 0x69)) : new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
        DbTab.Foreground = dbTab ? new SolidColorBrush(Color.FromRgb(0x0E, 0x74, 0x90)) : new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
        UpdateFooter();
    }

    private void FixEnv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = new EnvFixWindow(JdkView.InstalledJdks, NodeView.InstalledNodes,
                DbView.InstalledDatabases.Where(d => d.Kind == DatabaseKind.MySQL).ToList(),
                DbView.InstalledDatabases.Where(d => d.Kind == DatabaseKind.PostgreSQL).ToList()) { Owner = this };
            window.ShowDialog();
            UpdateFooter();
        }
        catch (Exception ex)
        {
            MessageBox.Show("打开环境检测窗口失败：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateFooter()
    {
        var nodeTab = NodeTab?.IsChecked == true;
        var dbTab = DbTab?.IsChecked == true;
        HomeLabel.Text = nodeTab ? "NODE_HOME：" : dbTab ? "数据库 HOME：" : "JAVA_HOME：";
        HomeText.Text = nodeTab ? EnvConfig.GetNodeHome()
            : dbTab ? ("MYSQL_HOME=" + EnvConfig.GetMySqlHomeRaw() + "   PG_HOME=" + EnvConfig.GetPgHomeRaw())
            : EnvConfig.GetJavaHome();
        var configured = nodeTab ? EnvConfig.IsNodePathConfigured() : dbTab
            ? (EnvConfig.GetMySqlPathEntries().Count > 0 || EnvConfig.GetPgPathEntries().Count > 0)
            : EnvConfig.IsPathConfigured();
        PathStatus.Text = configured ? "PATH 已配置 ✓" : "PATH 未配置 ⚠";
        PathStatus.Foreground = configured
            ? new SolidColorBrush(Color.FromRgb(21, 128, 61))
            : new SolidColorBrush(Color.FromRgb(217, 119, 6));
    }
}
