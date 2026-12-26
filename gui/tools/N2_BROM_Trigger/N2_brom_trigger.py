#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""N2 / G128N standalone Preloader -> BROM trigger (MT6789 / MT8781V).

What it does:
  1. Waits for the device in Preloader mode (USB 0E8D:2000).
  2. Drains READY, does the Preloader handshake, reads HW code.
  3. Sends SEND_DA with the embedded pl.bin, which resets the device.
  4. Waits until BROM enumerates as 0E8D:0003 and exits WITHOUT opening it.

After this prints BROM_READY COMx, keep the USB cable connected and run
mtkclient in another terminal, e.g.:
    python mtk.py printgpt --serialport=COM6
mtkclient then uploads the DA and runs the command. DA is only loaded while
the mtkclient process is connected; this trigger only parks the device in BROM.
"""
import sys, time, datetime, struct, argparse, base64, hashlib, ctypes
from pathlib import Path
from types import SimpleNamespace
try:
    import serial, serial.tools.list_ports
except Exception as exc:
    print('Missing pyserial: python -m pip install pyserial')
    print('import error:', repr(exc))
    raise SystemExit(2)

HERE = Path(__file__).resolve().parent
LOG = HERE / 'trigger_brom.log'
PAYLOAD_SHA256 = '330de824646e1f49c4784e2f515fcbb1e47132ea7ecc8ceb034c6c4f42e665ed'
PAYLOAD_B64 = '''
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
ZwIpDi0CA/gBH5NCReoYZU/qCCj10SBG//e6+jMdIh8kNlL4BB8EMwkOA/gIHFGIA/gHHBFoCQoD+AYcEWgD+AUcs0Lt0SBGvej4
Q//3dr8S8D8HBtEgRv/3mvoBIoT4KHD153ocJ0SH+CiQw+fwtZuwb0YERg1GOEYWRv/3Xv8yRilG//eE/yFGOEb/95//G7DwvS3p
8E+1sD6dgEaSRhxGAJFALQ7ZGq4wRv/3Rv8qRiFGMEYCrCAl//dp/yFGMEb/94T/Cq8E6wUJOEYiRgGXSkU00cXxQAs9RBquWkY2
IShG/Pfa/DBG//cn/0AiOUYwRv/3TP8AmTBGUkb/90f/QUYwRv/3Yv9MRR/RWkZcIShG/PfC/DBG//cP/wGZMEZAIv/3NP8gIkFG
MEb/9y//QUYwRv/3Sv81sL3o8I8S+AEbgfA2AQD4ARvB5xT4ASuC8FwCB/gBK9bnJTAyWCAAICAgAEdlbmVyaWMgcHJlbG9hZGVy
IHBheWxvYWQKAENvcHlyaWdodCB4eXosIGs0eTB6LCBia2VybGVyIDIwMjEKAHNlbmRfZHdvcmQgPSAlcAoAX3JlY3ZfZHdvcmQg
PSAlcAoARW50ZXJpbmcgY29tbWFuZCBsb29wCgBQcm90b2NvbCBlcnJvcgoATWFnaWMgcmVjZWl2ZWQgPSAweCUwOFgKAEV4aXRp
bmcgdGhlIHBheWxvYWQKAFJlYWQgYmxvY2sgMHglMDhYCgBSZWFkIGVycm9yIQoAV3JpdGUgYmxvY2sgMHglMDhYIABXcml0ZSBl
cnJvciEKAE9LCgBTd2l0Y2ggdG8gcGFydGl0aW9uICVkID0+IABSZWFkIHJwbWIKAFdyaXRlIHJwbWIKAFJlYm9vdAoAS2ljayB3
YXRjaGRvZwoASk1QCgBSZWcgZHdvcmQgMHglMDhYIGFkZHIgd2l0aCB2YWx1ZSAweCUwOFgKAFJlZyBzaG9ydCAweCUwOFggYWRk
ciB3aXRoIHZhbHVlIDB4JTA4WAoAUmVnIGJ5dGUgMHglMDhYIGFkZHIgd2l0aCB2YWx1ZSAweCUwOFgKAFdyaXRlICVkIEJ5dGVz
IHRvIGFkZHJlc3MgMHglMDhYCgBJbnZhbGlkIGNvbW1hbmQKAERhdGEgdGltZW91dAoARGF0YSBDUkMKAFRyYW5zZmVyIGNvbXBs
ZXRlCgAgICAgICAgIFBJTyBSZWFkPCVkPmJ5dGVzCgByZWFkIHBpbyBkYXRhLT5lcnJvcjwlZD4gbGVmdDwlZD4gc2l6ZTwlZD4K
ACAgICAgICAgUElPIFdyaXRlPCVkPmJ5dGVzCgB3cml0ZSBwaW8gZGF0YS0+ZXJyb3I8JWQ+CgBbS0VSTl0gbXNkYyVkIHNlbGVj
dCBjYXJkPDB4JS44eD4AQ01EPCVkPjwweCUuOHg+IEFyZzwweCUuOHg+CgBYWFggQ01EPCVkPiBNU0RDX0lOVF9SU1BDUkNFUlIg
QXJnPDB4JS44eD4AWFhYIENNRDwlZD4gTVNEQ19JTlRfQ01EVE1PIEFyZzwweCUuOHg+AGF1dG9jbWQyMyBjcmMgZXJyb3IKAGF1
dG9jbWQyMyB0byBlcnJvcgoAICAgICAgICByZXR1cm48JWQ+IHJlc3A8MHglLjh4PgoAAAAAAAABAAAAAgAAAAMAAAAEAAAAAQAA
AAEAAAABAAAABwAAAG1zZGNfY21kIFNFVF9CTE9DS19DT1VOVCBmYWlsICVkCgBtc2RjX2NtZCBSRUFEL1dSSVRFIE1VTFRJUExF
X0JMT0NLIGZhaWwgJWQKAE1TREMwACVzOiB1bmV4cGVjdGVkIHN0YXR1cyAlI3ggYWZ0ZXIgc3dpdGNoACVzOiBtbWNfaW9jX3Jw
bWJfcmVxIGlzIG5vdCBwcmVwYXJlZAoAJXM6IHJlcXVlc3Qgd3JpdGUgY291bnRlciBmYWlsZWQgKCVkKQoAJXM6IHJlc3BvbnNl
IHdyaXRlIGNvdW50ZXIgZmFpbGVkICglZCkKAHBvc3QtZnJhbWU6CgAlczogbW1jX2lvY19ycG1iX3JlcSBpcyBOVUxMLiBXcm9u
ZyBwYXJhbWV0ZXIKACVzOiBUeXBlICVkIGhhcyBOVUxMIHBvaW50ZXIgZm9yIHJlc3VsdAoAJXM6IFR5cGUgJWQgaGFzIE5VTEwg
cG9pbnRlciBmb3Igbm9uY2Uvd2MKACVzOiBUeXBlICVkIGhhcyB6ZXJvIGJsb2NrIGNvdW50CgAlczogVHlwZSAlZCBoYXMgTlVM
TCBwb2ludGVyIGZvciBkYXRhCgAlczogVHlwZSAlZCBoYXMgTlVMTCBwb2ludGVyIGZvciB3cml0ZSBjb3VudGVyL01BQwoAJXM6
IFR5cGUgJWQgaGFzIE5VTEwgcG9pbnRlciBmb3Igbm9uY2UKACVzOiBUeXBlICVkIGhhcyBOVUxMIHBvaW50ZXIgZm9yIE1BQwoA
cnBtYiBvbmx5IDEgYmxvY2sgYWxsb3dlZCwgZ290ICVkCgAlczogV2Ugc2hvdWxkbid0IGJlIGhlcmUKACVzOiBwcmVwYXJlIGZy
YW1lIGZhaWxlZAoAbW1jX3NldF9wYXJ0IGZhaWwgJWQKACVzOiBmYWlsZWQgKCVkKSB0byBoYW5kbGUgUlBNQiByZXF1ZXN0IHR5
cGUgKCVkKSEKAHJlc3VsdCA9ICVkCgBobWFjIG92ZXIgCgB1c2luZyBrZXkgCgByZXN1bHRzIGluIAoAbW1jX3JwbWJfZ2V0X3dy
aXRlX2NvdW50ICVkCgB3YyA9ICVkCgBNU0RDX0NGRzogMHglMDhYCgBHT19JRExFID0gMHglMDhYCgBTRU5EX09QX0NPTkQgPSAw
eCUwOFggb2NyID0gMHglMDhYCgBuZXcgb2NyID0gMHglMDhYCgBBTExfU0VORF9DSUQgPSAweCUwOFggY2lkID0gMHglMDhYIDB4
JTA4WCAweCUwOFggMHglMDhYCgBTRVRfUkVMQVRJVkVfQUREUiA9IDB4JTA4WAoAU0VMRUNUX0NBUkQgPSAweCUwOFgKAJgvikKR
RDdxz/vAtaXbtelbwlY58RHxWaSCP5LVXhyrmKoH2AFbgxK+hTEkw30MVXRdvnL+sd6Apwbcm3Txm8HBaZvkhke+78adwQ/MoQwk
byzpLaqEdErcqbBc2oj5dlJRPphtxjGoyCcDsMd/Wb/zC+DGR5Gn1VFjygZnKSkUhQq3JzghGy78bSxNEw04U1RzCmW7Cmp2LsnC
gYUscpKh6L+iS2YaqHCLS8KjUWzHGeiS0SQGmdaFNQ70cKBqEBbBpBkIbDceTHdIJ7W8sDSzDBw5SqrYTk/KnFvzby5o7oKPdG9j
pXgUeMiECALHjPr/vpDrbFCk96P5vvJ4ccZIRiBAFwAAAAe1Aw4OSwAicLUFHgtGAACAuowBAITXFwDC6wsAX0wJgBnZCgBfTAkA
4fUFAHwxJQC+mBKAuowBANRlDADh9QUAX0wJgBnZCgBfTAmAEJwKAMLrCwEAAAEBAQEBAAAACAEAAAABAAAAgAIAABBGIEAAAAAA
AAAAAAAAAAA=
'''

def get_payload():
    data = base64.b64decode(''.join(PAYLOAD_B64.split()))
    digest = hashlib.sha256(data).hexdigest()
    if digest != PAYLOAD_SHA256:
        raise RuntimeError('embedded pl.bin hash mismatch: ' + digest)
    return data

def ts():
    return datetime.datetime.now().strftime('%H:%M:%S.%f')[:-3]

def log(*a):
    line = f"{ts()} " + ' '.join(str(x) for x in a)
    print(line, flush=True)
    try:
        with LOG.open('a', encoding='utf-8') as f:
            f.write(line + '\n')
    except Exception:
        pass

def all_ports():
    try:
        return list(serial.tools.list_ports.comports())
    except Exception:
        return []

def _find_mtk_usb_pnp(pid):
    r"""Detect a present USB\VID_0E8D&PID_xxxx device via Win32 SetupAPI (works for WinUSB without COM port)."""
    if sys.platform != 'win32':
        return None
    try:
        setupapi = ctypes.windll.setupapi
        DIGCF_PRESENT = 0x00000002
        DIGCF_ALLCLASSES = 0x00000004
        SPDRP_HARDWAREID = 0x00000001
        SPDRP_DEVICEDESC = 0x00000000

        class SP_DEVINFO_DATA(ctypes.Structure):
            _fields_ = [
                ('cbSize', ctypes.c_uint32),
                ('ClassGuid', ctypes.c_byte * 16),
                ('DevInst', ctypes.c_uint32),
                ('Reserved', ctypes.c_void_p),
            ]

        setupapi.SetupDiGetClassDevsW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_void_p, ctypes.c_uint32]
        setupapi.SetupDiGetClassDevsW.restype = ctypes.c_void_p
        setupapi.SetupDiEnumDeviceInfo.argtypes = [ctypes.c_void_p, ctypes.c_uint32, ctypes.POINTER(SP_DEVINFO_DATA)]
        setupapi.SetupDiEnumDeviceInfo.restype = ctypes.c_bool
        setupapi.SetupDiGetDeviceRegistryPropertyW.argtypes = [
            ctypes.c_void_p, ctypes.POINTER(SP_DEVINFO_DATA), ctypes.c_uint32,
            ctypes.POINTER(ctypes.c_uint32), ctypes.c_void_p, ctypes.c_uint32, ctypes.POINTER(ctypes.c_uint32)
        ]
        setupapi.SetupDiGetDeviceRegistryPropertyW.restype = ctypes.c_bool
        setupapi.SetupDiDestroyDeviceInfoList.argtypes = [ctypes.c_void_p]
        setupapi.SetupDiDestroyDeviceInfoList.restype = ctypes.c_bool

        h = setupapi.SetupDiGetClassDevsW(None, 'USB', None, DIGCF_PRESENT | DIGCF_ALLCLASSES)
        if not h or h == ctypes.c_void_p(-1).value:
            return None
        needle = f'VID_0E8D&PID_{pid:04X}'
        try:
            idx = 0
            dev = SP_DEVINFO_DATA()
            dev.cbSize = ctypes.sizeof(SP_DEVINFO_DATA)
            buf = ctypes.create_unicode_buffer(1024)
            reg_type = ctypes.c_uint32()
            req_sz = ctypes.c_uint32()
            while setupapi.SetupDiEnumDeviceInfo(h, idx, ctypes.byref(dev)):
                idx += 1
                if setupapi.SetupDiGetDeviceRegistryPropertyW(
                    h, ctypes.byref(dev), SPDRP_HARDWAREID, ctypes.byref(reg_type),
                    buf, ctypes.sizeof(buf), ctypes.byref(req_sz)
                ):
                    hwid_raw = ctypes.wstring_at(buf, req_sz.value // 2)
                    if needle in hwid_raw.upper():
                        desc = 'MediaTek USB Port (WinUSB)'
                        if setupapi.SetupDiGetDeviceRegistryPropertyW(
                            h, ctypes.byref(dev), SPDRP_DEVICEDESC, ctypes.byref(reg_type),
                            buf, ctypes.sizeof(buf), ctypes.byref(req_sz)
                        ):
                            d = buf.value.strip()
                            if d:
                                desc = f'{d} (WinUSB)'
                        return SimpleNamespace(
                            device='USB',
                            description=desc,
                            hwid=hwid_raw.split('\x00')[0],
                            vid=0x0E8D,
                            pid=pid,
                        )
        finally:
            setupapi.SetupDiDestroyDeviceInfoList(h)
    except Exception:
        pass
    return None

def find_mtk(pid):
    for p in all_ports():
        if p.vid == 0x0E8D and p.pid == pid:
            return p
    if pid == 0x0003:
        return _find_mtk_usb_pnp(pid)
    return None

def read_exact(ser, n, timeout=0.25):
    d = b''; t0 = time.time()
    while len(d) < n and time.time() - t0 < timeout:
        try:
            b = ser.read(n - len(d))
        except Exception as e:
            return d, repr(e)
        if b:
            d += b
    return d, None

def open_retry(portname, secs=3.0):
    t0 = time.time(); last = None
    while time.time() - t0 < secs:
        try:
            return serial.Serial(port=portname, baudrate=115200, bytesize=serial.EIGHTBITS,
                                 parity=serial.PARITY_NONE, stopbits=serial.STOPBITS_ONE,
                                 timeout=0.05, write_timeout=1), None
        except Exception as e:
            last = e; time.sleep(0.005)
    return None, repr(last)

def wait_fresh_preloader(timeout=900.0):
    if find_mtk(0x2000) is not None:
        log('existing 0e8d:2000 present; waiting for it to disappear (unplug / power off device) ...')
        t0 = time.time()
        while find_mtk(0x2000) is not None and time.time() - t0 < 120:
            time.sleep(0.02)
        if find_mtk(0x2000) is not None:
            log('timeout waiting for old preloader port to disappear'); return None
    log('waiting for fresh 0e8d:2000 preloader port (plug the powered-off device now) ...')
    end = time.time() + timeout
    while time.time() < end:
        p = find_mtk(0x2000)
        if p is not None:
            return p
        time.sleep(0.005)
    log('timeout waiting for preloader'); return None

def handshake_preloader(ser):
    pend = b''; tw = time.time()
    while time.time() - tw < 2.5 and len(pend) < 5:
        try:
            if ser.in_waiting:
                pend += ser.read(ser.in_waiting)
            else:
                b = ser.read(1)
                if b: pend += b
        except Exception:
            break
        if pend.startswith(b'READY'):
            break
    log('initial ready bytes', len(pend), repr(pend[:30]))
    for tries in range(6):
        try:
            ser.write(b'\xa0'); ser.flush()
        except Exception as e:
            log('handshake write error', repr(e)); return False
        r, err = read_exact(ser, 1, 0.3)
        log('hs try', tries, 'tx a0 rx', r.hex(), err)
        if r == b'\x5f':
            ok = True
            for b, ex in [(0x0a, 0xf5), (0x50, 0xaf), (0x05, 0xfa)]:
                ser.write(bytes([b])); ser.flush()
                rr, er = read_exact(ser, 1, 0.25)
                log('hs tx', hex(b), 'rx', rr.hex(), er)
                if rr != bytes([ex]):
                    ok = False; break
            if ok:
                return True
        elif r == b'\xa0':
            log('preloader already in command mode (raw echo)'); return True
        elif r == b'\x52':
            time.sleep(0.02)
            try:
                n = ser.in_waiting
                if n: log('drained after R', len(ser.read(n)))
            except Exception:
                pass
        elif r == b'':
            continue
        else:
            log('unexpected handshake byte', r.hex(), '-> aborting'); return False
    return False

def trigger_brom(timeout=900.0, fresh=True):
    # Wait for any stale 0E8D:0003 (e.g. previous single-task DA session) to be unplugged first!
    existing = find_mtk(0x0003)
    if existing is not None:
        if not fresh:
            log('BROM already present on', existing.device, '- leaving it untouched for mtkclient')
            return existing
        log('existing 0e8d:0003 BROM/DA detected on', existing.device, '- please unplug USB and power off the tablet...')
        t0 = time.time()
        while find_mtk(0x0003) is not None:
            if time.time() - t0 > timeout:
                log('timeout waiting for old BROM/DA port to disappear')
                return None
            time.sleep(0.15)
        time.sleep(0.3)
    try:
        LOG.write_text('', encoding='utf-8')
    except Exception:
        pass
    p = wait_fresh_preloader(timeout)
    if p is None:
        return None
    log('found preloader', p.device, p.description)
    ser, err = open_retry(p.device, 3.0)
    if ser is None:
        log('open failed', err); return None
    log('opened', p.device)
    try:
        ser.dtr = True; ser.rts = True
    except Exception:
        pass
    if not handshake_preloader(ser):
        try: ser.close()
        except Exception: pass
        return None
    try:
        ser.write(b'\xfd'); ser.flush()
        r, err = read_exact(ser, 5, 0.3)
        log('PRE GET_HW_CODE', r.hex(), err)
    except Exception as e:
        log('hwcode err', repr(e))
    pl = get_payload()
    size = len(pl); siglen = 0x100; addr = 0x40200000
    data = pl
    if len(data) % 2:
        data += b'\x00'
    log('trigger reset via SEND_DA: len', len(data), 'addr', hex(addr), 'siglen', hex(siglen))
    for val, label in [(b'\xd7', 'cmd'), (struct.pack('>I', addr), 'addr'),
                       (struct.pack('>I', len(data)), 'len'), (struct.pack('>I', siglen), 'siglen')]:
        try:
            ser.write(val); ser.flush()
        except Exception as e:
            log('hdr write err', label, repr(e)); break
        rr, er = read_exact(ser, len(val), 0.3)
        log('hdr', label, 'rx', rr.hex(), er)
    st, err = read_exact(ser, 2, 0.3)
    log('hdr status', st.hex(), err)
    pos = 0; t1 = time.time()
    while pos < len(data):
        try:
            n = ser.write(data[pos:pos + 512]); ser.flush(); pos += n
        except Exception as e:
            log('data write err at', pos, repr(e)); break
    log('data sent', pos, 'in', round(time.time() - t1, 3), 's')
    try: ser.close()
    except Exception: pass
    log('waiting for BROM 0e8d:0003 ...')
    brom = None; t2 = time.time()
    while time.time() - t2 < 15.0:
        brom = find_mtk(0x0003)
        if brom is not None:
            break
        time.sleep(0.005)
    if brom is None:
        log('BROM 0003 not found'); return None
    log('BROM_READY', brom.device, brom.description, 'hwid=' + str(getattr(brom, 'hwid', '')))
    return brom

def main():
    ap = argparse.ArgumentParser(description='N2 (MT6789/MT8781V) standalone Preloader -> BROM trigger')
    ap.add_argument('--timeout', type=float, default=900.0, help='seconds to wait for preloader plug-in')
    ap.add_argument('--check', action='store_true', help='only check pyserial and embedded payload hash')
    ap.add_argument('--allow-existing', action='store_true', help='reuse an existing 0e8d:0003 BROM port without waiting for unplug')
    args = ap.parse_args()
    if args.check:
        pl = get_payload()
        print('pyserial', serial.__version__, '| embedded pl.bin', len(pl), 'bytes | sha256', hashlib.sha256(pl).hexdigest())
        return 0
    res = trigger_brom(args.timeout, fresh=(not args.allow_existing))
    if res is None:
        print('FAILED: BROM not reached', flush=True)
        return 1
    print(f"SUCCESS: BROM ready on {res.device}. Keep USB connected; now run: python mtk.py printgpt --serialport={res.device}", flush=True)
    return 0

if __name__ == '__main__':
    raise SystemExit(main())