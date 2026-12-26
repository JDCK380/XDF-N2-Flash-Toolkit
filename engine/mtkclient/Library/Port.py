#!/usr/bin/python3
# -*- coding: utf-8 -*-
# (c) B.Kerler 2018-2026 GPLv3 License
import os
import sys
import logging
import time
from binascii import hexlify
from struct import pack
from mtkclient.Library.gui_utils import LogBase, logsetup
from mtkclient.Library.Connection.usblib import UsbClass
from mtkclient.Library.Connection.seriallib import SerialClass


class Port(metaclass=LogBase):
    class DeviceClass:
        vid = 0
        pid = 0

        def __init__(self, vid, pid):
            self.vid = vid
            self.pid = pid

    def __init__(self, mtk, portconfig, serialportname: str = None, loglevel=logging.INFO):
        self.__logger, self.info, self.debug, self.warning, self.error = logsetup(self, self.__logger,
                                                                                  loglevel, mtk.config.gui)
        self.config = mtk.config
        self.mtk = mtk
        self.serialportname = None
        if serialportname is not None and serialportname != "":
            self.cdc = SerialClass(portconfig=portconfig, loglevel=loglevel, devclass=10)
            self.cdc.setportname(serialportname)
        else:
            self.cdc = UsbClass(portconfig=portconfig, loglevel=loglevel, devclass=10)
        self.usbread = self.cdc.usbread
        self.usbwrite = self.cdc.usbwrite
        self.close = self.cdc.close
        self.rdword = self.cdc.rdword
        self.rword = self.cdc.rword
        self.rbyte = self.cdc.rbyte
        self.detectusbdevices = self.cdc.detectdevices
        self.usbreadwrite = self.cdc.usbreadwrite

        if loglevel == logging.DEBUG:
            logfilename = os.path.join("logs", "log.txt")
            fh = logging.FileHandler(logfilename, encoding='utf-8')
            self.__logger.addHandler(fh)
            self.__logger.setLevel(logging.DEBUG)
        else:
            self.__logger.setLevel(logging.INFO)

    def wait_for_device(self, max_attempts=300, interval=2, wait=True):
        # Retry loop - wait for the device to be plugged in (BROM) instead of failing immediately
        for attempt in range(max_attempts):
            try:
                self.cdc.connected = self.cdc.connect()
            except Exception as err:
                self.warning(f"USB enumeration error: {str(err)} - retrying...")
                self.cdc.connected = False
            if self.cdc.connected:
                return True
            if not wait:
                return False
            if attempt == 0:
                self.info("Waiting for device... plug the powered-off phone with USB cable (BROM mode)")
            elif attempt % 15 == 0:
                self.info(f"Still waiting for device... ({attempt * interval}s elapsed)")
            time.sleep(interval)
        return False

    def _drain_input(self, max_ms=120, timeout=15):
        drained = b""
        dev = getattr(self.cdc, "device", None)
        if dev is not None and hasattr(dev, "in_waiting"):
            try:
                pending = dev.in_waiting
                if pending:
                    drained = bytes(dev.read(pending))
            except Exception as err:
                self.debug(str(err))
            return drained
        ep = getattr(self.cdc, "EP_IN", None)
        if ep is None:
            return drained
        start = time.time()
        drain_sz = getattr(ep, "wMaxPacketSize", 512) or 512
        while (time.time() - start) * 1000 < max_ms:
            try:
                chunk = ep.read(drain_sz, timeout=timeout)
                if not chunk:
                    break
                drained += bytes(chunk)
            except Exception:
                break
        if drained:
            self.debug(f"Drained {len(drained)} bytes: {drained[:32]!r}")
        return drained

    def run_serial_handshake(self):
        try:  # Support for serial port where ep_out is unknown
            if hasattr(self.cdc, 'ep_out'):
                ep_out = self.cdc.EP_OUT.write
                # maxinsize = self.cdc.ep_in.wMaxPacketSize
            else:
                ep_out = self.cdc.write
        except Exception:
            ep_out = self.cdc.write
        try:
            if hasattr(self.cdc, 'ep_in'):
                ep_in = self.cdc.EP_IN.read
            else:
                ep_in = self.cdc.read
        except Exception:
            ep_in = self.cdc.read

        i = 0
        startcmd = b"\xa0\x0a\x50\x05"  # 5F F5 AF FA
        length = len(startcmd)
        try:
            # Preloader actively sends READY right after opening; discard it first.
            self._drain_input()
            while i < length:
                if ep_out(int.to_bytes(startcmd[i], 1, 'little')):
                    v = ep_in(1, timeout=20)  # Do not wait 1 sec, bootloader is only active for 0.3 sec.
                    if len(v) == 1 and v[0] == ~(startcmd[i]) & 0xFF:
                        i += 1
                    elif len(v) == 1 and v[0] == startcmd[i]:
                        # Device echoes raw bytes: it is already past handshake in command mode.
                        self.info("Preloader already in command mode, skipping START handshake")
                        return True
                    else:
                        i = 0
                        time.sleep(0.02)
                        self._drain_input()
            self.info("Device detected :)")
            return True
        except Exception as serr:
            self.debug(str(serr))
            time.sleep(0.005)
        return False

    def serial_handshake(self, maxtries=None, loop=0):
        counter = 0
        if not self.cdc.connected:
            self.wait_for_device(max_attempts=1, wait=False)
        while 1:  # Workaround for serial port
            try:
                if not self.cdc.connected:
                    self.wait_for_device(max_attempts=1, wait=False)
                if maxtries is not None and counter == maxtries:
                    break
                counter += 1
                # self.cdc.connected = self.cdc.connect()
                if self.cdc.connected and self.run_serial_handshake():
                    self.info("Handshake successful.")
                    return True
                else:
                    if loop == 5:
                        sys.stdout.write('\n')
                        self.info("Hint:\n\nPower off the phone before connecting.\n" +
                                  "For brom mode, press and hold vol up, vol dwn, or all hw buttons and " +
                                  "connect usb.\n" +
                                  "For preloader mode, don't press any hw button and connect usb.\n"
                                  "If it is already connected and on, hold power for 10 seconds to reset.\n")
                        sys.stdout.write('\n')
                    if loop >= 10:
                        sys.stdout.write('.')
                    if loop >= 20:
                        sys.stdout.write('\n')
                        loop = 0
                    loop += 1
                    time.sleep(0.1)
                    sys.stdout.flush()

            except Exception as serr:
                print(f"Handshake: {str(serr)}")
                if "access denied" in str(serr):
                    self.warning(str(serr))
                self.debug(str(serr))
                pass
        return False

    def run_handshake(self, retries=5):
        ep_out = self.cdc.EP_OUT.write
        ep_in = self.cdc.EP_IN.read
        maxinsize = self.cdc.EP_IN.wMaxPacketSize

        self.cdc.set_line_coding(921600, 0, 8, 1)
        self.cdc.setcontrollinestate(rts=True)

        startcmd = b"\xa0\x0a\x50\x05"
        expected_echo = bytes(~b & 0xFF for b in startcmd)  # Precompute: b'\x5f\xf5\xaf\xfa'

        # Preloader spams ASCII "READY" on bulk-IN after enumeration.
        # Drain it before sending the sync sequence and skip stray bytes while
        # waiting for each inverted echo.
        self._drain_input(max_ms=150)

        for attempt in range(retries):
            received = b""
            try:
                for byte in startcmd:
                    self._drain_input(max_ms=15)
                    written = ep_out(bytes([byte]), timeout=500)  # Explicit timeout
                    if written != 1:
                        raise ValueError("Write failed")

                    expected = (~byte) & 0xFF
                    echo = b""
                    deadline = time.time() + 0.6
                    while time.time() < deadline:
                        try:
                            chunk = ep_in(maxinsize, timeout=100)
                        except Exception:
                            chunk = b""
                        if chunk:
                            found = False
                            for bval in chunk:
                                if bval == expected:
                                    echo = bytes([bval])
                                    found = True
                                    break
                                self.debug(f"Skipping stray handshake byte: {bval:02x}")
                            if found:
                                break
                    if len(echo) != 1:
                        raise ValueError(f"Echo mismatch: expected {expected:02x}")

                    received += echo

                if received == expected_echo:
                    self._drain_input(max_ms=30)
                    self.info("Device detected :)")
                    return True

            except Exception as e:  # Includes USBError, timeout, pipe error
                self.debug(f"Handshake attempt {attempt + 1} failed: {e}")
                time.sleep(0.01)  # Short backoff

            self._drain_input(max_ms=60)

        self.info("Handshake failed after retries")
        return False

    def handshake(self, maxtries=None, loop=0):
        counter = 0

        while not self.cdc.connected:
            try:
                if maxtries is not None and counter == maxtries:
                    break
                counter += 1
                if self.wait_for_device(max_attempts=1, wait=False) and self.run_handshake():
                    return True
                else:
                    if loop == 5:
                        sys.stdout.write('\n')
                        self.info("Hint:\n\nPower off the phone before connecting.\n" +
                                  "For brom mode, press and hold vol up, vol dwn, or all hw buttons and " +
                                  "connect usb.\n" +
                                  "For preloader mode, don't press any hw button and connect usb.\n"
                                  "If it is already connected and on, hold power for 10 seconds to reset.\n")
                        sys.stdout.write('\n')
                    if loop >= 10:
                        sys.stdout.write('.')
                    if loop >= 20:
                        sys.stdout.write('\n')
                        loop = 0
                    loop += 1
                    time.sleep(0.3)
                    sys.stdout.flush()

            except Exception as serr:
                if "access denied" in str(serr):
                    self.warning(str(serr))
                self.debug(str(serr))
                pass
        return False

    def mtk_cmd(self, value, bytestoread=0, nocmd=False):
        resp = b""
        dlen = len(value)
        wr = self.usbwrite(value)
        time.sleep(0.05)
        if wr:
            if nocmd:
                cmdrsp = self.usbread(bytestoread)
                return cmdrsp
            else:
                cmdrsp = self.usbread(dlen)
                if cmdrsp[0] is not value[0]:
                    self.error(f"Cmd error :{hexlify(cmdrsp).decode('utf-8')}")
                    return -1
                if bytestoread > 0:
                    resp = self.usbread(bytestoread)
                return resp
        else:
            self.warning(f"Couldn't send :{hexlify(value).decode('utf-8')}")
            return resp

    def echo(self, data):
        if isinstance(data, int):
            data = pack(">I", data)
        if isinstance(data, bytes):
            data = [data]
        for val in data:
            self.usbwrite(val)
            tmp = self.usbread(len(val), maxtimeout=0)
            # print(hexlify(tmp))
            if val != tmp:
                return False
        return True
