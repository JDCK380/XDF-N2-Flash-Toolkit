#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""XDF-N2 原厂系统完整还原与 Bootloader 回锁向导（断点续刷 + AVB 预检）.

基于本目录中的 58 个原厂校验镜像（含原厂 boot_b、全套 flags=0 的 vbmeta_* 与 9.00 GiB 原厂 super.img），
严格遵循 XDF-N2 单次 DA 会话仅执行一次写入/擦除的规则，每步自动调用 BROM 触发器并通过高速 USB 直连执行：

  1. w vbmeta_b        -> 恢复原厂 vbmeta_b (AVB0 flags=0)
  2. w vbmeta_system_b -> 恢复原厂 vbmeta_system_b (AVB0 flags=0)
  3. w vbmeta_vendor_b -> 恢复原厂 vbmeta_vendor_b (AVB0 flags=0)
  4. w boot_b          -> 恢复原厂 boot_b (AVBf 签名链校验通过)
  5. w super           -> 恢复 9.00 GiB 原厂 super.img (Android 13 原厂系统)
  6. e metadata        -> 擦除 metadata（清除 GSI 加密元数据与快照状态）
  7. e userdata        -> 擦除 userdata（恢复出厂数据状态，避免系统跨版本冲突）
  8. da seccfg lock    -> 回锁 Bootloader 至出厂 LKS_DEFAULT 绿锁状态（可选择跳过先试开机）
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import struct
import subprocess
import sys
import time
from pathlib import Path
from typing import Dict, List, Optional, Tuple

BUNDLE_DIR = Path(__file__).resolve().parent
MTK_ROOT = BUNDLE_DIR.parent.parent
PROGRESS_FILE = BUNDLE_DIR / "restore_progress.json"
TRIGGER_SCRIPT = MTK_ROOT / "GUI" / "v1.0" / "tools" / "N2_BROM_Trigger" / "N2_brom_trigger.py"

EXPECTED_STOCK_BOOT_B_SHA = "2fbb225b585676bf6c5b5d4a8eec7c0fb5457560eea931601717ae7611f9491c"
EXPECTED_STOCK_VBMETA_B_SHA = "d5443fe5b13c36fe163fb1ea"
EXPECTED_STOCK_SUPER_SIZE = 9663676416

STEPS: List[Tuple[str, str, str, str, str]] = [
    ("vbmeta_b", "w", "vbmeta_b", str(BUNDLE_DIR / "vbmeta_b.img"), "恢复原厂 vbmeta_b (AVB0 flags=0)"),
    ("vbmeta_system_b", "w", "vbmeta_system_b", str(BUNDLE_DIR / "vbmeta_system_b.img"), "恢复原厂 vbmeta_system_b (AVB0 flags=0)"),
    ("vbmeta_vendor_b", "w", "vbmeta_vendor_b", str(BUNDLE_DIR / "vbmeta_vendor_b.img"), "恢复原厂 vbmeta_vendor_b (AVB0 flags=0)"),
    ("boot_b", "w", "boot_b", str(BUNDLE_DIR / "boot_b.img"), "恢复原厂 boot_b (64 MiB，原厂 AVB 签名完整)"),
    ("super", "w", "super", str(BUNDLE_DIR / "super.img"), "恢复原厂 super.img (9.00 GiB，USB 直连流式写入)"),
    ("metadata", "e", "metadata", "", "擦除 metadata（清除 GSI 加密与快照状态）"),
    ("userdata", "e", "userdata", "", "擦除 userdata（清理用户数据以匹配原厂系统）"),
    ("seccfg_lock", "da", "seccfg", "lock", "回锁 Bootloader (da seccfg lock -> 出厂锁定状态)"),
]


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        while True:
            buf = f.read(4 * 1024 * 1024)
            if not buf:
                break
            h.update(buf)
    return h.hexdigest()


def preflight_verify() -> bool:
    print("[预检] 正在核验原厂镜像完整性与 AVB 签名链...")
    # 1. Check all vbmeta files exist and have flags=0
    for vf in ("vbmeta_b.img", "vbmeta_system_b.img", "vbmeta_vendor_b.img"):
        vp = BUNDLE_DIR / vf
        if not vp.is_file():
            print(f"  [ERROR] 缺少 {vp}")
            return False
        hdr = vp.read_bytes()[:256]
        if hdr[:4] != b"AVB0":
            print(f"  [ERROR] {vf} 不是有效的 AVB0 镜像")
            return False
        flags = struct.unpack_from(">I", hdr, 120)[0]
        if flags != 0:
            print(f"  [ERROR] {vf} 的 flags={flags}（不是原厂 flags=0），禁止继续回锁！")
            return False
    vb_sha = sha256_file(BUNDLE_DIR / "vbmeta_b.img")
    if not vb_sha.startswith(EXPECTED_STOCK_VBMETA_B_SHA):
        print(f"  [ERROR] vbmeta_b.img SHA-256 异常: {vb_sha}")
        return False
    print("  [OK] vbmeta_b / vbmeta_system_b / vbmeta_vendor_b 均为原厂 flags=0")

    # 2. Check boot_b.img matches stock SHA-256
    bp = BUNDLE_DIR / "boot_b.img"
    if not bp.is_file():
        print(f"  [ERROR] 缺少 {bp}")
        return False
    bsha = sha256_file(bp)
    if bsha != EXPECTED_STOCK_BOOT_B_SHA:
        print(f"  [ERROR] boot_b.img 不是原厂镜像！当前 sha256={bsha}")
        print(f"          期望原厂 sha256={EXPECTED_STOCK_BOOT_B_SHA}")
        return False
    print(f"  [OK] boot_b.img 为已验签原厂镜像 ({bsha[:16]}...)")

    # 3. Check super.img exists, exact size, LP geometry magic intact
    sp = BUNDLE_DIR / "super.img"
    if not sp.is_file():
        print(f"  [ERROR] 缺少 {sp}")
        return False
    ssz = sp.stat().st_size
    if ssz != EXPECTED_STOCK_SUPER_SIZE:
        print(f"  [ERROR] super.img 大小异常: {ssz} B (期望 {EXPECTED_STOCK_SUPER_SIZE} B)")
        return False
    with sp.open("rb") as f:
        f.seek(4096)
        lp_magic = struct.unpack("<I", f.read(4))[0]
    if lp_magic != 0x616C4467:
        print(f"  [ERROR] super.img LP 元数据头魔数异常: 0x{lp_magic:08x}")
        return False
    print(f"  [OK] super.img 原厂 9.00 GiB 镜像与 LP 头正常")

    if not (MTK_ROOT / "mtk.py").is_file() or not TRIGGER_SCRIPT.is_file():
        print(f"  [ERROR] 未找到 mtk.py 或 N2_brom_trigger.py（MTK_ROOT={MTK_ROOT}）")
        return False
    return True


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
    PROGRESS_FILE.write_text(json.dumps(prog, indent=2, ensure_ascii=False), encoding="utf-8")


def run_trigger(timeout_s: float) -> Optional[str]:
    spec = importlib.util.spec_from_file_location("n2_brom_trigger_restore", str(TRIGGER_SCRIPT))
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


def run_mtk_step(op: str, arg1: str, arg2: str, serialport: str) -> int:
    remove_stale_state()
    cmd = [sys.executable, "-u", str(MTK_ROOT / "mtk.py"), op, arg1]
    if arg2:
        cmd.append(arg2)
    if serialport:
        cmd.append(f"--serialport={serialport}")
    print("  $", " ".join(cmd), flush=True)
    proc = subprocess.run(cmd, cwd=str(MTK_ROOT))
    return proc.returncode


def main() -> int:
    ap = argparse.ArgumentParser(description="XDF-N2 原厂系统完整还原与 Bootloader 回锁向导")
    ap.add_argument("--no-relock", action="store_true", help="仅还原原厂分区与擦除数据，不执行第 8 步回锁")
    ap.add_argument("--relock-only", action="store_true", help="仅执行第 8 步 da seccfg lock（仅限已还原全套原厂分区后使用）")
    ap.add_argument("--step", type=int, default=0, help="仅执行指定步骤编号 (1~8)")
    ap.add_argument("--reset-progress", action="store_true", help="清空断点进度从第 1 步重新开始")
    ap.add_argument("--serialport", default="", help="可选：强制串口模式如 COM6；默认高速 USB 直连")
    ap.add_argument("--timeout", type=float, default=300.0, help="等待进 BROM 超时秒数")
    args = ap.parse_args()

    if not preflight_verify():
        return 1

    prog = {} if args.reset_progress else load_progress()
    if args.reset_progress and PROGRESS_FILE.exists():
        PROGRESS_FILE.unlink()

    print("\n============================================================")
    print("  XDF-N2 · 原厂系统完整还原 & Bootloader 回锁向导")
    print("============================================================")
    for idx, (key, op, a1, a2, desc) in enumerate(STEPS, 1):
        st = "已完成" if key in prog else "待执行"
        print(f"  [{idx}] {st:4s} | {desc}")
    print("------------------------------------------------------------")

    if args.step:
        indices = [args.step]
    elif args.relock_only:
        indices = [8]
    elif args.no_relock:
        indices = list(range(1, 8))
    else:
        print("请选择执行模式：")
        print("  [1] 完整还原原厂系统 + 自动回锁 Bootloader（步骤 1~8 一步到位）")
        print("  [2] 仅还原原厂系统，暂不回锁（步骤 1~7，方便先开机确认原厂系统正常）")
        print("  [3] 仅执行回锁 Bootloader（步骤 8，请务必先确认 1~7 均已刷回原厂！）")
        choice = input("请输入 1 / 2 / 3（直接回车取消）: ").strip()
        if choice == "1":
            indices = list(range(1, 9))
        elif choice == "2":
            indices = list(range(1, 8))
        elif choice == "3":
            indices = [8]
        else:
            print("已取消。")
            return 0

    if 8 in indices and any(k not in prog for k, *_ in STEPS[:5]) and indices == [8]:
        print("\n[WARNING] 检测到进度记录中步骤 1~5 未全部标记完成！")
        print("          若设备内仍有非原厂 boot / super / vbmeta 时强行回锁，开机将触发 AVB 红屏拒启！")
        c2 = input("如你 100% 确认设备已全部为原厂分区，请输入 FORCE_LOCK 继续: ").strip()
        if c2 != "FORCE_LOCK":
            print("已取消回锁。")
            return 0

    confirm_word = "RESTORE_AND_LOCK" if 8 in indices else "RESTORE"
    print(f"\n[警告] 此操作将覆盖当前 crDroid 系统并擦除 userdata（全部应用与数据）！")
    ans = input(f"确认继续请输入 {confirm_word}（其他任意输入取消）: ").strip()
    if ans != confirm_word:
        print("已取消，未对设备做任何写入。")
        return 0

    first_step = True
    for idx in indices:
        if not (1 <= idx <= len(STEPS)):
            print(f"[ERROR] 无效步骤号: {idx}")
            return 1
        key, op, a1, a2, desc = STEPS[idx - 1]
        if args.step == 0 and not args.relock_only and key in prog:
            print(f"[跳过 {idx}/8] {desc} (已完成于 {prog[key]})")
            continue

        # Extra safety gate before relocking in combined mode
        if key == "seccfg_lock" and indices != [8]:
            missing = [k for k, *_ in STEPS[:7] if k not in prog]
            if missing:
                print(f"[ABORT] 步骤 {missing} 尚未完成，为防止砖机已自动中止回锁！")
                return 1

        if not first_step:
            print("\n>>> 请【拔掉 USB 线】→ 确认平板关机 → 准备好后按回车开始下一步 <<<")
            input("按 Enter 继续（Ctrl+C 可随时暂停，下次自动断点续传）: ")
        first_step = False

        print(f"\n========== 步骤 [{idx}/8]: {desc} ==========")
        print("等待进入 BROM（请保持平板关机、不按音量键插入 USB 线）...")
        dev = run_trigger(args.timeout)
        if not dev:
            print("[ERROR] 未能进入 BROM，请重试。")
            return 1
        print(f"BROM 就绪 ({dev})，开始执行...")

        rc = run_mtk_step(op, a1, a2, args.serialport.strip())
        if rc != 0:
            print(f"[ERROR] 步骤 [{idx}/8] ({key}) 失败 (exit={rc})，已停止。")
            return rc

        prog[key] = time.strftime("%Y-%m-%d %H:%M:%S")
        save_progress(prog)
        print(f"[OK] 步骤 [{idx}/8] ({key}) 完成！")

    print("\n============================================================")
    if 8 in indices:
        print("  [ALL DONE] 原厂系统已全部还原，且 Bootloader 已安全回锁！")
        print("  拔掉 USB 线，长按电源键即可正常进入出厂原版系统（无橙屏解锁警告）。")
    else:
        print("  [DONE] 原厂系统已全部还原（暂未回锁）。")
        print("  拔线开机确认原厂系统一切正常后，再次运行本脚本选 [3] 即可一键回锁。")
    print("============================================================")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
