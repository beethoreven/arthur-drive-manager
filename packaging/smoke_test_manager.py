"""打包好的阿舍雲管理的冒煙測試：build_installer.bat 在 Inno Setup 之前呼叫。

    python packaging\\smoke_test_manager.py packaging\\staging\\app\\ArthurDriveManager.exe

建置成功不代表程式起得來（例如自帶的 .NET 執行環境少了檔案、找不到 host\\ 裡的服務）。
這裡實際啟動一次：用 --background 啟動、等它把服務帶起來（出現 runtime.json），再用 --exit 請它收尾結束。

用一個暫存的 LOCALAPPDATA，設定資料夾就是暫存資料夾裡的 ArthurDrive：不會碰到這台電腦上真的設定，
也不會跟正在執行的阿舍雲管理或服務衝突（同一個設定資料夾才算同一個）。全新的設定資料夾還沒選雲端資料夾，
服務只開管理入口，不占用私人入口與公開入口的埠號。執行中右下角會短暫出現阿舍雲的圖示。
只用標準函式庫；成功時結束代碼 0。
"""

from __future__ import annotations

import json
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

STARTUP_TIMEOUT = 180.0
"""剛打包好的程式第一次啟動時，防毒軟體可能會先掃過自帶的 .NET 與服務，給寬一點。"""
EXIT_TIMEOUT = 120.0
"""--exit 自己最多等 90 秒（服務收尾最多約 45 秒）。"""
LOG_TAIL = 40


class SmokeFailure(Exception):
    pass


def clean_env(local_appdata: Path) -> dict[str, str]:
    env = {name: value for name, value in os.environ.items() if not name.upper().startswith("ARTHUR_DRIVE")}
    env["LOCALAPPDATA"] = str(local_appdata)
    return env


def read_state(runtime: Path) -> str | None:
    with open(runtime, encoding="utf-8") as handle:
        return json.load(handle).get("state")


def run(exe: Path, local_appdata: Path) -> None:
    home = local_appdata / "ArthurDrive"
    runtime = home / "runtime.json"
    env = clean_env(local_appdata)
    quiet = {"stdin": subprocess.DEVNULL, "stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL, "env": env}
    manager = subprocess.Popen([str(exe), "--background"], **quiet)
    try:
        deadline = time.monotonic() + STARTUP_TIMEOUT
        while not runtime.exists():
            if manager.poll() is not None:
                raise SmokeFailure(f"阿舍雲管理一啟動就結束了（結束代碼 {manager.returncode}）")
            if time.monotonic() > deadline:
                raise SmokeFailure(f"{STARTUP_TIMEOUT:.0f} 秒內沒有把服務帶起來（設定資料夾裡沒有出現 runtime.json）")
            time.sleep(0.3)
        state = read_state(runtime)
        if state != "setup_required":
            raise SmokeFailure(f"服務的狀態是 {state!r}；全新的設定資料夾應該是 'setup_required'")
        print("啟動：阿舍雲管理把服務帶起來了")

        exit_code = subprocess.run([str(exe), "--exit"], timeout=EXIT_TIMEOUT, check=False, **quiet).returncode
        if exit_code != 0:
            raise SmokeFailure(f"--exit 的結束代碼是 {exit_code}（等太久阿舍雲管理還沒結束）")
        try:
            manager.wait(timeout=15)
        except subprocess.TimeoutExpired:
            raise SmokeFailure("--exit 說已經結束了，阿舍雲管理卻還在執行") from None
        if runtime.exists():
            raise SmokeFailure("阿舍雲管理結束了，服務卻沒有收尾（runtime.json 還在）")
        print("結束：--exit 停掉了服務，阿舍雲管理也結束了")
    except BaseException:
        for log in (home / "logs" / "manager.log", home / "logs" / "host.log"):
            if log.exists():
                print(f"--- {log.name} 最後 {LOG_TAIL} 行 ---", file=sys.stderr)
                with open(log, encoding="utf-8", errors="replace") as handle:
                    for line in handle.readlines()[-LOG_TAIL:]:
                        print(line.rstrip(), file=sys.stderr)
        raise
    finally:
        if manager.poll() is None:
            manager.kill()  # 服務在阿舍雲管理的 Job Object 裡，會跟著結束
            manager.wait()


def main(argv: list[str]) -> int:
    # 輸出可能被導到檔案（例如把整個建置過程存成紀錄）：這時用的是主控台的字碼頁，印不出的字換掉，不要讓測試因此當掉。
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(errors="replace")
        sys.stderr.reconfigure(errors="replace")
    if len(argv) != 1:
        print("用法：python packaging\\smoke_test_manager.py packaging\\staging\\app\\ArthurDriveManager.exe", file=sys.stderr)
        return 2
    exe = Path(argv[0]).resolve()
    if not exe.is_file():
        print(f"找不到 {exe}", file=sys.stderr)
        return 2
    started = time.monotonic()
    with tempfile.TemporaryDirectory(prefix="arthur-drive-manager-smoke-", ignore_cleanup_errors=True) as temp:
        try:
            run(exe, Path(temp))
        except (SmokeFailure, OSError, subprocess.SubprocessError, ValueError) as exc:
            print(f"阿舍雲管理的冒煙測試失敗：{exc}", file=sys.stderr)
            return 1
    print(f"阿舍雲管理的冒煙測試通過（{time.monotonic() - started:.1f} 秒）")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
