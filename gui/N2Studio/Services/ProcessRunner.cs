using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace N2Studio.Services
{
    public class ProcessRunner
    {
        private static readonly Regex AnsiRe = new Regex(@"\x1b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);
        private static readonly Regex ProgressRe = new Regex(@"\|[█\-]+\|\s*(\d+(?:\.\d+)?)%\s*(.*)", RegexOptions.Compiled);
        private static readonly Regex SpeedRe = new Regex(@"(\d+(?:\.\d+)?)\s*(MB/s|KB/s|GB/s|B/s)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex BromReadyRe = new Regex(@"BROM_READY\s+(COM\d+|USB)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Harmless expected MTK V6 / WinUSB fallback chatter on XDF-N2 that should never spam red errors
        private static readonly string[] IgnoredNoiseSubstrings =
        {
            "Failed to dump preloader from ram",
            "Target config is still unset after the initial connection attempt",
            "Trying fallback backend",
            "Access denied with default backend, connected via fallback backend",
            "Interface claim failed on default backend, trying fallback backend",
            "Status: Handshake failed, retrying..."
        };

        private Process _proc;
        private volatile bool _stopped;
        private volatile bool _stopping;

        public int? CurrentPid { get; private set; }
        public bool IsRunning { get; private set; }

        public event Action<string, string> OnLog;
        public event Action<int, string, string> OnProgress;
        public event Action<int, string> OnCompleted;

        private static bool ShouldSuppressNoise(string line)
        {
            foreach (string s in IgnoredNoiseSubstrings)
            {
                if (line.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            // Also suppress bare empty "[LIB]:" header lines left by mtkclient logger
            string t = line.Trim();
            if (t == "DaHandler" || t == "Preloader" || t == "DAXML" || t == "DaHandler - [LIB]:" || t == "Preloader - [LIB]:")
                return true;
            return false;
        }

        public void StartMtk(AppSettings settings, List<string> mtkArgs)
        {
            string pyExe = settings.EffectivePython();
            string scriptPath = MtkCommandHelper.GetMtkScript(settings);
            string engineRoot = MtkCommandHelper.GetEngineRoot(settings);

            StringBuilder sb = new StringBuilder("-u ").Append(MtkCommandHelper.QuoteArg(scriptPath));
            foreach (string a in mtkArgs) sb.Append(' ').Append(MtkCommandHelper.QuoteArg(a));

            Dictionary<string, string> env = BuildMtkEnv(settings, engineRoot);
            StartProcess(pyExe, sb.ToString(), MtkCommandHelper.MtkRoot, env, false);
        }

        public void StartPythonScript(AppSettings settings, string scriptPath, List<string> scriptArgs, string workDir)
        {
            string pyExe = settings.EffectivePython();
            StringBuilder sb = new StringBuilder("-u ").Append(MtkCommandHelper.QuoteArg(scriptPath));
            if (scriptArgs != null)
            {
                foreach (string a in scriptArgs) sb.Append(' ').Append(MtkCommandHelper.QuoteArg(a));
            }
            Dictionary<string, string> env = BuildMtkEnv(settings, MtkCommandHelper.MtkRoot);
            StartProcess(pyExe, sb.ToString(), string.IsNullOrEmpty(workDir) ? MtkCommandHelper.MtkRoot : workDir, env, false);
        }

        public void StartExternal(string exePath, string arguments, string workDir)
        {
            Dictionary<string, string> env = new Dictionary<string, string>
            {
                { "PYTHONUNBUFFERED", "1" },
                { "PYTHONIOENCODING", "utf-8" }
            };
            StartProcess(exePath, arguments ?? "", string.IsNullOrEmpty(workDir) ? MtkCommandHelper.MtkRoot : workDir, env, false);
        }

        private static Dictionary<string, string> BuildMtkEnv(AppSettings settings, string engineRoot)
        {
            Dictionary<string, string> env = new Dictionary<string, string>
            {
                { "PYTHONUNBUFFERED", "1" },
                { "PYTHONIOENCODING", "utf-8" }
            };
            string pp = Environment.GetEnvironmentVariable("PYTHONPATH") ?? "";
            env["PYTHONPATH"] = string.IsNullOrEmpty(pp) ? engineRoot : engineRoot + ";" + pp;

            if (!string.IsNullOrWhiteSpace(settings.serial_chunk_size)) env["MTK_SERIAL_CHUNK"] = settings.serial_chunk_size.Trim();
            if (!string.IsNullOrWhiteSpace(settings.serial_rx_buf)) env["MTK_SERIAL_RX_BUF"] = settings.serial_rx_buf.Trim();
            if (!string.IsNullOrWhiteSpace(settings.serial_tx_pkt)) env["MTK_SERIAL_TX_PKT"] = settings.serial_tx_pkt.Trim();
            if (!string.IsNullOrWhiteSpace(settings.xflash_param_pkt)) env["MTK_XFLASH_PARAM_PKT"] = settings.xflash_param_pkt.Trim();
            if (!string.IsNullOrWhiteSpace(settings.usb_write_pkt)) env["MTK_USB_WRITE_PKT"] = settings.usb_write_pkt.Trim();
            return env;
        }

        public void StartN2Trigger(AppSettings settings, int timeoutSec, Action<bool, string, string> onDone)
        {
            string pyExe = settings.EffectivePython();
            string script = MtkCommandHelper.N2TriggerScript;
            // Always wait for fresh powered-off plug-in (default fresh=True in N2_brom_trigger.py)
            string args = string.Format("-u {0} --timeout {1}", MtkCommandHelper.QuoteArg(script), timeoutSec);
            Dictionary<string, string> env = new Dictionary<string, string>
            {
                { "PYTHONUNBUFFERED", "1" },
                { "PYTHONIOENCODING", "utf-8" }
            };

            string detected = "";
            Action<string, string> logHook = null;
            Action<int, string> doneHook = null;

            logHook = delegate(string line, string lvl)
            {
                Match m = BromReadyRe.Match(line);
                if (m.Success) detected = m.Groups[1].Value.ToUpperInvariant();
            };
            doneHook = delegate(int code, string fullOut)
            {
                OnLog -= logHook;
                OnCompleted -= doneHook;
                if (string.IsNullOrEmpty(detected))
                {
                    Match m = BromReadyRe.Match(fullOut ?? "");
                    if (m.Success) detected = m.Groups[1].Value.ToUpperInvariant();
                }
                bool ok = (code == 0 && !string.IsNullOrEmpty(detected));
                string msg = ok
                    ? string.Format("全新 BROM 已就绪 ({0})。", detected)
                    : (_stopped ? "已手动停止等待。" : "未达到 BROM 状态，请拔线确认关机后重试。");
                if (onDone != null) onDone(ok, detected, msg);
            };

            OnLog += logHook;
            OnCompleted += doneHook;
            StartProcess(pyExe, args, Path.GetDirectoryName(script), env, true);
        }

        public static string RunQuickCapture(string exe, string args, string workDir, string stdinText, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = stdinText != null,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                psi.Environment["PYTHONIOENCODING"] = "utf-8";
                psi.Environment["PYTHONUNBUFFERED"] = "1";

                using (Process p = Process.Start(psi))
                {
                    if (stdinText != null)
                    {
                        p.StandardInput.Write(stdinText);
                        p.StandardInput.Close();
                    }
                    string so = p.StandardOutput.ReadToEnd();
                    string se = p.StandardError.ReadToEnd();
                    p.WaitForExit(timeoutMs);
                    exitCode = p.HasExited ? p.ExitCode : -1;
                    return string.IsNullOrEmpty(se) ? so : (so + "\n" + se).Trim();
                }
            }
            catch (Exception ex)
            {
                return "启动失败: " + ex.Message;
            }
        }

        private void StartProcess(string exe, string args, string workDir, Dictionary<string, string> env, bool isTrigger)
        {
            _stopped = false;
            _stopping = false;
            IsRunning = true;

            Task.Run(delegate
            {
                StringBuilder full = new StringBuilder();
                int code = -1;
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = args,
                        WorkingDirectory = workDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        RedirectStandardInput = true
                    };
                    foreach (KeyValuePair<string, string> kv in env) psi.Environment[kv.Key] = kv.Value;

                    _proc = new Process { StartInfo = psi };
                    _proc.Start();
                    CurrentPid = _proc.Id;
                    try { _proc.StandardInput.Close(); } catch { }

                    object sync = new object();
                    int lastProg = -1;

                    Action<string, bool> handle = delegate(string raw, bool isCr)
                    {
                        string text = AnsiRe.Replace(raw, "").TrimEnd();
                        if (string.IsNullOrWhiteSpace(text)) return;
                        if (ShouldSuppressNoise(text)) return;

                        Match pm = ProgressRe.Match(text);
                        if (pm.Success)
                        {
                            double pctD;
                            double.TryParse(pm.Groups[1].Value, out pctD);
                            int pct = Math.Max(0, Math.Min(100, (int)Math.Round(pctD)));
                            string det = pm.Groups[2].Value.Trim();
                            Match sm = SpeedRe.Match(det);
                            string spd = sm.Success ? sm.Value : "";
                            EmitProgress(pct, spd, det);
                            if (pct >= 100 && lastProg != 100)
                            {
                                EmitLog(text, "success");
                                lock (sync) { full.AppendLine(text); }
                            }
                            lastProg = pct;
                            return;
                        }
                        if (isCr && (text.Contains("Progress") || text.Contains("Done ")))
                        {
                            EmitProgress(Math.Max(0, lastProg), "", text);
                            return;
                        }
                        string display = isTrigger ? "[N2] " + text : text;
                        EmitLog(display, ClassifyLevel(display));
                        lock (sync) { full.AppendLine(text); }
                    };

                    Task t1 = Task.Run(delegate { ReadStream(_proc.StandardOutput.BaseStream, handle); });
                    Task t2 = Task.Run(delegate { ReadStream(_proc.StandardError.BaseStream, handle); });
                    Task.WaitAll(new Task[] { t1, t2 }, 60000 * 60 * 12);
                    if (!_proc.WaitForExit(2000)) KillTree(_proc, CurrentPid);
                    try { code = _proc.ExitCode; } catch { code = -1; }
                }
                catch (Exception ex)
                {
                    if (!_stopped)
                    {
                        string msg = "子进程异常: " + ex.Message;
                        EmitLog(msg, "error");
                        full.AppendLine(msg);
                    }
                }
                finally
                {
                    if (_stopped) EmitLog("任务已被中止。", "warn");
                    IsRunning = false;
                    CurrentPid = null;
                    try { if (_proc != null) _proc.Dispose(); } catch { }
                    _proc = null;
                    Action<int, string> done = OnCompleted;
                    if (done != null) done(code, full.ToString());
                }
            });
        }

        private void ReadStream(Stream s, Action<string, bool> onSeg)
        {
            byte[] buf = new byte[4096];
            MemoryStream pending = new MemoryStream();
            try
            {
                while (!_stopped)
                {
                    int n = s.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    pending.Write(buf, 0, n);
                    byte[] all = pending.ToArray();
                    int start = 0;
                    for (int i = 0; i < all.Length; i++)
                    {
                        byte b = all[i];
                        if (b == (byte)'\r' || b == (byte)'\n')
                        {
                            int len = i - start;
                            if (len > 0)
                            {
                                string seg = Encoding.UTF8.GetString(all, start, len);
                                bool isCr = (b == (byte)'\r');
                                if (isCr && i + 1 < all.Length && all[i + 1] == (byte)'\n') { isCr = false; i++; }
                                onSeg(seg, isCr);
                            }
                            else if (b == (byte)'\r' && i + 1 < all.Length && all[i + 1] == (byte)'\n') i++;
                            start = i + 1;
                        }
                    }
                    pending.SetLength(0);
                    if (start < all.Length) pending.Write(all, start, all.Length - start);
                }
                if (!_stopped && pending.Length > 0) onSeg(Encoding.UTF8.GetString(pending.ToArray()), false);
            }
            catch { }
        }

        public void Stop()
        {
            _stopped = true;
            if (_stopping) return;
            _stopping = true;
            Process p = _proc;
            int? pid = CurrentPid;
            Task.Run(delegate { KillTree(p, pid); });
        }

        public static void KillTree(Process proc, int? pid)
        {
            int target = pid ?? 0;
            if (target == 0 && proc != null) { try { target = proc.Id; } catch { } }
            if (target > 0)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("taskkill", "/F /T /PID " + target)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (Process tk = Process.Start(psi)) { if (tk != null) tk.WaitForExit(4000); }
                }
                catch { }
            }
            if (proc != null)
            {
                try { if (!proc.HasExited) proc.Kill(); } catch { }
                try { proc.StandardOutput.Close(); } catch { }
                try { proc.StandardError.Close(); } catch { }
            }
        }

        private void EmitLog(string text, string level)
        {
            Action<string, string> h = OnLog;
            if (h != null) h(text, level);
        }

        private void EmitProgress(int pct, string spd, string det)
        {
            Action<int, string, string> h = OnProgress;
            if (h != null) h(pct, spd, det);
        }

        public static string ClassifyLevel(string line)
        {
            string low = line.ToLowerInvariant();
            if (low.Contains("error") || low.Contains("failed") || low.Contains("traceback") || low.Contains("exception") || low.Contains("abort") || low.Contains("[失败]"))
                return "error";
            if (low.Contains("warning") || low.Contains("warn:") || low.Contains("timeout") || low.Contains("waiting for") || low.Contains("please unplug"))
                return "warn";
            if (low.Contains("successfully") || low.Contains("brom_ready") || low.Contains("done ") || low.Contains("finished") || low.Contains("dumped ") || low.Contains("[ok]") || low.Contains("success"))
                return "success";
            return "info";
        }
    }
}
