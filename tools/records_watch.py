"""기록 파일이 바뀔 때마다 그 내용을 다른 폴더에 시각을 붙여 떠 둔다(실제 게임 확인의 전후 견주기용).

쓰는 법 (프로젝트 폴더에서):
    .venv\\Scripts\\python.exe tools\\records_watch.py <records.json> <떠 둘 폴더> [--minutes 120]

 - 기록 파일은 읽기만 한다. 앱이 파일을 바꿔 넣는 것을 막지 않게 공유(읽기·쓰기·지우기)를 다 열고 읽는다.
 - 내용(sha256)이 달라졌을 때만 뜬다. 이름은 snap-<차례>-<시각 HHMMSS>.json, 한 줄씩 watch-log.txt 에 적는다.
 - 떠 둘 폴더에 stop 이라는 파일이 생기면 끝낸다. --minutes 가 지나도 끝낸다.
 - 뜬 것끼리는 tools\\records_diff.py 로 견준다.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import datetime
import hashlib
import json
import msvcrt
import os
import sys
import time
from pathlib import Path

_k = ctypes.WinDLL("kernel32", use_last_error=True)
_k.CreateFileW.restype = wt.HANDLE
_k.CreateFileW.argtypes = [wt.LPCWSTR, wt.DWORD, wt.DWORD, wt.LPVOID, wt.DWORD, wt.DWORD, wt.HANDLE]
_INVALID = ctypes.c_void_p(-1).value


def read_shared(path):
    """다른 프로그램의 쓰기·바꿔 넣기를 막지 않고 읽는다. 열지 못하면 None."""
    handle = _k.CreateFileW(str(path), 0x80000000, 7, None, 3, 0x80, None)   # GENERIC_READ, 공유 읽기|쓰기|지우기, OPEN_EXISTING
    if handle is None or handle == _INVALID:
        return None
    with os.fdopen(msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY), "rb") as f:
        return f.read()


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("records")
    ap.add_argument("out")
    ap.add_argument("--minutes", type=float, default=120)
    a = ap.parse_args()
    source, out = Path(a.records), Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    log = out / "watch-log.txt"

    def note(text):
        with open(log, "a", encoding="utf-8") as f:
            f.write(f"{datetime.datetime.now():%Y-%m-%d %H:%M:%S} {text}\n")

    seen, last, count, end = None, None, 0, time.time() + a.minutes * 60
    note(f"시작: {source}")
    while time.time() < end and not (out / "stop").exists():
        try:
            st = os.stat(source)
            mark = (st.st_mtime_ns, st.st_size)
        except OSError:
            mark = None
        if mark is not None and mark != seen:
            data = read_shared(source)
            ok = False
            if data:
                try:
                    json.loads(data.decode("utf-8-sig"))
                    ok = True
                except ValueError:
                    pass
            if ok:
                seen = mark
                digest = hashlib.sha256(data).hexdigest()
                if digest != last:
                    last = digest
                    name = f"snap-{count:02d}-{datetime.datetime.now():%H%M%S}.json"
                    (out / name).write_bytes(data)
                    note(f"{name} {len(data)}바이트 sha256 {digest[:16]}")
                    count += 1
        time.sleep(1)
    note("끝: " + ("stop 파일" if (out / "stop").exists() else "시간이 다 됨"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
