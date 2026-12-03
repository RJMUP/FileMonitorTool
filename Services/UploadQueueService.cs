using System;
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

    /// <summary>变化事件 → 待备份文件夹记录（生产者-消费者）</summary>
    public class UploadQueueService
    {
        private readonly Channel<QueueItem> _queue;
        private readonly PendingFolderStore _store;

        public UploadQueueService(MonitorConfig config, PendingFolderStore store)
        {
            _store = store;
            _queue = Channel.CreateBounded<QueueItem>(new BoundedChannelOptions(config.MaxQueueSize)
            {
                FullMode = BoundedChannelFullMode.Wait
            });
        }

        /// <summary>
        /// 监控环节不做忽略过滤（统一在备份环节过滤），也不做防抖（文件夹记录天然去重）
        /// </summary>
        public async Task<bool> EnqueueAsync(string fullPath, WatcherChangeTypes changeType)
        {
            await _queue.Writer.WriteAsync(new QueueItem { FullPath = fullPath, ChangeType = changeType });
            return true;
        }

        public async Task StartConsumerAsync(CancellationToken token = default)
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(token))
            {
                try
                {
                    // 删除事件不触发备份（备份目录只增改不删）
                    if (item.ChangeType == WatcherChangeTypes.Deleted) continue;

                    string? folder;
                    if (Directory.Exists(item.FullPath))
                    {
                        // 目录事件：目录自身的 Changed 是内部文件变化引起的，
                        // 这些文件各自会产生文件事件并记录其直接父文件夹，无需把父目录加入列表
                        if (item.ChangeType == WatcherChangeTypes.Changed) continue;
                        // 目录新建/重命名：记录该目录本身（其内文件需要比对备份）
                        folder = item.FullPath;
                    }
                    else
                    {
                        // 文件事件：只加入包含该文件的直接父文件夹，不加入任何上级文件夹
                        folder = Path.GetDirectoryName(item.FullPath);
                    }

                    if (string.IsNullOrEmpty(folder)) continue;

                    if (_store.Add(folder))
                        LogService.Info($"[待备份] {folder}（由 {item.ChangeType}: {item.FullPath} 触发）");
                }
                catch (Exception ex)
                {
                    LogService.Error($"处理 {item.FullPath}: {ex.Message}");
                }
            }
        }
    }
}
