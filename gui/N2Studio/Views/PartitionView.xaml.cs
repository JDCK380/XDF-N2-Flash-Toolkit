using Microsoft.Win32;
using N2Studio.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace N2Studio.Views
{
    public partial class PartitionView : UserControl
    {
        public ObservableCollection<PartitionRow> Rows { get; private set; } = new ObservableCollection<PartitionRow>();
        private Action<List<string>, string, bool> _runSingleBromTask;
        private Action<List<DeviceStep>, string, string> _runStepQueue;
        private Action<string, string> _log;
        private bool _ready;

        public PartitionView()
        {
            InitializeComponent();
            PartGrid.ItemsSource = Rows;
            _ready = true;
        }

        public void Init(
            Action<List<string>, string, bool> runSingleBromTask,
            Action<List<DeviceStep>, string, string> runStepQueue,
            Action<string, string> log)
        {
            _runSingleBromTask = runSingleBromTask;
            _runStepQueue = runStepQueue;
            _log = log;
            ReadDirBox.Text = Path.Combine(MtkCommandHelper.MtkRoot, "backups");
            if (File.Exists(MtkCommandHelper.N2PartitionsJson))
            {
                List<PartitionRow> list = MtkCommandHelper.LoadPartitionsJson(MtkCommandHelper.N2PartitionsJson, 4096);
                SetPartitions(list, "N2 分区表");
            }
            ApplyMode();
        }

        public void SetPartitions(List<PartitionRow> list, string source)
        {
            Rows.Clear();
            foreach (PartitionRow r in list) Rows.Add(r);
            SummaryText.Text = string.Format("共 {0} 个分区 · {1}", Rows.Count, source);
            ApplyFilter();
        }

        public void SetMode(int idx)
        {
            if (idx == 0) SegFlash.IsChecked = true;
            else if (idx == 1) SegRead.IsChecked = true;
            else if (idx == 2) SegErase.IsChecked = true;
            else SegRaw.IsChecked = true;
            ApplyMode();
        }

        private void OnModeChanged(object sender, RoutedEventArgs e)
        {
            if (_ready) ApplyMode();
        }

        private void ApplyMode()
        {
            bool isFlash = SegFlash.IsChecked == true;
            bool isRead = SegRead.IsChecked == true;
            bool isErase = SegErase.IsChecked == true;
            bool isRaw = SegRaw.IsChecked == true;

            ToolbarRow.Visibility = isRaw ? Visibility.Collapsed : Visibility.Visible;
            TableCard.Visibility = isRaw ? Visibility.Collapsed : Visibility.Visible;
            RawPanel.Visibility = isRaw ? Visibility.Visible : Visibility.Collapsed;

            ActionBarFlash.Visibility = isFlash ? Visibility.Visible : Visibility.Collapsed;
            ActionBarRead.Visibility = isRead ? Visibility.Visible : Visibility.Collapsed;
            ActionBarErase.Visibility = isErase ? Visibility.Visible : Visibility.Collapsed;

            BtnAutoMatch.Visibility = isFlash ? Visibility.Visible : Visibility.Collapsed;
            OnlyBoundCb.Visibility = isFlash ? Visibility.Visible : Visibility.Collapsed;
            BtnQuickBoot.Visibility = (isRead || isErase) ? Visibility.Visible : Visibility.Collapsed;
            BtnQuickNoUd.Visibility = isRead ? Visibility.Visible : Visibility.Collapsed;
            BtnQuickNone.Visibility = (isRead || isErase) ? Visibility.Visible : Visibility.Collapsed;

            ColImage.Visibility = isFlash ? Visibility.Visible : Visibility.Collapsed;
            ColStatus.Visibility = isFlash ? Visibility.Visible : Visibility.Collapsed;
            ColActions.Visibility = isFlash ? Visibility.Visible : Visibility.Collapsed;

            ApplyFilter();
        }

        private void OnFilterChanged(object sender, RoutedEventArgs e) { ApplyFilter(); }

        private void ApplyFilter()
        {
            if (!_ready) return;
            string kw = (SearchBox.Text ?? "").Trim().ToLowerInvariant();
            bool onlyBound = SegFlash.IsChecked == true && OnlyBoundCb.IsChecked == true;
            ICollectionView view = CollectionViewSource.GetDefaultView(Rows);
            if (view == null) return;
            view.Filter = delegate(object item)
            {
                PartitionRow r = item as PartitionRow;
                if (r == null) return false;
                if (onlyBound && string.IsNullOrEmpty(r.ImagePath)) return false;
                if (!string.IsNullOrEmpty(kw) && r.Name.ToLowerInvariant().IndexOf(kw) < 0) return false;
                return true;
            };
            view.Refresh();
        }

        public int AutoMatchFolder(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return 0;
            int matched = 0;
            string[] files = Directory.GetFiles(dir);
            foreach (PartitionRow row in Rows)
            {
                foreach (string f in files)
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".img" && ext != ".bin") continue;
                    if (string.Equals(Path.GetFileNameWithoutExtension(f), row.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        row.SetImage(f);
                        matched++;
                        break;
                    }
                }
            }
            ApplyFilter();
            return matched;
        }

        private void OnPrintGpt(object sender, RoutedEventArgs e)
        {
            _runSingleBromTask(new List<string> { "printgpt" }, "读取 GPT 分区表", true);
        }

        private void OnLoadN2Json(object sender, RoutedEventArgs e)
        {
            if (File.Exists(MtkCommandHelper.N2PartitionsJson))
            {
                List<PartitionRow> list = MtkCommandHelper.LoadPartitionsJson(MtkCommandHelper.N2PartitionsJson, 4096);
                SetPartitions(list, "n2_partitions.json");
                _log("已载入 XDF-N2 分区表（" + list.Count + " 个分区）。", "success");
            }
        }

        private void OnAutoMatchFolder(object sender, RoutedEventArgs e)
        {
            OpenFolderDialog dlg = new OpenFolderDialog { Title = "选择包含分区镜像 (.img/.bin) 的文件夹" };
            if (dlg.ShowDialog() == true)
            {
                int n = AutoMatchFolder(dlg.FolderName);
                _log(string.Format("自动匹配完成：{0} 个分区已绑定镜像。", n), n > 0 ? "success" : "warn");
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDropFiles(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            int n = 0;
            foreach (string f in files)
            {
                if (Directory.Exists(f)) { n += AutoMatchFolder(f); continue; }
                string stem = Path.GetFileNameWithoutExtension(f);
                PartitionRow hit = Rows.FirstOrDefault(r => string.Equals(r.Name, stem, StringComparison.OrdinalIgnoreCase));
                if (hit != null) { hit.SetImage(f); n++; }
            }
            _log("拖放匹配完成：绑定 " + n + " 个分区镜像。", n > 0 ? "success" : "warn");
            ApplyFilter();
        }

        private void OnRowPick(object sender, RoutedEventArgs e)
        {
            PartitionRow row = (sender as FrameworkElement)?.DataContext as PartitionRow;
            if (row == null) return;
            OpenFileDialog dlg = new OpenFileDialog { Title = "选择刷入 " + row.Name + " 的镜像", Filter = "镜像 (*.img;*.bin)|*.img;*.bin|所有文件 (*.*)|*.*" };
            if (dlg.ShowDialog() == true)
            {
                row.SetImage(dlg.FileName);
                _log(string.Format("已绑定 {0} ← {1} ({2})", row.Name, row.ImageFileName, row.ValidationText), row.IsOverflow ? "error" : "info");
            }
        }

        private void OnRowClear(object sender, RoutedEventArgs e)
        {
            PartitionRow row = (sender as FrameworkElement)?.DataContext as PartitionRow;
            if (row != null) row.ClearImage();
        }

        private void OnFlashSelected(object sender, RoutedEventArgs e)
        {
            List<PartitionRow> sel = Rows.Where(r => r.IsSelected && !string.IsNullOrEmpty(r.ImagePath)).ToList();
            if (sel.Count == 0) { _log("请先为至少一个分区选择镜像。", "warn"); return; }
            PartitionRow bad = sel.FirstOrDefault(r => r.IsOverflow);
            if (bad != null) { MessageBox.Show(Window.GetWindow(this), bad.Name + " 镜像校验未通过：" + bad.ValidationText, "拦截刷写", MessageBoxButton.OK, MessageBoxImage.Error); return; }

            StringBuilder sb = new StringBuilder("即将刷写 " + sel.Count + " 个分区");
            if (sel.Count > 1) sb.Append("（将按 XDF-N2 单次 DA 规则逐个分步引导）");
            sb.AppendLine("：\n");
            foreach (PartitionRow r in sel) sb.AppendLine("• " + r.Name + "  ←  " + r.ImageFileName + "  (" + MtkCommandHelper.FormatSize(r.ImageSize) + ")");
            if (MessageBox.Show(Window.GetWindow(this), sb.ToString(), "确认刷写分区", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            if (sel.Count == 1)
            {
                PartitionRow r = sel[0];
                _runSingleBromTask(new List<string> { "w", r.Name, r.ImagePath }, "刷写 " + r.Name, true);
            }
            else
            {
                List<DeviceStep> steps = new List<DeviceStep>();
                foreach (PartitionRow r in sel)
                    steps.Add(new DeviceStep { Key = "w_" + r.Name, Args = new List<string> { "w", r.Name, r.ImagePath }, Label = "刷写 " + r.Name });
                _runStepQueue(steps, "分步刷写 " + sel.Count + " 个分区", null);
            }
        }

        private void OnPickReadDir(object sender, RoutedEventArgs e)
        {
            OpenFolderDialog dlg = new OpenFolderDialog { Title = "选择备份保存目录" };
            if (dlg.ShowDialog() == true) ReadDirBox.Text = dlg.FolderName;
        }

        private void OnReadSelected(object sender, RoutedEventArgs e)
        {
            List<PartitionRow> sel = Rows.Where(r => r.IsSelected).ToList();
            if (sel.Count == 0) { _log("请先勾选要读取的分区。", "warn"); return; }
            string dir = ReadDirBox.Text.Trim();
            if (string.IsNullOrEmpty(dir)) { _log("请指定保存目录。", "warn"); return; }
            Directory.CreateDirectory(dir);
            string parts = string.Join(",", sel.Select(r => r.Name));
            string files = string.Join(",", sel.Select(r => Path.Combine(dir, r.Name + ".img")));
            _runSingleBromTask(new List<string> { "r", parts, files }, "读取 " + sel.Count + " 个分区", true);
        }

        private void OnSelectBoot(object sender, RoutedEventArgs e)
        {
            foreach (PartitionRow r in Rows)
            {
                string l = r.Name.ToLowerInvariant();
                r.IsSelected = l.Contains("boot") || l.Contains("vbmeta") || l.Contains("dtbo") || l.Contains("lk") || l.Contains("seccfg");
            }
        }
        private void OnSelectNoSuperUserdata(object sender, RoutedEventArgs e)
        {
            foreach (PartitionRow r in Rows)
                r.IsSelected = !string.Equals(r.Name, "userdata", StringComparison.OrdinalIgnoreCase) && !string.Equals(r.Name, "super", StringComparison.OrdinalIgnoreCase);
        }
        private void OnSelectNone(object sender, RoutedEventArgs e) { foreach (PartitionRow r in Rows) r.IsSelected = false; }
        private void OnSelectUnlockWipe(object sender, RoutedEventArgs e)
        {
            foreach (PartitionRow r in Rows)
            {
                string l = r.Name.ToLowerInvariant();
                r.IsSelected = (l == "metadata" || l == "userdata");
            }
        }

        private void OnEraseSelected(object sender, RoutedEventArgs e)
        {
            List<PartitionRow> sel = Rows.Where(r => r.IsSelected).ToList();
            if (sel.Count == 0) { _log("请先勾选要擦除的分区。", "warn"); return; }
            string parts = string.Join(", ", sel.Select(r => r.Name));
            if (MessageBox.Show(Window.GetWindow(this), "即将永久擦除分区：\n" + parts + (sel.Count > 1 ? "\n（将按单次 DA 规则逐个分步擦除）" : ""), "确认擦除", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            if (sel.Count == 1)
            {
                _runSingleBromTask(new List<string> { "e", sel[0].Name }, "擦除 " + sel[0].Name, true);
            }
            else
            {
                List<DeviceStep> steps = new List<DeviceStep>();
                foreach (PartitionRow r in sel)
                    steps.Add(new DeviceStep { Key = "e_" + r.Name, Args = new List<string> { "e", r.Name }, Label = "擦除 " + r.Name });
                _runStepQueue(steps, "分步擦除 " + sel.Count + " 个分区", null);
            }
        }

        private void OnRoClick(object sender, RoutedEventArgs e) { _runSingleBromTask(new List<string> { "ro", RoOffBox.Text.Trim(), RoLenBox.Text.Trim(), RoFileBox.Text.Trim() }, "按偏移读取 (ro)", true); }
        private void OnWoClick(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(Window.GetWindow(this), "高危操作：即将按字节偏移写入闪存！确认继续？", "确认写入", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                _runSingleBromTask(new List<string> { "wo", RoOffBox.Text.Trim(), RoLenBox.Text.Trim(), RoFileBox.Text.Trim() }, "按偏移写入 (wo)", true);
        }
    }
}
