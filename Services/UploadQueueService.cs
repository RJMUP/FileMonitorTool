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
                    var folder = Path.GetDirectoryName(item.FullPath);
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
