using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FileMonitorTool.Models;
using Microsoft.Extensions.Hosting;

namespace FileMonitorTool.Services
{
    /// <summary>定时比对备份：按配置间隔处理待备份文件夹，忽略规则在此环节生效</summary>
    public class PendingBackupService : BackgroundService
    {
        private readonly MonitorConfig _config;
        private readonly BackupService _backup;
        private readonly FileFilterService _filter;
        private readonly PendingFolderStore _store;

        public PendingBackupService(MonitorConfig config, BackupService backup,
            FileFilterService filter, PendingFolderStore store)
        {
            _config = config;
            _backup = backup;
            _filter = filter;
            _store = store;
        }

        protected override async Task ExecuteAsync(CancellationToken token)
        {
            var interval = TimeSpan.FromMinutes(
                _config.BackupIntervalMinutes > 0 ? _config.BackupIntervalMinutes : 1);
            LogService.Info($"[备份调度] 已启动，每 {interval.TotalMinutes} 分钟比对一次待备份文件夹\n");

            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(interval, token); }
                catch (OperationCanceledException) { break; }

                try
                {
                    BackupPending();
                }
                catch (Exception ex)
                {
                    LogService.Error($"[备份调度] 轮次出错: {ex.Message}");
                }
            }
            LogService.Info("[备份调度] 已停止");
        }

        private void BackupPending()
        {
            var folders = _store.TakeSnapshot();
            if (folders.Length == 0) return;

            LogService.Info($"[比对备份] === 开始，待处理文件夹 {folders.Length} 个 ===");
            var failed = new List<string>();
            var scanned = 0;
            var copied = 0;
            var deleted = 0;
            var verifyFailed = 0;

            foreach (var folder in folders)
            {
                // 忽略规则仅在备份环节生效
                if (_filter.IsIgnored(folder)) continue;

                // 文件夹已不存在（被删除/移动），直接清除记录
                if (!Directory.Exists(folder)) continue;

                try
                {
                    copied += _backup.BackupFolder(folder, out var folderDeleted);
                    deleted += folderDeleted;
                    scanned++;

                    // 备份完成后校验：文件个数与大小总和
                    var verify = _backup.VerifyFolder(folder);
                    if (verify.Ok)
                    {
                        LogService.Info($"[校验通过] {folder}：{verify.SourceCount} 个文件，{verify.SourceBytes} 字节");
                    }
                    else
                    {
                        verifyFailed++;
                        LogService.Error($"[校验失败] {folder} -> {verify.DestFolder}："
                                         + $"源 {verify.SourceCount} 个/{verify.SourceBytes} 字节，"
                                         + $"备份 {verify.DestCount} 个/{verify.DestBytes} 字节");
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error($"[比对备份] {folder}: {ex.Message}");
                    failed.Add(folder);
                }
            }

            _store.Commit(failed);
            LogService.Info($"[比对备份] === 完成：扫描 {scanned} 个文件夹，新增/更新 {copied} 个文件，"
                            + $"清理已删除 {deleted} 个，失败 {failed.Count} 个，校验失败 {verifyFailed} 个 ===\n");
        }
    }
}
