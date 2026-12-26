# XDF-N2 (G128N) Flash Toolkit / 新东方 N2 专用刷机工具箱

[![Platform](https://img.shields.io/badge/Device-XDF--N2%20(G128N%20%2F%20MT6789)-blue)]()
[![OS](https://img.shields.io/badge/Windows-x64%20WPF%20.NET%2010-teal)]()
[![License](https://img.shields.io/badge/License-GPL--3.0-green)](LICENSE)

面向 **新东方 XDF-N2（型号 G128N，联发科 MT6789 / MT8781V，UFS 存储）** 的一体化开源刷机、备份、第三方 GSI 移植、外设兼容修复与原厂还原回锁工具箱。

> ⚠️ **使用前请务必完整阅读 [`免责声明.txt`](免责声明.txt)！** 本仓库**不包含任何官方分区镜像与大体积二进制文件**（受限于 GitHub 国内下载速度及版权要求，请通过下方网盘获取镜像）。

---

## 📦 镜像与网盘资源（不含在本仓库内）

- **已打包修补好的 crDroid 10.13 (Android 14) `super_gsi.img`（含原厂驱动）**：
  - 🔗 OneDrive 下载：[super_gsi.img](https://1drv.ms/u/c/21ddab99bcce244a/IQBbxOJwlrE1S7Bu_ybyYEQJAV-SBJwIU_4fzV-rtn8tkpY?e=NehN5X)
- **完整工具箱免安装单文件版（内置 .NET 10 运行时）、KernelSU `boot_b`、配件修复模块及原厂还原镜像**：
  - 📎 请从作者发布的国内网盘链接获取（避免 GitHub 国内拉取大文件过慢）。

---

## ✨ 主要特性

1. **专为 XDF-N2 优化的 WPF 图形界面 (`gui/N2Studio`)**：
   - 精简剔除与 N2 无关的通用 MTK 调试页，保留 4 个核心页面：**控制台 / 一键刷机中心 / 分区刷写 / 设置与声明**；
   - **全程统一关机插线触发**：任意 BROM / DA 操作均自动等待「拔掉残留线 → 关机不按键插线」触发进 BROM，彻底消除因 XDF-N2 V6 DA 单次任务限制导致的二次会话报错；
   - **多步刷机自动分步队列 & 断点续刷**：内置 7 步 GSI 刷入、8 步原厂还原 + AVB 预检 + 回锁 BL、57 分区备份、开机后 ADB 一键配置；
   - 支持打包为 **单文件自包含 EXE（内置 .NET 10 运行时，用户端免装 .NET）**。
2. **针对 XDF-N2 深度修复提速的 `mtkclient` 引擎 (`engine/`)**：
   - 修复 Windows `libusb` 后端回退与 `usbread` 齐包逻辑，配合 Zadig WinUSB (`0E8D:0003`) 跑满 **20~35 MB/s**；
   - 修复大镜像（3.46 GiB / 9.00 GiB `super.img`）零内存流式上传与上游 `formatflash()` 协议卡死 Bug；
   - 静音 DA V6 下无害的 `Failed to dump preloader from ram` 等误报日志；
   - 串口兜底自动锁定 4 KiB 块，彻底消除 Windows `usbser.sys` 丢包 (`short read`)。
3. **完整的 XDF-N2 硬件生态兼容方案 (`scripts/`)**：
   - **5 触点磁吸键盘 + 触控板修复** (`build_pogo_keyboard_module.py`)：定位原厂 `mid_uart_dock.ko` + `/system/bin/mid_uart_dock` + `SW_MID_UART_DOCK (0x0a)` 机制，制作零占用 KernelSU 热插拔/唤醒守护模块，拔下键盘自动恢复软键盘；
   - **磁吸无线充电笔电量弹窗**：监听原厂 MT5805 (`wireless_pen` `0x00f9` / `0x00fa`) 与 `/sys/class/power_supply/battery/wireless_uisoc`，以 UID 2000 实时推送充电电量通知；
   - **国内 Wi-Fi 联网检测修复**：一键切换华为/小米/vivo/高通国内 204 服务器，解决类原生感叹号与不自动回连问题；
   - **原厂全分区还原与安全回锁**：内置 AVB 签名链预检（校验原厂 `vbmeta_* flags=0` 与原厂 `boot_b` 链式公钥），防错锁变砖。

---

## 📁 仓库结构

```text
XDF-N2-Flash-Toolkit/
├── gui/
│   ├── N2Studio/                  # .NET 10 WPF 图形工具箱完整源码
│   └── tools/N2_BROM_Trigger/     # XDF-N2 Preloader -> BROM 触发器脚本
├── engine/                        # 修复提速版 mtkclient 引擎 + n2_partitions.json
├── scripts/                       # 全部独立命令行刷机 / 打包 / 备份 / 还原 / ADB 脚本
├── 免责声明.txt                    # 正式免责声明与 XDF-N2 硬件操作铁律
├── LICENSE                        # GPL-3.0 开源协议
└── README.md
```

---

## 🛠️ 自行编译免安装单文件 GUI（无需用户装 .NET）

如需从源码自行编译内置 .NET 10 运行时的单文件 `MtkClientPro.exe`（Windows x64）：

```powershell
dotnet publish gui/N2Studio/N2Studio.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -o ./dist/gui
```

Python 运行依赖（供底层 `mtkclient` 与触发器使用）：

```powershell
pip install pyserial pyusb pycryptodome colorama
```

---

## ⚠️ 驱动与操作要点

1. **驱动配置**：安装联发科 VCOM 驱动后，使用 **Zadig** **仅**将 `0E8D:0003` (BROM) 替换为 **WinUSB**；**切勿修改 `0E8D:2000` (Preloader)** 原版串口驱动。
2. **操作铁律**：任何 BROM/DA 任务都必须**先拔线、确认关机、不按任何按键插线**；多步操作时每步完成务必按提示拔线重插。
3. **回锁警告**：回锁 Bootloader (`da seccfg lock`) 前，请务必先刷回全部原厂分区（原厂 `vbmeta_*` `flags=0`、原厂 `boot_b`、原厂 `super`）并先开机验证进入原厂系统后再执行回锁。

## 📜 开源协议

本项目基于 [GPL-3.0](LICENSE) 开源（与上游 [bkerler/mtkclient](https://github.com/bkerler/mtkclient) 协议保持一致）。
