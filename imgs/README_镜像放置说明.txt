========================================================================
                 XDF-N2 分区镜像下载与放置说明 (imgs 目录)
========================================================================

一、工具包已直接内置的文件（无需再单独下载！）
1. 本工具包 `imgs\replaced\` 已内置全部修改好的刷机引导镜像：
   - boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img (KernelSU + ADB)
   - vbmeta_b_disabled.img
   - vbmeta_system_b_disabled.img
   - vbmeta_vendor_b_disabled.img
2. 本工具包 `modules\` 已内置开机后要用到的全部模块：
   - KernelSU_v3.3.2_32767-release.apk
   - Zygisk-Next-1.5.3-880-22a1bf5-release.zip
   - Vector-v2.2-3080-Release.zip
   - XDF-N2-Accessories-Fix-v1.3.zip (5 触点磁吸键盘 + 触控板 + 磁吸笔电量修复)

二、大体积系统镜像下载（直接下载网盘里的两个文件夹并覆盖本目录！）
由于原厂 57 分区备份与修改好的 super_gsi.img 体积较大，请从以下任一网盘下载
分享中的两个文件夹，**直接解压/复制到本工具包的 `imgs\` 文件夹下覆盖即可**：

- 百度网盘（其他镜像文件-imgs）：
  链接：https://pan.baidu.com/s/11dnZVHTcMtAFv3msZVBI8w?pwd=zbgq
  提取码：zbgq

- 夸克网盘（其他N2镜像文件-imgs）：
  链接：https://pan.quark.cn/s/1b3c1a01deee
  夸克口令：/~ebe73dGIbv~:/

- OneDrive 备用直链（已修补 crDroid 10.13 `super_gsi.img`）：
  链接：https://1drv.ms/u/c/21ddab99bcce244a/IQBbxOJwlrE1S7Bu_ybyYEQJAV-SBJwIU_4fzV-rtn8tkpY?e=NehN5X
  （修改好的 super_gsi.img 也会同步放入上述百度/夸克网盘分享中，直接放进 `imgs\` 目录即可）

覆盖完成后，工具箱会自动默认读取：
- 刷入 GSI：`imgs\super_gsi.img`（或 `imgs\replaced\super_gsi.img`）+ `imgs\replaced\*`
- 原厂还原：`imgs\original\`

三、重要提醒：刷机前请务必先全量备份你自己的平板！
打开工具箱后，请务必先点击首页高亮的「第一步：全量备份」，依次备份：
  1. 你自己平板的 `super` 分区（约 9.00 GiB）
  2. 除 `super/userdata` 外全部 57 个底层分区（含机身专属 nvram/proinfo/seccfg）
完成备份后再执行下一步刷机！
========================================================================
