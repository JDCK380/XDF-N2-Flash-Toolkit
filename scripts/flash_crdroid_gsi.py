#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Guided, resumable BROM flasher for XDF-N2 crDroid 10.13 (Android 14) GSI package.

Respects XDF-N2's single-write-per-DA-session rule:
  Each step triggers Preloader (COM5) -> BROM (0E8D:0003) -> high-speed USB Direct DA,
  performs ONE clean flash/erase operation, records completion in gsi_out/flash_progress.json,
  and prompts you to replug for the next step (or resume anytime).

Steps:
  1. w vbmeta_b        gsi_out/vbmeta_b_disabled.img
  2. w vbmeta_system_b gsi_out/vbmeta_system_b_disabled.img
  3. w vbmeta_vendor_b gsi_out/vbmeta_vendor_b_disabled.img
  4. w boot_b          D:/XDF-N2/kernel_su/boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img
  5. w super           gsi_out/super_gsi.img  (3.46 GiB streamed over USB Direct)
  6. e metadata
  7. e userdata
"""
from __future__ import annotations

import argparse
import importlib.util
import json
import subprocess
import sys
import time
from pathlib import Path
from typing import Dict, List, Optional

SCRIPT_DIR = Path(__file__).resolve().parent
TOOL_ROOT = SCRIPT_DIR.parent if (SCRIPT_DIR.parent / "engine" / "mtk.py").is_file() else SCRIPT_DIR
MTK_ROOT = TOOL_ROOT / "engine" if (TOOL_ROOT / "engine" / "mtk.py").is_file() else TOOL_ROOT
IMGS_DIR = TOOL_ROOT / "imgs"
REPLACED_DIR = IMGS_DIR / "replaced"
GSI_OUT = IMGS_DIR if IMGS_DIR.is_dir() else (MTK_ROOT / "gsi_out")
PROGRESS_FILE = GSI_OUT / "flash_progress.json"
BOOT_IMG = REPLACED_DIR / "boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img"
if not BOOT_IMG.is_file():
    BOOT_IMG = TOOL_ROOT / "modules" / "boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img"
TRIGGER_SCRIPT = TOOL_ROOT / "gui" / "tools" / "N2_BROM_Trigger" / "N2_brom_trigger.py"
if not TRIGGER_SCRIPT.is_file():
    TRIGGER_SCRIPT = MTK_ROOT / "GUI" / "v1.0" / "tools" / "N2_BROM_Trigger" / "N2_brom_trigger.py"

SUPER_GSI_IMG = GSI_OUT / "super_gsi.img"
if not SUPER_GSI_IMG.is_file() and (REPLACED_DIR / "super_gsi.img").is_file():
    SUPER_GSI_IMG = REPLACED_DIR / "super_gsi.img"

VBMETA_DIR = REPLACED_DIR if (REPLACED_DIR / "vbmeta_b_disabled.img").is_file() else GSI_OUT

STEPS = [
    ("vbmeta_b", "w", "vbmeta_b", str(VBMETA_DIR / "vbmeta_b_disabled.img"), "刷入禁用校验的 vbmeta_b (64 KiB)"),
    ("vbmeta_system_b", "w", "vbmeta_system_b", str(VBMETA_DIR / "vbmeta_system_b_disabled.img"), "刷入禁用校验的 vbmeta_system_b (64 KiB)"),
    ("vbmeta_vendor_b", "w", "vbmeta_vendor_b", str(VBMETA_DIR / "vbmeta_vendor_b_disabled.img"), "刷入禁用校验的 vbmeta_vendor_b (64 KiB)"),
    ("boot_b", "w", "boot_b", str(BOOT_IMG), "刷入 KernelSU v3.3.2 + ADB boot_b (64 MiB)"),
    ("super", "w", "super", str(SUPER_GSI_IMG), "刷入 crDroid 10.13 + 原厂驱动 super_gsi.img (3.46 GiB)"),
    ("metadata", "e", "metadata", "", "擦除 metadata（清除旧加密密钥与快照状态）"),
    ("userdata", "e", "userdata", "", "擦除 userdata（清除旧数据与新东方 MDM 限制）"),
]


def load_progress() -> Dict[str, str]:
    if PROGRESS_FILE.is_file():
        try:
            data = json.loads(PROGRESS_FILE.read_text(encoding="utf-8"))
            if isinstance(data, dict):
                return data
        except Exception:
            pass
    return {}


def save_progress(prog: Dict[str, str]) -> None:
    PROGRESS_FILE.parent.mkdir(parents=True, exist_ok=True)
    PROGRESS_FILE.write_text(json.dumps(prog, indent=2, ensure_ascii=False), encoding="utf-8")


def run_trigger(timeout_s: float) -> Optional[str]:
    spec = importlib.util.spec_from_file_location("n2_brom_trigger_gsi", str(TRIGGER_SCRIPT))
    if spec is None or spec.loader is None:
        raise RuntimeError(f"无法加载触发器: {TRIGGER_SCRIPT}")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    res = mod.trigger_brom(timeout=timeout_s)
    if res is None:
        return None
    return str(getattr(res, "device", "USB"))


def remove_stale_state() -> None:
    st = MTK_ROOT / ".state"
    if st.exists():
        try:
            st.unlink()
        except Exception:
            pass


def run_mtk_step(op: str, part: str, img: str, serialport: str) -> int:
    remove_stale_state()
    cmd = [sys.executable, "-u", str(MTK_ROOT / "mtk.py"), op, part]
    if op == "w":
        cmd.append(img)
    if serialport:
        cmd.append(f"--serialport={serialport}")
    print("  $", " ".join(cmd), flush=True)
    proc = subprocess.run(cmd, cwd=str(MTK_ROOT))
    return proc.returncode


def main() -> int:
    ap = argparse.ArgumentParser(description="XDF-N2 crDroid 10.13 GSI 分步自动刷入工具")
    ap.add_argument("--step", type=int, default=0, help="仅执行指定步骤编号 (1~7)，默认按进度依次执行")
    ap.add_argument("--skip-boot", action="store_true", help="跳过第 4 步 boot_b（如果当前手机里已经是这份 boot_b）")
    ap.add_argument("--reset-progress", action="store_true", help="清空断点进度从第 1 步重新开始")
    ap.add_argument("--serialport", default="", help="可选：强制走串口如 COM6；默认留空走高速 USB 直连")
    ap.add_argument("--timeout", type=float, default=300.0, help="每步等待插线进 BROM 超时秒数")
    args = ap.parse_args()

    # Pre-check all files
    for key, op, part, img, desc in STEPS:
        if op == "w" and not Path(img).is_file():
            print(f"[ERROR] 缺少镜像文件 ({key}): {img}")
            print("        请先运行 python build_gsi_package.py 生成 gsi_out 打包产物。")
            return 1

    prog = {} if args.reset_progress else load_progress()
    if args.reset_progress and PROGRESS_FILE.exists():
        PROGRESS_FILE.unlink()

    print("============================================================")
    print("  XDF-N2 · crDroid 10.13 (Android 14) + KernelSU 刷入向导")
    print("============================================================")
    for idx, (key, op, part, img, desc) in enumerate(STEPS, 1):
        st = "已完成" if key in prog else ("将跳过" if (key == "boot_b" and args.skip_boot) else "待执行")
        print(f"  [{idx}] {st:4s} | {desc}")
    print("------------------------------------------------------------")
    print("提示：XDF-N2 每次写入需要重新拔线→关机插线进 BROM，本脚本支持断点续刷。")
    print("      全部刷完后重启开机，再运行 install_ksu_zygisk_vector.cmd 一键装入 KernelSU/Zygisk Next/Vector。\n")

    indices = [args.step] if args.step else list(range(1, len(STEPS) + 1))
    first_step = True
    for idx in indices:
        if not (1 <= idx <= len(STEPS)):
            print(f"[ERROR] 无效步骤号: {idx}")
            return 1
        key, op, part, img, desc = STEPS[idx - 1]
        if args.step == 0 and key in prog:
            print(f"[跳过 {idx}/7] {desc} (已完成于 {prog[key]})")
            continue
        if args.step == 0 and key == "boot_b" and args.skip_boot:
            print(f"[跳过 {idx}/7] {desc} (--skip-boot)")
            continue

        if not first_step:
            print("\n>>> 请【拔掉 USB 线】→ 确认平板关机 → 准备好后按回车开始下一步 <<<")
            input("按 Enter 继续（Ctrl+C 可随时暂停，下次自动续传）: ")
        first_step = False

        print(f"\n========== 步骤 [{idx}/7]: {desc} ==========")
        print("等待进入 BROM（请保持平板关机、不按音量键插入 USB 线）...")
        dev = run_trigger(args.timeout)
        if not dev:
            print("[ERROR] 未能进入 BROM，请重试。")
            return 1
        print(f"BROM 就绪 ({dev})，开始执行...")

        rc = run_mtk_step(op, part, img, args.serialport.strip())
        if rc != 0:
            print(f"[ERROR] 步骤 [{idx}/7] ({key}) 返回退出码 {rc}，已停止。重新插线运行本脚本将从本步重试。")
            return rc

        prog[key] = time.strftime("%Y-%m-%d %H:%M:%S")
        save_progress(prog)
        print(f"[OK] 步骤 [{idx}/7] ({key}) 完成！")

    print("\n============================================================")
    print("  [ALL DONE] 所有刷入与清理步骤已全部完成！")
    print("  1. 拔掉 USB 线，长按电源键开机进入 crDroid 10.13（首次开机约 1~2 分钟）。")
    print("  2. 进入系统后插上 USB 线，运行 install_ksu_zygisk_vector.cmd")
    print("     即可一键安装 KernelSU APK + Zygisk Next 1.5.3 + Vector v2.2！")
    print("============================================================")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
