using System.Collections.ObjectModel;
using System.Windows;

namespace JdkManager;

public partial class EnvFixWindow : Window
{
    private readonly ObservableCollection<EnvIssue> _issues = new();
    private readonly IReadOnlyList<JdkInfo> _jdks;
    private readonly IReadOnlyList<NodeInfo> _nodes;
    private readonly IReadOnlyList<DatabaseInfo> _mySqls;
    private readonly IReadOnlyList<DatabaseInfo> _pgs;

    public EnvFixWindow(IReadOnlyList<JdkInfo> jdks, IReadOnlyList<NodeInfo> nodes,
        IReadOnlyList<DatabaseInfo> mySqls, IReadOnlyList<DatabaseInfo> pgs)
    {
        InitializeComponent();
        _jdks = jdks;
        _nodes = nodes;
        _mySqls = mySqls;
        _pgs = pgs;

        IssueList.ItemsSource = _issues;
        JdkTargetCombo.ItemsSource = _jdks;
        NodeTargetCombo.ItemsSource = _nodes;
        MySqlTargetCombo.ItemsSource = _mySqls;
        PgTargetCombo.ItemsSource = _pgs;
        JdkTargetCombo.SelectedItem = jdks.FirstOrDefault(j => j.IsActive) ?? jdks.FirstOrDefault();
        NodeTargetCombo.SelectedItem = nodes.FirstOrDefault(n => n.IsActive) ?? nodes.FirstOrDefault();
        MySqlTargetCombo.SelectedItem = mySqls.FirstOrDefault(d => d.IsActive) ?? mySqls.FirstOrDefault();
        PgTargetCombo.SelectedItem = pgs.FirstOrDefault(d => d.IsActive) ?? pgs.FirstOrDefault();
        UseJdkCheck.IsChecked = jdks.Count > 0;
        UseNodeCheck.IsChecked = nodes.Count > 0;
        UseMySqlCheck.IsChecked = mySqls.Count > 0;
        UsePgCheck.IsChecked = pgs.Count > 0;

        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        _issues.Clear();
        foreach (var issue in EnvDiagnostics.Diagnose(_jdks, _nodes, _mySqls, _pgs))
            _issues.Add(issue);

        var errors = _issues.Count(i => i.Level == "error");
        var warns = _issues.Count(i => i.Level == "warn");
        SummaryText.Text = errors > 0
            ? $"发现 {errors} 个错误、{warns} 个警告，建议点击“一键修复”。"
            : warns > 0
                ? $"发现 {warns} 个警告，基础环境可用，可选择修复。"
                : "环境配置正常，无需修复。";
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Fix_Click(object sender, RoutedEventArgs e)
    {
        if (UseJdkCheck.IsChecked == true && JdkTargetCombo.SelectedItem is not JdkInfo jdk)
        {
            MessageBox.Show("请选择一个 JDK 版本，或取消勾选“修复 JDK 环境”。",
                "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (UseNodeCheck.IsChecked == true && NodeTargetCombo.SelectedItem is not NodeInfo)
        {
            MessageBox.Show("请选择一个 Node.js 版本，或取消勾选“修复 Node.js 环境”。",
                "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (UseMySqlCheck.IsChecked == true && MySqlTargetCombo.SelectedItem is not DatabaseInfo)
        {
            MessageBox.Show("请选择一个 MySQL 版本，或取消勾选“修复 MySQL 环境”。",
                "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (UsePgCheck.IsChecked == true && PgTargetCombo.SelectedItem is not DatabaseInfo)
        {
            MessageBox.Show("请选择一个 PostgreSQL 版本，或取消勾选“修复 PostgreSQL 环境”。",
                "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            "将清理 PATH 中重复 / 失效 / 无法展开的条目，并按所选版本重建各运行时的 HOME 与 PATH。\n\n继续修复？",
            "一键修复环境", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            var jdkPath = UseJdkCheck.IsChecked == true ? (JdkTargetCombo.SelectedItem as JdkInfo)?.Path : null;
            var nodePath = UseNodeCheck.IsChecked == true ? (NodeTargetCombo.SelectedItem as NodeInfo)?.Path : null;
            var mySqlPath = UseMySqlCheck.IsChecked == true ? (MySqlTargetCombo.SelectedItem as DatabaseInfo)?.Path : null;
            var pgPath = UsePgCheck.IsChecked == true ? (PgTargetCombo.SelectedItem as DatabaseInfo)?.Path : null;
            var result = EnvDiagnostics.Fix(jdkPath, nodePath, _jdks, _nodes, mySqlPath, pgPath, _mySqls, _pgs);
            Refresh();
            MessageBox.Show(result, "修复完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("修复失败：\n" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
