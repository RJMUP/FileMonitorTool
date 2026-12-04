using System;
using System.IO;
using FileMonitorTool.Models;

namespace FileMonitorTool.Services
{
    public class FileWatcherService
    {
        private readonly PendingFolderStore _store;
        private readonly FileFilterService _filter;
        private FileSystemWatcher _watcher;

        public FileWatcherService(MonitorConfig config, PendingFolderStore store, FileFilterService filter)
        {
            _store = store;
            _filter = filter;
            _watcher = new FileSystemWatcher
            {
                Path = config.WatchFolder,
                // 监控必须递归所有子目录：否则子文件夹内的文件变化无法感知。
                // IncludeSubDirectories 配置只控制备份比对时是否递归子文件夹。
                IncludeSubdirectories = true,

                // Filter 默认 "*" 而非 "*.*"：
                // 1) *.* 只匹配带扩展名的文件，漏掉无扩展名文件；
                // 2) Renamed 事件按"旧文件名"匹配 Filter，Office/Excel 保存时
                //    写无扩展名临时文件再重命名回原名，旧名不匹配 *.* 会导致事件被吞
                Filter = string.IsNullOrEmpty(config.Filter) ? "*" : config.Filter,

                // 内部缓冲区放大到 64KB（默认 4KB），批量变动时避免事件溢出丢失
                InternalBufferSize = 64 * 1024,
                EnableRaisingEvents = true,
                NotifyFilter = NotifyFilters.FileName

                             | NotifyFilters.DirectoryName
                             | NotifyFilters.LastWrite
                             | NotifyFilters.Size
            };
        }

        public void Start()
        {
            _watcher.Created += OnChange;
            _watcher.Changed += OnChange;
            _watcher.Renamed += (s, e) => RecordFolder(e.FullPath, e.ChangeType);

            // 缓冲区溢出等内部错误：事件会成批丢失，必须留痕
            _watcher.Error += (s, e) =>
                LogService.Error($"[监控异常] {e.GetException().Message}（事件可能丢失，建议重启服务）");

            LogService.Info($"监控已启动: {_watcher.Path}");
            LogService.Info($"监控过滤器: {_watcher.Filter}");
            LogService.Info($"忽略规则数: {_filter.RuleCount}（仅在备份环节生效）");
        }

        private void OnChange(object sender, FileSystemEventArgs e)
            => RecordFolder(e.FullPath, e.ChangeType);

        /// <summary>记录变化文件所在的直接父文件夹（无队列，监控回调中直接记录）</summary>
        private void RecordFolder(string fullPath, WatcherChangeTypes changeType)
        {
            try
            {
                // 删除事件不触发备份（备份目录只增改不删）
                if (changeType == WatcherChangeTypes.Deleted) return;

                string? folder;
                if (Directory.Exists(fullPath))
                {
                    // 目录自身 Changed 是内部文件变化引起的，
                    // 文件事件会各自记录其直接父文件夹，无需把父目录加入列表
                    if (changeType == WatcherChangeTypes.Changed) return;
                    // 目录新建/重命名：记录该目录本身
                    folder = fullPath;
                }
                else
                {
                    // 文件事件：只记录直接父文件夹
                    folder = Path.GetDirectoryName(fullPath);
                }

                if (string.IsNullOrEmpty(folder)) return;

                if (_store.Add(folder))
                    LogService.Info($"[待备份] {folder}（由 {changeType}: {fullPath} 触发）");
            }
            catch (Exception ex)
            {
                LogService.Error($"记录 {fullPath} 失败: {ex.Message}");
            }
        }

        public void Stop() => _watcher?.Dispose();
    }
}
