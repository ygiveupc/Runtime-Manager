using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace JdkManager;

public class DbCredentials
{
    public DatabaseKind Kind { get; set; }
    public string Version { get; set; } = "";
    public string InstallPath { get; set; } = "";
    public string Host { get; set; } = "127.0.0.1";
    public string Port { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Database { get; set; } = "";
    public string Note { get; set; } = "";

    public string Summary =>
        $"数据库：{(Kind == DatabaseKind.MySQL ? "MySQL" : "PostgreSQL")} {Version}\n" +
        $"主机：{Host}\n端口：{Port}\n" +
        $"用户名：{Username}\n密码：{Password}\n" +
        (string.IsNullOrEmpty(Database) ? "" : $"默认数据库：{Database}\n") +
        $"安装目录：{InstallPath}\n" +
        (string.IsNullOrEmpty(Note) ? "" : $"\n备注：{Note}");
}

public static class DatabaseInitializer
{
    private const string PasswordChars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    public static string GeneratePassword(int length = 16)
    {
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
            sb.Append(PasswordChars[RandomNumberGenerator.GetInt32(PasswordChars.Length)]);
        return sb.ToString();
    }

    public static async Task<DbCredentials> InitializeAsync(DatabaseKind kind, string installPath,
        string version, IProgress<(double Percent, string Message)> progress, CancellationToken cancellationToken)
    {
        var bin = Path.Combine(installPath, "bin");
        var data = Path.Combine(installPath, "data");
        if (!Directory.Exists(bin)) throw new Exception("未找到 bin 目录，无法初始化。");
        if (Directory.Exists(data) && Directory.EnumerateFileSystemEntries(data).Any())
            throw new Exception("数据目录已存在且非空，为避免破坏数据已跳过初始化。");

        Directory.CreateDirectory(data);
        var password = GeneratePassword();
        progress.Report((0, kind == DatabaseKind.MySQL
            ? "正在初始化 MySQL 数据目录…" : "正在初始化 PostgreSQL 数据目录…"));

        return kind == DatabaseKind.MySQL
            ? await InitMySqlAsync(bin, installPath, data, version, password, progress, cancellationToken)
            : await InitPostgreSqlAsync(bin, data, version, password, progress, cancellationToken);
    }

    private static async Task<DbCredentials> InitMySqlAsync(string bin, string baseDir, string data,
        string version, string password, IProgress<(double Percent, string Message)> progress,
        CancellationToken cancellationToken)
    {
        var mysqld = Path.Combine(bin, "mysqld.exe");
        var mysql = Path.Combine(bin, "mysql.exe");
        if (!File.Exists(mysqld)) throw new Exception("未找到 mysqld.exe，无法初始化。");

        // 1) 初始化数据目录（root 空密码）
        var initInfo = new ProcessStartInfo(mysqld)
        {
            WorkingDirectory = bin,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        initInfo.ArgumentList.Add("--initialize-insecure");
        initInfo.ArgumentList.Add("--datadir=" + data);
        initInfo.ArgumentList.Add("--basedir=" + baseDir);
        initInfo.ArgumentList.Add("--console");

        using (var init = Process.Start(initInfo)!)
        {
            var outTask = init.StandardOutput.ReadToEndAsync();
            var errTask = init.StandardError.ReadToEndAsync();
            await init.WaitForExitAsync(cancellationToken);
            if (init.ExitCode != 0)
            {
                var log = (await errTask) + (await outTask);
                throw new Exception("MySQL 数据目录初始化失败：\n" + Trim(log, 400));
            }
        }

        var result = new DbCredentials
        {
            Kind = DatabaseKind.MySQL,
            Version = version,
            InstallPath = baseDir,
            Port = "3306",
            Username = "root",
            Password = "",
            Database = "mysql",
            Note = "root 当前为空密码，请尽快手动设置。启动命令：bin\\mysqld --console",
        };

        if (!File.Exists(mysql)) return result;

        // 2) 临时启动服务，设置 root 密码（尽力而为，失败不影响安装）
        var port = GetFreePort();
        var serverInfo = new ProcessStartInfo(mysqld)
        {
            WorkingDirectory = bin,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        serverInfo.ArgumentList.Add("--datadir=" + data);
        serverInfo.ArgumentList.Add("--basedir=" + baseDir);
        serverInfo.ArgumentList.Add("--port=" + port);
        serverInfo.ArgumentList.Add("--bind-address=127.0.0.1");
        serverInfo.ArgumentList.Add("--skip-name-resolve");
        serverInfo.ArgumentList.Add("--console");

        var server = Process.Start(serverInfo);
        if (server == null) return result;
        try
        {
            var ready = await WaitForPortAsync(port, TimeSpan.FromSeconds(40), cancellationToken);
            if (!ready)
            {
                result.Note = "临时服务启动超时，密码未设置。可用空密码 root 登录后执行 " +
                              "ALTER USER 'root'@'localhost' IDENTIFIED BY '你的密码';";
                return result;
            }

            progress.Report((0.6, "正在设置 MySQL root 密码…"));
            var sql = $"ALTER USER 'root'@'localhost' IDENTIFIED BY '{password}'; FLUSH PRIVILEGES;";
            var cliInfo = new ProcessStartInfo(mysql)
            {
                WorkingDirectory = bin,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            cliInfo.ArgumentList.Add("-h"); cliInfo.ArgumentList.Add("127.0.0.1");
            cliInfo.ArgumentList.Add("-P"); cliInfo.ArgumentList.Add(port.ToString());
            cliInfo.ArgumentList.Add("-u"); cliInfo.ArgumentList.Add("root");
            cliInfo.ArgumentList.Add("--execute=" + sql);

            using var cli = Process.Start(cliInfo)!;
            var cout = await cli.StandardOutput.ReadToEndAsync();
            var cerr = await cli.StandardError.ReadToEndAsync();
            await cli.WaitForExitAsync(cancellationToken);
            if (cli.ExitCode == 0)
            {
                result.Password = password;
                result.Note = "首次启动：bin\\mysqld --console；客户端连接：bin\\mysql -u root -p";
            }
            else
            {
                result.Note = "自动设置密码失败（" + Trim(cerr.Trim(), 150) +
                              "）。可用空密码 root 登录后手动执行 ALTER USER 设置密码。";
            }
        }
        finally
        {
            try { if (!server.HasExited) server.Kill(entireProcessTree: true); } catch { }
            try { server.Dispose(); } catch { }
        }
        return result;
    }

    private static async Task<DbCredentials> InitPostgreSqlAsync(string bin, string data,
        string version, string password, IProgress<(double Percent, string Message)> progress,
        CancellationToken cancellationToken)
    {
        var initdb = Path.Combine(bin, "initdb.exe");
        if (!File.Exists(initdb)) throw new Exception("未找到 initdb.exe，无法初始化。");

        var pwFile = Path.Combine(Path.GetTempPath(), "rm_pg_pw_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(pwFile, password + "\n", new UTF8Encoding(false));
        try
        {
            var psi = new ProcessStartInfo(initdb)
            {
                WorkingDirectory = bin,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-D"); psi.ArgumentList.Add(data);
            psi.ArgumentList.Add("-U"); psi.ArgumentList.Add("postgres");
            psi.ArgumentList.Add("-E"); psi.ArgumentList.Add("UTF8");
            psi.ArgumentList.Add("--auth-local=trust");
            psi.ArgumentList.Add("--auth-host=scram-sha-256");
            psi.ArgumentList.Add("--pwfile"); psi.ArgumentList.Add(pwFile);
            psi.ArgumentList.Add("--no-instructions");

            using var proc = Process.Start(psi)!;
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync(cancellationToken);
            if (proc.ExitCode != 0)
            {
                var log = (await errTask) + (await outTask);
                throw new Exception("PostgreSQL 数据目录初始化失败：\n" + Trim(log, 400));
            }

            progress.Report((0.7, "PostgreSQL 数据目录初始化完成"));
            return new DbCredentials
            {
                Kind = DatabaseKind.PostgreSQL,
                Version = version,
                InstallPath = Path.GetDirectoryName(bin)!,
                Port = "5432",
                Username = "postgres",
                Password = password,
                Database = "postgres",
                Note = "首次启动：bin\\pg_ctl -D data start；客户端连接：bin\\psql -U postgres",
            };
        }
        finally
        {
            try { File.Delete(pwFile); } catch { }
        }
    }

    public static void SaveCredentials(DbCredentials cred, string installPath)
    {
        var file = Path.Combine(installPath, "访问信息.txt");
        var text = "Runtime Manager 已自动生成数据库访问信息（作者 Yxx）\n" +
                   "========================================\n\n" + cred.Summary +
                   "\n\n首次使用请先启动服务，再用上面的账号密码连接。";
        File.WriteAllText(file, text, new UTF8Encoding(false));
    }

    public static DbCredentials? LoadCredentials(string installPath)
    {
        var file = Path.Combine(installPath, "访问信息.txt");
        if (!File.Exists(file)) return null;
        var cred = new DbCredentials { InstallPath = installPath };
        try
        {
            foreach (var raw in File.ReadAllLines(file, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.StartsWith("用户名：")) cred.Username = line[4..].Trim();
                else if (line.StartsWith("密码：")) cred.Password = line[3..].Trim();
                else if (line.StartsWith("端口：")) cred.Port = line[3..].Trim();
            }
        }
        catch { return null; }
        return cred;
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<bool> WaitForPortAsync(int port, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var client = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(800);
                await client.ConnectAsync("127.0.0.1", port, cts.Token);
                if (client.Connected) return true;
            }
            catch { }
            await Task.Delay(700, ct);
        }
        return false;
    }

    private static string Trim(string text, int max) =>
        string.IsNullOrEmpty(text) ? "(无输出)" : (text.Length <= max ? text : text[..max] + "…");
}
