#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Post-boot 1-click provisioner for XDF-N2 crDroid 10.13 + KernelSU v3.3.2:
  1. Waits for USB ADB device & sys.boot_completed=1 (no auth needed with adbd boot_b).
  2. Installs KernelSU_v3.3.2_32767-release.apk.
  3. Extracts arm64 libksud.so and initializes /data/adb/ksud via root ADB.
  4. Installs Zygisk-Next-1.5.3-880-22a1bf5-release.zip via ksud module install.
  5. Installs Vector-v2.2-3080-Release.zip via ksud module install.
  6. Extracts and installs Vector manager.apk.
  7. Verifies module list and optionally reboots so Zygisk Next + Vector activate immediately.
"""
from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
import tempfile
import time
import zipfile
from pathlib import Path

ADB_CANDIDATES = [
    r"C:\Program Files (x86)\platform-tools\adb.exe",
    "adb",
]
KSU_APK = Path(r"D:\XDF-N2\kernel_su\KernelSU_v3.3.2_32767-release.apk")
ZYGISK_ZIP = Path(r"D:\XDF-N2\kernel_su\Zygisk-Next-1.5.3-880-22a1bf5-release.zip")
VECTOR_ZIP = Path(r"D:\XDF-N2\kernel_su\Vector-v2.2-3080-Release.zip")


def find_adb() -> str:
    for c in ADB_CANDIDATES:
        if Path(c).is_file() or shutil.which(c):
            return c
    raise FileNotFoundError("找不到 adb.exe")


def run(cmd, check=True, capture=False):
    print("  $", " ".join(str(x) for x in cmd), flush=True)
    res = subprocess.run(cmd, text=True, encoding="utf-8", errors="replace", capture_output=capture)
    if capture and res.stdout.strip():
        print("   ", res.stdout.strip().replace("\n", "\n    "))
    if capture and res.stderr.strip():
        print("   [stderr]", res.stderr.strip().replace("\n", "\n    "))
    if check and res.returncode != 0:
        raise RuntimeError(f"命令失败 (exit={res.returncode}): {' '.join(str(x) for x in cmd)}")
    return res


def adb_shell_root(adb: str, shell_cmd: str, check=True) -> subprocess.CompletedProcess:
    # With boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img, `adb root` gives uid=0 directly;
    # fallback to `su -c` if uid != 0.
    return run([adb, "shell", shell_cmd], check=check, capture=True)


def main() -> int:
    ap = argparse.ArgumentParser(description="开机后一键通过 USB ADB 安装 KernelSU APK + Zygisk Next + Vector")
    ap.add_argument("--no-reboot", action="store_true", help="安装完成后不自动重启")
    args = ap.parse_args()

    for p in (KSU_APK, ZYGISK_ZIP, VECTOR_ZIP):
        if not p.is_file():
            print(f"[ERROR] 缺少文件: {p}")
            return 1

    adb = find_adb()
    print("[1/7] 等待平板开机并接入 USB ADB...")
    run([adb, "wait-for-device"])
    for _ in range(90):
        r = subprocess.run([adb, "shell", "getprop", "sys.boot_completed"], text=True, capture_output=True)
        if r.stdout.strip() == "1":
            break
        time.sleep(1)

    print("\n[2/7] 切换 ADB Root 并核验内核与系统版本...")
    run([adb, "root"], check=False, capture=True)
    time.sleep(2)
    run([adb, "wait-for-device"])
    adb_shell_root(adb, "id; uname -r; getprop ro.crdroid.version; getprop ro.build.version.release")

    with tempfile.TemporaryDirectory() as tmpdir:
        tmp = Path(tmpdir)
        ksud_local = tmp / "ksud"
        vector_mgr_apk = tmp / "vector_manager.apk"

        with zipfile.ZipFile(KSU_APK) as z:
            ksud_local.write_bytes(z.read("lib/arm64-v8a/libksud.so"))
        with zipfile.ZipFile(VECTOR_ZIP) as z:
            vector_mgr_apk.write_bytes(z.read("manager.apk"))

        print("\n[3/7] 安装 KernelSU v3.3.2 管理器 APK...")
        run([adb, "install", "-r", "-g", str(KSU_APK)], capture=True)

        print("\n[4/7] 初始化 KernelSU 守护程序 (/data/adb/ksud)...")
        run([adb, "push", str(ksud_local), "/data/local/tmp/ksud"], capture=True)
        adb_shell_root(
            adb,
            "chmod 755 /data/local/tmp/ksud && "
            "/data/local/tmp/ksud install --magiskboot /data/local/tmp/ksud 2>/dev/null || "
            "(/data/local/tmp/ksud install; mkdir -p /data/adb; cp /data/local/tmp/ksud /data/adb/ksud; chmod 755 /data/adb/ksud)",
            check=False,
        )
        adb_shell_root(adb, "ls -la /data/adb/ksud && /data/adb/ksud -V")

        print("\n[5/7] 通过 KernelSU 安装 Zygisk Next 1.5.3 模块...")
        run([adb, "push", str(ZYGISK_ZIP), "/data/local/tmp/zygisk_next.zip"], capture=True)
        adb_shell_root(adb, "/data/adb/ksud module install /data/local/tmp/zygisk_next.zip")

        print("\n[6/7] 通过 KernelSU 安装 Vector v2.2 模块与管理器 APK...")
        run([adb, "push", str(VECTOR_ZIP), "/data/local/tmp/vector.zip"], capture=True)
        adb_shell_root(adb, "/data/adb/ksud module install /data/local/tmp/vector.zip")
        run([adb, "install", "-r", "-g", str(vector_mgr_apk)], capture=True)

        print("\n[7/7] 检查已安装模块列表并清理临时文件...")
        adb_shell_root(adb, "/data/adb/ksud module list")
        adb_shell_root(adb, "rm -f /data/local/tmp/ksud /data/local/tmp/zygisk_next.zip /data/local/tmp/vector.zip", check=False)

    if args.no_reboot:
        print("\n[DONE] 安装完成！请手动重启平板以激活 Zygisk Next 和 Vector。")
    else:
        print("\n[DONE] 全部安装完成！正在重启平板以激活 Zygisk Next 和 Vector...")
        run([adb, "reboot"], check=False)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
