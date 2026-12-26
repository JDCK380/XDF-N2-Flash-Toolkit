# XDF-N2 (G128N) Flash Toolkit / 新东方 N2 专用刷机工具箱

[![Platform](https://img.shields.io/badge/Device-XDF--N2%20(G128N%20%2F%20MT6789)-blue)]()
[![Release](https://img.shields.io/badge/Release-v1.14514%20Zero--Dependency%20SFX-brightgreen)](https://github.com/JDCK380/XDF-N2-Flash-Toolkit/releases)
[![License](https://img.shields.io/badge/License-CC%20BY--NC--SA%204.0-orange)](LICENSE)

面向 **新东方 XDF-N2（型号 G128N，联发科 MT6789 / MT8781V，UFS 存储）** 的一体化开源刷机、备份、第三方 GSI 移植、外设兼容修复与原厂还原回锁工具箱。

> ⚠️ **使用前请务必完整阅读 [`免责声明.txt`](免责声明.txt) 与 [`LICENSE`](LICENSE)！**
> - **开源协议（CC BY-NC-SA 4.0）**：允许自由学习与二次开发，但**必须清晰署名原作者 `JDCK380` 并保留本仓库链接，严禁用于任何商业盈利、付费代刷或倒卖**（上游 `engine/mtkclient` 遵循 GPL-3.0）。
> - **本仓库源码不含任何官方分区镜像**，大体积系统镜像请通过下方网盘获取。

---

## 📦 下载方式

### 1. 小白开箱即用版（免装 .NET / 免装 Python / 免装 ADB！）
- 前往右侧 **[Releases v1.14514](https://github.com/JDCK380/XDF-N2-Flash-Toolkit/releases/tag/v1.14514)** 下载自解压安装包 `XDF-N2-Flash-Toolkit-v1.14514-win-x64-sfx.exe`。
- **双击自解压 EXE 选择目录解压即可**，已完整内置：
  - **.NET 10 单文件独立运行时**（免装 .NET）
  - **便携版 Python 3.12 + 全套依赖 (`pyserial / pyusb / pycryptodome / colorama / capstone / keystone / unicorn / libusb-1.0.dll`)**（免装 Python）
  - **ADB (`platform-tools`)**（免装 ADB）
  - **全部修改好的刷机小镜像 (`imgs\replaced\`) 与全部外设/Root 模块 (`modules\`)**：含 KernelSU `boot_b`、禁用校验 `vbmeta_*`、KernelSU APK、Zygisk Next、Vector、磁吸键盘/笔修复模块，**无需再单独下载**！
  - 解压后双击 `Start_N2_Flash_Toolbox.cmd` 即可直接使用！

### 2. 大体积分区镜像（直接下载网盘里两个文件夹覆盖到 `imgs\` 即可！）
> ⚠️ **刷机前强烈建议先打开工具箱首页高亮的「第一步：全量备份」，先备份你自己平板的 `super` 分区 + 57 个底层分区（除 `userdata` 外全量备份），完成后再刷机！**

请从以下任一网盘下载分享中的两个文件夹，**直接覆盖到本工具包的 `imgs\` 文件夹下**（工具箱已默认自动读取 `imgs\` 下的 `super_gsi.img`、`imgs\replaced\` 与 `imgs\original\`）：

- **百度网盘（其他镜像文件-imgs，含原厂镜像与修改好的 `super_gsi.img`）**：
  - 🔗 链接：https://pan.baidu.com/s/11dnZVHTcMtAFv3msZVBI8w?pwd=zbgq （提取码：`zbgq`）
- **夸克网盘（其他N2镜像文件-imgs，含原厂镜像与修改好的 `super_gsi.img`）**：
  - 🔗 链接：https://pan.quark.cn/s/1b3c1a01deee （口令：`/~ebe73dGIbv~:/`）
- **OneDrive 备用直链（已修补 crDroid 10.13 `super_gsi.img`）**：
  - 🔗 [super_gsi.img](https://1drv.ms/u/c/21ddab99bcce244a/IQBbxOJwlrE1S7Bu_ybyYEQJAV-SBJwIU_4fzV-rtn8tkpY?e=NehN5X)

---

## ✨ 主要特性

1. **专为 XDF-N2 精简定制的 WPF 图形界面 (`gui/N2Studio`)**：
   - 剔除与 N2 无关的通用 MTK 调试页，保留 4 个核心页面：**控制台 / 一键刷机中心 / 分区刷写 / 设置与声明**；
   - **全程强制从关机插线开始等待**：任意 BROM / DA 操作均自动等待「拔掉残留线 → 关机不按键插线」触发进 BROM，彻底解决 XDF-N2 V6 DA 单次任务限制导致的二次会话报错；
   - **多步刷机自动分步队列 & 断点续刷**：内置 7 步 GSI 刷入、8 步原厂还原 + AVB 预检 + 回锁 BL、57 分区备份、开机后 ADB 一键配置。
2. **针对 XDF-N2 深度修复提速的 `mtkclient` 引擎 (`engine/`)**：
   - 修复 Windows `libusb` 后端回退与 `usbread` 齐包逻辑，配合 Zadig WinUSB (`0E8D:0003`) 跑满 **20~35 MB/s**；
   - 修复大镜像（3.46 GiB / 9.00 GiB `super.img`）零内存流式上传与上游 `formatflash()` 协议卡死 Bug；
   - 静音 DA V6 下无害的 `Failed to dump preloader from ram` 等误报日志；
   - 串口兜底自动锁定 4 KiB 块，彻底消除 Windows `usbser.sys` 丢包 (`short read`)。
3. **完整的 XDF-N2 硬件生态兼容方案 (`scripts/`)**：
   - **5 触点磁吸键盘 + 触控板修复** (`build_pogo_keyboard_module.py`)：还原原厂 `mid_uart_dock` + `SW_MID_UART_DOCK (0x0a)` 零占用热插拔/唤醒守护，拔下键盘自动恢复软键盘；
   - **磁吸无线充电笔电量弹窗**：监听原厂 MT5805 (`wireless_pen` `0x00f9` / `0x00fa`) 与 `/sys/class/power_supply/battery/wireless_uisoc`，实时推送充电电量通知；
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
├── LICENSE                        # CC BY-NC-SA 4.0（原创部分）+ GPL-3.0（上游 mtkclient）
└── README.md
```

---

## ⚠️ 驱动与操作要点

1. **驱动配置**：安装联发科 VCOM 驱动后，使用 **Zadig** **仅**将 `0E8D:0003` (BROM) 替换为 **WinUSB**；**切勿修改 `0E8D:2000` (Preloader)** 原版串口驱动。
2. **操作铁律**：任何 BROM/DA 任务都必须**先拔线、确认关机、不按任何按键插线**；多步操作时每步完成务必按提示拔线重插。
3. **回锁警告**：回锁 Bootloader (`da seccfg lock`) 前，请务必先刷回全部原厂分区（原厂 `vbmeta_*` `flags=0`、原厂 `boot_b`、原厂 `super`）并先开机验证进入原厂系统后再执行回锁。

## 📜 开源协议与署名要求

- 本项目原创部分采用 **[CC BY-NC-SA 4.0](LICENSE)** 开源：允许自由修改与二次开发，但**必须声明原作者为 `JDCK380` 并保留本仓库链接，严禁用于任何盈利/商业用途**。
- 内置联发科底层引擎 `engine/mtkclient` 源自 [bkerler/mtkclient](https://github.com/bkerler/mtkclient)，遵循其原始 **GPL-3.0** 协议。

---

## 🙏 特别致谢

- 特别感谢 XDF-N1 刷机工具箱 **[Folralorwns/XDFBoom_Toolkit-R](https://github.com/Folralorwns/XDFBoom_Toolkit-R)** 的作者在本项目开发与探索过程中给予的宝贵启发和帮助！
