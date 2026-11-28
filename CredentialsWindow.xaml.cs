using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JdkManager;

public partial class CredentialsWindow : Window
{
    private readonly DbCredentials _cred;

    public CredentialsWindow(DbCredentials cred, string? title = null)
    {
        InitializeComponent();
        _cred = cred;

        TitleText.Text = title ?? $"{DbLabel} 访问信息";
        SubText.Text = $"{DbLabel} {cred.Version}  ·  连接参数与常用 SQL，可直接选中复制";
        KindBadge.Text = DbLabel;

        HostBox.Text = string.IsNullOrWhiteSpace(cred.Host) ? "127.0.0.1" : cred.Host;
        PortBox.Text = cred.Port;
        UserBox.Text = cred.Username;
        PasswordBox.Text = cred.Password;
        DatabaseBox.Text = cred.Database;
        PathBox.Text = cred.InstallPath;

        SqlBox.Text = BuildPasswordSql();
        SqlTipText.Text = _cred.Kind == DatabaseKind.MySQL
            ? "连接后粘贴执行即可修改当前用户密码；执行完请用新密码重新连接。"
            : "在 psql 里粘贴执行即可修改当前用户密码；执行完请用新密码重新连接。";
        HintText.Text = "首次使用请先点「启动服务」，再点「连接数据库」。密码经环境变量传递，不会出现在命令行。";

        Loaded += async (_, _) => await RefreshStatusAsync();
    }

    private string DbLabel => _cred.Kind == DatabaseKind.MySQL ? "MySQL" : "PostgreSQL";
    private string BinDir => Path.Combine(_cred.InstallPath, "bin");
    private string DataDir => Path.Combine(_cred.InstallPath, "data");

    private string BuildPasswordSql()
    {
        var user = string.IsNullOrWhiteSpace(_cred.Username)
            ? (_cred.Kind == DatabaseKind.MySQL ? "root" : "postgres")
            : _cred.Username;
        return _cred.Kind == DatabaseKind.MySQL
            ? $"ALTER USER '{user}'@'localhost' IDENTIFIED BY '你的新密码';\nFLUSH PRIVILEGES;"
            : $"ALTER USER {user} WITH PASSWORD '你的新密码';";
    }

    private string BuildAllText() =>
        $"数据库：{DbLabel} {_cred.Version}\n" +
        $"主机：{HostBox.Text}\n端口：{PortBox.Text}\n" +
        $"用户名：{UserBox.Text}\n密码：{PasswordBox.Text}\n" +
        (string.IsNullOrWhiteSpace(DatabaseBox.Text) ? "" : $"默认数据库：{DatabaseBox.Text}\n") +
        $"安装目录：{PathBox.Text}\n\n" +
        $"--- 修改密码 SQL ---\n{SqlBox.Text}" +
        (string.IsNullOrWhiteSpace(_cred.Note) ? "" : $"\n\n备注：{_cred.Note}");

    // ---------- 服务状态 ----------

    private void RefreshStatus_Click(object sender, RoutedEventArgs e) => _ = RefreshStatusAsync();

    private async Task RefreshStatusAsync()
    {
        StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
        ServiceStatusText.Text = "正在检测服务状态…";
        // 先在 UI 线程取值，避免后台 lambda 访问控件
        var host = HostBox.Text;
        var port = PortBox.Text;
        var open = await Task.Run(() => IsPortOpen(host, port));
        if (open)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
            ServiceStatusText.Text = $"服务运行中（{HostBox.Text}:{PortBox.Text}）";
        }
        else
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            ServiceStatusText.Text = $"服务未启动（{HostBox.Text}:{PortBox.Text}），点「启动服务」";
        }
    }

    private static bool IsPortOpen(string host, string portText)
    {
        if (!int.TryParse(portText, out var port) || string.IsNullOrWhiteSpace(host)) return false;
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync(host, port);
            if (!task.Wait(TimeSpan.FromMilliseconds(700))) return false;
            return client.Connected;
        }
        catch { return false; }
    }

    // ---------- 启动服务 ----------

    private async void StartService_Click(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(DataDir) || !Directory.EnumerateFileSystemEntries(DataDir).Any())
        {
            MessageBox.Show("数据目录尚未初始化。请先回到数据库标签，点该版本的「初始化」生成数据目录与账号。",
                "无法启动服务", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StartServiceBtn.IsEnabled = false;
        ActionText.Text = "正在启动服务…";
        // 先在 UI 线程取值，避免后台 lambda 访问控件
        var host = HostBox.Text;
        var port = PortBox.Text;
        try
        {
            await Task.Run(StartServiceProcess);
            for (var i = 0; i < 50; i++)
            {
                await Task.Delay(500);
                if (await Task.Run(() => IsPortOpen(host, port)))
                {
                    ActionText.Text = "服务已就绪，可以连接了。";
                    await RefreshStatusAsync();
                    return;
                }
            }
            ActionText.Text = "启动命令已执行，但端口仍未就绪，请检查安装目录下的日志。";
            await RefreshStatusAsync();
        }
        catch (Exception ex)
        {
            ActionText.Text = "启动失败";
            MessageBox.Show("启动服务失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { StartServiceBtn.IsEnabled = true; }
    }

    private void StartServiceProcess()
    {
        if (_cred.Kind == DatabaseKind.MySQL)
        {
            var exe = Path.Combine(BinDir, "mysqld.exe");
            if (!File.Exists(exe)) throw new Exception("未找到 bin\\mysqld.exe。");
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = BinDir,
                Arguments = $"--console --datadir=\"{DataDir}\" --basedir=\"{_cred.InstallPath}\""
            };
            if (Process.Start(psi) == null) throw new Exception("mysqld 启动失败。");
            return;
        }

        var pgCtl = Path.Combine(BinDir, "pg_ctl.exe");
        if (!File.Exists(pgCtl)) throw new Exception("未找到 bin\\pg_ctl.exe。");
        var psiPg = new ProcessStartInfo(pgCtl)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = BinDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psiPg.ArgumentList.Add("-D"); psiPg.ArgumentList.Add(DataDir);
        psiPg.ArgumentList.Add("-l"); psiPg.ArgumentList.Add(Path.Combine(_cred.InstallPath, "server.log"));
        psiPg.ArgumentList.Add("start");
        using var p = Process.Start(psiPg) ?? throw new Exception("pg_ctl 启动失败。");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(20000)) throw new Exception("pg_ctl 启动超时。");
        if (p.ExitCode != 0) throw new Exception((errTask.Result + outTask.Result).Trim());
    }

    // ---------- 连接数据库 ----------

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        var isMySql = _cred.Kind == DatabaseKind.MySQL;
        var client = Path.Combine(BinDir, isMySql ? "mysql.exe" : "psql.exe");
        if (!File.Exists(client))
        {
            MessageBox.Show($"未找到 bin\\{Path.GetFileName(client)}，无法打开命令行客户端。",
                "无法连接", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!IsPortOpen(HostBox.Text, PortBox.Text))
        {
            var choice = MessageBox.Show("数据库服务似乎未启动，要先启动服务吗？", "服务未运行",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (choice == MessageBoxResult.Yes) { StartService_Click(sender, e); return; }
        }

        try
        {
            var psi = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                WorkingDirectory = BinDir,
                CreateNoWindow = false
            };
            // 密码走环境变量，命令行里看不到，也不会留在 cmd 历史里
            psi.EnvironmentVariables[isMySql ? "MYSQL_PWD" : "PGPASSWORD"] = _cred.Password;

            var host = string.IsNullOrWhiteSpace(_cred.Host) ? "127.0.0.1" : _cred.Host;
            var port = string.IsNullOrWhiteSpace(_cred.Port) ? (isMySql ? "3306" : "5432") : _cred.Port;
            var user = string.IsNullOrWhiteSpace(_cred.Username) ? (isMySql ? "root" : "postgres") : _cred.Username;
            var dbName = string.IsNullOrWhiteSpace(_cred.Database) ? (isMySql ? "" : "postgres") : _cred.Database;

            var command = isMySql
                ? $"\"{client}\" -h {host} -P {port} -u {user}" + (string.IsNullOrWhiteSpace(dbName) ? "" : $" {dbName}")
                : $"\"{client}\" -h {host} -p {port} -U {user} -d {dbName}";
            psi.Arguments = $"/K \"{command}\"";
            Process.Start(psi);
            ActionText.Text = "已打开命令行客户端，粘贴上面 SQL 即可改密码。";
        }
        catch (Exception ex)
        {
            MessageBox.Show("打开客户端失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ---------- 复制 ----------

    private void CopyField_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as Button)?.Tag?.ToString();
        var (text, label) = tag switch
        {
            "host" => (HostBox.Text, "主机"),
            "port" => (PortBox.Text, "端口"),
            "user" => (UserBox.Text, "用户名"),
            "password" => (PasswordBox.Text, "密码"),
            "database" => (DatabaseBox.Text, "默认库"),
            "path" => (PathBox.Text, "安装目录"),
            _ => ("", "")
        };
        if (string.IsNullOrEmpty(text)) { CopiedText.Text = $"{label}为空"; return; }
        Copy(text, $"已复制{label}");
    }

    private void CopySql_Click(object sender, RoutedEventArgs e) => Copy(SqlBox.Text, "已复制 SQL");
    private void CopyAll_Click(object sender, RoutedEventArgs e) => Copy(BuildAllText(), "已复制全部信息");

    private void Copy(string text, string message)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            Clipboard.SetText(text);
            CopiedText.Text = message;
        }
        catch
        {
            // 剪贴板被占用时回退为让用户手动 Ctrl+C
            SqlBox.SelectAll();
            SqlBox.Focus();
            CopiedText.Text = "已全选，请按 Ctrl+C 复制";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
