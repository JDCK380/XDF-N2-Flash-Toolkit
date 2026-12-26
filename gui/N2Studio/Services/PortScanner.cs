using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace N2Studio.Services
{
    public static class PortScanner
    {
        private static readonly Guid GuidDevClassPorts = new Guid("4D36E978-E325-11CE-BFC1-08002BE10318");
        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_ALLCLASSES = 0x00000004;
        private const uint SPDRP_DEVICEDESC = 0x00000000;
        private const uint SPDRP_HARDWAREID = 0x00000001;
        private const uint SPDRP_FRIENDLYNAME = 0x0000000C;

        private static readonly Regex ComRegex = new Regex(@"\((COM\d+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex VidRegex = new Regex(@"VID_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PidRegex = new Regex(@"PID_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetupDiGetDeviceRegistryProperty(
            IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, uint property,
            out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        public static List<PortInfo> ScanPorts()
        {
            Dictionary<string, PortInfo> map = new Dictionary<string, PortInfo>(StringComparer.OrdinalIgnoreCase);

            try
            {
                Guid cls = GuidDevClassPorts;
                IntPtr infoSet = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, DIGCF_PRESENT);
                if (infoSet != IntPtr.Zero && infoSet != new IntPtr(-1))
                {
                    try
                    {
                        uint idx = 0;
                        SP_DEVINFO_DATA devData = new SP_DEVINFO_DATA();
                        devData.cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>();

                        while (SetupDiEnumDeviceInfo(infoSet, idx, ref devData))
                        {
                            idx++;
                            string friendly = ReadStringProp(infoSet, ref devData, SPDRP_FRIENDLYNAME);
                            if (string.IsNullOrEmpty(friendly)) continue;
                            Match cm = ComRegex.Match(friendly);
                            if (!cm.Success) continue;

                            string dev = cm.Groups[1].Value.ToUpperInvariant();
                            string hwid = ReadStringProp(infoSet, ref devData, SPDRP_HARDWAREID);
                            int? vid = null, pid = null;
                            Match vm = VidRegex.Match(hwid);
                            if (vm.Success)
                            {
                                int v;
                                if (int.TryParse(vm.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) vid = v;
                            }
                            Match pm = PidRegex.Match(hwid);
                            if (pm.Success)
                            {
                                int p;
                                if (int.TryParse(pm.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out p)) pid = p;
                            }

                            string mode = "OTHER";
                            if (vid == 0x0E8D)
                            {
                                if (pid == 0x0003) mode = "BROM";
                                else if (pid == 0x2000) mode = "PRELOADER";
                                else mode = "MTK_OTHER";
                            }

                            map[dev] = new PortInfo
                            {
                                Device = dev,
                                Description = friendly,
                                Hwid = hwid.Split('\0')[0],
                                Vid = vid,
                                Pid = pid,
                                Mode = mode
                            };
                        }
                    }
                    finally
                    {
                        SetupDiDestroyDeviceInfoList(infoSet);
                    }
                }
            }
            catch { }

            // Merge Registry SERIALCOMM fallback
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
                {
                    if (key != null)
                    {
                        foreach (string valName in key.GetValueNames())
                        {
                            string dev = Convert.ToString(key.GetValue(valName) ?? "").Trim().ToUpperInvariant();
                            if (!string.IsNullOrEmpty(dev) && !map.ContainsKey(dev))
                            {
                                map[dev] = new PortInfo { Device = dev, Description = dev, Hwid = "", Mode = "OTHER" };
                            }
                        }
                    }
                }
            }
            catch { }

            // Also detect WinUSB/libusb BROM (0E8D:0003) devices that do not expose a COM port
            bool hasBrom = false;
            foreach (PortInfo pi in map.Values) if (pi.Mode == "BROM") { hasBrom = true; break; }
            if (!hasBrom)
            {
                try
                {
                    IntPtr usbSet = SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
                    if (usbSet != IntPtr.Zero && usbSet != new IntPtr(-1))
                    {
                        try
                        {
                            uint idx = 0;
                            SP_DEVINFO_DATA devData = new SP_DEVINFO_DATA();
                            devData.cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>();
                            while (SetupDiEnumDeviceInfo(usbSet, idx, ref devData))
                            {
                                idx++;
                                string hwid = ReadStringProp(usbSet, ref devData, SPDRP_HARDWAREID);
                                if (hwid.IndexOf("VID_0E8D&PID_0003", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    string desc = ReadStringProp(usbSet, ref devData, SPDRP_DEVICEDESC);
                                    map["USB"] = new PortInfo
                                    {
                                        Device = "USB",
                                        Description = string.IsNullOrEmpty(desc) ? "MediaTek USB Port (WinUSB)" : desc + " (WinUSB)",
                                        Hwid = hwid.Split('\0')[0],
                                        Vid = 0x0E8D,
                                        Pid = 0x0003,
                                        Mode = "BROM"
                                    };
                                    break;
                                }
                            }
                        }
                        finally
                        {
                            SetupDiDestroyDeviceInfoList(usbSet);
                        }
                    }
                }
                catch { }
            }

            List<PortInfo> list = new List<PortInfo>(map.Values);
            list.Sort(delegate(PortInfo a, PortInfo b)
            {
                int ra = Rank(a.Mode), rb = Rank(b.Mode);
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(a.Device, b.Device, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static int Rank(string mode)
        {
            if (mode == "BROM") return 0;
            if (mode == "PRELOADER") return 1;
            if (mode == "MTK_OTHER") return 2;
            return 3;
        }

        private static string ReadStringProp(IntPtr infoSet, ref SP_DEVINFO_DATA devData, uint prop)
        {
            byte[] buf = new byte[1024];
            uint regType, reqSize;
            if (SetupDiGetDeviceRegistryProperty(infoSet, ref devData, prop, out regType, buf, (uint)buf.Length, out reqSize))
            {
                int len = (int)Math.Min(reqSize, (uint)buf.Length);
                return Encoding.Unicode.GetString(buf, 0, len).TrimEnd('\0');
            }
            return "";
        }
    }
}
