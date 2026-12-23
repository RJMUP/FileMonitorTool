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
            if (string.IsNullOrEmpty(_config.BackupFolder))
            {
                LogService.Warn("[备份失败] BackupFolder 未配置");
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
                    // 保留原始文件属性（最后修改时间、创建时间、最后访问时间、文件属性）
                    // 先设置时间再设置属性，避免只读属性导致写入时间失败
                    File.SetLastWriteTime(destPath, File.GetLastWriteTime(sourcePath));
                    File.SetCreationTime(destPath, File.GetCreationTime(sourcePath));
                    File.SetLastAccessTime(destPath, File.GetLastAccessTime(sourcePath));
                    File.SetAttributes(destPath, File.GetAttributes(sourcePath));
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

        /// <summary>
        /// 比对备份指定文件夹：新增/更新变化文件，并清理源目录中已删除的文件，使两边一致便于校验
        /// </summary>
        public int BackupFolder(string folder, out int deleted)
        {
            deleted = 0;
            if (!Directory.Exists(folder)) return 0;
            var copied = 0;
            var searchOption = _config.IncludeSubDirectories
                ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var filter = string.IsNullOrEmpty(_config.Filter) ? "*" : _config.Filter;

            // 1. 正向备份：新增/更新
            foreach (var file in Directory.EnumerateFiles(folder, filter, searchOption))
            {
                if (_filter.IsIgnored(file)) continue;   // 忽略规则仅在备份环节生效
                if (BackupFile(file)) copied++;
            }

            // 2. 反向清理：删除备份目录中对应源目录已不存在（或已被忽略）的文件
            deleted = RemoveDeletedFiles(folder, searchOption);
            return copied;
        }

        /// <summary>清理备份目录中对应文件夹下、源目录已不存在的文件</summary>
        private int RemoveDeletedFiles(string folder, SearchOption searchOption)
        {
            if (string.IsNullOrEmpty(_config.BackupFolder) || !Directory.Exists(_config.BackupFolder))
                return 0;

            var relativeFolder = Path.GetRelativePath(_config.WatchFolder, folder);
            if (relativeFolder.StartsWith("..")) return 0;
            var destFolder = Path.Combine(_config.BackupFolder, relativeFolder);
            if (!Directory.Exists(destFolder)) return 0;

            var removed = 0;
            foreach (var backupFile in Directory.EnumerateFiles(destFolder, "*", searchOption))
            {
                var relativeToBackup = Path.GetRelativePath(_config.BackupFolder, backupFile);
                if (relativeToBackup.StartsWith("..")) continue;

                var sourceFile = Path.Combine(_config.WatchFolder, relativeToBackup);
                if (File.Exists(sourceFile) && !_filter.IsIgnored(sourceFile)) continue;

                try
                {
                    File.Delete(backupFile);
                    removed++;
                    LogService.Info($"[清理已删除] {backupFile}");
                }
                catch (Exception ex)
                {
                    LogService.Error($"[清理已删除] {backupFile}: {ex.Message}");
                }
            }
            return removed;
        }

        /// <summary>
        /// 备份后校验：比较源文件夹与备份目录对应文件夹的文件个数与大小总和（均不含文件夹）
        /// </summary>
        public FolderVerifyResult VerifyFolder(string folder)
        {
            var result = new FolderVerifyResult { Folder = folder };
            if (!Directory.Exists(folder) || string.IsNullOrEmpty(_config.BackupFolder))
                return result;

            var relative = Path.GetRelativePath(_config.WatchFolder, folder);
            if (relative.StartsWith("..")) return result;
            var destFolder = Path.Combine(_config.BackupFolder, relative);
            result.DestFolder = destFolder;

            var searchOption = _config.IncludeSubDirectories
                ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var filter = string.IsNullOrEmpty(_config.Filter) ? "*" : _config.Filter;

            // 源文件夹：排除被忽略的文件（与备份范围一致）
            foreach (var file in Directory.EnumerateFiles(folder, filter, searchOption))
            {
                if (_filter.IsIgnored(file)) continue;
                result.SourceCount++;
                result.SourceBytes += new FileInfo(file).Length;
            }

            // 备份目录对应文件夹：统计全部文件
            if (Directory.Exists(destFolder))
            {
                foreach (var file in Directory.EnumerateFiles(destFolder, filter, searchOption))
                {
                    result.DestCount++;
                    result.DestBytes += new FileInfo(file).Length;
                }
            }

            result.Ok = result.SourceCount == result.DestCount
                        && result.SourceBytes == result.DestBytes;
            return result;
        }
    }

    public class FolderVerifyResult
    {
        public string Folder { get; set; } = string.Empty;
        public string DestFolder { get; set; } = string.Empty;
        public int SourceCount { get; set; }
        public long SourceBytes { get; set; }
        public int DestCount { get; set; }
        public long DestBytes { get; set; }
        public bool Ok { get; set; }
    }
}
