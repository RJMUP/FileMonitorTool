using System.Collections.Generic;

namespace FileMonitorTool.Models
{
    public class MonitorConfig
    {
        public string WatchFolder { get; set; } = @"C:\Data\Source";
        public string BackupFolder { get; set; } = @"C:\Data\Backup";
        public bool IncludeSubDirectories { get; set; } = true;
        // "*" 匹配所有文件（含无扩展名），注意 *.* 会漏掉无扩展名文件
        public string Filter { get; set; } = "*";
        // 忽略规则在 config.json 中维护（与 .gitignore 对齐），模型不设默认值
        public List<string> IgnoreRules { get; set; } = new();
        public int MaxQueueSize { get; set; } = 1000;
        public bool AutoBackup { get; set; } = true;
        public bool LogIgnored { get; set; } = true;

        // ===== 备份调度配置 =====
        // 变化只记录所在文件夹（持久化），按该间隔定时比对备份
        public int BackupIntervalMinutes { get; set; } = 5;

        // ===== 日志配置 =====
        public string LogFolder { get; set; } = "logs";
        // 日志保留天数：超过自动删除
        public int LogRetainDays { get; set; } = 30;
        // 单个日志文件大小上限（MB）：超过后新建文件滚动写入
        public int LogMaxFileSizeMB { get; set; } = 10;
    }
}
