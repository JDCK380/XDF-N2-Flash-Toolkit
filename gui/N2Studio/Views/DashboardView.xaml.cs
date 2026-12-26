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
        private void OnGoGsi(object sender, RoutedEventArgs e) { _goWorkflowTab(0); }
        private void OnGoRestore(object sender, RoutedEventArgs e) { _goWorkflowTab(1); }
        private void OnGoBackup(object sender, RoutedEventArgs e) { _goWorkflowTab(2); }
        private void OnGoAdb(object sender, RoutedEventArgs e) { _goWorkflowTab(3); }
        private void OnQuickPrintGpt(object sender, RoutedEventArgs e) { _runSingleBromTask(new List<string> { "printgpt" }, "读取分区表 (GPT)", true); }
        private void OnQuickReset(object sender, RoutedEventArgs e) { _runSingleBromTask(new List<string> { "reset" }, "重启设备", true); }
    }
}
