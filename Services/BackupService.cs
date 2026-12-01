using System;
using System.IO;
using System.Threading;
using FileMonitorTool.Models;

namespace FileMonitorTool.Services
{
    public class BackupService
    {
        private readonly MonitorConfig _config;
        private readonly FileFilterService _filter;

        public BackupService(MonitorConfig config, FileFilterService filter)
        {
            _config = config;
            _filter = filter;
        }

        public void BackupFile(string sourcePath)
        {
            if (!_config.AutoBackup || string.IsNullOrEmpty(_config.BackupFolder))
            {
                LogService.Info($"[待备份·未启用自动备份] {sourcePath}");
                return;
            }

            // 目录事件（目录本身 Changed/Created）不作为文件复制
            if (Directory.Exists(sourcePath)) return;

            // 最终防线：即使事件侧漏过滤，也不会复制被忽略的文件
            if (_filter.IsIgnored(sourcePath)) return;

            var relative = Path.GetRelativePath(_config.WatchFolder, sourcePath);
            if (relative.StartsWith(".."))
            {
                LogService.Warn($"[跳过·越界路径] {sourcePath}");
                return;
            }
            var destPath = Path.Combine(_config.BackupFolder, relative);
            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

            if (File.Exists(destPath) &&
                File.GetLastWriteTime(sourcePath) <= File.GetLastWriteTime(destPath))
                return;

            // 源文件可能正被其他进程写入而暂时锁定，退避重试 3 次
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Copy(sourcePath, destPath, overwrite: true);
                    LogService.Info($"[已备份] {sourcePath} -> {destPath}");
                    return;
                }
                catch (IOException) when (attempt < 3)
                {
                    Thread.Sleep(200 * attempt);
                }
                catch (FileNotFoundException)
                {
                    // 临时文件在重试间隙被删除，属正常情况，静默跳过
                    return;
                }
            }
        }

        /// <summary>定时备份：只新增和修改，从不删除备份目录中的任何文件</summary>
        public int SnapBackup()
        {
            if (!Directory.Exists(_config.WatchFolder)) return 0;
            var count = 0;
            var searchOption = _config.IncludeSubDirectories
                ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            foreach (var file in Directory.EnumerateFiles(_config.WatchFolder, _config.Filter ?? "*.*", searchOption))
            {
                if (_filter.IsIgnored(file)) continue;
                BackupFile(file);
                count++;
            }
            LogService.Info($"[定时备份] 处理 {count} 个文件");
            return count;
        }
    }
}
