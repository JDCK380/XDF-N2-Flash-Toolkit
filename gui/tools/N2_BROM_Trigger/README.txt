N2 / G128N 独立 BROM 触发器（Preloader 0E8D:2000 -> BROM 0E8D:0003）
=====================================================================

目录内容：
  N2_brom_trigger.py   单文件触发器（已内置 pl.bin，只用 pyserial）
  run_trigger_brom.cmd 双击/命令行启动包装（自动找 D:\XDF-N2\.venv）
  README.txt           本说明

为什么直接运行 `python mtk.py printgpt` 抓不到设备：
  mtk.py 只会在已经存在的 MediaTek 端口（BROM 0003 或 Preloader 2000）上连接。
  正常开机的设备是 MTP 0E8D:2008；关机插线后的 Preloader 0E8D:2000 只停留约 2.7 秒，
  而且会持续吐出 ASCII READY，必须先清理 READY、做 a0 0a 50 05 握手，再发 SEND_DA
  (pl.bin, 0x40200000, 18008 字节) 让 Preloader 复位，约 1.1 秒后才出现 BROM 0003。
  mtk.py 自己不会替你做这组 Preloader SEND_DA 触发；它等待不到 PreLoader VCOM 时就只输出
  `Waiting for PreLoader VCOM`，这就是 gpt.txt 里看到的结果。

  之前 N2_Panel 能做到，是因为它先在 Preloader 上启动 mtkclient，检测到端口从 2000 切成
  0003 后杀掉旧进程、再用 BROM 端口重跑；本脚本则直接把 2000 -> 0003 这一步单独完成，
  并且不打开 BROM 串口，把它留给你手动运行 mtk.py。

重要：脚本停在的是 BROM（0E8D:0003），不是 DA。
  DA 是 mtk.py 连上 BROM 之后上传到设备 RAM 里跑的；mtk.py 进程在运行时 DA 才在。
  所以正确顺序是：先运行本脚本 -> 看到 BROM_READY COMx -> 不要拔线 -> 手动运行 mtk.py。

一、使用步骤
------------
1. 关闭 N2_Panel、mtkclient、任何串口工具，避免抢占 COM 口。
2. 设备关机并拔掉 USB 线（如果没电/无法确认，长按电源 10 秒再拔线）。
3. 先运行触发器（在 cmd 里运行，或者双击 run_trigger_brom.cmd）：

   cd /d D:\XDF-N2\brom_kit\export\N2_BROM_Trigger
   run_trigger_brom.cmd

   或者直接：
   D:\XDF-N2\.venv\Scripts\python.exe N2_brom_trigger.py

   它会显示 waiting for fresh 0e8d:2000 preloader port ...
4. 现在把设备（保持关机、不要按音量键）插到 USB。
   脚本会完成握手、发送 SEND_DA；约 1 秒后设备枚举为 0E8D:0003。
   成功后最后一行类似：
     BROM_READY COM6 ...
     SUCCESS: BROM ready on COM6. Keep USB connected; now run: python mtk.py printgpt --serialport=COM6
5. 不要拔线/不要断电，另开一个 cmd 运行 mtkclient：

   cd /d D:\XDF-N2\mtkclient
   D:\XDF-N2\.venv\Scripts\python.exe mtk.py printgpt --serialport=COM6

   （COM 号按脚本打印的为准；如果自动检测也能用，但显式 --serialport 最稳。）
   mtk.py 会自己上传 DA 并继续执行 printgpt；这就是“截停到 DA”实际发生的时刻。

二、如果已经处于 BROM：
------------------------
脚本启动时如果发现 0E8D:0003 已存在，会打印 BROM already present 并直接退出，
不会打开串口，也不会破坏现有 BROM 会话；这时直接跑 mtk.py 即可。

三、如果显示 existing 0e8d:2000 present：
-----------------------------------------
说明旧 Preloader 端口还在（可能设备已经插着或处于 Preloader 窗口）。
脚本会等它消失（最多 120 秒），期间请拔线/关机，然后再插一次；
或者先拔线关机、确认没有 2000 端口后再重跑脚本，然后插线。

四、常见失败
------------
- 先运行了 mtk.py，之后再插线：Preloader 窗口可能被 mtk.py 占用或错过；务必先启动触发器。
- 其他串口工具/N2_Panel 正在占用 COM 口：关掉后重试。
- 不是关机状态下插线：设备会进 Android（MTP）或充电模式，不会出现 2000。
- 缺 pyserial：在使用的 Python 里执行 `python -m pip install pyserial`。
  本目录的 run_trigger_brom.cmd 会优先使用 D:\XDF-N2\.venv\Scripts\python.exe。
- 触发脚本只负责 Preloader -> BROM；后续 mtk.py 报 DA/XML 错误时属于 mtkclient 与 DA 的交互问题，
  不是触发器没有把设备送到 BROM。

五、自检/验证
-------------
  D:\XDF-N2\.venv\Scripts\python.exe N2_brom_trigger.py --check
应输出：
  pyserial 3.5 | embedded pl.bin 18008 bytes | sha256 330de824646e1f49c4784e2f515fcbb1e47132ea7ecc8ceb034c6c4f42e665ed

内嵌 payload 来自 D:\XDF-N2\mtkclient\mtkclient\payloads\pl.bin。
本触发器等价于原来的 brom_kit\scripts\trigger_brom.py，但把 payload 嵌入脚本，
不再依赖目录相对路径；手柄步骤与原来相同。
