using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace UsagePeek
{
    internal sealed class DiagnosticsSnapshot
    {
        [DllImport("user32.dll")]
        private static extern uint GetGuiResources(IntPtr process, uint kind);

        // WinForms can show an exception dialog without leaving a Windows crash report.
        // Observe only the first memory failure. Never handle it or copy messages, arguments or paths.
        internal static void WatchMemoryFailure(string directory)
        {
            int recorded = 0;
            AppDomain.CurrentDomain.FirstChanceException += (sender, args) =>
            {
                if (!(args.Exception is OutOfMemoryException) || Interlocked.Exchange(ref recorded, 1) != 0) return;
                try
                {
                    var report = new StringBuilder(1024);
                    report.AppendLine(DateTime.UtcNow.ToString("O"));
                    using (Process process = Process.GetCurrentProcess())
                    {
                        report.AppendLine("Private bytes: " + process.PrivateMemorySize64);
                        report.AppendLine("Managed bytes: " + GC.GetTotalMemory(false));
                        report.AppendLine("GDI objects: " + GetGuiResources(process.Handle, 0));
                        report.AppendLine("USER objects: " + GetGuiResources(process.Handle, 1));
                    }
                    var trace = new StackTrace(1, false);
                    for (int i = 0; i < Math.Min(16, trace.FrameCount); ++i)
                    {
                        var method = trace.GetFrame(i).GetMethod();
                        if (method == null || method.DeclaringType == null) continue;
                        report.AppendLine(method.DeclaringType.Name + "." + method.Name);
                    }
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(Path.Combine(directory, "last-memory-error.txt"), report.ToString());
                }
                catch (Exception) { } // Low memory must not trigger a second diagnostic failure.
            };
        }

        public DateTime GeneratedAtUtc { get; set; }
        public string AppVersion { get; set; }
        public string OperatingSystem { get; set; }
        public string ProcessArchitecture { get; set; }
        public string ExecutablePath { get; set; }
        public string ExecutableSha256 { get; set; }
        public int DisplayCount { get; set; }
        public int CurrentDpi { get; set; }
        public string DisplayMode { get; set; }
        public string PetAppearance { get; set; }
        public string PetUsageMode { get; set; }
        public int PetScalePercent { get; set; }
        public bool PetAlwaysOnTop { get; set; }
        public bool StartupEnabled { get; set; }
        public bool UpdateConfigured { get; set; }
        public string CodexStatus { get; set; }
        public int CodexCandidateCount { get; set; }
        public string CodexSource { get; set; }
        public string CodexPath { get; set; }
        public string UsageStatus { get; set; }
        public string ProviderName { get; set; }
        public DateTime? SnapshotFetchedAtUtc { get; set; }
        public DateTime? LastRefreshAttemptUtc { get; set; }
        public DateTime? LastRefreshSuccessUtc { get; set; }
        public string LastRefreshError { get; set; }
        public int? LocalFilesScanned { get; set; }
        public string PriceCoverage { get; set; }
        public bool? HasLocalUsage { get; set; }
        public bool? HasCompletePriceCoverage { get; set; }
        public int? PriceCoveragePercent { get; set; }
        public int? UnpricedModelCount { get; set; }

        internal string AutoRefreshIntervalText
        {
            get { return "每 " + UsageRefreshPolicy.IntervalMinutes + " 分钟"; }
        }

        internal string CodexSourceDisplay
        {
            get { return SafeCodexSource(CodexSource); }
        }

        internal string ConnectionGuidance
        {
            get
            {
                string error = LastRefreshError ?? string.Empty;
                if (error.StartsWith("UP-CX-001", StringComparison.Ordinal))
                    return "未找到本地组件，请先完成 Codex 安装。";
                if (error.StartsWith("UP-CX-003", StringComparison.Ordinal))
                    return "自定义组件路径不可用，请检查诊断详情。";
                if (error.StartsWith("UP-CX-004", StringComparison.Ordinal))
                    return "请先完成 Codex 登录，再测试连接。";
                if (error.StartsWith("UP-CX-006", StringComparison.Ordinal))
                    return "连接超时，可点击测试连接重试。";
                return "确认 Codex 已安装并登录后，测试连接。";
            }
        }

        public string BuildReport()
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("UsagePeek 诊断信息");
            text.AppendLine("生成时间: " + FormatTime(GeneratedAtUtc));
            text.AppendLine();
            text.AppendLine("[程序]");
            text.AppendLine("版本: " + Safe(AppVersion));
            text.AppendLine("系统: " + Safe(OperatingSystem));
            text.AppendLine("进程架构: " + Safe(ProcessArchitecture));
            text.AppendLine("显示器 / DPI: " + DisplayCount + " / " +
                CurrentDpi);
            text.AppendLine("程序路径: " + RedactPath(ExecutablePath));
            text.AppendLine("EXE SHA-256: " + SafeSha256(ExecutableSha256));
            text.AppendLine("开机自启: " + YesNo(StartupEnabled));
            text.AppendLine("在线更新: " +
                (UpdateConfigured ? "已配置" : "未配置"));
            text.AppendLine();
            text.AppendLine("[界面]");
            text.AppendLine("显示模式: " + Safe(DisplayMode));
            text.AppendLine("桌宠形象: " + Safe(PetAppearance));
            text.AppendLine("气泡口径: " + Safe(PetUsageMode));
            text.AppendLine("桌宠大小: " + PetScalePercent + "%");
            text.AppendLine("桌宠置顶: " + YesNo(PetAlwaysOnTop));
            text.AppendLine();
            text.AppendLine("[Codex 连接]");
            text.AppendLine("状态: " + SafeCodexStatus(CodexStatus));
            text.AppendLine("候选组件: " + CodexCandidateCount);
            text.AppendLine("首选来源: " + SafeCodexSource(CodexSource));
            text.AppendLine("组件路径: " + RedactPath(CodexPath));
            text.AppendLine();
            text.AppendLine("[用量数据]");
            text.AppendLine("状态: " + Safe(UsageStatus));
            text.AppendLine("来源: " +
                (string.Equals(ProviderName, "ChatGPT / Codex",
                    StringComparison.Ordinal) ? ProviderName : "--"));
            text.AppendLine("快照时间: " + FormatTime(SnapshotFetchedAtUtc));
            text.AppendLine("最近尝试: " + FormatTime(LastRefreshAttemptUtc));
            text.AppendLine("最近成功: " + FormatTime(LastRefreshSuccessUtc));
            text.AppendLine("自动刷新: " + AutoRefreshIntervalText);
            text.AppendLine("扫描文件数: " +
                (LocalFilesScanned.HasValue
                    ? LocalFilesScanned.Value.ToString()
                    : "--"));
            text.AppendLine("价格覆盖: " + Safe(PriceCoverage));
            text.AppendLine("最近错误: " + SafeError(LastRefreshError));
            text.AppendLine();
            text.Append("隐私说明: 未包含登录令牌、Cookie、账号标识或会话正文。");
            return text.ToString();
        }

        internal static string RedactPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "--";
            }

            try
            {
                string result = value.Trim();
                result = ReplacePrefix(result,
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.LocalApplicationData),
                    "%LOCALAPPDATA%");
                result = ReplacePrefix(result,
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.ApplicationData),
                    "%APPDATA%");
                result = ReplacePrefix(result,
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.UserProfile),
                    "%USERPROFILE%");
                if (result.StartsWith("%", StringComparison.Ordinal))
                {
                    int placeholderEnd = result.IndexOf('%', 1);
                    string placeholder = placeholderEnd >= 0
                        ? result.Substring(0, placeholderEnd + 1)
                        : "%USERPROFILE%";
                    if (string.Equals(result, placeholder,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        return placeholder;
                    }
                    string privateFileName = Path.GetFileName(result);
                    return string.IsNullOrWhiteSpace(privateFileName)
                        ? placeholder
                        : placeholder + Path.DirectorySeparatorChar + "…" +
                            Path.DirectorySeparatorChar + privateFileName;
                }

                string root = Path.GetPathRoot(result);
                string fileName = Path.GetFileName(result);
                if (!string.IsNullOrWhiteSpace(root) &&
                    !string.IsNullOrWhiteSpace(fileName))
                {
                    if (root.StartsWith(@"\\",
                        StringComparison.Ordinal))
                    {
                        return @"\\…\" + fileName;
                    }
                    return root.TrimEnd(Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar) +
                        Path.DirectorySeparatorChar + "…" +
                        Path.DirectorySeparatorChar + fileName;
                }
                return string.IsNullOrWhiteSpace(fileName)
                    ? "--"
                    : fileName;
            }
            catch
            {
                return "--";
            }
        }

        private static string FormatTime(DateTime? value)
        {
            return value.HasValue
                ? value.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                : "--";
        }

        private static string Safe(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "--" : value.Trim();
        }

        private static string SafeSha256(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 64)
            {
                return "--";
            }
            foreach (char character in value)
            {
                if (!Uri.IsHexDigit(character))
                {
                    return "--";
                }
            }
            return value.ToUpperInvariant();
        }

        private static string SafeError(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "--";
            }

            string[] allowedMessages =
            {
                "UP-CX-001 未找到 Codex 本地组件",
                "UP-CX-003 自定义 Codex 路径无效",
                "UP-CX-004 Codex 登录状态不可用",
                "UP-CX-005 Codex 本地组件无法启动",
                "UP-CX-006 连接 Codex 超时",
                "UP-CX-007 Codex 返回的数据无法解析",
                "UP-CX-999 读取失败（详细信息已隐藏）"
            };
            foreach (string message in allowedMessages)
            {
                string code = message.Substring(0, 9) + " ";
                if (value.StartsWith(code,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return message;
                }
            }
            return "UP-CX-999 读取失败（详细信息已隐藏）";
        }

        private static string SafeCodexStatus(string value)
        {
            string[] allowed =
            {
                "已找到本地组件",
                "未找到本地组件",
                "自定义组件路径无效"
            };
            foreach (string item in allowed)
            {
                if (string.Equals(value, item, StringComparison.Ordinal))
                {
                    return item;
                }
            }
            return "--";
        }

        private static string SafeCodexSource(string value)
        {
            string[] allowed =
            {
                "自定义路径",
                "Codex 独立安装",
                "系统 PATH",
                "npm 原生组件",
                "Codex IDE 扩展",
                "Codex Windows 桌面版",
                "npm 命令",
                "pnpm 命令",
                "Scoop 安装"
            };
            foreach (string item in allowed)
            {
                if (string.Equals(value, item, StringComparison.Ordinal))
                {
                    return item;
                }
            }
            return string.IsNullOrWhiteSpace(value)
                ? "--"
                : "其他本地组件";
        }

        private static string YesNo(bool value)
        {
            return value ? "已开启" : "未开启";
        }

        private static string ReplacePrefix(
            string value, string prefix, string replacement)
        {
            if (string.IsNullOrWhiteSpace(prefix))
            {
                return value;
            }

            string normalizedValue = value.Trim();
            string normalizedPrefix = prefix.Trim()
                .TrimEnd(Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
            if (string.Equals(normalizedValue, normalizedPrefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                return replacement;
            }
            if (normalizedValue.StartsWith(normalizedPrefix +
                    Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                return replacement + normalizedValue.Substring(
                    normalizedPrefix.Length);
            }
            return value;
        }

    }
}
