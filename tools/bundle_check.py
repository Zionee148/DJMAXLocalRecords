"""묶음정보.txt 의 파일 목록과 실제 묶음 폴더를 크기·SHA-256 으로 견준다(읽기만 한다).

쓰는 법 (프로젝트 폴더에서):
    .venv\\Scripts\\python.exe tools\\bundle_check.py 개인용
    .venv\\Scripts\\python.exe tools\\bundle_check.py 배포용
    .venv\\Scripts\\python.exe tools\\bundle_check.py <묶음정보.txt 의 경로>
종류를 주면 local-paths.json 의 bundle_out 아래 <종류>\\묶음정보.txt 와 그 옆의 DJMAXLocalRecords 를 본다.
목록에 없는 파일, 목록에 있지만 없는 파일, 크기나 해시가 다른 파일을 적고, 하나라도 있으면 종료 1.
"""
import hashlib
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ROW = re.compile(r"^([0-9a-f]{64})\s+([\d,]+)\s+(.+)$")


def info_path(arg: str) -> Path:
    if arg in ("개인용", "배포용"):
        out = json.loads((ROOT / "local-paths.json").read_text(encoding="utf-8"))["bundle_out"]
        return Path(out) / arg / "묶음정보.txt"
    return Path(arg)


def sha256(p: Path) -> str:
    h = hashlib.sha256()
    with p.open("rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    info = info_path(sys.argv[1])
    folder = info.parent / "DJMAXLocalRecords"
    lines = info.read_text(encoding="utf-8-sig").splitlines()
    head = {k: v for k, _, v in (l.partition(": ") for l in lines[:8]) if v}
    listed = {}
    for l in lines:
        m = ROW.match(l)
        if m:
            listed[m.group(3)] = (m.group(1), int(m.group(2).replace(",", "")))
    actual = {p.relative_to(folder).as_posix(): p for p in folder.rglob("*") if p.is_file()}
    extra = sorted(set(actual) - set(listed))
    missing = sorted(set(listed) - set(actual))
    differ = [k for k in sorted(set(listed) & set(actual))
              if actual[k].stat().st_size != listed[k][1] or sha256(actual[k]) != listed[k][0]]
    total = sum(size for _, size in listed.values())
    print(f"{info}")
    print(f"소스 커밋: {head.get('소스 커밋', '?')}, 커밋하지 않은 변경: {head.get('커밋하지 않은 변경', '?')}")
    print(f"목록 {len(listed)}개, 실제 {len(actual)}개, 합계 {total:,}바이트")
    print(f"목록에 없음 {len(extra)}, 없는 파일 {len(missing)}, 크기·해시 다름 {len(differ)}")
    for name, items in (("목록에 없음", extra), ("없는 파일", missing), ("다름", differ)):
        for k in items[:20]:
            print(f"  {name}: {k}")
    return 1 if extra or missing or differ else 0


if __name__ == "__main__":
    sys.exit(main())
