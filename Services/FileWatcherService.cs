using System;
using System.IO;
using FileMonitorTool.Models;

namespace FileMonitorTool.Services
{
    public class FileWatcherService
    {
        private readonly UploadQueueService _queue;
        private readonly FileFilterService _filter;
        private FileSystemWatcher _watcher;

        public FileWatcherService(MonitorConfig config, UploadQueueService queue, FileFilterService filter)
        {
            _queue = queue;
            _filter = filter;
            _watcher = new FileSystemWatcher
            {
                Path = config.WatchFolder,
                IncludeSubdirectories = config.IncludeSubDirectories,

                // Filter 默认 "*" 而非 "*.*"：
                // 1) *.* 只匹配带扩展名的文件，漏掉无扩展名文件；
                // 2) Renamed 事件按"旧文件名"匹配 Filter，Office/Excel 保存时
                //    写无扩展名临时文件再重命名回原名，旧名不匹配 *.* 会导致事件被吞
                Filter = string.IsNullOrEmpty(config.Filter) ? "*" : config.Filter,

                // 内部缓冲区放大到 64KB（默认 4KB），批量复制大量文件时避免事件溢出丢失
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
            _watcher.Renamed += (s, e) => _ = _queue.EnqueueAsync(e.FullPath, e.ChangeType);
            _watcher.Deleted += (s, e) => _ = _queue.EnqueueAsync(e.FullPath, WatcherChangeTypes.Deleted);

            // 缓冲区溢出等内部错误：事件会成批丢失，必须留痕
            _watcher.Error += (s, e) =>
                LogService.Error($"[监控异常] {e.GetException().Message}（事件可能丢失，建议重启服务；"
                                 + "如频繁发生可开启定时备份兜底）");

            LogService.Info($"监控已启动: {_watcher.Path}");
            LogService.Info($"监控过滤器: {_watcher.Filter}");
            LogService.Info($"忽略规则数: {_filter.RuleCount}");
        }

        private void OnChange(object sender, FileSystemEventArgs e)
            => _ = _queue.EnqueueAsync(e.FullPath, e.ChangeType);
        public void Stop() => _watcher?.Dispose();
    }
}
