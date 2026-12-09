using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace FileMonitorTool.Services
{
    /// <summary>托管服务：随 Windows 服务生命周期启动/停止文件监控</summary>
    public class FileMonitorWorker : BackgroundService
    {
        private readonly FileWatcherService _watcher;

        public FileMonitorWorker(FileWatcherService watcher)
        {
            _watcher = watcher;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _watcher.Start();
            LogService.Info("[文件监控] 已随服务启动");

            // 保持托管服务存活，直到服务停止
            return WaitUntilStoppedAsync(stoppingToken);
        }

        private static async Task WaitUntilStoppedAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            catch (OperationCanceledException)
            {
                // 服务正常停止
            }
        }

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            _watcher.Stop();
            LogService.Info("[文件监控] 已随服务停止");
            return base.StopAsync(cancellationToken);
        }
    }
}
