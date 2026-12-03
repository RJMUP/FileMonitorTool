using System;
using System.Collections.Generic;
using System.IO;

namespace FileMonitorTool.Services
{
    /// <summary>待备份文件夹记录：持久化到磁盘文件（每行一个文件夹），重启后不丢失</summary>
    public class PendingFolderStore
    {
        private readonly string _filePath;
        private readonly object _fileLock = new();
        private readonly object _setLock = new();
        private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);

        public PendingFolderStore(string filePath)
        {
            _filePath = filePath;
            Load();
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_filePath)) return;
                foreach (var line in File.ReadAllLines(_filePath))
                {
                    var folder = line.Trim();
                    if (folder.Length > 0) _pending.Add(folder);
                }
                LogService.Info($"[待备份记录] 已从磁盘恢复 {_pending.Count} 个待备份文件夹");
            }
            catch (Exception ex)
            {
                LogService.Error($"[待备份记录] 读取失败: {ex.Message}");
            }
        }

        /// <summary>记录待备份文件夹，返回是否为新记录</summary>
        public bool Add(string folder)
        {
            bool added;
            lock (_setLock) added = _pending.Add(folder);
            if (added)
            {
                try
                {
                    lock (_fileLock) File.AppendAllText(_filePath, folder + Environment.NewLine);
                }
                catch (Exception ex)
                {
                    LogService.Error($"[待备份记录] 写入失败: {ex.Message}");
                }
            }
            return added;
        }

        /// <summary>取走当前全部待备份文件夹（内存清空，磁盘记录由 Commit 重写）</summary>
        public string[] TakeSnapshot()
        {
            lock (_setLock)
            {
                var folders = new string[_pending.Count];
                _pending.CopyTo(folders);
                _pending.Clear();
                return folders;
            }
        }

        /// <summary>备份轮次结束：失败的文件夹重新挂起，磁盘记录重写为剩余项（合并轮次期间新增的记录）</summary>
        public void Commit(IEnumerable<string> remaining)
        {
            lock (_setLock)
                foreach (var folder in remaining) _pending.Add(folder);

            List<string> snapshot;
            lock (_setLock) snapshot = new List<string>(_pending);

            try
            {
                lock (_fileLock) File.WriteAllLines(_filePath, snapshot);
            }
            catch (Exception ex)
            {
                LogService.Error($"[待备份记录] 重写失败: {ex.Message}");
            }
        }
    }
}
