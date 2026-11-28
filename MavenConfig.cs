using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace JdkManager;

/// <summary>
/// Maven 用户级配置：把阿里云公共仓库镜像与本地仓库写入 ~/.m2/settings.xml。
/// 已有配置会先备份再合并（保留 servers / proxies / profiles 等），不粗暴覆盖。
/// </summary>
public static class MavenConfig
{
    private const string MirrorId = "aliyunmaven";
    private const string MirrorName = "阿里云公共仓库";
    private const string MirrorUrl = "https://maven.aliyun.com/repository/public";
    private const string MirrorOf = "central";

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".m2", "settings.xml");

    public static string LocalRepository => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".m2", "repository");

    /// <summary>确保配置完成。返回 (是否成功, 结果说明, 备份路径)。</summary>
    public static (bool Success, string Message, string BackupPath) EnsureConfigured()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            Directory.CreateDirectory(LocalRepository);

            var backupPath = "";
            XDocument doc;
            if (File.Exists(SettingsPath))
            {
                backupPath = SettingsPath + ".bak." + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(SettingsPath, backupPath, true);
                try
                {
                    doc = XDocument.Load(SettingsPath, LoadOptions.PreserveWhitespace);
                    if (doc.Root == null) doc = NewDocument();
                }
                catch
                {
                    // 原文件不是合法 XML：已备份，用新文档替换
                    doc = NewDocument();
                }
            }
            else
            {
                doc = NewDocument();
            }

            var root = doc.Root!;
            XNamespace ns = root.Name.Namespace;

            // 1) 本地仓库
            var localRepo = root.Element(ns + "localRepository");
            if (localRepo == null)
                root.AddFirst(new XElement(ns + "localRepository", LocalRepository));
            else
                localRepo.Value = LocalRepository;

            // 2) 阿里云镜像（保留其他镜像，只更新/新增 aliyunmaven）
            var mirrors = root.Element(ns + "mirrors");
            if (mirrors == null)
            {
                mirrors = new XElement(ns + "mirrors");
                root.Add(mirrors);
            }
            var mirror = mirrors.Elements(ns + "mirror")
                .FirstOrDefault(m => string.Equals((string?)m.Element(ns + "id"), MirrorId, StringComparison.OrdinalIgnoreCase));
            if (mirror == null)
            {
                mirror = new XElement(ns + "mirror");
                mirrors.Add(mirror);
            }
            SetChild(mirror, ns, "id", MirrorId);
            SetChild(mirror, ns, "name", MirrorName);
            SetChild(mirror, ns, "url", MirrorUrl);
            SetChild(mirror, ns, "mirrorOf", MirrorOf);

            // 用 UTF-8 无 BOM 保存，避免部分 Maven 版本解析告警
            var settings = new System.Xml.XmlWriterSettings
            {
                Encoding = new System.Text.UTF8Encoding(false),
                Indent = true,
            };
            using (var writer = System.Xml.XmlWriter.Create(SettingsPath, settings))
            {
                doc.Save(writer);
            }

            var message =
                $"Maven 用户配置已就绪：\n" +
                $"· 镜像：阿里云公共仓库（{MirrorUrl}）\n" +
                $"· 镜像范围：{MirrorOf}（中央仓库走阿里云，其他仓库不受影响）\n" +
                $"· 本地仓库：{LocalRepository}\n" +
                $"· 配置文件：{SettingsPath}" +
                (string.IsNullOrEmpty(backupPath) ? "" : $"\n· 原配置已备份：{backupPath}");
            return (true, message, backupPath);
        }
        catch (Exception ex)
        {
            return (false, "Maven 配置失败：" + ex.Message, "");
        }
    }

    private static XDocument NewDocument()
    {
        XNamespace ns = "http://maven.apache.org/SETTINGS/1.0.0";
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        return new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(ns + "settings",
                new XAttribute(XNamespace.Xmlns + "xsi", xsi.NamespaceName),
                new XAttribute(xsi + "schemaLocation",
                    "http://maven.apache.org/SETTINGS/1.0.0 https://maven.apache.org/xsd/settings-1.0.0.xsd"),
                new XComment("由 Runtime Manager 自动生成（作者 Yxx）"),
                new XElement(ns + "localRepository", LocalRepository),
                new XElement(ns + "mirrors",
                    new XElement(ns + "mirror",
                        new XElement(ns + "id", MirrorId),
                        new XElement(ns + "name", MirrorName),
                        new XElement(ns + "url", MirrorUrl),
                        new XElement(ns + "mirrorOf", MirrorOf)))));
    }

    private static void SetChild(XElement parent, XNamespace ns, string name, string value)
    {
        var child = parent.Element(ns + name);
        if (child == null) parent.Add(new XElement(ns + name, value));
        else child.Value = value;
    }
}
