using Microsoft.Win32;
using N2Studio.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace N2Studio
{
    public partial class MainWindow : Window
    {
        public AppSettings Settings { get; private set; }
        public ObservableCollection<LogEntry> Logs { get; private set; } = new ObservableCollection<LogEntry>();

        private ProcessRunner _runner = new ProcessRunner();
        private DispatcherTimer _portTimer;
        private string _lastPortsSig = "";
        private bool _sidebarCollapsed;
        private bool _isSyncingPort;
        private bool _currentIsPrintGpt;

        private List<string> _pendingChainArgs;
        private string _pendingChainLabel;
        private bool _pendingChainAttachGlobal;

        // Multi-step single-DA-session queue state
        private List<DeviceStep> _stepQueue;
        private int _stepIndex;
        private string _stepWorkflowName;
        private string _stepProgressPath;
        private Dictionary<string, string> _stepProgress;

        private int _stopToken;
        private bool _ready;

        public MainWindow(AppSettings settings, bool startTimer)
        {
            Settings = settings ?? new AppSettings();
            InitializeComponent();
            AcrylicHelper.ConfigureWindowChrome(this);

            LogList.ItemsSource = Logs;

            _runner.OnLog += delegate(string line, string lvl) { Dispatcher.BeginInvoke(new Action(() => AppendLog(line, lvl))); };
            _runner.OnProgress += delegate(int pct, string spd, string det) { Dispatcher.BeginInvoke(new Action(() => UpdateProgress(pct, spd, det))); };

            DashView.Init(Settings, RunSingleBromTask, StartTriggerOnly, GoWorkflowTab, ShowDisclaimerModal, AppendLog);
            WorkflowView.Init(Settings, RunSingleBromTask, RunStepQueue, RunPythonTool, RunExternalTool, AppendLog);
            PartView.Init(RunSingleBromTask, RunStepQueue, AppendLog);
            SettingsView.Init(Settings, OnSettingsChanged, SaveSettings);

            _ready = true;
            UpdateThemeUi(Settings.theme == "dark");
            UpdateEngineLabel();

            SourceInitialized += delegate { AcrylicHelper.EnableAcrylic(this, Settings.theme == "dark"); };
            ContentRendered += delegate
            {
                if (startTimer && !Settings.disclaimer_accepted)
                    ShowFirstRunDisclaimer();
            };
            Closing += delegate { StopAll(); Settings.Save(MtkCommandHelper.SettingsPath); };

            RefreshPorts(true);
            _portTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _portTimer.Tick += delegate { RefreshPorts(false); };
            if (startTimer) _portTimer.Start();

            AppendLog("XDF-N2 刷机工具箱已就绪 — 所有 BROM/DA 任务均强制从「拔线关机→不按键插线」开始等待，单次 DA 自动分步执行。", "success");
        }

        private void ShowFirstRunDisclaimer()
        {
            MessageBoxResult res = MessageBox.Show(
                this,
                MtkCommandHelper.DisclaimerText + "\n\n点击「是」表示您已阅读并同意上述免责声明；点击「否」将退出程序。",
                "XDF-N2 刷机工具箱 — 首次使用免责声明",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.Yes);
            if (res == MessageBoxResult.Yes)
            {
                Settings.disclaimer_accepted = true;
                Settings.Save(MtkCommandHelper.SettingsPath);
            }
            else
            {
                Close();
            }
        }

        private void ShowDisclaimerModal()
        {
            MessageBox.Show(this, MtkCommandHelper.DisclaimerText, "XDF-N2 刷机工具箱 — 免责声明与使用须知", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void GoWorkflowTab(int tabIdx)
        {
            NavWorkflow.IsChecked = true;
            SelectPage(1);
            WorkflowView.SetTab(tabIdx);
        }

        public void ApplyLiveTheme(bool darkMode)
        {
            App.ApplyTheme(darkMode);
            Settings.theme = darkMode ? "dark" : "light";
            UpdateThemeUi(darkMode);
            AcrylicHelper.EnableAcrylic(this, darkMode);
        }

        private void UpdateThemeUi(bool darkMode)
        {
            ThemeLabel.Text = darkMode ? "浅色模式" : "深色模式";
            ThemeIcon.Data = (Geometry)Application.Current.FindResource(darkMode ? "IconSun" : "IconMoon");
        }

        private void OnToggleTheme(object s, RoutedEventArgs e)
        {
            ApplyLiveTheme(Settings.theme != "dark");
            Settings.Save(MtkCommandHelper.SettingsPath);
        }

        private void OnToggleSidebar(object s, RoutedEventArgs e)
        {
            _sidebarCollapsed = !_sidebarCollapsed;
            SidebarCol.Width = new GridLength(_sidebarCollapsed ? 62 : 196);
            Visibility v = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            BrandText.Visibility = v;
            NavDashText.Visibility = v; NavWorkflowText.Visibility = v; NavPartText.Visibility = v;
            NavLogText.Visibility = v; ThemeLabel.Visibility = v; NavSettingsText.Visibility = v;
            LogCountBadge.Visibility = v;
        }

        private void OnNavSelected(object s, RoutedEventArgs e)
        {
            if (!_ready) return;
            if (s == NavDash) SelectPage(0);
            else if (s == NavWorkflow) SelectPage(1);
            else if (s == NavPart) SelectPage(2);
            else if (s == NavSettings) SelectPage(3);
        }

        public void SelectPage(int idx)
        {
            UIElement[] pages = { DashView, WorkflowView, PartView, SettingsView };
            for (int i = 0; i < pages.Length; i++)
                pages[i].Visibility = (i == idx) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnToggleLogDrawer(object s, RoutedEventArgs e)
        {
            bool show = LogDrawer.Visibility != Visibility.Visible;
            LogDrawer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            BtnToggleLog.Content = show ? "收起日志" : "展开日志";
        }

        private void OnWinMin(object s, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        private void OnWinMax(object s, RoutedEventArgs e) { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        private void OnWinClose(object s, RoutedEventArgs e) { Close(); }

        private void OnSettingsChanged()
        {
            UpdateEngineLabel();
            SyncPortComboFromSettings();
        }

        private void UpdateEngineLabel()
        {
            if (Settings.serialport_mode == "auto")
                EnginePillText.Text = "USB 直连高速 (WinUSB/UsbDk) · 全程关机插线触发";
            else
                EnginePillText.Text = "串口兜底 (4 KiB 零丢包) · 全程关机插线触发";
        }

        private void SaveSettings()
        {
            if (Settings.Save(MtkCommandHelper.SettingsPath))
                AppendLog("配置已保存到 " + MtkCommandHelper.SettingsPath, "success");
            else
                AppendLog("保存配置失败。", "error");
        }

        public void RefreshPorts(bool force)
        {
            List<PortInfo> ports = PortScanner.ScanPorts();
            string sig = string.Join("|", ports.Select(p => p.Device + ":" + p.Mode));
            if (!force && sig == _lastPortsSig) return;
            _lastPortsSig = sig;

            PortInfo brom = ports.FirstOrDefault(p => p.Mode == "BROM");
            PortInfo pl = ports.FirstOrDefault(p => p.Mode == "PRELOADER");
            if (brom != null) DashView.SetDeviceStatus("BROM " + brom.Device + "（新任务请先拔线关机）", "BROM");
            else if (pl != null) DashView.SetDeviceStatus("Preloader " + pl.Device, "PRELOADER");
            else DashView.SetDeviceStatus("未检测到 MTK 设备", "IDLE");

            _isSyncingPort = true;
            PortCombo.Items.Clear();
            PortCombo.Items.Add(new ComboBoxItem { Content = "USB 直连 (默认高速)", Tag = "auto|" });
            PortCombo.Items.Add(new ComboBoxItem { Content = "自动串口 (DETECT)", Tag = "detect|" });
            foreach (PortInfo p in ports)
            {
                if (string.Equals(p.Device, "USB", StringComparison.OrdinalIgnoreCase)) continue;
                PortCombo.Items.Add(new ComboBoxItem { Content = p.DisplayLabel, Tag = "manual|" + p.Device });
            }
            SyncPortComboFromSettings();
            _isSyncingPort = false;
        }

        private void SyncPortComboFromSettings()
        {
            _isSyncingPort = true;
            string want = Settings.serialport_mode + "|" + (Settings.serialport_mode == "manual" ? (Settings.serialport ?? "").Trim() : "");
            bool found = false;
            foreach (object it in PortCombo.Items)
            {
                ComboBoxItem ci = it as ComboBoxItem;
                if (ci != null && string.Equals(Convert.ToString(ci.Tag), want, StringComparison.OrdinalIgnoreCase))
                {
                    PortCombo.SelectedItem = ci; found = true; break;
                }
            }
            if (!found && Settings.serialport_mode == "manual" && !string.IsNullOrWhiteSpace(Settings.serialport))
            {
                ComboBoxItem custom = new ComboBoxItem { Content = Settings.serialport.Trim() + " (手动)", Tag = want };
                PortCombo.Items.Add(custom); PortCombo.SelectedItem = custom;
            }
            else if (!found && PortCombo.Items.Count > 0) PortCombo.SelectedIndex = 0;
            _isSyncingPort = false;
        }

        private void OnPortComboChanged(object s, SelectionChangedEventArgs e)
        {
            if (_isSyncingPort) return;
            ComboBoxItem ci = PortCombo.SelectedItem as ComboBoxItem;
            if (ci == null) return;
            string[] p = Convert.ToString(ci.Tag ?? "auto|").Split('|');
            SettingsView.SetSerialQuick(p[0], p.Length > 1 ? p[1] : "");
        }

        private void SetBusy(bool busy)
        {
            BtnStop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            BtnStop.IsEnabled = busy;
            DashView.SetBusy(busy);
        }

        private void EnsureLogVisible()
        {
            if (LogDrawer.Visibility != Visibility.Visible)
            {
                LogDrawer.Visibility = Visibility.Visible;
                BtnToggleLog.Content = "收起日志";
            }
        }

        private void StartTriggerOnly()
        {
            if (_runner.IsRunning) { AppendLog("已有任务运行中。", "warn"); return; }
            _pendingChainArgs = null;
            _stepQueue = null;
            EnsureLogVisible();
            BeginTrigger();
        }

        private void ClearStaleMtkState()
        {
            try
            {
                string stateFile = Path.Combine(MtkCommandHelper.MtkRoot, ".state");
                if (File.Exists(stateFile)) File.Delete(stateFile);
            }
            catch { }
        }

        private string ResolveBromSerialOverride(string detectedPort)
        {
            if (Settings.serialport_mode == "auto" || string.IsNullOrEmpty(detectedPort) || string.Equals(detectedPort, "USB", StringComparison.OrdinalIgnoreCase))
                return "";
            return detectedPort;
        }

        // ==================== ALWAYS-FRESH-TRIGGER SINGLE BROM TASK ====================
        private void RunSingleBromTask(List<string> args, string label, bool attachGlobal)
        {
            if (_runner.IsRunning) { AppendLog("已有任务运行中，请先停止。", "warn"); return; }
            if (args == null || args.Count == 0) return;

            _stepQueue = null;
            _pendingChainArgs = new List<string>(args);
            _pendingChainLabel = label;
            _pendingChainAttachGlobal = attachGlobal;
            EnsureLogVisible();
            AppendLog("========== 新任务：" + label + " ==========", "cmd");
            AppendLog("请保持平板【完全关机】，不按任何按键插入 USB 线（如仍插着线请先拔下再重插）…", "warn");
            BeginTrigger();
        }

        // ==================== MULTI-STEP WORKFLOW QUEUE (1 DA SESSION PER STEP) ====================
        private void RunStepQueue(List<DeviceStep> steps, string workflowName, string progressFilePath)
        {
            if (_runner.IsRunning) { AppendLog("已有任务运行中，请先停止。", "warn"); return; }
            if (steps == null || steps.Count == 0) return;

            _stepQueue = new List<DeviceStep>(steps);
            _stepWorkflowName = workflowName;
            _stepProgressPath = progressFilePath;
            _stepProgress = LoadProgress(progressFilePath);
            _stepIndex = 0;

            EnsureLogVisible();
            AppendLog("============================================================", "cmd");
            AppendLog("开始多步流程：" + workflowName + "（共 " + steps.Count + " 步，自动遵循单次 DA 限制）", "cmd");
            AppendLog("============================================================", "cmd");
            AdvanceStepQueue(false);
        }

        private void AdvanceStepQueue(bool promptUnplugFirst)
        {
            if (_stepQueue == null) return;

            while (_stepIndex < _stepQueue.Count && !string.IsNullOrEmpty(_stepQueue[_stepIndex].Key) && _stepProgress != null && _stepProgress.ContainsKey(_stepQueue[_stepIndex].Key))
            {
                DeviceStep skipped = _stepQueue[_stepIndex];
                AppendLog(string.Format("[跳过 {0}/{1}] {2}（已完成于 {3}）", _stepIndex + 1, _stepQueue.Count, skipped.Label, _stepProgress[skipped.Key]), "info");
                _stepIndex++;
            }

            if (_stepIndex >= _stepQueue.Count)
            {
                string doneName = _stepWorkflowName;
                _stepQueue = null;
                FooterStatus.Text = "全部完成：" + doneName;
                FooterProgress.Value = 100;
                AppendLog("[ALL DONE] 流程「" + doneName + "」已全部执行完成！请拔掉 USB 线长按电源键开机。", "success");
                MessageBox.Show(this, "流程「" + doneName + "」已全部完成！\n\n请拔掉 USB 线，长按电源键开机。", "全部完成", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            DeviceStep cur = _stepQueue[_stepIndex];
            string stepTag = string.Format("步骤 [{0}/{1}] {2}", _stepIndex + 1, _stepQueue.Count, cur.Label);

            if (promptUnplugFirst)
            {
                MessageBoxResult r = MessageBox.Show(
                    this,
                    "上一步已完成！\n\n即将执行：" + stepTag + "\n\n请先【拔掉 USB 线】并确认平板处于关机状态，\n准备好后点击「确定」，然后不按任何按键重新插入 USB 线。\n（点击「取消」可暂停，下次从本步断点续传）",
                    _stepWorkflowName + " — 准备下一步",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Information,
                    MessageBoxResult.OK);
                if (r != MessageBoxResult.OK)
                {
                    _stepQueue = null;
                    FooterStatus.Text = "已暂停（进度已保存）";
                    AppendLog("多步流程已暂停，下次点击将继续从 " + stepTag + " 开始。", "warn");
                    return;
                }
            }

            _pendingChainArgs = new List<string>(cur.Args);
            _pendingChainLabel = stepTag;
            _pendingChainAttachGlobal = cur.AttachGlobal;
            AppendLog("---------- " + stepTag + " ----------", "cmd");
            AppendLog("等待关机插线进 BROM（请不按任何按键插入 USB 线）…", "warn");
            BeginTrigger();
        }

        private static Dictionary<string, string> LoadProgress(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new Dictionary<string, string>();
            try
            {
                var d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, Encoding.UTF8));
                return d ?? new Dictionary<string, string>();
            }
            catch { return new Dictionary<string, string>(); }
        }

        private static void SaveProgress(string path, Dictionary<string, string> prog)
        {
            if (string.IsNullOrEmpty(path) || prog == null) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, JsonSerializer.Serialize(prog, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            }
            catch { }
        }

        // ==================== PYTHON / EXTERNAL ADB TOOLS ====================
        private void RunPythonTool(string scriptPath, List<string> scriptArgs, string workDir, string label)
        {
            if (_runner.IsRunning) { AppendLog("已有任务运行中，请先停止。", "warn"); return; }
            _stepQueue = null;
            _pendingChainArgs = null;
            EnsureLogVisible();
            AppendLog("$ python " + Path.GetFileName(scriptPath) + (scriptArgs.Count > 0 ? " " + string.Join(" ", scriptArgs) : ""), "cmd");
            FooterStatus.Text = "正在执行：" + label;
            FooterProgress.IsIndeterminate = true;
            SetBusy(true);

            Action<int, string> onDone = null;
            onDone = delegate(int code, string fullOut)
            {
                _runner.OnCompleted -= onDone;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    FooterProgress.IsIndeterminate = false;
                    SetBusy(false);
                    if (code == 0)
                    {
                        FooterProgress.Value = 100;
                        FooterStatus.Text = "完成：" + label;
                        AppendLog("[OK] " + label + " 完成 (退出码 0)。", "success");
                    }
                    else
                    {
                        FooterProgress.Value = 0;
                        FooterStatus.Text = "结束 (退出码 " + code + ")";
                        AppendLog("[结束] " + label + " 退出码: " + code, "warn");
                    }
                }));
            };
            _runner.OnCompleted += onDone;
            _runner.StartPythonScript(Settings, scriptPath, scriptArgs, workDir);
        }

        private void RunExternalTool(string exePath, string arguments, string workDir)
        {
            if (_runner.IsRunning) { AppendLog("已有任务运行中，请先停止。", "warn"); return; }
            _stepQueue = null;
            _pendingChainArgs = null;
            EnsureLogVisible();
            AppendLog("$ " + Path.GetFileName(exePath) + " " + arguments, "cmd");
            FooterStatus.Text = "正在执行 ADB 命令…";
            FooterProgress.IsIndeterminate = true;
            SetBusy(true);

            Action<int, string> onDone = null;
            onDone = delegate(int code, string fullOut)
            {
                _runner.OnCompleted -= onDone;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    FooterProgress.IsIndeterminate = false;
                    SetBusy(false);
                    FooterProgress.Value = code == 0 ? 100 : 0;
                    FooterStatus.Text = code == 0 ? "ADB 命令完成" : ("ADB 退出码 " + code);
                    AppendLog(code == 0 ? "[OK] ADB 操作完成。" : ("[WARN] ADB 返回退出码: " + code + "（请确认平板已开机并插好 USB 线）"), code == 0 ? "success" : "warn");
                }));
            };
            _runner.OnCompleted += onDone;
            _runner.StartExternal(exePath, arguments, workDir);
        }

        // ==================== TRIGGER -> DA EXECUTION ====================
        private void BeginTrigger()
        {
            FooterProgress.IsIndeterminate = true;
            FooterStatus.Text = "等待拔线关机→不按键插线进 BROM…";
            DashView.SetStage(0, "等待全新 Preloader (0E8D:2000) 接入（请关机不按键插线）…", false);
            SetBusy(true);

            _runner.StartN2Trigger(Settings, 900, delegate(bool ok, string port, string msg)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    FooterProgress.IsIndeterminate = false;
                    SetBusy(false);
                    RefreshPorts(true);
                    if (ok)
                    {
                        ClearStaleMtkState();
                        FooterProgress.Value = 100;
                        DashView.SetStage(2, "全新 BROM 已就绪 (" + port + ")", true);
                        AppendLog("[N2] " + msg, "success");
                        string serialOverride = ResolveBromSerialOverride(port);
                        if (!string.IsNullOrEmpty(serialOverride) && Settings.auto_bind_brom_port)
                        {
                            SettingsView.SetSerialQuick("manual", serialOverride);
                            SyncPortComboFromSettings();
                        }
                        if (_pendingChainArgs != null)
                        {
                            List<string> next = _pendingChainArgs;
                            string lbl = _pendingChainLabel;
                            bool att = _pendingChainAttachGlobal;
                            _pendingChainArgs = null;
                            string modeHint = string.IsNullOrEmpty(serialOverride) ? "USB 直连高速" : ("串口 " + serialOverride);
                            DashView.SetStage(3, "进入 DA (" + modeHint + ")：" + lbl, false);
                            RunMtkDirect(next, lbl, att, serialOverride);
                            return;
                        }
                        FooterStatus.Text = "BROM 就绪 (" + port + ")";
                    }
                    else
                    {
                        _pendingChainArgs = null;
                        _stepQueue = null;
                        FooterProgress.Value = 0;
                        FooterStatus.Text = "空闲 · 就绪";
                        AppendLog("[N2] " + msg, msg.Contains("停止") ? "warn" : "error");
                    }
                }));
            });
        }

        private void RunMtkDirect(List<string> cmdArgs, string label, bool attachGlobal, string overrideSerial)
        {
            List<string> finalArgs = MtkCommandHelper.BuildMtkArgs(cmdArgs, Settings, overrideSerial, !attachGlobal);
            AppendLog("$ " + MtkCommandHelper.FormatCommandPreview(Settings.EffectivePython(), finalArgs), "cmd");
            EnsureLogVisible();

            _currentIsPrintGpt = (cmdArgs[0] == "printgpt");
            FooterStatus.Text = "正在执行：" + label;
            FooterProgress.IsIndeterminate = false;
            FooterProgress.Value = 0;
            SetBusy(true);

            Action<int, string> onDone = null;
            onDone = delegate(int code, string fullOut)
            {
                _runner.OnCompleted -= onDone;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetBusy(false);
                    if (code == 0)
                    {
                        FooterProgress.Value = 100;
                        FooterStatus.Text = "完成：" + label;
                        DashView.SetStage(3, "完成：" + label, true);
                        AppendLog("[OK] " + label + " 完成 (退出码: 0)。", "success");

                        if (_currentIsPrintGpt)
                        {
                            string sum;
                            List<PartitionRow> rows = MtkCommandHelper.ParseGptOutput(fullOut, out sum);
                            if (rows.Count > 0)
                            {
                                PartView.SetPartitions(rows, sum);
                                AppendLog("已自动解析 " + rows.Count + " 个 GPT 分区到分区刷写表格。", "success");
                            }
                        }

                        if (_stepQueue != null && _stepIndex < _stepQueue.Count)
                        {
                            string k = _stepQueue[_stepIndex].Key;
                            if (!string.IsNullOrEmpty(k) && _stepProgress != null)
                            {
                                _stepProgress[k] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                                SaveProgress(_stepProgressPath, _stepProgress);
                            }
                            _stepIndex++;
                            _currentIsPrintGpt = false;
                            AdvanceStepQueue(true);
                            return;
                        }
                        AppendLog("提示：如需执行下一项 BROM 操作，请先拔掉 USB 线并确认关机后再重新插线。", "info");
                    }
                    else
                    {
                        FooterStatus.Text = "失败 (退出码 " + code + ")";
                        AppendLog("[失败] " + label + " 退出码: " + code + "。请拔线确认关机后重试。", "error");
                        _stepQueue = null;
                    }
                    _currentIsPrintGpt = false;
                }));
            };
            _runner.OnCompleted += onDone;
            _runner.StartMtk(Settings, finalArgs);
        }

        private void OnStop(object s, RoutedEventArgs e) { StopAll(); }
        public void StopAll()
        {
            _pendingChainArgs = null;
            _stepQueue = null;
            if (!_runner.IsRunning) return;
            _stopToken++;
            int tok = _stopToken;
            BtnStop.IsEnabled = false;
            int? pid = _runner.CurrentPid;
            AppendLog("正在强制中止任务" + (pid.HasValue ? (" (PID " + pid.Value + ")") : "") + "…", "warn");
            _runner.Stop();

            DispatcherTimer wd = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            wd.Tick += delegate
            {
                wd.Stop();
                if (tok == _stopToken && _runner.IsRunning)
                {
                    AppendLog("若驱动未释放句柄，请拔插 USB 线以立即退出。", "warn");
                    BtnStop.IsEnabled = true;
                }
            };
            wd.Start();
        }

        private void UpdateProgress(int pct, string speed, string detail)
        {
            FooterProgress.IsIndeterminate = false;
            FooterProgress.Value = pct;
            if (!string.IsNullOrEmpty(speed)) FooterSpeed.Text = speed;
            if (!string.IsNullOrEmpty(detail)) FooterStatus.Text = detail;
        }

        public void AppendLog(string text, string level)
        {
            Logs.Add(new LogEntry { Timestamp = DateTime.Now.ToString("HH:mm:ss"), Text = text, Level = level });
            while (Logs.Count > 1500) Logs.RemoveAt(0);
            LogCountText.Text = Logs.Count.ToString();
            if (LogDrawer.Visibility == Visibility.Visible && Logs.Count > 0)
                LogList.ScrollIntoView(Logs[Logs.Count - 1]);
        }

        private string GetAllLogText()
        {
            StringBuilder sb = new StringBuilder();
            foreach (LogEntry e in Logs) sb.AppendLine("[" + e.Timestamp + "] " + e.Text);
            return sb.ToString();
        }

        private void OnCopyLogs(object s, RoutedEventArgs e) { Clipboard.SetText(GetAllLogText()); }
        private void OnClearLogs(object s, RoutedEventArgs e) { Logs.Clear(); LogCountText.Text = "0"; FooterProgress.Value = 0; FooterSpeed.Text = "0.0 MB/s"; }
        private void OnExportLogs(object s, RoutedEventArgs e)
        {
            SaveFileDialog d = new SaveFileDialog { Filter = "日志 (*.log;*.txt)|*.log;*.txt|所有文件 (*.*)|*.*", FileName = "n2_studio.log" };
            if (d.ShowDialog() == true) { File.WriteAllText(d.FileName, GetAllLogText(), Encoding.UTF8); AppendLog("已导出日志：" + d.FileName, "success"); }
        }
    }
}
