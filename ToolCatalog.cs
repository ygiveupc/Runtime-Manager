using System;
using System.Collections.Generic;
using System.Linq;

namespace JdkManager;

/// <summary>常用工具目录：版本列表 + 下载链接规则（免安装 zip，解压即用）。</summary>
public static class ToolCatalog
{
    private const string MavenArchive = "https://archive.apache.org/dist/maven/maven-3";
    private const string MavenMirror = "https://mirrors.tuna.tsinghua.edu.cn/apache/maven/maven-3";
    private const string NginxBase = "https://nginx.org/download";
    private const string RedisProxy = "https://gh-proxy.com/https://github.com";
    private const string RedisOldProxy = "https://gh-proxy.com/https://github.com/tporadowski/redis/releases/download";
    private const string DbBase = "https://dbeaver.io/files";

    public static string DisplayName(ToolKind kind) => kind switch
    {
        ToolKind.Maven => "Maven",
        ToolKind.Redis => "Redis",
        ToolKind.Nginx => "Nginx",
        ToolKind.DBeaver => "DBeaver",
        _ => kind.ToString(),
    };

    public static List<ToolRelease> GetVersions(ToolKind kind) => kind switch
    {
        ToolKind.Maven => new[]
        {
            "3.9.16", "3.9.11", "3.9.9", "3.9.6", "3.8.8", "3.6.3"
        }.Select(v => new ToolRelease { Kind = kind, Version = v, Label = "Apache Maven " + v }).ToList(),

        ToolKind.Redis => new[]
        {
            "8.12.0", "7.4.0", "6.4.0"
        }.Select(v => new ToolRelease { Kind = kind, Version = v, Label = "Redis " + v + " (Windows)" }).ToList(),

        ToolKind.Nginx => new[]
        {
            "1.28.0", "1.27.5", "1.26.3", "1.24.0", "1.22.1"
        }.Select(v => new ToolRelease { Kind = kind, Version = v, Label = "Nginx " + v }).ToList(),

        ToolKind.DBeaver => new[]
        {
            "25.2.5", "24.3.5", "23.3.5"
        }.Select(v => new ToolRelease { Kind = kind, Version = v, Label = "DBeaver CE " + v }).ToList(),

        _ => new List<ToolRelease>(),
    };

    public static ToolAsset GetAsset(ToolKind kind, string version) => kind switch
    {
        ToolKind.Maven => new ToolAsset
        {
            Kind = kind,
            Version = version,
            FileName = $"apache-maven-{version}-bin.zip",
            Url = $"{MavenArchive}/{version}/binaries/apache-maven-{version}-bin.zip",
            MirrorUrl = $"{MavenMirror}/{version}/binaries/apache-maven-{version}-bin.zip",
            HomeVar = "MAVEN_HOME",
            BinRelative = "bin",
            ExeProbe = "mvn.cmd",
        },

        ToolKind.Redis => BuildRedisAsset(version),

        ToolKind.Nginx => new ToolAsset
        {
            Kind = kind,
            Version = version,
            FileName = $"nginx-{version}.zip",
            Url = $"{NginxBase}/nginx-{version}.zip",
            MirrorUrl = "",
            HomeVar = "NGINX_HOME",
            BinRelative = "",
            ExeProbe = "nginx.exe",
        },

        ToolKind.DBeaver => new ToolAsset
        {
            Kind = kind,
            Version = version,
            FileName = $"dbeaver-ce-{version}-win32.win32.x86_64.zip",
            Url = $"{DbBase}/{version}/dbeaver-ce-{version}-win32.win32.x86_64.zip",
            MirrorUrl = $"https://repo.huaweicloud.com/dbeaver/{version}/dbeaver-ce-{version}-win32.win32.x86_64.zip",
            HomeVar = "DBEAVER_HOME",
            BinRelative = "",
            ExeProbe = "dbeaver.exe",
        },

        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static ToolAsset BuildRedisAsset(string version)
    {
        // 新版 redis-windows (8.x) 与旧版 tporadowski (5.x) 文件名规则不同
        var modern = string.CompareOrdinal(version, "6.0.0") >= 0;
        var file = modern
            ? $"Redis-{version}-Windows-x64-msys2.zip"
            : $"Redis-x64-{version}.zip";
        var repo = modern ? "redis-windows/redis-windows" : "tporadowski/redis";
        var tag = modern ? version : "v" + version;
        var url = $"{RedisProxy}/{repo}/releases/download/{tag}/{file}";
        return new ToolAsset
        {
            Kind = ToolKind.Redis,
            Version = version,
            FileName = file,
            Url = url,
            MirrorUrl = url,
            HomeVar = "REDIS_HOME",
            BinRelative = "",
            ExeProbe = "redis-server.exe",
        };
    }

    public static string RootFolder(ToolKind kind) => kind switch
    {
        ToolKind.Maven => "maven",
        ToolKind.Redis => "redis",
        ToolKind.Nginx => "nginx",
        ToolKind.DBeaver => "dbeaver",
        _ => "tools",
    };

    public static string InstalledName(ToolKind kind, string version) => kind switch
    {
        ToolKind.Maven => $"apache-maven-{version}",
        ToolKind.Redis => $"redis-{version}",
        ToolKind.Nginx => $"nginx-{version}",
        ToolKind.DBeaver => $"dbeaver-{version}",
        _ => $"{kind}-{version}",
    };
}
