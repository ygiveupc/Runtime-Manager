# Runtime Manager

一个美观易用的 Windows 运行时版本管理工具 — JDK、Node.js、MySQL、PostgreSQL 一键切换、下载、自动配置。

**作者：Yxx**

## 功能

### ☕ JDK
- 自动扫描本机已安装的 JDK（Oracle JDK / Azul Zulu / Eclipse Temurin / Amazon Corretto / Microsoft OpenJDK 等），自动排除 JRE
- 一键切换 `JAVA_HOME`，自动更新用户 `PATH` 并广播环境变量变更
- 在线下载 JDK 8 ~ 25（Eclipse Temurin / Adoptium 官方发行版），清华镜像优先，失败自动回退官方源
- 支持 x64 / ARM64 架构
- 安全卸载：目录移入回收站（可恢复），并清理 PATH / 自定义路径记录；当前使用中的版本会被阻止卸载

### ⬢ Node.js
- 自动扫描本机 Node.js（官方安装 / nvm / Volta / DevEco 内置等）
- 一键切换 `NODE_HOME` 与用户 `PATH`
- 在线下载 Node.js 14 ~ 26，LTS 长期支持版优先，淘宝镜像优先，失败自动回退官方源
- 从 nodejs.org 拉取 `SHASUMS256.txt` 做 SHA256 完整性校验
- 安全卸载：同样移入回收站并清理残留配置

### 🗄 数据库（MySQL / PostgreSQL）
- 自动扫描本机已安装的 MySQL / PostgreSQL（含 `C:\Program Files\MySQL`、`PostgreSQL` 等目录）
- 一键切换 `MYSQL_HOME` / `PG_HOME` 与用户 `PATH`
- 在线下载 MySQL 官方免安装 zip（8.4 / 8.0 / 5.7，官方源 + 华为云镜像回退）
- 在线下载 PostgreSQL binaries zip（15 ~ 19，从 postgresql.org 版本接口动态获取），带 SHA256 校验
- 解压安装到 `~\.databases`，可选装完自动配置环境变量
- 安全卸载：与 JDK/Node 一致，移入回收站并清理环境变量；卸载前提示备份数据目录

### ⚙ 环境检测与修复
- 一键诊断 `JAVA_HOME` / `NODE_HOME` 是否有效、PATH 条目是否重复 / 失效 / 无法展开
- 检测 PATH 注册表类型（`REG_EXPAND_SZ`），修复 `%JAVA_HOME%\bin` 不展开导致 cmd 找不到 `java` 的问题
- 同时覆盖数据库的 `MYSQL_HOME` / `PG_HOME` 与 PATH 条目诊断
- 可选择修复目标版本，清理残留条目后按正确类型重建配置

### 通用
- 下载带进度显示、SHA256 校验、自动解压安装，可选装完直接切换
- 支持添加自定义安装目录
- 单文件 exe，无需安装

## 构建

需要 .NET 10 SDK（Windows）。

```bash
dotnet publish JdkManager.csproj -c Release -r win-x64 \
  --self-contained false -p:PublishSingleFile=true -p:DebugType=None
```

生成的单文件 exe 位于 `publish/Runtime Manager.exe`。

> 运行需要 .NET 10 Desktop Runtime。窗口图标使用 Pack URI
> `pack://application:,,,/app.ico` 并声明为 `Resource`，单文件发布下不要用相对路径。

## 技术栈

- .NET 10 / WPF（C#）
- Adoptium API（JDK 版本与下载源）
- Node.js dist API（Node 版本、校验值）
- 图标：`app.ico`（蓝紫渐变 + 白色 R）
