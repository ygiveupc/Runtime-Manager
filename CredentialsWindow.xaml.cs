using System.Windows;

namespace JdkManager;

public partial class CredentialsWindow : Window
{
    private readonly DbCredentials _cred;

    public CredentialsWindow(DbCredentials cred, string? title = null)
    {
        InitializeComponent();
        _cred = cred;
        TitleText.Text = title ?? $"{cred.Summary.Split('\n')[0]} 访问信息";
        InfoBox.Text = cred.Summary;
        HintText.Text = cred.Kind == DatabaseKind.MySQL
            ? "首次使用请先启动：bin\\mysqld --console，再用下面的账号密码连接。"
            : "首次使用请先启动：bin\\pg_ctl -D data start，再用下面的账号密码连接。";
        Loaded += (_, _) => InfoBox.Focus();
    }

    private void CopyAll_Click(object sender, RoutedEventArgs e)
    {
        Copy(InfoBox.Text, "已复制全部信息");
    }

    private void CopyPassword_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_cred.Password))
        {
            CopiedText.Text = "当前为空密码";
            return;
        }
        Copy(_cred.Password, "已复制密码");
    }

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
            // 剪贴板可能被其他程序占用，回退为选中文本让用户手动 Ctrl+C
            InfoBox.SelectAll();
            InfoBox.Focus();
            CopiedText.Text = "已全选，请按 Ctrl+C 复制";
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
