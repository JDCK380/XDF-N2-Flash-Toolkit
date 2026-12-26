using N2Studio.Services;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace N2Studio.Views
{
    public partial class DashboardView : UserControl
    {
        private AppSettings _settings;
        private Action<List<string>, string, bool> _runSingleBromTask;
        private Action _triggerOnly;
        private Action<int> _goWorkflowTab;
        private Action _showDisclaimer;
        private Action<string, string> _log;

        public DashboardView()
        {
            InitializeComponent();
        }

        public void Init(
            AppSettings settings,
            Action<List<string>, string, bool> runSingleBromTask,
            Action triggerOnly,
            Action<int> goWorkflowTab,
            Action showDisclaimer,
            Action<string, string> log)
        {
            _settings = settings;
            _runSingleBromTask = runSingleBromTask;
            _triggerOnly = triggerOnly;
            _goWorkflowTab = goWorkflowTab;
            _showDisclaimer = showDisclaimer;
            _log = log;
        }

        public void SetDeviceStatus(string text, string mode)
        {
            DeviceStatusText.Text = text;
            if (mode == "BROM") StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "SuccessBrush");
            else if (mode == "PRELOADER") StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WarnBrush");
            else StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextMuted");
        }

        public void SetStage(int idx, string hint, bool done)
        {
            Border[] steps = { Step0, Step1, Step2, Step3 };
            for (int i = 0; i < steps.Length; i++)
            {
                if (i < idx || (i == idx && done))
                {
                    steps[i].SetResourceReference(Border.BackgroundProperty, "TealSoftBg");
                    steps[i].SetResourceReference(Border.BorderBrushProperty, "TealBrush");
                }
                else if (i == idx)
                {
                    steps[i].SetResourceReference(Border.BackgroundProperty, "WarnSoftBg");
                    steps[i].SetResourceReference(Border.BorderBrushProperty, "WarnBrush");
                }
                else
                {
                    steps[i].SetResourceReference(Border.BackgroundProperty, "CardBg");
                    steps[i].SetResourceReference(Border.BorderBrushProperty, "BorderHairline");
                }
            }
            StageHint.Text = "  ·  " + hint;
        }

        public void SetBusy(bool busy)
        {
            BtnTriggerOnly.IsEnabled = !busy;
        }

        private void OnViewDisclaimer(object sender, RoutedEventArgs e) { _showDisclaimer(); }

        private void OnCheckPayload(object sender, RoutedEventArgs e)
        {
            int code;
            string outTxt = ProcessRunner.RunQuickCapture(
                _settings.EffectivePython(),
                "-u " + MtkCommandHelper.QuoteArg(MtkCommandHelper.N2TriggerScript) + " --check",
                MtkCommandHelper.GuiDir, null, 8000, out code);
            CheckHint.Text = (code == 0 ? "自检通过：" : "自检失败：") + outTxt.Trim();
            _log("[N2自检] " + outTxt.Trim(), code == 0 ? "success" : "error");
        }

        private void OnTriggerOnly(object sender, RoutedEventArgs e) { _triggerOnly(); }
        private void OnGoBackup(object sender, RoutedEventArgs e) { _goWorkflowTab(0); }
        private void OnGoGsi(object sender, RoutedEventArgs e) { _goWorkflowTab(1); }
        private void OnGoRestore(object sender, RoutedEventArgs e) { _goWorkflowTab(2); }
        private void OnGoAdb(object sender, RoutedEventArgs e) { _goWorkflowTab(3); }

        private void OnQuickBackupSuper(object sender, RoutedEventArgs e)
        {
            string toolRoot = System.IO.Directory.GetParent(MtkCommandHelper.GuiDir)?.FullName ?? MtkCommandHelper.MtkRoot;
            string outDir = System.IO.Path.Combine(toolRoot, "backups", "super_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            string outFile = System.IO.Path.Combine(outDir, "super.img");
            if (MessageBox.Show(Window.GetWindow(this),
                "即将备份您平板当前的原厂 super 分区（约 9.00 GiB，USB WinUSB 高速约需 4~6 分钟）。\n\n" +
                "保存路径：\n" + outFile + "\n\n" +
                "点击「是」后，请拔掉旧线、确认平板完全关机、不按任何按键插入 USB 线开始备份。",
                "第一步：备份自己的 super 分区",
                MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            System.IO.Directory.CreateDirectory(outDir);
            _log("即将备份自己的 super 分区 (9.00 GiB) → " + outFile, "info");
            _runSingleBromTask(new List<string> { "r", "super", outFile }, "备份自己的 super 分区 (9.00 GiB)", true);
        }

        private void OnQuickPrintGpt(object sender, RoutedEventArgs e) { _runSingleBromTask(new List<string> { "printgpt" }, "读取分区表 (GPT)", true); }
        private void OnQuickReset(object sender, RoutedEventArgs e) { _runSingleBromTask(new List<string> { "reset" }, "重启设备", true); }
    }
}
