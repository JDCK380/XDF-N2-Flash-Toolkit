using Microsoft.Win32;
using N2Studio.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace N2Studio.Views
{
    public partial class WorkflowView : UserControl
    {
        private AppSettings _settings;
        private Action<List<string>, string, bool> _runSingleBromTask;
        private Action<List<DeviceStep>, string, string> _runStepQueue;
        private Action<string, List<string>, string, string> _runPythonTool;
        private Action<string, string, string> _runExternalTool;
        private Action<string, string> _log;
        private bool _ready;

        public WorkflowView()
        {
            InitializeComponent();
            _ready = true;
        }

        public void Init(
            AppSettings settings,
            Action<List<string>, string, bool> runSingleBromTask,
            Action<List<DeviceStep>, string, string> runStepQueue,
            Action<string, List<string>, string, string> runPythonTool,
            Action<string, string, string> runExternalTool,
            Action<string, string> log)
        {
            _settings = settings;
            _runSingleBromTask = runSingleBromTask;
            _runStepQueue = runStepQueue;
            _runPythonTool = runPythonTool;
            _runExternalTool = runExternalTool;
            _log = log;

            AutoDetectPaths();
        }

        public void SetTab(int idx)
        {
            if (idx == 0) SegBackup.IsChecked = true;
            else if (idx == 1) SegGsi.IsChecked = true;
            else if (idx == 2) SegRestore.IsChecked = true;
            else SegAdb.IsChecked = true;
            OnTab(null, null);
        }

        private void OnTab(object s, RoutedEventArgs e)
        {
            if (!_ready) return;
            PanelBackup.Visibility = SegBackup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelGsi.Visibility = SegGsi.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelRestore.Visibility = SegRestore.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelAdb.Visibility = SegAdb.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnNextToGsi(object s, RoutedEventArgs e) { SetTab(1); }

        private static string GetToolRoot()
        {
            string parent = Directory.GetParent(MtkCommandHelper.GuiDir)?.FullName;
            if (!string.IsNullOrEmpty(parent) && (Directory.Exists(Path.Combine(parent, "imgs")) || Directory.Exists(Path.Combine(parent, "modules"))))
                return parent;
            return MtkCommandHelper.MtkRoot;
        }

        private void AutoDetectPaths()
        {
            string toolRoot = GetToolRoot();
            string imgsDir = Path.Combine(toolRoot, "imgs");

            string gsiDir = MtkCommandHelper.FindExistingPath(
                imgsDir,
                Path.Combine(MtkCommandHelper.MtkRoot, "gsi_out"),
                Path.Combine(MtkCommandHelper.GuiDir, "gsi_out"));
            GsiOutDirBox.Text = string.IsNullOrEmpty(gsiDir) ? imgsDir : gsiDir;

            string bootImg = MtkCommandHelper.FindExistingPath(
                Path.Combine(imgsDir, "replaced", "boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img"),
                Path.Combine(toolRoot, "modules", "boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img"),
                Path.Combine(MtkCommandHelper.GuiDir, "modules", "boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img"));
            GsiBootBox.Text = bootImg;

            string restoreDir = MtkCommandHelper.FindExistingPath(
                Path.Combine(imgsDir, "original"),
                Path.Combine(MtkCommandHelper.MtkRoot, "backups", "all_except_super_userdata_20261227_022431"));
            RestoreDirBox.Text = string.IsNullOrEmpty(restoreDir) ? Path.Combine(imgsDir, "original") : restoreDir;

            BackupRootBox.Text = Path.Combine(toolRoot, "backups");

            string accZip = MtkCommandHelper.FindExistingPath(
                Path.Combine(toolRoot, "modules", "XDF-N2-Accessories-Fix-v1.3.zip"),
                Path.Combine(MtkCommandHelper.GuiDir, "modules", "XDF-N2-Accessories-Fix-v1.3.zip"));
            AccZipBox.Text = accZip;
        }

        // ==================== TAB 0: GSI ====================
        private void OnPickGsiDir(object s, RoutedEventArgs e)
        {
            OpenFolderDialog dlg = new OpenFolderDialog { Title = "选择 GSI 输出目录 (包含 super_gsi.img 与 vbmeta_*_disabled.img)" };
            if (dlg.ShowDialog() == true) GsiOutDirBox.Text = dlg.FolderName;
        }

        private void OnPickGsiBoot(object s, RoutedEventArgs e)
        {
            OpenFileDialog dlg = new OpenFileDialog { Title = "选择 KernelSU boot_b 镜像", Filter = "镜像 (*.img)|*.img|所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog() == true) GsiBootBox.Text = dlg.FileName;
        }

        private void OnBuildGsiPackage(object s, RoutedEventArgs e)
        {
            string script = MtkCommandHelper.FindScript("build_gsi_package.py");
            if (string.IsNullOrEmpty(script))
            {
                MessageBox.Show(Window.GetWindow(this), "未找到 build_gsi_package.py 脚本。", "缺少脚本", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _runPythonTool(script, new List<string>(), Path.GetDirectoryName(script), "打包 crDroid 10.13 GSI (super_gsi.img)");
        }

        private void OnStartFlashGsi(object s, RoutedEventArgs e) { StartFlashGsi(false); }
        private void OnStartFlashGsiNoBoot(object s, RoutedEventArgs e) { StartFlashGsi(true); }

        private void StartFlashGsi(bool skipBoot)
        {
            string gsiDir = (GsiOutDirBox.Text ?? "").Trim();
            string toolRoot = GetToolRoot();
            string defaultReplaced = Path.Combine(toolRoot, "imgs", "replaced");
            string bootImg = (GsiBootBox.Text ?? "").Trim();

            string vbB = MtkCommandHelper.FindExistingPath(
                Path.Combine(gsiDir, "replaced", "vbmeta_b_disabled.img"),
                Path.Combine(gsiDir, "vbmeta_b_disabled.img"),
                Path.Combine(defaultReplaced, "vbmeta_b_disabled.img"));
            string vbSys = MtkCommandHelper.FindExistingPath(
                Path.Combine(gsiDir, "replaced", "vbmeta_system_b_disabled.img"),
                Path.Combine(gsiDir, "vbmeta_system_b_disabled.img"),
                Path.Combine(defaultReplaced, "vbmeta_system_b_disabled.img"));
            string vbVen = MtkCommandHelper.FindExistingPath(
                Path.Combine(gsiDir, "replaced", "vbmeta_vendor_b_disabled.img"),
                Path.Combine(gsiDir, "vbmeta_vendor_b_disabled.img"),
                Path.Combine(defaultReplaced, "vbmeta_vendor_b_disabled.img"));
            string superImg = MtkCommandHelper.FindExistingPath(
                Path.Combine(gsiDir, "super_gsi.img"),
                Path.Combine(gsiDir, "replaced", "super_gsi.img"),
                Path.Combine(gsiDir, "gsi", "super_gsi.img"),
                Path.Combine(toolRoot, "imgs", "super_gsi.img"),
                Path.Combine(toolRoot, "imgs", "replaced", "super_gsi.img"));

            List<string> missing = new List<string>();
            if (string.IsNullOrEmpty(vbB)) missing.Add(Path.Combine(gsiDir, "replaced", "vbmeta_b_disabled.img"));
            if (string.IsNullOrEmpty(vbSys)) missing.Add(Path.Combine(gsiDir, "replaced", "vbmeta_system_b_disabled.img"));
            if (string.IsNullOrEmpty(vbVen)) missing.Add(Path.Combine(gsiDir, "replaced", "vbmeta_vendor_b_disabled.img"));
            if (!skipBoot && !File.Exists(bootImg)) missing.Add(string.IsNullOrEmpty(bootImg) ? "boot_b.img (未选择)" : bootImg);
            if (string.IsNullOrEmpty(superImg)) missing.Add(Path.Combine(gsiDir, "super_gsi.img") + "（请从网盘下载 imgs 文件夹覆盖至工具包 imgs 目录）");
            if (missing.Count > 0)
            {
                MessageBox.Show(Window.GetWindow(this), "以下镜像文件缺失，请先从网盘下载 imgs 文件夹覆盖到本工具包 imgs\\ 目录：\n\n" + string.Join("\n", missing), "文件缺失", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            List<DeviceStep> steps = new List<DeviceStep>
            {
                new DeviceStep { Key = "vbmeta_b", Args = new List<string> { "w", "vbmeta_b", vbB }, Label = "刷入禁用校验 vbmeta_b" },
                new DeviceStep { Key = "vbmeta_system_b", Args = new List<string> { "w", "vbmeta_system_b", vbSys }, Label = "刷入禁用校验 vbmeta_system_b" },
                new DeviceStep { Key = "vbmeta_vendor_b", Args = new List<string> { "w", "vbmeta_vendor_b", vbVen }, Label = "刷入禁用校验 vbmeta_vendor_b" },
            };
            if (!skipBoot)
                steps.Add(new DeviceStep { Key = "boot_b", Args = new List<string> { "w", "boot_b", bootImg }, Label = "刷入 KernelSU + ADB boot_b" });
            steps.Add(new DeviceStep { Key = "super", Args = new List<string> { "w", "super", superImg }, Label = "刷入 crDroid 10.13 super_gsi.img" });
            steps.Add(new DeviceStep { Key = "metadata", Args = new List<string> { "e", "metadata" }, Label = "擦除 metadata" });
            steps.Add(new DeviceStep { Key = "userdata", Args = new List<string> { "e", "userdata" }, Label = "擦除 userdata（清除旧数据）" });

            if (MessageBox.Show(Window.GetWindow(this),
                "即将开始 " + steps.Count + " 步刷入 crDroid 10.13 GSI（会擦除 userdata 全部数据）。\n每完成一步后请拔线确认关机再按提示重新插线。\n确认开始吗？",
                "确认刷入 GSI", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            string progFile = Path.Combine(gsiDir, "flash_progress.json");
            _runStepQueue(steps, "刷入 crDroid 10.13 GSI", progFile);
        }

        private void OnResetGsiProgress(object s, RoutedEventArgs e)
        {
            string p = Path.Combine((GsiOutDirBox.Text ?? "").Trim(), "flash_progress.json");
            if (File.Exists(p)) { File.Delete(p); _log("已清空 GSI 刷入断点进度。", "info"); }
            else _log("当前没有 GSI 刷入进度记录。", "info");
        }

        // ==================== TAB 1: Restore & Relock ====================
        private void OnPickRestoreDir(object s, RoutedEventArgs e)
        {
            OpenFolderDialog dlg = new OpenFolderDialog { Title = "选择原厂 58 镜像还原包目录" };
            if (dlg.ShowDialog() == true) RestoreDirBox.Text = dlg.FolderName;
        }

        private bool VerifyRestoreBundle(string dir, out string summary)
        {
            StringBuilder sb = new StringBuilder();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                summary = "还原目录不存在：" + dir;
                return false;
            }
            foreach (string vf in new[] { "vbmeta_b.img", "vbmeta_system_b.img", "vbmeta_vendor_b.img" })
            {
                string vp = Path.Combine(dir, vf);
                if (!File.Exists(vp)) { summary = "缺少 " + vf; return false; }
                byte[] hdr = new byte[256];
                using (FileStream fs = File.OpenRead(vp)) fs.ReadExactly(hdr, 0, hdr.Length);
                if (hdr[0] != 'A' || hdr[1] != 'V' || hdr[2] != 'B' || hdr[3] != '0') { summary = vf + " 非有效 AVB0"; return false; }
                uint flags = (uint)((hdr[120] << 24) | (hdr[121] << 16) | (hdr[122] << 8) | hdr[123]);
                if (flags != 0) { summary = vf + " flags=" + flags + "（非原厂 flags=0），禁止回锁！"; return false; }
            }
            sb.Append("vbmeta_* 均为原厂 flags=0；");

            string bp = Path.Combine(dir, "boot_b.img");
            if (!File.Exists(bp)) { summary = "缺少 boot_b.img"; return false; }
            string bsha = Sha256Hex(bp);
            if (!bsha.Equals("2fbb225b585676bf6c5b5d4a8eec7c0fb5457560eea931601717ae7611f9491c", StringComparison.OrdinalIgnoreCase))
            {
                summary = "boot_b.img 不是原厂已验签镜像！(sha256=" + bsha.Substring(0, 16) + "...)";
                return false;
            }
            sb.Append("boot_b 为原厂签链镜像；");

            string sp = Path.Combine(dir, "super.img");
            if (!File.Exists(sp)) { summary = "缺少原厂 9.00 GiB super.img"; return false; }
            long ssz = new FileInfo(sp).Length;
            if (ssz != 9663676416L) { summary = "super.img 大小异常：" + ssz + " B"; return false; }
            using (FileStream fs = File.OpenRead(sp))
            {
                fs.Seek(4096, SeekOrigin.Begin);
                byte[] m = new byte[4];
                fs.ReadExactly(m, 0, 4);
                uint lp = BitConverter.ToUInt32(m, 0);
                if (lp != 0x616C4467u) { summary = "super.img LP 头魔数异常！"; return false; }
            }
            sb.Append("super.img (9.00 GiB) 完整正常。");
            summary = "预检通过：" + sb.ToString();
            return true;
        }

        private static string Sha256Hex(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private void OnVerifyRestoreBundle(object s, RoutedEventArgs e)
        {
            string msg;
            bool ok = VerifyRestoreBundle((RestoreDirBox.Text ?? "").Trim(), out msg);
            RestoreVerifyText.Text = msg;
            _log("[原厂预检] " + msg, ok ? "success" : "error");
        }

        private void OnRestoreOnly(object s, RoutedEventArgs e) { StartRestore(false); }
        private void OnRestoreAndRelock(object s, RoutedEventArgs e) { StartRestore(true); }

        private void StartRestore(bool includeRelock)
        {
            string dir = (RestoreDirBox.Text ?? "").Trim();
            string msg;
            if (!VerifyRestoreBundle(dir, out msg))
            {
                RestoreVerifyText.Text = msg;
                MessageBox.Show(Window.GetWindow(this), "原厂预检未通过，已拦截操作：\n" + msg, "预检失败", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            RestoreVerifyText.Text = msg;
            _log("[原厂预检] " + msg, "success");

            List<DeviceStep> steps = new List<DeviceStep>
            {
                new DeviceStep { Key = "vbmeta_b", Args = new List<string> { "w", "vbmeta_b", Path.Combine(dir, "vbmeta_b.img") }, Label = "恢复原厂 vbmeta_b (flags=0)" },
                new DeviceStep { Key = "vbmeta_system_b", Args = new List<string> { "w", "vbmeta_system_b", Path.Combine(dir, "vbmeta_system_b.img") }, Label = "恢复原厂 vbmeta_system_b (flags=0)" },
                new DeviceStep { Key = "vbmeta_vendor_b", Args = new List<string> { "w", "vbmeta_vendor_b", Path.Combine(dir, "vbmeta_vendor_b.img") }, Label = "恢复原厂 vbmeta_vendor_b (flags=0)" },
                new DeviceStep { Key = "boot_b", Args = new List<string> { "w", "boot_b", Path.Combine(dir, "boot_b.img") }, Label = "恢复原厂 boot_b (已验签)" },
                new DeviceStep { Key = "super", Args = new List<string> { "w", "super", Path.Combine(dir, "super.img") }, Label = "恢复原厂 super.img (9.00 GiB)" },
                new DeviceStep { Key = "metadata", Args = new List<string> { "e", "metadata" }, Label = "擦除 metadata" },
                new DeviceStep { Key = "userdata", Args = new List<string> { "e", "userdata" }, Label = "擦除 userdata（恢复出厂数据）" },
            };
            if (includeRelock)
                steps.Add(new DeviceStep { Key = "seccfg_lock", Args = new List<string> { "da", "seccfg", "lock" }, Label = "回锁 Bootloader (LKS_DEFAULT)" });

            string warn = includeRelock
                ? "即将还原全套原厂系统、清除全部用户数据并回锁 Bootloader（共 8 步，每步需拔线关机重新插线）。\n确定继续吗？"
                : "即将还原全套原厂系统并清除用户数据（共 7 步，暂不回锁，开机验证正常后再回锁）。\n确定继续吗？";
            if (MessageBox.Show(Window.GetWindow(this), warn, "确认还原原厂系统", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            string progFile = Path.Combine(dir, "restore_progress.json");
            _runStepQueue(steps, includeRelock ? "原厂完整还原 + 回锁 BL" : "原厂系统还原 (1~7)", progFile);
        }

        private void OnResetRestoreProgress(object s, RoutedEventArgs e)
        {
            string p = Path.Combine((RestoreDirBox.Text ?? "").Trim(), "restore_progress.json");
            if (File.Exists(p)) { File.Delete(p); _log("已清空原厂还原断点进度。", "info"); }
            else _log("当前没有原厂还原进度记录。", "info");
        }

        private void OnUnlockBl(object s, RoutedEventArgs e)
        {
            if (MessageBox.Show(Window.GetWindow(this), "即将执行 da seccfg unlock 解锁 Bootloader（从关机插线开始等待）。\n确认继续？", "解锁 Bootloader", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                _runSingleBromTask(new List<string> { "da", "seccfg", "unlock" }, "解锁 Bootloader", true);
        }

        private void OnRelockBl(object s, RoutedEventArgs e)
        {
            if (MessageBox.Show(Window.GetWindow(this), "高危提示：请 100% 确认设备内 boot_b、super、vbmeta_* 已全部刷回原厂，否则回锁后将红屏无法开机！\n确定执行 da seccfg lock 回锁 Bootloader 吗？", "确认回锁 Bootloader", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                _runSingleBromTask(new List<string> { "da", "seccfg", "lock" }, "回锁 Bootloader", true);
        }

        private void OnDisableVbmeta(object s, RoutedEventArgs e)
        {
            if (MessageBox.Show(Window.GetWindow(this), "即将执行 da vbmeta 3 关闭 AVB 校验（从关机插线开始等待）。\n确认继续？", "关闭 VBMeta", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                _runSingleBromTask(new List<string> { "da", "vbmeta", "3" }, "关闭 VBMeta 校验", true);
        }

        // ==================== TAB 0: Backup ====================
        private void OnPickBackupDir(object s, RoutedEventArgs e)
        {
            OpenFolderDialog dlg = new OpenFolderDialog { Title = "选择备份保存根目录" };
            if (dlg.ShowDialog() == true) BackupRootBox.Text = dlg.FolderName;
        }

        private void OnBackupSuper(object s, RoutedEventArgs e)
        {
            string bRoot = (BackupRootBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(bRoot)) bRoot = Path.Combine(GetToolRoot(), "backups");
            string outDir = Path.Combine(bRoot, "super_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string outFile = Path.Combine(outDir, "super.img");
            if (MessageBox.Show(Window.GetWindow(this),
                "即将备份您平板当前的原厂 super 分区（约 9.00 GiB，USB WinUSB 高速约需 4~6 分钟）。\n\n" +
                "保存路径：\n" + outFile + "\n\n" +
                "点击「是」后，请拔掉旧线、确认平板完全关机、不按任何按键插入 USB 线开始备份。",
                "备份自己的 super 分区",
                MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            Directory.CreateDirectory(outDir);
            _log("即将备份自己的 super 分区 (9.00 GiB) → " + outFile, "info");
            _runSingleBromTask(new List<string> { "r", "super", outFile }, "备份自己的 super 分区 (9.00 GiB)", true);
        }

        private void OnBackupAll57(object s, RoutedEventArgs e)
        {
            string script = MtkCommandHelper.FindScript("backup_all_except_super_userdata.py");
            if (string.IsNullOrEmpty(script))
            {
                MessageBox.Show(Window.GetWindow(this), "未找到 backup_all_except_super_userdata.py 脚本。", "缺少脚本", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string outDir = Path.Combine((BackupRootBox.Text ?? "").Trim(), "all_except_super_userdata_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            List<string> args = new List<string> { "--out", outDir };
            _log("即将启动全分区备份（请拔线确认平板关机，不按任何按键插线）→ " + outDir, "info");
            _runPythonTool(script, args, Path.GetDirectoryName(script), "备份全部 57 个底层分区");
        }

        private void OnBackupBootOnly(object s, RoutedEventArgs e)
        {
            string outDir = Path.Combine((BackupRootBox.Text ?? "").Trim(), "boot_pack_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(outDir);
            string[] parts = { "boot_b", "init_boot_b", "vendor_boot_b", "vbmeta_b", "vbmeta_system_b", "vbmeta_vendor_b", "dtbo_b" };
            List<string> files = new List<string>();
            foreach (string p in parts) files.Add(Path.Combine(outDir, p + ".img"));
            _log("关键启动分区将保存至：" + outDir, "info");
            _runSingleBromTask(new List<string> { "r", string.Join(",", parts), string.Join(",", files) }, "备份 7 个关键启动分区", true);
        }

        // ==================== TAB 3: Post-boot ADB ====================
        private void OnPickAccZip(object s, RoutedEventArgs e)
        {
            OpenFileDialog dlg = new OpenFileDialog { Title = "选择配件修复模块 ZIP", Filter = "ZIP (*.zip)|*.zip|所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog() == true) AccZipBox.Text = dlg.FileName;
        }

        private void OnCheckAdb(object s, RoutedEventArgs e)
        {
            string adb = _settings.EffectiveAdb();
            _runExternalTool(adb, "devices -l", MtkCommandHelper.MtkRoot);
        }

        private void OnInstallKsuZygiskVector(object s, RoutedEventArgs e)
        {
            string script = MtkCommandHelper.FindScript("install_ksu_zygisk_vector.py");
            if (string.IsNullOrEmpty(script))
            {
                MessageBox.Show(Window.GetWindow(this), "未找到 install_ksu_zygisk_vector.py 脚本。", "缺少脚本", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _runPythonTool(script, new List<string>(), Path.GetDirectoryName(script), "ADB 安装 KernelSU + 推送 Zygisk Next & Vector");
        }

        private void OnPushAccessoriesZip(object s, RoutedEventArgs e)
        {
            string zip = (AccZipBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(zip) || !File.Exists(zip))
            {
                MessageBox.Show(Window.GetWindow(this), "请先选择有效的配件修复模块 ZIP（如 XDF-N2-Accessories-Fix-v1.3.zip）。", "文件不存在", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string adb = _settings.EffectiveAdb();
            string remote = "/sdcard/Download/" + Path.GetFileName(zip);
            _log("推送模块至 " + remote + "（推送完成后请在平板 KernelSU 管理器 → 模块 → 安装并重启）", "info");
            _runExternalTool(adb, "push " + MtkCommandHelper.QuoteArg(zip) + " " + MtkCommandHelper.QuoteArg(remote), MtkCommandHelper.MtkRoot);
        }

        private void OnFixChinaWifi(object s, RoutedEventArgs e)
        {
            string adb = _settings.EffectiveAdb();
            string sh =
                "settings put global captive_portal_mode 1 && " +
                "settings put global captive_portal_use_https 1 && " +
                "settings put global captive_portal_server connectivitycheck.platform.hicloud.com && " +
                "settings put global captive_portal_https_url https://connectivitycheck.platform.hicloud.com/generate_204 && " +
                "settings put global captive_portal_http_url http://connectivitycheck.platform.hicloud.com/generate_204 && " +
                "settings put global captive_portal_fallback_url http://connect.rom.miui.com/generate_204 && " +
                "settings put global captive_portal_other_fallback_urls http://wifi.vivo.com.cn/generate_204,http://www.qualcomm.cn/generate_204 && " +
                "echo '[OK] 国内 204 联网检测配置已写入（请手动点击已保存 Wi-Fi 重连一次以清除旧禁用标记）'";
            _runExternalTool(adb, "shell " + MtkCommandHelper.QuoteArg(sh), MtkCommandHelper.MtkRoot);
        }

        private void OnReadAccessoriesLog(object s, RoutedEventArgs e)
        {
            string adb = _settings.EffectiveAdb();
            string sh = "echo '=== xdf_accessories.log ==='; cat /data/local/tmp/xdf_accessories.log 2>&1; echo '=== mid_input SwitchValues ==='; dumpsys input | awk '/Device [0-9]+: mid_input/{f=1} f && /SwitchValues:/{print $0; exit}'";
            _runExternalTool(adb, "shell " + MtkCommandHelper.QuoteArg(sh), MtkCommandHelper.MtkRoot);
        }
    }
}
