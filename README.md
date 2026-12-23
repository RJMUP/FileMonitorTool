# FileMonitorTool

一个 .NET 10 Windows 服务工具：监控源目录文件变化，只记录变化文件所在的文件夹（持久化到磁盘，重启不丢），
再按可配置间隔定时比对备份这些文件夹，并在备份后校验文件个数与大小总和，保证备份目录与源目录一致。
忽略规则只在备份环节生效；源文件删除后，备份目录中的对应文件也会同步清理。

## 快速开始

1. 编辑 config.json，设置 WatchFolder（源）与 BackupFolder（备份）
2. 发布并注册为 Windows 服务（见下方"安装步骤"），开机自动运行

## 主要功能

* 实时监控：基于 FileSystemWatcher 监听文件创建/修改/重命名/删除
* 变化记录：文件变化只记录其**直接父文件夹**到 `pending-folders.txt`（持久化，关机/重启不遗漏）；目录自身 Changed 事件（内部文件变化引起）跳过，上级文件夹不加入；文件夹天然去重
* 忽略规则：仅在备份环节使用（正则，整路径 + 逐路径段匹配），监控环节不丢弃任何事件
* 定时比对：按 `BackupIntervalMinutes`（默认 5 分钟）比对备份待备份文件夹，新增/更新变化文件，并同步清理源目录中已删除的文件
* 备份校验：每个文件夹备份完成后校验文件个数与大小总和（不含文件夹），结果写入日志
* 属性保留：备份文件保留原始文件属性（最后修改时间、创建时间、最后访问时间、只读/隐藏等）
* 同步删除：源文件删除后，备份目录中的对应文件在下一轮比对时一并清理，保持两边一致
* 日志插件：基于 Serilog，按天 + 按文件大小滚动，自动清理超期日志

## 使用教程

### 第 1 步：环境准备

* 安装 .NET 10 SDK（`dotnet --info` 可查看版本）
* 确认源目录存在（如 `D:\Work\Project`），备份目录可以不存在，程序会自动创建

### 第 2 步：修改配置

编辑项目根目录下的 `config.json`，至少修改以下两项：

```json
{
  "WatchFolder": "D:\\Work\\Project",
  "BackupFolder": "E:\\Backup\\Project"
}
```

> 注意：JSON 中 Windows 路径的反斜杠需要写成 `\\`。

### 第 3 步：发布并注册为 Windows 服务

以管理员身份运行 PowerShell：

```powershell
# 1. 编辑项目根目录的 config.json（发布时会自动复制到 publish 目录）
# 2. 发布程序
dotnet publish -c Release -r win-x64 --self-contained false -o publish

# 3. 创建服务（开机自动启动）
sc.exe create FileMonitorTool binPath= "\"D:\Apps\FileMonitorTool\publish\FileMonitorTool.exe\"" start= auto DisplayName= "File Monitor Backup Tool"

# 4. 设置服务描述（services.msc 的"描述"列显示）
sc.exe description FileMonitorTool "监控源目录文件变化并定时比对备份，同步删除、校验文件数量与大小，支持日志自动清理。"

# 5. 启动服务
sc.exe start FileMonitorTool
```

### 第 4 步：验证备份效果

在源目录中新建或修改任意文件（如 `a.txt`），查看日志 `logs\yyyyMMdd.log`：

```
2026-11-27 10:00:00 [INF] [待备份] D:\Work\Project（由 Created: D:\Work\Project\a.txt 触发）
...
2026-11-27 10:05:00 [INF] [比对备份] === 开始，待处理文件夹 1 个 ===
2026-11-27 10:05:00 [INF] [已备份] D:\Work\Project\a.txt -> E:\Backup\Project\a.txt
2026-11-27 10:05:00 [INF] [校验通过] D:\Work\Project：1 个文件，128 字节
2026-11-27 10:05:00 [INF] [比对备份] === 完成：扫描 1 个文件夹，新增/更新 1 个文件，清理已删除 0 个，失败 0 个，校验失败 0 个 ===
```

变化发生后不会立即复制，而是**等到下一个备份周期**（默认 5 分钟）统一比对；
待备份文件夹记录在 exe 同目录的 `pending-folders.txt`，关机重启后继续处理。

同时检查：

* 备份目录中出现了同样的文件（子目录结构保持一致）
* `logs/` 目录下生成了当天的日志文件
* 新建 `bin\test.dll` 或 `.git\config` 等命中忽略规则的文件，比对时不会备份，日志显示 `[忽略]`

### 第 5 步：验证同步删除

删除源目录中的 `a.txt`，该文件夹会被记录并在下个周期比对，
备份目录中的 `a.txt` 会被同步清理（日志 `[清理已删除]`），随后 `[校验通过]`。

### 常见场景配置

**场景 1：调整比对备份间隔**

```json
"BackupIntervalMinutes": 10
```

间隔越短，变化后进入备份的延迟越小；间隔越长，比对次数越少。

**场景 2：删除同步——保持备份与源目录一致**

无需任何配置，这是本工具的默认行为：源文件被删除后，备份目录中的对应文件
会在下一轮比对时同步清理，保证 `[校验通过]`。

**场景 3：只想备份某类文件**

```json
"Filter": "*.docx"
```

**场景 4：比对备份时包含子文件夹**

```json
"IncludeSubDirectories": true
```

默认 false：比对备份时只处理待备份文件夹本身的文件；监控始终递归所有子目录，
子文件夹内的文件变化会各自记录其直接父文件夹（因此默认配置不会遗漏子目录文件）

**场景 5：源文件被误删，从备份找回**

由于删除会同步清理备份，误删后需在下一个备份周期前尽快到备份目录按相同相对路径
复制回来；一旦下个周期比对完成，备份中的对应文件也会被清理。

### 常见问题（FAQ）

| 现象 | 原因与处理 |
|---|---|
| 启动即提示 `[警告] 源目录不存在` | 检查 WatchFolder 路径是否正确 |
| 文件改动频繁导致日志刷屏 | 正常现象：同一文件夹只记录一次，后续变化不再重复打日志 |
| 变化后没有立刻备份 | 设计如此：变化只记录文件夹，按 `BackupIntervalMinutes` 间隔统一比对备份 |
| 修改 config.json 后不生效 | 需重启服务（`sc.exe stop` 后 `sc.exe start`），配置只在启动时加载 |
| 忽略规则不生效 | 规则是正则表达式，注意转义（如 `\.` 表示点号）；目录规则用 `^目录名$` 命中任意层级同名目录；忽略规则只在备份环节生效 |
| 备份目录中源目录已删除的文件 | 下一轮比对时会自动清理（日志 `[清理已删除]`），以保持两边一致 |
| 日志出现 `[校验失败]` | 源文件夹与备份目录对应文件夹的文件个数或大小总和不一致；通常是备份期间文件正被其他程序写入导致，可等待下一轮比对或人工核对 |
| `pending-folders.txt` 内容很多 | 每个待比对文件夹一行；完成比对后自动清空（失败项保留），可手动查看哪些文件夹待处理 |
| 日志出现 `[监控异常]`（Error） | FileSystemWatcher 内部缓冲区溢出（已放大到 64KB），事件会成批丢失；频繁发生请考虑排除高频变动目录或缩短备份间隔 |

## Windows 服务管理

* 服务停止/系统关机时优雅退出：停止监控、等待队列消费完成、取消定时任务
* 日志始终写入 `logs/yyyyMMdd.log`，无人值守可追踪

```powershell
sc.exe query  FileMonitorTool   # 查看状态
sc.exe stop   FileMonitorTool   # 停止（修改 config.json 后也需重启服务）
sc.exe start  FileMonitorTool   # 启动
sc.exe delete FileMonitorTool   # 卸载
```

> 注意：`sc.exe` 的 `binPath=`、`start=` 等号后必须有空格；服务以 exe 所在目录为工作目录
> 读取 `config.json`（发布时自动从项目根目录复制过去，直接改 publish 目录里的那份后重启服务即可）。
> 服务以 SYSTEM 账户运行，映射的网络驱动器（如 Z:\）不可见，请使用本地路径或 UNC 路径。

## 配置说明

### 基础

* WatchFolder: 源目录
* BackupFolder: 备份目录
* IncludeSubDirectories: 备份比对时是否递归子文件夹（默认 false，只比对待备份文件夹本身；监控本身始终递归）
* Filter: 文件通配符（**默认 `*`**，匹配所有文件；注意 `*.*` 会漏掉无扩展名文件，且 `Renamed` 事件按旧文件名匹配——Office/Excel 保存时写无扩展名临时文件再重命名，会导致重命名事件被吞、文件更新无感知）
* IgnoreRules: 忽略规则（正则，忽略大小写），**仅在备份环节生效**；默认值与 .gitignore 对齐（bin/obj/logs/publish/dist/_verify*/.vs/.vscode/.idea、*.user、*.suo、*.tmp、`.*~$`、~$*、百度网盘上传临时配置等）

### 备份调度

* BackupIntervalMinutes: 比对备份间隔分钟数（默认 5），定时处理 `pending-folders.txt` 中记录的文件夹
* 待备份文件夹记录文件：`pending-folders.txt`（位于 exe 同目录，每行一个文件夹，重启后自动恢复，比对成功后清空、失败项保留）

### 服务

* 服务描述在安装时通过 `sc.exe description` 命令设置（见安装步骤第 4 步），程序内不包含该逻辑；
  随时可用 `sc.exe description FileMonitorTool "新描述"` 修改，立即生效、无需重启

### 日志

* LogFolder: 日志目录
* LogRetainDays: 日志保留天数，超过自动删除（默认 15）
* LogMaxFileSizeMB: 单个日志文件大小上限（MB），超过后新建文件滚动写入（默认 10）
* 日志文件命名：`log-yyyyMMdd.log`（按天）；超过大小后追加序号（如 `log-20261127_001.log`）
* 说明：保留天数按滚动文件数量清理，单日内频繁滚动会产生多个文件，实际保留时间可能短于配置值

## 文件结构

FileMonitorTool/

├── FileMonitorTool.csproj        # .NET 10 项目文件

├── Program.cs                    # 程序入口

├── config.json                   # 配置文件

├── README.md                     # 使用说明

├── Models/

│   └── MonitorConfig.cs          # 配置模型

└── Services/

    ├── ConfigService.cs          # 配置加载/保存

    ├── FileFilterService.cs      # 忽略规则过滤

    ├── LogService.cs             # 日志门面（Serilog：滚动文件+控制台+自动清理）

    ├── BackupService.cs          # 核心备份逻辑（按文件夹比对、同步删除、校验、属性保留）

    ├── FileWatcherService.cs     # 文件监控：事件回调中直接记录变化文件夹

    ├── PendingFolderStore.cs     # 待备份文件夹持久化存储（pending-folders.txt）

    ├── FileMonitorWorker.cs      # 托管服务：随服务生命周期启动/停止文件监控

    └── PendingBackupService.cs   # 定时比对备份服务（BackgroundService）
