import os
import zipfile
import hashlib
import subprocess

BIN_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mid_uart_dock")
OUT_ZIP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "XDF-N2-Accessories-Fix-v1.3.zip")
ADB = r"C:\Program Files (x86)\platform-tools\adb.exe"

MODULE_PROP = """id=xdf_n2_pogo_keyboard
name=XDF-N2 5-Pin Keyboard & Magnetic Pen Fix
version=v1.3
versionCode=4
author=XDF-N2 GSI Fix
description=Restores stock mid_uart_dock (5-pin pogo keyboard & touchpad) plus working UID-2000 notifications/heads-up popups for keyboard connect/disconnect and magnetic pen charging & battery level.
"""

CUSTOMIZE_SH = """#!/system/bin/sh
ui_print "*************************************************"
ui_print "  XDF-N2 Keyboard & Magnetic Pen Fix v1.3"
ui_print "*************************************************"
ui_print "- Installing stock /system/bin/mid_uart_dock"
set_perm "$MODPATH/system/bin/mid_uart_dock" 0 0 0755 u:object_r:mid_uart_dock_exec:s0
set_perm "$MODPATH/bin/mid_uart_dock" 0 0 0755
set_perm "$MODPATH/service.sh" 0 0 0755
ui_print "- Fixed: run cmd notification as UID 2000 (shell)"
ui_print "- Polish: single crisp popup with pen battery %"
ui_print "- Done! Reboot to activate."
"""

SERVICE_SH = r"""#!/system/bin/sh
export PATH="/data/adb/ksu/bin:/system/bin:/system/xbin:/vendor/bin:$PATH"

MODDIR=${0%/*}
BIN="$MODDIR/bin/mid_uart_dock"
BB="/data/adb/ksu/bin/busybox"
[ -x "$BB" ] || BB="busybox"

LOG="/data/local/tmp/xdf_accessories.log"
STATE_DIR="/dev/.xdf_accessories"
DOCK_FLAG="$STATE_DIR/docked"
KEEPER_PID="$STATE_DIR/keeper.pid"
BIN_PID="$STATE_DIR/bin.pid"
PEN_FLAG="$STATE_DIR/pen_charging"
PEN_POLL_PID="$STATE_DIR/pen_poll.pid"
PEN_LAST_LVL="$STATE_DIR/pen_last_lvl"

PEN_DISABLE_NODE="/sys/class/power_supply/battery/mt5805_wireless_disable"
PEN_SOC_NODE="/sys/class/power_supply/battery/wireless_uisoc"
PEN_EXIST_NODE="/sys/class/power_supply/battery/wireless_exit"

mkdir -p "$STATE_DIR"
: > "$LOG"
chmod 0644 "$LOG" 2>/dev/null
log() {
    echo "$(date '+%H:%M:%S') $*" >> "$LOG"
}

# Android 14 NotificationShellCmd requires UID 2000 (com.android.shell); UID 0 throws NameNotFoundException: root
post_notice() {
    tag="$1"
    title="$2"
    body="$3"
    err=""
    if "$BB" --list 2>/dev/null | grep -qx "setuidgid"; then
        err=$("$BB" setuidgid 2000 /system/bin/cmd notification post -t "$title" "$tag" "$body" 2>&1)
        rc=$?
    elif "$BB" --list 2>/dev/null | grep -qx "chpst"; then
        err=$("$BB" chpst -u 2000:2000 /system/bin/cmd notification post -t "$title" "$tag" "$body" 2>&1)
        rc=$?
    else
        err=$(su 2000 -c "/system/bin/cmd notification post -t \"$title\" \"$tag\" \"$body\"" 2>&1)
        rc=$?
    fi
    if [ "$rc" -ne 0 ]; then
        log "notice($tag) failed rc=$rc err=$err"
    else
        log "notice($tag): $title | $body"
    fi
}

# 1. Wait for boot_completed
i=0
while [ "$(getprop sys.boot_completed)" != "1" ] && [ "$i" -lt 90 ]; do
    sleep 1
    i=$((i + 1))
done
sleep 1

# Ensure vendor init does not run a conflicting duplicate copy
setprop persist.sys.uart.dock 0 2>/dev/null

# Ensure kernel dock detection is enabled (kernel queues dock_check_work +5s)
if [ -e /dev/mid_uart ]; then
    echo 1 > /dev/mid_uart 2>/dev/null
    log "dock: wrote 1 to /dev/mid_uart"
fi

# Only re-enable MT5805 wireless pen TX if explicitly disabled ("1")
if [ -e "$PEN_DISABLE_NODE" ]; then
    cur_dis=$(cat "$PEN_DISABLE_NODE" 2>/dev/null | tr -d ' \r\n')
    log "pen: mt5805_wireless_disable=$cur_dis"
    if [ "$cur_dis" = "1" ]; then
        echo 0 > "$PEN_DISABLE_NODE" 2>/dev/null
        log "pen: reset mt5805_wireless_disable to 0"
    fi
fi

# ==============================================================================
# PART A: 5-Pin Pogo Keyboard & Touchpad (mid_uart_dock + SW_MID_UART_DOCK 0x0a)
# ==============================================================================
is_docked_sys() {
    sw_hex=$(dumpsys input 2>/dev/null | awk '/Device [0-9]+: mid_input/{f=1} f && /SwitchValues:/{print $2; exit}')
    [ -z "$sw_hex" ] && return 1
    sw=$(( 0x$sw_hex & 1024 ))
    [ "$sw" -ne 0 ]
}

start_dock() {
    if [ -f "$DOCK_FLAG" ] && [ -f "$KEEPER_PID" ]; then
        kpid=$(cat "$KEEPER_PID" 2>/dev/null)
        if [ -n "$kpid" ] && kill -0 "$kpid" 2>/dev/null; then
            return 0
        fi
    fi
    : > "$DOCK_FLAG"
    log "dock: attached -> starting mid_uart_dock keeper ($BIN)"
    (
        first_run=1
        while [ -f "$DOCK_FLAG" ]; do
            "$BIN" >> "$LOG" 2>&1 &
            pid=$!
            echo "$pid" > "$BIN_PID"
            log "dock: mid_uart_dock started (pid=$pid)"
            if [ "$first_run" -eq 1 ]; then
                first_run=0
                (
                    sleep 1
                    if [ -f "$DOCK_FLAG" ]; then
                        if kill -0 "$pid" 2>/dev/null; then
                            if dumpsys input 2>/dev/null | grep -q "uart_dock"; then
                                log "dock: verified uart_dock input device registered"
                                post_notice xdf_dock_status "磁吸键盘已连接" "5 触点键盘与触控板已就绪"
                            else
                                log "dock: mid_uart_dock running (pid=$pid) without uart_dock yet"
                                post_notice xdf_dock_status "磁吸键盘已连接" "串口桥接已启动"
                            fi
                        else
                            log "dock: WARNING mid_uart_dock exited within 1s"
                            post_notice xdf_dock_status "磁吸键盘连接异常" "串口程序意外退出，请检查日志"
                        fi
                    fi
                ) &
            fi
            wait "$pid"
            rc=$?
            log "dock: mid_uart_dock exited (rc=$rc)"
            [ -f "$DOCK_FLAG" ] && sleep 1
        done
    ) &
    echo $! > "$KEEPER_PID"
}

stop_dock() {
    if [ ! -f "$DOCK_FLAG" ] && [ ! -f "$KEEPER_PID" ] && [ ! -f "$BIN_PID" ]; then
        return 0
    fi
    log "dock: detached -> stopping mid_uart_dock"
    rm -f "$DOCK_FLAG"
    if [ -f "$BIN_PID" ]; then
        bpid=$(cat "$BIN_PID" 2>/dev/null)
        [ -n "$bpid" ] && kill "$bpid" 2>/dev/null
        rm -f "$BIN_PID"
    fi
    if [ -f "$KEEPER_PID" ]; then
        kpid=$(cat "$KEEPER_PID" 2>/dev/null)
        [ -n "$kpid" ] && kill "$kpid" 2>/dev/null
        rm -f "$KEEPER_PID"
    fi
    post_notice xdf_dock_status "磁吸键盘已断开" "已恢复屏幕虚拟键盘"
}

run_dock_watcher() {
    EVDEV=""
    i=0
    while [ -z "$EVDEV" ] && [ "$i" -lt 30 ]; do
        EVDEV=$(getevent -p 2>/dev/null | awk '/add device/{dev=$4} /name:.*"mid_input"/{print dev; exit}')
        [ -z "$EVDEV" ] && sleep 1
        i=$((i + 1))
    done

    if [ -z "$EVDEV" ]; then
        log "dock: ERROR mid_input not found"
        return 1
    fi
    log "dock: watching mid_input at $EVDEV"

    if is_docked_sys; then
        log "dock: initial SwitchValues shows docked"
        start_dock
    fi
    (
        sleep 6
        if is_docked_sys; then
            log "dock: +6s check shows docked"
            start_dock
        fi
    ) &

    while true; do
        evline=$(getevent -q -c 1 "$EVDEV" 2>/dev/null)
        case "$evline" in
            *"0005 000a 00000001"*)
                log "dock: EV_SW 0x0a -> 1"
                start_dock
                ;;
            *"0005 000a 00000000"*)
                log "dock: EV_SW 0x0a -> 0"
                stop_dock
                ;;
        esac
    done
}

# ==============================================================================
# PART B: Magnetic Stylus Wireless Charging Watcher (wireless_pen + MT5805)
# ==============================================================================
read_pen_soc() {
    raw=$(cat "$PEN_SOC_NODE" 2>/dev/null | tr -d ' \r\n')
    case "$raw" in
        ""|*[!0-9a-fA-FxX-]*)
            echo "-1"
            return
            ;;
        0x*|0X*)
            echo $(( raw ))
            return
            ;;
        *)
            case "$raw" in
                *[a-fA-F]*) echo $(( 0x$raw )) ;;
                -*) echo "-1" ;;
                *)
                    raw=$(echo "$raw" | sed 's/^0*//')
                    [ -z "$raw" ] && raw=0
                    echo $(( raw ))
                    ;;
            esac
            ;;
    esac
}

start_pen_monitor() {
    if [ -f "$PEN_FLAG" ] && [ -f "$PEN_POLL_PID" ]; then
        ppid=$(cat "$PEN_POLL_PID" 2>/dev/null)
        if [ -n "$ppid" ] && kill -0 "$ppid" 2>/dev/null; then
            return 0
        fi
    fi
    : > "$PEN_FLAG"
    log "pen: charging started -> starting battery monitor"
    (
        # Wait 1.8s so MT5805 finishes handshake and reads real battery % (single crisp popup!)
        sleep 1.8
        prev=""
        while [ -f "$PEN_FLAG" ]; do
            lvl=$(read_pen_soc)
            if [ "$lvl" -ge 0 ] && [ "$lvl" -le 100 ]; then
                echo "$lvl" > "$PEN_LAST_LVL"
                if [ "$lvl" != "$prev" ]; then
                    prev="$lvl"
                    log "pen: battery level=${lvl}%"
                    if [ "$lvl" -ge 100 ]; then
                        post_notice xdf_pen_charge "磁吸笔已充满" "当前电量: 100%"
                    else
                        post_notice xdf_pen_charge "磁吸笔无线充电中" "当前电量: ${lvl}%"
                    fi
                    am broadcast -a android.intent.action.PEN_START_CHARGE --ei level "$lvl" >/dev/null 2>&1
                fi
            elif [ -z "$prev" ]; then
                prev="init"
                post_notice xdf_pen_charge "磁吸笔已吸附" "正在无线充电..."
            fi
            sleep 15
        done
    ) &
    echo $! > "$PEN_POLL_PID"
}

stop_pen_monitor() {
    if [ ! -f "$PEN_FLAG" ] && [ ! -f "$PEN_POLL_PID" ]; then
        return 0
    fi
    log "pen: charging stopped"
    rm -f "$PEN_FLAG"
    if [ -f "$PEN_POLL_PID" ]; then
        ppid=$(cat "$PEN_POLL_PID" 2>/dev/null)
        [ -n "$ppid" ] && kill "$ppid" 2>/dev/null
        rm -f "$PEN_POLL_PID"
    fi
    last=$(cat "$PEN_LAST_LVL" 2>/dev/null)
    if [ -n "$last" ]; then
        post_notice xdf_pen_charge "磁吸笔已取下" "上次电量: ${last}%"
    else
        post_notice xdf_pen_charge "磁吸笔已取下" "无线充电已停止"
    fi
    am broadcast -a android.intent.action.PEN_STOP_CHARGE >/dev/null 2>&1
}

run_pen_watcher() {
    PEN_EVDEV=""
    i=0
    while [ -z "$PEN_EVDEV" ] && [ "$i" -lt 30 ]; do
        PEN_EVDEV=$(getevent -p 2>/dev/null | awk '/add device/{dev=$4} /name:.*"wireless_pen"/{print dev; exit}')
        [ -z "$PEN_EVDEV" ] && sleep 1
        i=$((i + 1))
    done

    if [ -z "$PEN_EVDEV" ]; then
        log "pen: wireless_pen input device not found; skipping pen watcher"
        return 1
    fi
    log "pen: watching wireless_pen at $PEN_EVDEV"

    ex=$(cat "$PEN_EXIST_NODE" 2>/dev/null | tr -d ' \r\n')
    init_lvl=$(read_pen_soc)
    if [ "$ex" = "1" ] || [ "$init_lvl" -gt 0 ]; then
        start_pen_monitor
    fi

    while true; do
        evline=$(getevent -q -c 1 "$PEN_EVDEV" 2>/dev/null)
        case "$evline" in
            *"0001 00f9 00000001"*)
                log "pen: KEY 0x00f9 -> start charge"
                start_pen_monitor
                ;;
            *"0001 00fa 00000001"*)
                log "pen: KEY 0x00fa -> stop charge"
                stop_pen_monitor
                ;;
        esac
    done
}

run_dock_watcher &
run_pen_watcher &
wait
"""


def main():
    with open(BIN_PATH, "rb") as f:
        bin_data = f.read()
    assert len(bin_data) == 11056 and bin_data[:4] == b"\x7fELF", "Invalid mid_uart_dock ELF"
    bin_sha = hashlib.sha256(bin_data).hexdigest()

    os.makedirs(os.path.dirname(OUT_ZIP), exist_ok=True)
    with zipfile.ZipFile(OUT_ZIP, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        def add_entry(arcname, data, mode=0o644):
            zi = zipfile.ZipInfo(arcname)
            zi.compress_type = zipfile.ZIP_DEFLATED
            zi.external_attr = (0o100000 | mode) << 16
            zf.writestr(zi, data)

        add_entry("module.prop", MODULE_PROP.replace("\r\n", "\n").encode("utf-8"), 0o644)
        add_entry("customize.sh", CUSTOMIZE_SH.replace("\r\n", "\n").encode("utf-8"), 0o755)
        add_entry("service.sh", SERVICE_SH.replace("\r\n", "\n").encode("utf-8"), 0o755)
        add_entry("bin/mid_uart_dock", bin_data, 0o755)
        add_entry("system/bin/mid_uart_dock", bin_data, 0o755)

    print(f"Built {OUT_ZIP} ({os.path.getsize(OUT_ZIP)} bytes)")
    print(f"mid_uart_dock SHA-256: {bin_sha}")
    with zipfile.ZipFile(OUT_ZIP, "r") as zf:
        for info in zf.infolist():
            print(f"  {info.filename:32s} {info.file_size:6d} B  mode={oct((info.external_attr >> 16) & 0o777)}")

    devs = subprocess.run([ADB, "devices"], capture_output=True, text=True).stdout
    online = any("\tdevice" in ln for ln in devs.splitlines())
    if online:
        chk = subprocess.run(
            [ADB, "shell", "sh", "-n"],
            input=SERVICE_SH.replace("\r\n", "\n").encode("utf-8"),
            capture_output=True,
        )
        print("Android sh -n check rc:", chk.returncode, chk.stderr.decode("utf-8", "ignore").strip())
        assert chk.returncode == 0, "service.sh syntax check failed!"
        push = subprocess.run(
            [ADB, "push", OUT_ZIP, "/sdcard/Download/XDF-N2-Accessories-Fix-v1.3.zip"],
            capture_output=True,
            text=True,
        )
        print("ADB push rc:", push.returncode, push.stdout.strip(), push.stderr.strip())
    else:
        print("ADB: tablet not currently plugged in (skipped live push).")


if __name__ == "__main__":
    main()
