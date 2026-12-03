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

        /// <summary>备份单个文件，返回是否发生了复制（新增或更新）</summary>
        public bool BackupFile(string sourcePath)
        {
            if (!_config.AutoBackup || string.IsNullOrEmpty(_config.BackupFolder))
            {
                LogService.Info($"[待备份·未启用自动备份] {sourcePath}");
                return false;
            }

            // 目录本身不作为文件复制
            if (Directory.Exists(sourcePath)) return false;

            // 忽略规则仅在备份环节生效
            if (_filter.IsIgnored(sourcePath)) return false;

            var relative = Path.GetRelativePath(_config.WatchFolder, sourcePath);
            if (relative.StartsWith(".."))
            {
                LogService.Warn($"[跳过·越界路径] {sourcePath}");
                return false;
            }
            var destPath = Path.Combine(_config.BackupFolder, relative);
            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

            if (File.Exists(destPath) &&
                File.GetLastWriteTime(sourcePath) <= File.GetLastWriteTime(destPath))
                return false;   // 未变化，跳过

            // 源文件可能正被其他进程写入而暂时锁定，退避重试 3 次
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Copy(sourcePath, destPath, overwrite: true);
                    LogService.Info($"[已备份] {sourcePath} -> {destPath}");
                    return true;
                }
                catch (IOException) when (attempt < 3)
                {
                    Thread.Sleep(200 * attempt);
                }
                catch (FileNotFoundException)
                {
                    // 临时文件在重试间隙被删除，属正常情况，静默跳过
                    return false;
                }
            }
        }

        /// <summary>比对备份指定文件夹：只新增和修改，从不删除备份目录中的任何文件</summary>
        public int BackupFolder(string folder)
        {
            if (!Directory.Exists(folder)) return 0;
            var copied = 0;
            var searchOption = _config.IncludeSubDirectories
                ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            foreach (var file in Directory.EnumerateFiles(
                         folder, string.IsNullOrEmpty(_config.Filter) ? "*" : _config.Filter, searchOption))
            {
                if (_filter.IsIgnored(file)) continue;   // 忽略规则仅在备份环节生效
                if (BackupFile(file)) copied++;
            }
            return copied;
        }
    }
}
