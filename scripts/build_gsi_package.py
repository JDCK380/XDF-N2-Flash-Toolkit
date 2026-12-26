#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Build a verified, clean Android 14 crDroid 10.13 super_gsi.img + disabled vbmeta images for XDF-N2.

Outputs in D:\\XDF-N2\\mtkclient\\gsi_out\\:
  - super_gsi.img               (~3.46 GiB packed, exact liblp v10.2 layout for slot B)
  - vbmeta_b_disabled.img       (flags=3: disable verity + verification)
  - vbmeta_system_b_disabled.img(flags=3)
  - vbmeta_vendor_b_disabled.img(flags=3)
  - build_manifest.json         (SHA-256 & layout verification summary)
"""
from __future__ import annotations

import hashlib
import json
import struct
import sys
import time
from pathlib import Path
from typing import Dict, List, Tuple

MTK_ROOT = Path(__file__).resolve().parent
STOCK_SUPER = Path(r"D:\XDF-N2\gptmcp\N2-super\super.img")
GSI_SYSTEM = Path(r"D:\XDF-N2\gptmcp\N2-GSI\crDroid-10.13-arm64_bvN-Unofficial.img")
VBMETA_DIR = Path(r"D:\XDF-N2\gptmcp")
OUT_DIR = MTK_ROOT / "gsi_out"

LP_GEOMETRY_MAGIC = 0x616C4467
LP_HEADER_MAGIC = 0x414C5030
LP_SECTOR_SIZE = 512
LP_ALIGN = 1048576  # 1 MiB
LP_FIRST_SECTOR = 2048  # 0x100000
LP_META_MAX_SIZE = 65536
LP_META_SLOTS = 3
LP_LOGICAL_BLOCK_SIZE = 4096
SUPER_TOTAL_SIZE = 9663676416  # 9.00 GiB
MAIN_GROUP_MAX_SIZE = 9661579264  # matches stock super.img
LP_PARTITION_ATTR_READONLY = 0x1
LP_HEADER_FLAG_VIRTUAL_AB_DEVICE = 0x1
COPY_BUF = 4 * 1024 * 1024


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def parse_stock_slot1_extents(super_path: Path) -> Dict[str, List[Tuple[int, int]]]:
    """Read exact byte extents (offset, length) for each partition in stock super.img Slot 1."""
    with super_path.open("rb") as f:
        f.seek(0x13000)  # Slot 1 primary metadata
        meta = f.read(LP_META_MAX_SIZE)
    magic, maj, minv, hdr_sz, _, tbl_sz, _ = struct.unpack_from("<IHHI32sI32s", meta, 0)
    assert magic == LP_HEADER_MAGIC and maj == 10 and minv == 2, f"Unexpected LP header: {hex(magic)} {maj}.{minv}"
    poff, pnum, pesz = struct.unpack_from("<III", meta, 80)
    eoff, enum, eesz = struct.unpack_from("<III", meta, 92)
    tbl = meta[hdr_sz : hdr_sz + tbl_sz]

    extents: List[Tuple[int, int]] = []
    for i in range(enum):
        num_sec, ttype, target_sec, tsrc = struct.unpack_from("<QIQI", tbl, eoff + i * eesz)
        assert ttype == 0 and tsrc == 0, f"Unexpected non-linear extent {i}: type={ttype} src={tsrc}"
        extents.append((target_sec * LP_SECTOR_SIZE, num_sec * LP_SECTOR_SIZE))

    parts: Dict[str, List[Tuple[int, int]]] = {}
    for i in range(pnum):
        pname, _pattr, fe, ne, _gi = struct.unpack_from("<36sIIII", tbl, poff + i * pesz)
        name = pname.rstrip(b"\x00").decode("ascii")
        parts[name] = extents[fe : fe + ne]
    return parts


def build_lp_geometry() -> bytes:
    raw = bytearray(52)
    struct.pack_into("<II", raw, 0, LP_GEOMETRY_MAGIC, 52)
    struct.pack_into("<III", raw, 40, LP_META_MAX_SIZE, LP_META_SLOTS, LP_LOGICAL_BLOCK_SIZE)
    chk = hashlib.sha256(raw).digest()
    raw[8:40] = chk
    return bytes(raw) + b"\x00" * (4096 - 52)


def build_lp_metadata_blob(
    groups: List[Tuple[str, int, int]],
    partitions: List[Tuple[str, int, int, int, int]],
    extents: List[Tuple[int, int]],
) -> bytes:
    """Build a 65536-byte liblp v10.2 metadata slot with valid SHA-256 table & header checksums."""
    part_buf = bytearray()
    for name, attr, fe, ne, gi in partitions:
        nb = name.encode("ascii")
        assert len(nb) <= 36
        part_buf += struct.pack("<36sIIII", nb.ljust(36, b"\x00"), attr, fe, ne, gi)

    ext_buf = bytearray()
    for target_sec, num_sec in extents:
        ext_buf += struct.pack("<QIQI", num_sec, 0, target_sec, 0)

    grp_buf = bytearray()
    for gname, gflags, gmax in groups:
        nb = gname.encode("ascii")
        assert len(nb) <= 36
        grp_buf += struct.pack("<36sIQ", nb.ljust(36, b"\x00"), gflags, gmax)

    bdev_buf = struct.pack(
        "<QIIQ36sI",
        LP_FIRST_SECTOR,
        LP_ALIGN,
        0,
        SUPER_TOTAL_SIZE,
        b"super".ljust(36, b"\x00"),
        0,
    )

    p_off = 0
    e_off = len(part_buf)
    g_off = e_off + len(ext_buf)
    b_off = g_off + len(grp_buf)
    tables = bytes(part_buf + ext_buf + grp_buf + bdev_buf)
    tbl_chk = hashlib.sha256(tables).digest()

    hdr_sz = 256
    hdr = bytearray(hdr_sz)
    struct.pack_into("<IHHI", hdr, 0, LP_HEADER_MAGIC, 10, 2, hdr_sz)
    struct.pack_into("<I", hdr, 44, len(tables))
    hdr[48:80] = tbl_chk
    struct.pack_into("<III", hdr, 80, p_off, len(partitions), 52)
    struct.pack_into("<III", hdr, 92, e_off, len(extents), 24)
    struct.pack_into("<III", hdr, 104, g_off, len(groups), 48)
    struct.pack_into("<III", hdr, 116, b_off, 1, 64)
    struct.pack_into("<I", hdr, 128, LP_HEADER_FLAG_VIRTUAL_AB_DEVICE)
    hdr[12:44] = hashlib.sha256(hdr).digest()

    blob = bytes(hdr) + tables
    assert len(blob) <= LP_META_MAX_SIZE
    return blob + b"\x00" * (LP_META_MAX_SIZE - len(blob))


def align_up(val: int, align: int) -> int:
    return ((val + align - 1) // align) * align


def copy_range(src_f, src_off: int, length: int, dst_f, hasher) -> None:
    src_f.seek(src_off)
    rem = length
    while rem > 0:
        chunk = src_f.read(min(COPY_BUF, rem))
        if not chunk:
            raise IOError(f"Unexpected EOF reading offset {hex(src_off)} (remaining {rem})")
        dst_f.write(chunk)
        hasher.update(chunk)
        rem -= len(chunk)


def verify_super_gsi(out_path: Path, expected_hashes: Dict[str, Tuple[int, int, str]]) -> None:
    print("\n[VERIFY] Re-parsing super_gsi.img from disk...")
    with out_path.open("rb") as f:
        f.seek(0x1000)
        g1 = f.read(4096)
        f.seek(0x2000)
        g2 = f.read(4096)
        assert g1 == g2, "Primary and backup LP geometry differ!"
        g_magic, g_size, g_chk, max_sz, slots, blk_sz = struct.unpack_from("<II32sIII", g1, 0)
        assert g_magic == LP_GEOMETRY_MAGIC and g_size == 52 and max_sz == LP_META_MAX_SIZE and slots == LP_META_SLOTS
        g_zero = bytearray(g1[:52])
        g_zero[8:40] = b"\x00" * 32
        assert hashlib.sha256(g_zero).digest() == g_chk, "LP geometry SHA-256 invalid!"

        for slot in range(slots):
            off_p = 0x3000 + slot * max_sz
            off_b = 0x3000 + (slots + slot) * max_sz
            f.seek(off_p)
            mp = f.read(max_sz)
            f.seek(off_b)
            mb = f.read(max_sz)
            assert mp == mb, f"Slot {slot} primary != backup!"
            m_magic, maj, minv, hdr_sz, h_chk, tbl_sz, t_chk = struct.unpack_from("<IHHI32sI32s", mp, 0)
            assert m_magic == LP_HEADER_MAGIC and maj == 10 and minv == 2 and hdr_sz == 256
            h_zero = bytearray(mp[:hdr_sz])
            h_zero[12:44] = b"\x00" * 32
            assert hashlib.sha256(h_zero).digest() == h_chk, f"Slot {slot} header SHA-256 invalid!"
            assert hashlib.sha256(mp[hdr_sz : hdr_sz + tbl_sz]).digest() == t_chk, f"Slot {slot} table SHA-256 invalid!"

            if slot == 1:
                poff, pnum, pesz = struct.unpack_from("<III", mp, 80)
                eoff, enum, eesz = struct.unpack_from("<III", mp, 92)
                tbl = mp[hdr_sz : hdr_sz + tbl_sz]
                seen_ranges = []
                for i in range(pnum):
                    pname, pattr, fe, ne, gi = struct.unpack_from("<36sIIII", tbl, poff + i * pesz)
                    name = pname.rstrip(b"\x00").decode("ascii")
                    if ne == 0:
                        continue
                    assert ne == 1, f"Expected 1 contiguous extent for {name}"
                    num_sec, ttype, target_sec, tsrc = struct.unpack_from("<QIQI", tbl, eoff + fe * eesz)
                    byte_off = target_sec * LP_SECTOR_SIZE
                    byte_len = num_sec * LP_SECTOR_SIZE
                    seen_ranges.append((byte_off, byte_off + byte_len, name))
                    exp_off, exp_len, exp_sha = expected_hashes[name]
                    assert byte_off == exp_off and byte_len == exp_len, f"{name} offset/len mismatch"
                    # Verify EXT4 magic + full SHA-256
                    f.seek(byte_off)
                    head4k = f.read(4096)
                    assert head4k[1080:1082] == b"\x53\xef", f"{name} missing EXT4 magic!"
                    f.seek(byte_off)
                    h = hashlib.sha256()
                    rem = byte_len
                    while rem > 0:
                        c = f.read(min(COPY_BUF, rem))
                        h.update(c)
                        rem -= len(c)
                    got_sha = h.hexdigest()
                    assert got_sha == exp_sha, f"{name} SHA-256 mismatch: {got_sha} != {exp_sha}"
                    print(f"  [OK] {name:14s} @ 0x{byte_off:09X} len={byte_len:10d} ({byte_len/1024/1024:7.2f} MiB) EXT4 sha256={got_sha[:16]}...")

                # Verify no overlapping extents
                seen_ranges.sort()
                for idx in range(len(seen_ranges) - 1):
                    assert seen_ranges[idx][1] <= seen_ranges[idx + 1][0], "Overlapping extents!"
    print("[VERIFY] All LP geometry, 3x2 metadata slots, EXT4 magics, and partition SHA-256 checksums PASSED!")


def build_disabled_vbmetas() -> Dict[str, Dict[str, object]]:
    info = {}
    for name in ("vbmeta_b.img", "vbmeta_system_b.img", "vbmeta_vendor_b.img"):
        src = VBMETA_DIR / name
        if not src.is_file():
            raise FileNotFoundError(f"Missing vbmeta backup: {src}")
        data = bytearray(src.read_bytes())
        assert data[:4] == b"AVB0", f"Not AVB0: {src}"
        old_flags = struct.unpack_from(">I", data, 120)[0]
        struct.pack_into(">I", data, 120, 3)  # HASHTREE_DISABLED (1) | VERIFICATION_DISABLED (2)
        out_name = name.replace(".img", "_disabled.img")
        out_p = OUT_DIR / out_name
        out_p.write_bytes(data)
        info[out_name] = {
            "path": str(out_p),
            "size": len(data),
            "old_flags": old_flags,
            "new_flags": 3,
            "sha256": sha256_bytes(bytes(data)),
        }
        print(f"  [VBMETA] {out_name}: {len(data)} B, flags {old_flags} -> 3, sha256={info[out_name]['sha256'][:16]}...")
    return info


def main() -> int:
    t0 = time.monotonic()
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    assert STOCK_SUPER.is_file(), f"Missing stock super.img: {STOCK_SUPER}"
    assert GSI_SYSTEM.is_file(), f"Missing crDroid GSI img: {GSI_SYSTEM}"

    print("[1/4] Generating AVB-disabled vbmeta images (flags=3)...")
    vbmeta_info = build_disabled_vbmetas()

    print("\n[2/4] Parsing stock super.img Slot 1 extents for hardware layers...")
    stock_parts = parse_stock_slot1_extents(STOCK_SUPER)
    keep_stock = ("odm_dlkm_b", "vendor_b", "vendor_dlkm_b")
    for k in keep_stock:
        assert k in stock_parts and len(stock_parts[k]) > 0, f"Missing {k} in stock super.img"
        tot = sum(ln for _, ln in stock_parts[k])
        print(f"  stock {k:14s}: {len(stock_parts[k])} extent(s), {tot} B ({tot/1024/1024:.2f} MiB)")

    gsi_size = GSI_SYSTEM.stat().st_size
    assert gsi_size % 4096 == 0, f"GSI size not 4K aligned: {gsi_size}"
    print(f"  GSI   {'system_b':14s}: {gsi_size} B ({gsi_size/1024/1024:.2f} MiB)")

    # Layout active partitions contiguously (1 MiB aligned) starting at 0x100000
    order = [
        ("odm_dlkm_b", sum(ln for _, ln in stock_parts["odm_dlkm_b"])),
        ("system_b", gsi_size),
        ("vendor_b", sum(ln for _, ln in stock_parts["vendor_b"])),
        ("vendor_dlkm_b", sum(ln for _, ln in stock_parts["vendor_dlkm_b"])),
    ]
    total_payload = sum(sz for _, sz in order)
    assert total_payload <= MAIN_GROUP_MAX_SIZE, f"Total payload {total_payload} exceeds group max {MAIN_GROUP_MAX_SIZE}"

    cur_off = LP_FIRST_SECTOR * LP_SECTOR_SIZE  # 0x100000
    layout: List[Tuple[str, int, int]] = []
    extents_list: List[Tuple[int, int]] = []
    part_entries: List[Tuple[str, int, int, int, int]] = []

    for idx, (pname, psz) in enumerate(order):
        cur_off = align_up(cur_off, LP_ALIGN)
        layout.append((pname, cur_off, psz))
        extents_list.append((cur_off // LP_SECTOR_SIZE, psz // LP_SECTOR_SIZE))
        part_entries.append((pname, LP_PARTITION_ATTR_READONLY, idx, 1, 1))  # group 1 = main_b
        cur_off = align_up(cur_off + psz, LP_ALIGN)

    final_packed_size = cur_off
    print(f"\n[3/4] Writing packed super_gsi.img ({final_packed_size} B = {final_packed_size/1024/1024/1024:.2f} GiB)...")

    groups_slot1 = [
        ("default", 0, 0),
        ("main_b", 0, MAIN_GROUP_MAX_SIZE),
    ]
    meta_slot1 = build_lp_metadata_blob(groups_slot1, part_entries, extents_list)

    # Slot 0 & Slot 2: keep same clean structure pointing to our valid B partitions so any slot check stays consistent
    groups_slot0 = [
        ("default", 0, 0),
        ("main_a", 0, MAIN_GROUP_MAX_SIZE),
        ("main_b", 0, MAIN_GROUP_MAX_SIZE),
    ]
    parts_slot0 = [
        ("odm_dlkm_a", LP_PARTITION_ATTR_READONLY, 0, 0, 1),
        ("odm_dlkm_b", LP_PARTITION_ATTR_READONLY, 0, 1, 2),
        ("system_a", LP_PARTITION_ATTR_READONLY, 1, 0, 1),
        ("system_b", LP_PARTITION_ATTR_READONLY, 1, 1, 2),
        ("vendor_a", LP_PARTITION_ATTR_READONLY, 2, 0, 1),
        ("vendor_b", LP_PARTITION_ATTR_READONLY, 2, 1, 2),
        ("vendor_dlkm_a", LP_PARTITION_ATTR_READONLY, 3, 0, 1),
        ("vendor_dlkm_b", LP_PARTITION_ATTR_READONLY, 3, 1, 2),
    ]
    meta_slot0 = build_lp_metadata_blob(groups_slot0, parts_slot0, extents_list)
    geom_block = build_lp_geometry()

    out_super = OUT_DIR / "super_gsi.img"
    expected_hashes: Dict[str, Tuple[int, int, str]] = {}

    with out_super.open("wb") as out_f, STOCK_SUPER.open("rb") as stock_f, GSI_SYSTEM.open("rb") as gsi_f:
        # 0x0000: 4 KiB zeros
        out_f.write(b"\x00" * 4096)
        # 0x1000: primary geometry, 0x2000: backup geometry
        out_f.write(geom_block)
        out_f.write(geom_block)
        # 0x3000..0x33000: primary slots 0, 1, 2
        out_f.write(meta_slot0)
        out_f.write(meta_slot1)
        out_f.write(meta_slot0)
        # 0x33000..0x63000: backup slots 0, 1, 2
        out_f.write(meta_slot0)
        out_f.write(meta_slot1)
        out_f.write(meta_slot0)
        assert out_f.tell() == 0x63000
        # Pad to 0x100000 (first_logical_sector = 2048)
        out_f.write(b"\x00" * (LP_FIRST_SECTOR * LP_SECTOR_SIZE - 0x63000))

        for pname, dst_off, psz in layout:
            pos = out_f.tell()
            if pos < dst_off:
                out_f.write(b"\x00" * (dst_off - pos))
            assert out_f.tell() == dst_off
            h = hashlib.sha256()
            if pname == "system_b":
                print(f"  Copying {pname} from {GSI_SYSTEM.name} ({psz/1024/1024:.2f} MiB)...")
                copy_range(gsi_f, 0, psz, out_f, h)
            else:
                print(f"  Copying {pname} from stock super.img ({psz/1024/1024:.2f} MiB)...")
                for soff, slen in stock_parts[pname]:
                    copy_range(stock_f, soff, slen, out_f, h)
            expected_hashes[pname] = (dst_off, psz, h.hexdigest())

        if out_f.tell() < final_packed_size:
            out_f.write(b"\x00" * (final_packed_size - out_f.tell()))
        out_f.flush()

    print("\n[4/4] Verifying generated super_gsi.img...")
    verify_super_gsi(out_super, expected_hashes)

    manifest = {
        "created_at": time.strftime("%Y-%m-%d %H:%M:%S"),
        "source_gsi": str(GSI_SYSTEM),
        "source_stock_super": str(STOCK_SUPER),
        "super_gsi_path": str(out_super),
        "super_gsi_bytes": final_packed_size,
        "super_partition_total_bytes": SUPER_TOTAL_SIZE,
        "partitions_slot_b": {
            k: {"offset": hex(v[0]), "size": v[1], "sha256": v[2]} for k, v in expected_hashes.items()
        },
        "vbmeta_disabled": vbmeta_info,
        "compatible_boot_b": r"D:\XDF-N2\kernel_su\boot_b_kernelsu_v3.3.2_lkm_android12-5.10_adbd_usb.img",
        "post_boot_packages": {
            "kernelsu_apk": r"D:\XDF-N2\kernel_su\KernelSU_v3.3.2_32767-release.apk",
            "zygisk_next": r"D:\XDF-N2\kernel_su\Zygisk-Next-1.5.3-880-22a1bf5-release.zip",
            "vector": r"D:\XDF-N2\kernel_su\Vector-v2.2-3080-Release.zip",
        },
    }
    (OUT_DIR / "build_manifest.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"\n[DONE] Package built & verified in {time.monotonic() - t0:.1f}s -> {OUT_DIR}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
