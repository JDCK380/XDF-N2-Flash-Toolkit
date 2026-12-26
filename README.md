# XDF-N2 (G128N) 刷机工具箱

[![Device](https://img.shields.io/badge/Device-XDF--N2%20(G128N%20%2F%20MT6789)-blue)]()
[![Release](https://img.shields.io/badge/Release-v1.14514-brightgreen)](https://github.com/JDCK380/XDF-N2-Flash-Toolkit/releases/tag/v1.14514)
[![License](https://img.shields.io/badge/License-CC%20BY--NC--SA%204.0-orange)](LICENSE)

面向 **新东方 XDF-N2（G128N / MT6789 / UFS）** 的一体化刷机工具箱，支持原厂全量备份、刷入 crDroid 14 GSI、磁吸键盘/磁吸笔兼容修复及原厂还原回锁。

---

## 🚀 快速开始（两样都要下载，3 步完成）

### 第 1 步：下载刷机工具包（必下）
前往 **[Releases v1.14514](https://github.com/JDCK380/XDF-N2-Flash-Toolkit/releases/tag/v1.14514)** 下载 `XDF-N2-Flash-Toolkit-v1.14514-win-x64-sfx.exe`，**双击解压**。

> 已内置 `.NET 10`、`Python 3.12`、`ADB`、修改好的 `boot_b` / `vbmeta` 及全部 Root / 键盘磁吸笔模块，**无需安装任何运行环境**。

### 第 2 步：下载大体积镜像包 `imgs`（必下，含 `super` 镜像）
由于 `super` 系统镜像与原厂 57 分区体积较大，需从以下任一网盘下载，**将网盘里的两个文件夹直接覆盖到解压后的 `N2刷机工具包\imgs\` 目录**：

| 网盘 | 链接 | 提取码 / 口令 |
| :--- | :--- | :--- |
| **百度网盘**（推荐） | https://pan.baidu.com/s/11dnZVHTcMtAFv3msZVBI8w?pwd=zbgq | 提取码：`zbgq` |
| **夸克网盘**（推荐） | https://pan.quark.cn/s/1b3c1a01deee | 口令：`/~ebe73dGIbv~:/` |
| **OneDrive**（仅 `super_gsi.img` 备用） | [点击下载 super_gsi.img](https://1drv.ms/u/c/21ddab99bcce244a/IQBbxOJwlrE1S7Bu_ybyYEQJAV-SBJwIU_4fzV-rtn8tkpY?e=NehN5X) | — |

### 第 3 步：打开工具箱 → 先备份，再刷机
1. 双击 `N2刷机工具包\Start_N2_Flash_Toolbox.cmd` 启动图形界面；
2. **先备份**：按首页顶部高亮提示，先备份你自己的 **`super` 分区 + 57 个底层分区**（除 `userdata` 外全量备份）；
3. **再刷机**：前往「一键刷机中心」按提示逐步刷入 GSI，开机后一键推送 Root 与键盘/磁吸笔修复模块。

---

## ✨ 主要功能

- **全程傻瓜化分步引导**：强制「拔线关机 → 不按键插线」自动进 BROM，自动拆分 V6 DA 单次任务并支持断点续刷；
- **WinUSB 高速直连**：修复 `mtkclient` 传输与大镜像流式刷写，配合 Zadig WinUSB 可达 **20~35 MB/s**；
- **原厂外设与系统修复**：内置 5 触点磁吸键盘/触控板热插拔 + 磁吸笔电量通知模块、国内 Wi-Fi 204 联网检测修复；
- **原厂安全还原与回锁**：内置 AVB 签名链预检，防止非原厂镜像误锁变砖。

---

## ⚠️ 必看注意事项

1. **驱动配置**：安装 MTK VCOM 驱动后，用 **Zadig 仅将 `0E8D:0003` (BROM) 改为 WinUSB**；**切勿改动 `0E8D:2000` (Preloader)** 串口驱动。
2. **先备份再操作**：每台平板的 `nvram / proinfo / seccfg` 与原厂 `super` 都是重要保命备份，请务必先备份。
3. **风险自担**：刷机与回锁均存在变砖和数据清空风险，详细条款请阅读 [`免责声明.txt`](免责声明.txt)。

---

## 📜 开源协议与致谢

- **开源协议**：本项目原创部分采用 **[CC BY-NC-SA 4.0](LICENSE)** 开源——允许学习与二次开发，但**必须署名原作者 `JDCK380` 并保留本仓库链接，严禁用于任何商业盈利或倒卖**。内置 `engine/mtkclient` 源自 [bkerler/mtkclient](https://github.com/bkerler/mtkclient)，遵循其原始 **GPL-3.0** 协议。
- **特别致谢**：感谢 XDF-N1 刷机工具箱 **[Folralorwns/XDFBoom_Toolkit-R](https://github.com/Folralorwns/XDFBoom_Toolkit-R)** 的作者给予的启发和帮助！
