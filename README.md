# Runtime Manager

一个美观易用的 Windows 运行时与开发工具管理套件 — JDK、Node.js、MySQL、PostgreSQL 以及 Maven / Redis / Nginx / DBeaver，一键切换、下载、自动配置。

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
- **自动初始化数据目录并生成随机密码**，安装完成后弹窗显示用户名 / 密码 / 端口，并可一键复制；密码同时存到安装目录的「访问信息.txt」
- **访问信息窗口与主界面同款蓝紫渐变卡片风格**，每个连接参数（主机 / 端口 / 用户名 / 密码 / 默认库 / 安装目录）均可单独复制，也可一键复制全部
- **一键启动 / 连接数据库**：窗口内实时检测服务端口状态，点「启动服务」可拉起 mysqld / pg_ctl，点「连接数据库」自动打开命令行客户端并带出账号密码（密码经环境变量传递，不出现在命令行）
- **内置修改密码 SQL**：按 MySQL / PostgreSQL 自动生成 `ALTER USER` 语句，替换新密码后粘贴到客户端即可执行
- 每个版本卡片提供「初始化」按钮，可对已安装但未初始化的版本补做初始化
- 安全卸载：与 JDK/Node 一致，移入回收站并清理环境变量；卸载前提示备份数据目录
- **一键启动 / 停止服务**：每个数据库卡片上有「▶ 启动服务 / ⏹ 停止服务」按钮（按服务当前状态切换），并显示「● 服务运行中」状态徽章；启动走 `mysqld` / `pg_ctl`，停止走 `mysqladmin` / `pg_ctl` 优雅停止，失败才结束对应进程
- **卸载正在使用的版本**：可选择先停止数据库服务再卸载，无需先切换到其他版本
- **访问信息窗口也能启停服务**：除列表卡片外，访问信息弹窗内同样提供启动 / 停止服务与连接数据库按钮

### 🧰 工具箱（Java 开发常用工具）
- 统一管理 **Maven / Redis / Nginx / DBeaver**，每个工具有独立子标签
- 自动扫描本机已安装版本，一键切换对应 HOME 变量（`MAVEN_HOME` / `REDIS_HOME` / `NGINX_HOME` / `DBEAVER_HOME`）与 PATH
- 在线下载免安装 zip：Maven（清华镜像 / Apache 官方）、Redis Windows 版（GitHub 代理加速）、Nginx（nginx.org 官方）、DBeaver CE（华为云镜像 / 官方）
- 解压安装到 `~\.tools`，带进度显示；可选装完自动配置环境变量
- **Maven 专属配置**：安装完成后自动生成 `~\.m2\settings.xml`，配置阿里云公共仓库镜像（`https://maven.aliyun.com/repository/public`，仅镜像 central）与本地仓库（`~\.m2\repository`），并在弹窗中明确告知配置结果；已安装的 Maven 也可在卡片点「配置镜像」随时配置或更新
- Maven 配置采用「备份 + 合并」策略：已有 `settings.xml` 会先备份再合入新配置，保留你原有的 servers / proxies / 其他镜像等自定义内容
- **下载可停止，安装不可停止**：下载阶段可随时点「停止下载」（不留下半成品文件）；进入解压安装后按钮禁用，避免目录残留
- **Redis / Nginx 一键启动 / 停止**：安装卡片上直接操作，按钮按状态在「▶ 启动 / ⏹ 停止」间切换，带运行状态徽章；只结束属于该安装目录的进程，不误伤其他实例
- **进程检测兼容 32/64 位**：用 `QueryFullProcessImageName` 读取映像路径，解决 64 位程序检测 32 位 nginx 进程时匹配失败的问题；启动失败会给出进程输出、错误日志与端口占用等诊断信息
- **启动参数兼容 msys2 / 空目录自愈**：Redis 8.x（msys2 构建）传相对路径 `redis.conf`，避免绝对路径被误拼导致 `can't open config file`；nginx 启动前自动补齐 `logs/`、`temp/` 等空目录并修改解压器保留目录条目，避免 `could not open error log file` / `CreateDirectory() failed`，已安装的旧版本也无需重装
- **切换子标签互不干扰**：每个工具标签独立保存进度与状态，下载 Maven 时切到 Redis 不会串页
- 安全卸载：移入回收站并清理对应 HOME 与 PATH 条目
- 右侧面板小提示给出各工具的启动命令（如 `nginx`、`redis-server.exe`、`dbeaver.exe`）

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
- 免安装工具的统一抽象：`ToolCatalog`（版本与源规则）/ `ToolScanner` / `ToolDownloader` / `ToolPanel`
