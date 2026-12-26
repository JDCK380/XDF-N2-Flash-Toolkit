#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Backup all GPT partitions EXCEPT `super` and `userdata` in a single high-speed DA session.

Features:
  - Automatically triggers XDF-N2 Preloader (COM5) -> BROM (0E8D:0003) if needed.
  - Uses high-speed USB Direct (WinUSB / UsbDk) by default (or --serialport COM6 fallback).
  - Dumps GPT binary (`gpt.bin`) + JSON partition table (`gpt_table.json`).
  - Dumps all other partitions (~57 partitions, ~980 MiB total) to `<out>/<name>.img`.
  - Records per-file SHA-256 into `SHA256SUMS.txt` and `manifest.json` (supports resuming with `--out <dir>`).
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import sys
import time
from pathlib import Path
from typing import Dict, List, Optional, Set

MTK_ROOT = Path(__file__).resolve().parent
TRIGGER_SCRIPT = MTK_ROOT / "GUI" / "v1.0" / "tools" / "N2_BROM_Trigger" / "N2_brom_trigger.py"
DEFAULT_SKIP = {"super", "userdata"}

if str(MTK_ROOT) not in sys.path:
    sys.path.insert(0, str(MTK_ROOT))


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        while True:
            chunk = f.read(4 * 1024 * 1024)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def run_trigger(timeout_s: float) -> Optional[str]:
    spec = importlib.util.spec_from_file_location("n2_brom_trigger_bkp", str(TRIGGER_SCRIPT))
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


def main() -> int:
    ap = argparse.ArgumentParser(description="备份 XDF-N2 除 super 和 userdata 外的所有分区（含 GPT 与 SHA-256 校验）")
    ap.add_argument("--out", type=Path, default=None, help="输出目录（默认 backups/all_except_super_userdata_<时间>；指定旧目录可断点续传）")
    ap.add_argument("--skip", default="super,userdata", help="逗号分隔的跳过分区名（默认 super,userdata）")
    ap.add_argument("--serialport", default="", help="可选：强制走串口如 COM6；默认留空走高速 USB 直连 (WinUSB/UsbDk)")
    ap.add_argument("--stock", action="store_true", help="使用未修补的 --stock DA")
    ap.add_argument("--no-trigger", action="store_true", help="跳过 N2 Preloader->BROM 触发器（设备已在 BROM 时使用）")
    ap.add_argument("--trigger-timeout", type=float, default=300.0, help="等待关机插线进 BROM 超时秒数")
    args = ap.parse_args()

    skip_set: Set[str] = {s.strip().lower() for s in args.skip.split(",") if s.strip()}
    out_dir = args.out.resolve() if args.out else (MTK_ROOT / "backups" / ("all_except_super_userdata_" + time.strftime("%Y%m%d_%H%M%S")))
    out_dir.mkdir(parents=True, exist_ok=True)
    manifest_path = out_dir / "manifest.json"

    manifest: Dict[str, object] = {"files": {}}
    if manifest_path.is_file():
        try:
            loaded = json.loads(manifest_path.read_text(encoding="utf-8"))
            if isinstance(loaded, dict) and isinstance(loaded.get("files"), dict):
                manifest = loaded
        except Exception:
            pass
    files_meta: Dict[str, Dict[str, object]] = manifest["files"]  # type: ignore[assignment]

    print(f"[配置] 输出目录: {out_dir}")
    print(f"[配置] 跳过分区: {', '.join(sorted(skip_set))}")

    if not args.no_trigger:
        print("\n[1/3] 等待进入 BROM（若已在 BROM 将自动跳过；否则请关机不按键插线）...")
        dev = run_trigger(args.trigger_timeout)
        if not dev:
            print("[ERROR] 未能进入 BROM (0E8D:0003)，已中止。")
            return 1
        print(f"      BROM 就绪: {dev}")
    else:
        print("\n[1/3] 已跳过 N2 触发器（--no-trigger）。")

    remove_stale_state()

    import mtk
    from mtkclient.Library.DA.mtk_da_handler import DaHandler

    result_code = [1]

    def custom_handle(self, device, cmd, _parsed_args):
        t0 = time.monotonic()
        da = getattr(device, "daloader", None)
        if da is None:
            raise RuntimeError("DA 未初始化")

        print("\n[2/3] 读取实时 GPT 分区表...")
        gpt_data, guid_gpt = da.get_gpt(parttype="user")
        if not guid_gpt:
            raise RuntimeError("读取 GPT 失败！")

        bs = int(getattr(self.config, "pagesize", 4096) or 4096)
        (out_dir / "gpt.bin").write_bytes(gpt_data)
        print(f"      已保存 gpt.bin ({len(gpt_data)} B), pagesize={bs}")

        all_parts = list(guid_gpt.partentries)
        gpt_json = [
            {
                "name": p.name,
                "sector": p.sector,
                "sectors": p.sectors,
                "offset": p.sector * bs,
                "size": p.sectors * bs,
                "flags": getattr(p, "flags", 0),
                "type": str(getattr(p, "type", "")),
            }
            for p in all_parts
        ]
        (out_dir / "gpt_table.json").write_text(json.dumps(gpt_json, indent=2, ensure_ascii=False), encoding="utf-8")

        targets = [p for p in all_parts if p.name.lower() not in skip_set]
        skipped = [p.name for p in all_parts if p.name.lower() in skip_set]
        total_bytes = sum(p.sectors * bs for p in targets)
        print(f"      共 {len(all_parts)} 个分区，跳过 {len(skipped)} 个 ({', '.join(skipped)})")
        print(f"      待备份 {len(targets)} 个分区，合计 {total_bytes / (1024 * 1024):.2f} MiB")

        print("\n[3/3] 开始逐分区备份...")
        done_count = 0
        done_bytes = 0
        failed: List[str] = []

        for idx, p in enumerate(targets, 1):
            psize = p.sectors * bs
            poff = p.sector * bs
            dst = out_dir / f"{p.name}.img"

            # Resume check: skip if already verified in manifest with matching size
            prev = files_meta.get(p.name)
            if prev and dst.is_file() and dst.stat().st_size == psize and prev.get("size") == psize:
                if sha256_file(dst) == prev.get("sha256"):
                    done_count += 1
                    done_bytes += psize
                    print(f"  [{idx:2d}/{len(targets)}] {p.name:20s} {psize / (1024*1024):7.2f} MiB  [已存在且校验一致，跳过]")
                    continue

            part_t0 = time.monotonic()
            tmp_dst = out_dir / f"{p.name}.img.partial"
            print(f"  [{idx:2d}/{len(targets)}] 读取 {p.name:20s} @ {hex(poff)} ({psize / (1024*1024):.2f} MiB)...", flush=True)
            ok = da.readflash(addr=poff, length=psize, filename=str(tmp_dst), parttype="user", display=True)
            if not ok or not tmp_dst.is_file() or tmp_dst.stat().st_size != psize:
                got = tmp_dst.stat().st_size if tmp_dst.is_file() else 0
                print(f"      [FAIL] {p.name} 读取失败 (got={got}/{psize} B)")
                failed.append(p.name)
                break

            tmp_dst.replace(dst)
            digest = sha256_file(dst)
            dt = max(0.001, time.monotonic() - part_t0)
            spd = (psize / (1024 * 1024)) / dt
            files_meta[p.name] = {
                "file": dst.name,
                "sector": p.sector,
                "sectors": p.sectors,
                "offset": hex(poff),
                "size": psize,
                "sha256": digest,
            }
            manifest["updated_at"] = time.strftime("%Y-%m-%d %H:%M:%S")
            manifest["skipped"] = skipped
            manifest_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")

            done_count += 1
            done_bytes += psize
            print(f"      [OK] {dst.name}  {spd:.2f} MB/s  sha256={digest[:16]}...")

        # Write SHA256SUMS.txt
        sums_lines = [f"{v['sha256']}  {v['file']}" for _, v in sorted(files_meta.items())]
        (out_dir / "SHA256SUMS.txt").write_text("\n".join(sums_lines) + "\n", encoding="utf-8")

        elapsed = time.monotonic() - t0
        if failed:
            print(f"\n[PARTIAL] 备份中断：已完成 {done_count}/{len(targets)} 个分区，失败于 {', '.join(failed)}")
            print(f"          可拔线重插后使用以下命令续传（已完成的会自动跳过）：")
            print(f"          python {Path(__file__).name} --out \"{out_dir}\"")
            result_code[0] = 1
            return

        print(f"\n[SUCCESS] 全部 {done_count}/{len(targets)} 个分区备份完成！")
        print(f"          总大小: {done_bytes / (1024*1024):.2f} MiB | 耗时: {elapsed:.1f}s | 平均速度: {(done_bytes/(1024*1024))/max(0.1, elapsed):.2f} MB/s")
        print(f"          保存目录: {out_dir}")
        print(f"          校验文件: {out_dir / 'SHA256SUMS.txt'}")
        result_code[0] = 0

    DaHandler.handle_da_cmds = custom_handle

    mtk_argv = ["mtk.py", "printgpt"]
    if args.stock:
        mtk_argv.append("--stock")
    if args.serialport.strip():
        mtk_argv.append(f"--serialport={args.serialport.strip()}")
        print(f"\n[连接模式] 串口模式: {args.serialport.strip()}")
    else:
        print("\n[连接模式] USB 直连高速模式 (WinUSB / UsbDk)")

    sys.argv = mtk_argv
    try:
        mtk.main()
    except SystemExit as exc:
        if result_code[0] == 0:
            return 0
        code = exc.code if isinstance(exc.code, int) else 1
        return code if code != 0 else result_code[0]
    except Exception as exc:
        print(f"\n[ABORT] {exc}")
        return 1
    return result_code[0]


if __name__ == "__main__":
    raise SystemExit(main())
