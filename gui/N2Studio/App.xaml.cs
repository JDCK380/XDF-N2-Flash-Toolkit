using N2Studio.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace N2Studio
{
    public partial class App : Application
    {
        public static bool IsDark { get; private set; }

        public static void ApplyTheme(bool darkMode)
        {
            IsDark = darkMode;
            ResourceDictionary appRes = Current.Resources;
            string uriStr = darkMode ? "Themes/ThemeDark.xaml" : "Themes/ThemeLight.xaml";
            ResourceDictionary newTheme = new ResourceDictionary { Source = new Uri(uriStr, UriKind.Relative) };

            if (appRes.MergedDictionaries.Count > 0)
                appRes.MergedDictionaries[0] = newTheme;
            else
                appRes.MergedDictionaries.Insert(0, newTheme);
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            foreach (string arg in e.Args)
            {
                if (string.Equals(arg, "--selftest", StringComparison.OrdinalIgnoreCase))
                {
                    int code = RunSelfTest();
                    Shutdown(code);
                    return;
                }
            }

            AppSettings settings = AppSettings.Load(MtkCommandHelper.SettingsPath);
            ApplyTheme(settings.theme == "dark");

            MainWindow win = new MainWindow(settings, true);
            MainWindow = win;
            win.Show();
        }

        private static double Luminance(SolidColorBrush b)
        {
            Color c = b.Color;
            return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        }

        private int RunSelfTest()
        {
            try
            {
                List<PortInfo> ports = PortScanner.ScanPorts();
                Console.WriteLine("[OK] SetupAPI PortScanner: " + ports.Count + " ports");

                string sum;
                List<PartitionRow> gpt = MtkCommandHelper.ParseGptOutput(
                    "boot_b: Offset 0x0c0e0000, Length 0x04000000, Flags 0x4, UUID u1, Type EFI\nTotal disk size:0x3b9800000, sectors:0x3b98000\n", out sum);
                if (gpt.Count != 1 || gpt[0].Name != "boot_b") throw new Exception("ParseGptOutput failed");
                Console.WriteLine("[OK] ParseGptOutput: " + sum);

                List<PartitionRow> n2 = MtkCommandHelper.LoadPartitionsJson(MtkCommandHelper.N2PartitionsJson, 4096);
                if (n2.Count != 59) throw new Exception("Expected 59 N2 partitions, got " + n2.Count);
                Console.WriteLine("[OK] n2_partitions.json (59) OK");

                AppSettings s = AppSettings.Load(MtkCommandHelper.SettingsPath);
                int code;
                string trig = ProcessRunner.RunQuickCapture(s.EffectivePython(), "-u " + MtkCommandHelper.QuoteArg(MtkCommandHelper.N2TriggerScript) + " --check", MtkCommandHelper.GuiDir, null, 8000, out code);
                if (code != 0 || !trig.Contains("330de824646e1f49c4784e2f515fcbb1e47132ea7ecc8ceb034c6c4f42e665ed"))
                    throw new Exception("Trigger check failed: " + trig);
                Console.WriteLine("[OK] N2 trigger check OK");

                ApplyTheme(false);
                double lTextLight = Luminance((SolidColorBrush)Current.FindResource("TextPrimary"));
                double lBgLight = Luminance((SolidColorBrush)Current.FindResource("SheetBg"));
                if (lBgLight - lTextLight < 0.5) throw new Exception("Light theme contrast too low");

                ApplyTheme(true);
                double lTextDark = Luminance((SolidColorBrush)Current.FindResource("TextPrimary"));
                double lBgDark = Luminance((SolidColorBrush)Current.FindResource("SheetBg"));
                if (lTextDark - lBgDark < 0.5) throw new Exception("Dark theme contrast too low");

                ApplyTheme(s.theme == "dark");
                MainWindow win = new MainWindow(s, false);
                for (int i = 0; i < 4; i++) win.SelectPage(i);
                for (int t = 0; t < 4; t++) win.WorkflowView.SetTab(t);
                for (int m = 0; m < 4; m++) win.PartView.SetMode(m);
                for (int t = 0; t < 2; t++) win.SettingsView.SetTab(t);

                win.ApplyLiveTheme(true);
                win.ApplyLiveTheme(false);
                win.ApplyLiveTheme(s.theme == "dark");

                double ramMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
                Console.WriteLine(string.Format("[OK] Paths: GuiDir={0} | MtkRoot={1}", MtkCommandHelper.GuiDir, MtkCommandHelper.MtkRoot));
                Console.WriteLine(string.Format("[OK] Streamlined 4-page MainWindow + WorkflowView(4) + PartitionView(4) + SettingsView(2) OK | RAM: {0:0.0} MB", ramMb));
                Console.WriteLine("SELFTEST_PASSED");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[FAIL] " + ex);
                return 1;
            }
        }
    }
}
