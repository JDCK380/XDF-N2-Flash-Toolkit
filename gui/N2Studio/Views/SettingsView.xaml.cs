using N2Studio.Services;
using System;
using System.Windows;
using System.Windows.Controls;

namespace N2Studio.Views
{
    public partial class SettingsView : UserControl
    {
        private AppSettings _opt;
        private Action _onChanged;
        private Action _onSave;
        private bool _loading;
        private bool _ready;

        public SettingsView()
        {
            InitializeComponent();
            DisclaimerBox.Text = MtkCommandHelper.DisclaimerText;
            _ready = true;
        }

        public void Init(AppSettings opt, Action onChanged, Action onSave)
        {
            _opt = opt;
            _onChanged = onChanged;
            _onSave = onSave;
            LoadValues();
        }

        public void SetSerialQuick(string mode, string port)
        {
            _loading = true;
            _opt.serialport_mode = mode;
            _opt.serialport = port;
            SelectComboByPrefix(SpModeCombo, mode);
            SpBox.Text = port;
            _loading = false;
        }

        private void LoadValues()
        {
            _loading = true;
            SelectComboByPrefix(SpModeCombo, _opt.serialport_mode);
            SpBox.Text = _opt.serialport;
            PyBox.Text = _opt.python_exe;
            AdbBox.Text = _opt.adb_exe;
            _loading = false;
        }

        private static void SelectComboByPrefix(ComboBox cb, string val)
        {
            string want = val ?? "auto";
            for (int i = 0; i < cb.Items.Count; i++)
            {
                string txt = (cb.Items[i] as ComboBoxItem)?.Content?.ToString() ?? "";
                if (string.Equals(txt, want, StringComparison.OrdinalIgnoreCase)) { cb.SelectedIndex = i; return; }
            }
            cb.SelectedIndex = 0;
        }

        private string ComboVal(ComboBox cb) { return (cb.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "auto"; }

        private void OnTab(object s, RoutedEventArgs e)
        {
            if (!_ready) return;
            PanelConn.Visibility = SegConn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PanelDisclaimer.Visibility = SegDisclaimer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetTab(int idx)
        {
            if (idx == 0) SegConn.IsChecked = true;
            else SegDisclaimer.IsChecked = true;
            OnTab(null, null);
        }

        private void OnAnyChanged(object s, RoutedEventArgs e) { Sync(); }
        private void OnAnyChanged(object s, TextChangedEventArgs e) { Sync(); }
        private void OnAnyChanged(object s, SelectionChangedEventArgs e) { Sync(); }

        private void Sync()
        {
            if (!_ready || _loading || _opt == null) return;
            _opt.serialport_mode = ComboVal(SpModeCombo);
            _opt.serialport = SpBox.Text.Trim();
            _opt.python_exe = PyBox.Text.Trim();
            _opt.adb_exe = AdbBox.Text.Trim();
            if (_onChanged != null) _onChanged();
        }

        private void OnSave(object s, RoutedEventArgs e) { Sync(); if (_onSave != null) _onSave(); }

        private void OnPresetUsbFast(object s, RoutedEventArgs e)
        {
            _loading = true;
            SelectComboByPrefix(SpModeCombo, "auto");
            SpBox.Text = "";
            _opt.serial_chunk_size = "4096";
            _opt.xflash_param_pkt = "0x2008";
            _opt.usb_write_pkt = "0x40000";
            _loading = false;
            Sync();
            if (_onSave != null) _onSave();
        }

        private void OnPresetSerialSafe(object s, RoutedEventArgs e)
        {
            _loading = true;
            SelectComboByPrefix(SpModeCombo, "detect");
            _opt.serial_chunk_size = "4096";
            _opt.xflash_param_pkt = "0x2008";
            _opt.usb_write_pkt = "0x40000";
            _loading = false;
            Sync();
            if (_onSave != null) _onSave();
        }
    }
}
