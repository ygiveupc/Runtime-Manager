# JDK Manager

一个美观易用的 Windows JDK 版本管理工具 — 随时切换、下载、自动配置 JDK。

**作者：Yxx**

## 功能

- 自动扫描本机已安装的 JDK（Oracle JDK / Azul Zulu / Eclipse Temurin / Amazon Corretto / Microsoft OpenJDK 等）
- 一键切换 `JAVA_HOME`，自动更新用户 `PATH` 并广播环境变量变更（新开的终端 / IDE 立即生效）
- 在线下载 JDK 8 ~ 25（Eclipse Temurin / Adoptium 官方发行版），默认清华镜像加速，失败自动回退官方源
- 下载带进度显示、SHA256 完整性校验、自动解压安装，可选装完直接切换
- 支持 x64 / ARM64 架构，支持添加自定义 JDK 目录
- 单文件 exe，无需安装

## 构建

需要 .NET 10 SDK（Windows）。

```bash
dotnet publish JdkManager.csproj -c Release -r win-x64 \
  --self-contained false -p:PublishSingleFile=true -p:DebugType=None
```

生成的单文件 exe 位于 `publish/JdkManager.exe`。

> 运行需要 .NET 10 Desktop Runtime。修改窗口图标时请使用 Pack URI
> `pack://application:,,,/app.ico` 并将图标声明为 `Resource`，
> 单文件发布下不要使用相对路径，否则启动会崩溃。

## 技术栈

- .NET 10 / WPF（C#）
- Adoptium API（JDK 版本与下载源）
- 图标位于 `app.ico`（蓝紫渐变 + 白色 J）
