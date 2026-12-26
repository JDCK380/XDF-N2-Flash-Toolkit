using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace N2Studio.Services
{
    public class DeviceStep
    {
        public string Key { get; set; } = "";
        public List<string> Args { get; set; } = new List<string>();
        public string Label { get; set; } = "";
        public bool AttachGlobal { get; set; } = true;
    }

    public class AppSettings
    {
        public string serialport_mode { get; set; } = "auto";
        public string serialport { get; set; } = "";
        public string python_exe { get; set; } = "";
        public string adb_exe { get; set; } = "";
        public string theme { get; set; } = "light";
        public string last_output_dir { get; set; } = "";
        public bool auto_bind_brom_port { get; set; } = true;
        public bool disclaimer_accepted { get; set; } = false;

        // Verified optimal XDF-N2 transfer parameters
        public string serial_chunk_size { get; set; } = "4096";
        public string serial_rx_buf { get; set; } = "262144";
        public string serial_tx_pkt { get; set; } = "65536";
        public string xflash_param_pkt { get; set; } = "0x2008";
        public string usb_write_pkt { get; set; } = "0x40000";

        public string EffectivePython()
        {
            if (!string.IsNullOrWhiteSpace(python_exe) && File.Exists(python_exe.Trim()))
                return python_exe.Trim();
            return MtkCommandHelper.FindSystemPython();
        }

        public string EffectiveAdb()
        {
            if (!string.IsNullOrWhiteSpace(adb_exe) && File.Exists(adb_exe.Trim()))
                return adb_exe.Trim();
            return MtkCommandHelper.FindSystemAdb();
        }

        public List<string> ToCliArgs(string overrideSerialPort)
        {
            List<string> args = new List<string>();
            if (overrideSerialPort != null)
            {
                if (!string.IsNullOrWhiteSpace(overrideSerialPort))
                    args.Add("--serialport=" + overrideSerialPort.Trim());
            }
            else if (serialport_mode == "detect")
            {
                args.Add("--serialport=DETECT");
            }
            else if (serialport_mode == "manual" && !string.IsNullOrWhiteSpace(serialport))
            {
                args.Add("--serialport=" + serialport.Trim());
            }
            return args;
        }

        public static AppSettings Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return new AppSettings();
                string json = File.ReadAllText(path, Encoding.UTF8);
                AppSettings s = JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return s ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        public bool Save(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json, new UTF8Encoding(false));
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public class PortInfo
    {
        public string Device { get; set; } = "";
        public string Description { get; set; } = "";
        public string Hwid { get; set; } = "";
        public int? Vid { get; set; }
        public int? Pid { get; set; }
        public string Mode { get; set; } = "OTHER";

        public string DisplayLabel
        {
            get
            {
                if (Mode == "BROM") return Device + " [BROM]";
                if (Mode == "PRELOADER") return Device + " [Preloader]";
                if (Mode == "MTK_OTHER" && Vid.HasValue && Pid.HasValue)
                    return string.Format("{0} [MTK {1:X4}:{2:X4}]", Device, Vid.Value, Pid.Value);
                return string.IsNullOrEmpty(Description) ? Device : Device + " " + Description;
            }
        }
    }

    public class LogEntry
    {
        public string Timestamp { get; set; } = "";
        public string Text { get; set; } = "";
        public string Level { get; set; } = "info";
        public string ColorHex
        {
            get
            {
                if (Level == "error") return "#F87171";
                if (Level == "warn") return "#FBBF24";
                if (Level == "success") return "#34D399";
                if (Level == "cmd") return "#38BDF8";
                return "#E2E8F0";
            }
        }
    }

    public class PartitionRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _imagePath = "";
        private long _imageSize;
        private string _validationText = "未绑定";
        private bool _isOverflow;
        private string _dotColor = "#94A3B8";

        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set { if (_isSelected != value) { _isSelected = value; Notify("IsSelected"); } }
        }

        public string Name { get; set; } = "";
        public long Offset { get; set; }
        public long Length { get; set; }
        public long Flags { get; set; }
        public string PartType { get; set; } = "";
        public string Uuid { get; set; } = "";

        public string SizeHuman { get { return Length > 0 ? MtkCommandHelper.FormatSize(Length) : "未知"; } }
        public string OffsetHex { get { return string.Format("0x{0:X}", Offset); } }
        public string LengthHex { get { return Length > 0 ? string.Format("0x{0:X}", Length) : "-"; } }

        public string ImagePath
        {
            get { return _imagePath; }
            set { _imagePath = value ?? ""; Notify("ImagePath"); Notify("ImageFileName"); }
        }

        public string ImageFileName
        {
            get
            {
                if (string.IsNullOrEmpty(_imagePath)) return "未选择镜像";
                try { return Path.GetFileName(_imagePath); } catch { return _imagePath; }
            }
        }

        public long ImageSize { get { return _imageSize; } set { _imageSize = value; Notify("ImageSize"); } }
        public string ValidationText { get { return _validationText; } set { _validationText = value; Notify("ValidationText"); } }
        public bool IsOverflow { get { return _isOverflow; } set { _isOverflow = value; Notify("IsOverflow"); } }
        public string DotColor { get { return _dotColor; } set { _dotColor = value; Notify("DotColor"); Notify("DotBrush"); } }

        public System.Windows.Media.SolidColorBrush DotBrush
        {
            get
            {
                try
                {
                    var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_dotColor);
                    var b = new System.Windows.Media.SolidColorBrush(c);
                    b.Freeze();
                    return b;
                }
                catch { return System.Windows.Media.Brushes.Gray; }
            }
        }

        public void SetImage(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) { ClearImage(); return; }
            ImagePath = path.Trim();
            if (!File.Exists(ImagePath))
            {
                ImageSize = 0; IsOverflow = true; DotColor = "#EF4444"; ValidationText = "文件不存在"; return;
            }
            long sz = new FileInfo(ImagePath).Length;
            ImageSize = sz;
            if (sz <= 0)
            {
                IsOverflow = true; DotColor = "#EF4444"; ValidationText = "空文件 (0 B)";
            }
            else if (Length > 0 && sz > Length)
            {
                IsOverflow = true; DotColor = "#EF4444";
                ValidationText = string.Format("超容 {0}", MtkCommandHelper.FormatSize(sz));
            }
            else
            {
                IsOverflow = false; DotColor = "#10B981";
                ValidationText = string.Format("{0} · 就绪", MtkCommandHelper.FormatSize(sz));
                IsSelected = true;
            }
        }

        public void ClearImage()
        {
            ImagePath = ""; ImageSize = 0; IsOverflow = false;
            DotColor = "#94A3B8"; ValidationText = "未绑定"; IsSelected = false;
        }
    }

    public static class MtkCommandHelper
    {
        public static string GuiDir { get; private set; }
        public static string MtkRoot { get; private set; }
        public static string SettingsPath { get; private set; }
        public static string N2TriggerScript { get; private set; }
        public static string N2PartitionsJson { get; private set; }

        public const string DisclaimerText =
@"【XDF-N2 (G128N) 专用刷机工具包 — 免责声明与开源许可协议】

1. 开源协议（CC BY-NC-SA 4.0 + 上游 GPL-3.0）：
   • 本工具包原创部分（N2 图形工具箱源码、刷机/还原/回锁/备份/外设修复脚本与文档）采用【知识共享 署名-非商业性使用-相同方式共享 4.0 国际许可协议 (CC BY-NC-SA 4.0)】开源；
   • 允许自由学习、修改与二次开发，但必须清晰署名原作者（JDCK380）并保留原始仓库地址（https://github.com/JDCK380/XDF-N2-Flash-Toolkit）；
   • 严禁将本工具包或二次开发衍生作品用于任何商业盈利、付费代刷、引流售卖、加密倒卖或捆绑收费！
   • 内置上游引擎 mtkclient (bkerler) 仍遵循其原始 GPL-3.0 协议。

2. 适用机型限定：
   本工具包仅针对新东方 XDF-N2（型号 G128N，联发科 MT6789 / MT8781V，UFS 存储，Android 12 Vendor）定制与测试，严禁直接用于其他品牌或型号设备，否则极可能导致无法开机（变砖）。

3. 风险与责任自负：
   解锁 Bootloader、修改/刷写系统分区（boot、vbmeta、super、seccfg 等）、获取 Root 权限及刷入第三方 GSI 系统均属于高风险底层操作，可能导致失去保修、个人数据永久丢失或变砖；在存在非原厂镜像时强行回锁 Bootloader 将触发 AVB 红屏拒启。使用本工具包即表示您已充分理解并自愿承担全部风险，严禁用于任何违法用途。

4. XDF-N2 硬件操作铁律（务必遵守）：
   • 全程统一流程：本工具所有 BROM/DA 操作均强制从【拔线确认关机 → 不按任何按键插入 USB 线】开始等待；
   • 单次 DA 限制：XDF-N2 的 V6 DA 单次会话仅支持一次写入/擦除操作，本工具已将多步刷机自动拆分为单步引导，请务必按弹窗提示拔线关机后再插线继续下一步；
   • 高速驱动要求：使用 Zadig 仅将 BROM 设备 (0E8D:0003) 替换为 WinUSB 驱动（速度 20~35 MB/s），切勿修改 Preloader (0E8D:2000) 原版串口驱动。";

        static MtkCommandHelper()
        {
            string baseDir = AppContext.BaseDirectory.TrimEnd('\\', '/');

            // Search baseDir, baseDir\engine, and up to 4 parent levels for mtk.py
            string foundRoot = null;
            string[] directProbes =
            {
                Path.Combine(baseDir, "engine"),
                Path.Combine(baseDir, "mtkclient"),
                baseDir
            };
            foreach (string p in directProbes)
            {
                if (File.Exists(Path.Combine(p, "mtk.py"))) { foundRoot = p; break; }
            }
            if (foundRoot == null)
            {
                DirectoryInfo cur = new DirectoryInfo(baseDir);
                for (int i = 0; i <= 4 && cur != null; i++, cur = cur.Parent)
                {
                    if (File.Exists(Path.Combine(cur.FullName, "mtk.py"))) { foundRoot = cur.FullName; break; }
                    string eng = Path.Combine(cur.FullName, "engine");
                    if (File.Exists(Path.Combine(eng, "mtk.py"))) { foundRoot = eng; break; }
                }
            }

            string probeGui = baseDir;
            string bundledTrigger = Path.Combine(baseDir, "tools", "N2_BROM_Trigger", "N2_brom_trigger.py");
            if (!File.Exists(bundledTrigger))
            {
                DirectoryInfo parent = Directory.GetParent(baseDir);
                if (parent != null && File.Exists(Path.Combine(parent.FullName, "tools", "N2_BROM_Trigger", "N2_brom_trigger.py")))
                    probeGui = parent.FullName;
            }

            GuiDir = probeGui;
            MtkRoot = foundRoot ?? (Directory.GetParent(GuiDir)?.FullName ?? GuiDir);
            SettingsPath = Path.Combine(GuiDir, "settings.json");
            N2TriggerScript = Path.Combine(GuiDir, "tools", "N2_BROM_Trigger", "N2_brom_trigger.py");

            string[] partJsonCandidates =
            {
                Path.Combine(MtkRoot, "n2_partitions.json"),
                Path.Combine(GuiDir, "n2_partitions.json"),
                Path.Combine(GuiDir, "tools", "n2_partitions.json")
            };
            N2PartitionsJson = partJsonCandidates[0];
            foreach (string c in partJsonCandidates)
            {
                if (File.Exists(c)) { N2PartitionsJson = c; break; }
            }
        }

        public static string GetEngineRoot(AppSettings settings) { return MtkRoot; }
        public static string GetMtkScript(AppSettings settings) { return Path.Combine(MtkRoot, "mtk.py"); }

        public static string FindExistingPath(params string[] candidates)
        {
            foreach (string c in candidates)
            {
                if (!string.IsNullOrWhiteSpace(c) && (File.Exists(c) || Directory.Exists(c)))
                    return c;
            }
            return "";
        }

        public static string FindScript(string fileName)
        {
            DirectoryInfo parentRoot = Directory.GetParent(MtkRoot);
            DirectoryInfo parentGui = Directory.GetParent(GuiDir);
            return FindExistingPath(
                Path.Combine(MtkRoot, fileName),
                Path.Combine(GuiDir, "scripts", fileName),
                parentGui != null ? Path.Combine(parentGui.FullName, "scripts", fileName) : "",
                parentRoot != null ? Path.Combine(parentRoot.FullName, "scripts", fileName) : "",
                Path.Combine(@"D:\XDF-N2\mtkclient", fileName)
            );
        }

        public static string FindSystemPython()
        {
            // Prefer bundled portable Python inside the toolkit (zero user Python setup!)
            DirectoryInfo parentGui = Directory.GetParent(GuiDir);
            DirectoryInfo parentMtk = Directory.GetParent(MtkRoot);
            string[] bundled =
            {
                Path.Combine(GuiDir, "python", "python.exe"),
                parentGui != null ? Path.Combine(parentGui.FullName, "python", "python.exe") : "",
                Path.Combine(MtkRoot, "python", "python.exe"),
                parentMtk != null ? Path.Combine(parentMtk.FullName, "python", "python.exe") : ""
            };
            foreach (string b in bundled)
            {
                if (!string.IsNullOrWhiteSpace(b) && File.Exists(b)) return b;
            }

            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python\Python312\python.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python\Python311\python.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python\Python310\python.exe"),
                @"C:\Python312\python.exe"
            };
            foreach (string c in candidates) if (File.Exists(c)) return c;
            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in envPath.Split(';'))
            {
                try
                {
                    string p = Path.Combine(dir.Trim(), "python.exe");
                    if (File.Exists(p) && p.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0) return p;
                }
                catch { }
            }
            return "python";
        }

        public static string FindSystemAdb()
        {
            string[] candidates =
            {
                Path.Combine(GuiDir, "tools", "platform-tools", "adb.exe"),
                Path.Combine(MtkRoot, "platform-tools", "adb.exe"),
                @"C:\Program Files (x86)\platform-tools\adb.exe",
                @"C:\platform-tools\adb.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk\platform-tools\adb.exe")
            };
            foreach (string c in candidates) if (File.Exists(c)) return c;
            string envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in envPath.Split(';'))
            {
                try
                {
                    string p = Path.Combine(dir.Trim(), "adb.exe");
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return "adb";
        }

        public static List<string> BuildMtkArgs(List<string> cmdArgs, AppSettings opt, string overrideSerialPort, bool skipGlobal)
        {
            List<string> result = new List<string>();
            if (cmdArgs != null) result.AddRange(cmdArgs);
            if (result.Count == 0 || skipGlobal || opt == null) return result;
            foreach (string g in opt.ToCliArgs(overrideSerialPort))
            {
                int eq = g.IndexOf('=');
                string flag = eq >= 0 ? g.Substring(0, eq) : g;
                bool exists = false;
                foreach (string ex in result)
                {
                    if (ex == flag || ex.StartsWith(flag + "=", StringComparison.Ordinal)) { exists = true; break; }
                }
                if (!exists) result.Add(g);
            }
            return result;
        }

        public static string QuoteArg(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            if (s.IndexOfAny(new char[] { ' ', '\t', '"' }) >= 0) return "\"" + s.Replace("\"", "\\\"") + "\"";
            return s;
        }

        public static string FormatCommandPreview(string pyExe, List<string> mtkArgs)
        {
            string pyName = "python";
            try { pyName = Path.GetFileName(pyExe); } catch { }
            StringBuilder sb = new StringBuilder(pyName).Append(" mtk.py");
            foreach (string a in mtkArgs) sb.Append(' ').Append(QuoteArg(a));
            return sb.ToString();
        }

        private static readonly Regex GptLineRe = new Regex(
            @"^(\S+):\s+Offset\s+(0x[0-9a-fA-F]+),\s+Length\s+(0x[0-9a-fA-F]+),\s+Flags\s+(0x[0-9a-fA-F]+)(?:,\s+UUID\s+([^,\r\n]+))?(?:,\s+Type\s+([^\r\n]+))?",
            RegexOptions.Compiled);
        private static readonly Regex TotalRe = new Regex(
            @"Total disk size:\s*(0x[0-9a-fA-F]+),\s*sectors:\s*(0x[0-9a-fA-F]+)", RegexOptions.Compiled);

        public static List<PartitionRow> ParseGptOutput(string text, out string summary)
        {
            List<PartitionRow> list = new List<PartitionRow>();
            summary = "";
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string raw in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                Match m = GptLineRe.Match(line);
                if (m.Success)
                {
                    list.Add(new PartitionRow
                    {
                        Name = m.Groups[1].Value,
                        Offset = ParseHexOrDec(m.Groups[2].Value),
                        Length = ParseHexOrDec(m.Groups[3].Value),
                        Flags = ParseHexOrDec(m.Groups[4].Value),
                        Uuid = m.Groups[5].Success ? m.Groups[5].Value.Trim() : "",
                        PartType = m.Groups[6].Success ? m.Groups[6].Value.Trim() : ""
                    });
                    continue;
                }
                Match tm = TotalRe.Match(line);
                if (tm.Success)
                {
                    long totalB = ParseHexOrDec(tm.Groups[1].Value);
                    long sec = ParseHexOrDec(tm.Groups[2].Value);
                    summary = string.Format("总容量 {0} · {1} 扇区", FormatSize(totalB), sec);
                }
            }
            return list;
        }

        public static List<PartitionRow> LoadPartitionsJson(string path, int defaultSectorSize)
        {
            List<PartitionRow> rows = new List<PartitionRow>();
            if (!File.Exists(path)) return rows;
            if (defaultSectorSize <= 0) defaultSectorSize = 4096;

            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF')))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return rows;
                foreach (JsonElement el in doc.RootElement.EnumerateArray())
                {
                    if (!el.TryGetProperty("name", out JsonElement nEl)) continue;
                    string name = nEl.GetString() ?? "";
                    long sector = el.TryGetProperty("sector", out JsonElement sEl) ? sEl.GetInt64() : 0;
                    long sectors = el.TryGetProperty("sectors", out JsonElement scEl) ? scEl.GetInt64() : 0;
                    long size = el.TryGetProperty("size", out JsonElement szEl) ? szEl.GetInt64() : sectors * defaultSectorSize;
                    long secSz = (sectors > 0 && size > 0 && size % sectors == 0) ? size / sectors : defaultSectorSize;
                    long offset = el.TryGetProperty("offset", out JsonElement oEl) ? oEl.GetInt64() : sector * secSz;
                    long flags = el.TryGetProperty("flags", out JsonElement fEl) ? fEl.GetInt64() : 0;
                    string uuid = el.TryGetProperty("uuid", out JsonElement uEl) ? (uEl.GetString() ?? "") : "";
                    string ptype = el.TryGetProperty("type", out JsonElement tEl) ? (tEl.GetString() ?? "") : "";
                    rows.Add(new PartitionRow { Name = name, Offset = offset, Length = size, Flags = flags, Uuid = uuid, PartType = ptype });
                }
            }
            return rows;
        }

        public static long ParseHexOrDec(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return 0;
            string s = val.Trim();
            long r = 0;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r);
            else
                long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out r);
            return r;
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
            double n = bytes;
            int idx = 0;
            while (n >= 1024.0 && idx < units.Length - 1) { n /= 1024.0; idx++; }
            return idx == 0 ? bytes + " B" : string.Format("{0:0.00} {1}", n, units[idx]);
        }
    }
}
