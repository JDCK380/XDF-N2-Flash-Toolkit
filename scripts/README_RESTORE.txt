XDF-N2 原厂完整还原包（58 个全原厂分区镜像 + 一键还原回锁脚本）
================================================================

一、本目录包含内容（全部已完成密码学 AVB / SHA-256 校验）
1. 原厂 vbmeta 全家桶（全部为原厂 AVB0 flags=0，与 20261219_033427 备份逐字节一致）：
   - vbmeta_a.img / vbmeta_b.img (sha256=d5443fe5b13c36fe...)
   - vbmeta_system_a.img / vbmeta_system_b.img (sha256=0e6d27b6fc8e382e...)
   - vbmeta_vendor_a.img / vbmeta_vendor_b.img (sha256=dda743c0caad85d2...)
2. 原厂 boot_a.img & boot_b.img（已将原备份中修改过的 KernelSU boot_b 替换为 20261219_022310 原厂 boot_b）：
   - boot_b.img: sha256=2fbb225b585676bf6c5b5d4a8eec7c0fb5457560eea931601717ae7611f9491c
   - AVBf 签名链校验：与 vbmeta_b 内置公钥完全匹配，哈希 MATCH=True
   - （旧的 KernelSU boot_b 已归档保留在 _replaced_modified_files\boot_b_kernelsu_adbd_old.img）
3. 原厂 vendor_boot_b.img & dtbo_b.img（AVB 哈希与 vbmeta_b 完全匹配 MATCH=True）
4. 原厂 super.img（9.00 GiB / 9,663,676,416 B，原厂 Android 13 系统）：
   - sha256=deac246303bd34d8bebfbc671c1c27d6ce5a8392268938d339e052a5446025b7
5. 其余全套原厂底层分区（共 58 个 .img 镜像）+ gpt_table.json + manifest.json + SHA256SUMS.txt

二、如何使用（以后想还原出厂系统 + 回锁 Bootloader 时）
双击运行本目录下的：
  restore_stock_and_relock.cmd

脚本内置 3 种模式（均支持高速 USB 直连、断点续传、AVB 预检防砖）：
  [1] 完整还原原厂系统 + 自动回锁 Bootloader（步骤 1~8 一步到位，恢复出厂绿锁）
  [2] 仅还原原厂系统，暂不回锁（步骤 1~7，方便先开机确认原厂系统正常后再回锁）
  [3] 仅执行回锁 Bootloader（步骤 8：da seccfg lock，将 seccfg 改回出厂 LKS_DEFAULT）

注意：
- 刷回原厂并擦除 userdata 会清除当前 crDroid 系统和所有用户数据，请提前备份个人文件。
- 强烈建议优先选 [2] 刷完开机确认原厂系统能正常进桌面，再选 [3] 回锁，稳妥 100%。
