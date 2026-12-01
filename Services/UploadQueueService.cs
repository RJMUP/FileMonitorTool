using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Channels;
using System.Threading.Tasks;
using FileMonitorTool.Models;

namespace FileMonitorTool.Services
{
    public class QueueItem
    {
        public string FullPath { get; set; } = string.Empty;
        public WatcherChangeTypes ChangeType { get; set; }
    }

    public class UploadQueueService
    {
        private readonly Channel<QueueItem> _queue;
        private readonly ConcurrentDictionary<string, DateTime> _recent;
        private readonly TimeSpan _debounce;
        private readonly BackupService _backup;
        private readonly FileFilterService _filter;

        private DateTime _lastCleanTime = DateTime.MinValue;

        public UploadQueueService(MonitorConfig config, BackupService backup, FileFilterService filter)
        {
            _backup = backup;
            _filter = filter;
            _debounce = TimeSpan.FromMilliseconds(config.WatchDebounceMs);
            _queue = Channel.CreateBounded<QueueItem>(new BoundedChannelOptions(config.MaxQueueSize)
            {
                FullMode = BoundedChannelFullMode.Wait
            });
            _recent = new ConcurrentDictionary<string, DateTime>();
        }

        public async Task<bool> EnqueueAsync(string fullPath, WatcherChangeTypes changeType)
        {
            // 忽略规则在入队前过滤，避免无谓入队与复制
            if (_filter.IsIgnored(fullPath))
            {
                LogService.Info($"[忽略] {fullPath}");
                return false;
            }

            var now = DateTime.Now;

            // 删除事件不占用防抖记录：VS"安全保存"序列为 删除原文件→临时文件重命名回原名，
            // 若删除记入防抖，紧随其后的 Renamed/Created（同路径）会被误判为重复事件丢弃
            if (changeType != WatcherChangeTypes.Deleted)
            {
                if (_recent.TryGetValue(fullPath, out var last) && (now - last) < _debounce)
                    return false;
                _recent[fullPath] = now;

                // 每个防抖窗口最多做一次全量清理，避免每次入队都全表扫描
                if (now - _lastCleanTime > _debounce)
                {
                    _lastCleanTime = now;
                    CleanExpired(now);
                }
            }

            await _queue.Writer.WriteAsync(new QueueItem { FullPath = fullPath, ChangeType = changeType });
            LogService.Info($"[入队] {fullPath} ({changeType}) (待处理: {_queue.Reader.Count})");
            return true;
        }

        private void CleanExpired(DateTime now)
        {
            foreach (var kv in _recent)
                if (now - kv.Value > _debounce) _recent.TryRemove(kv.Key, out _);
        }

        public async Task StartConsumerAsync(CancellationToken token = default)
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(token))
            {
                try
                {
                    if (item.ChangeType == WatcherChangeTypes.Deleted)
                    {
                        LogService.Info($"[删除·不联动] {item.FullPath}（备份目录保留原文件）");
                        // VS"安全保存"是 删除原文件→临时文件重命名回原名 的序列：
                        // 清除防抖记录，让紧随其后的 Renamed/Created 事件能重新入队，否则修改内容会被误判为重复事件丢弃
                        _recent.TryRemove(item.FullPath, out _);
                    }
                    else
                        _backup.BackupFile(item.FullPath);
                }
                catch (Exception ex)
                {
                    LogService.Error($"处理 {item.FullPath}: {ex.Message}");
                }
            }
        }
    }
}
