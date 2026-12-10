"""밴 점수표(v1.3.0)의 재킷 자료를 다룬다: 내려받기, 전곡 서로 견주기.

쓰는 법 (프로젝트 폴더에서. 받은 그림은 남이 만든 파일이므로 -I 로 돌린다):
    .venv\\Scripts\\python.exe -I tools\\ban_jackets.py fetch            곡 목록의 곡 번호마다 재킷 한 장을 받는다(이미 받은 것은 건너뛴다)
    .venv\\Scripts\\python.exe -I tools\\ban_jackets.py check            받은 그림의 수, 크기, 깨진 것
    .venv\\Scripts\\python.exe -I tools\\ban_jackets.py pairs [--shapes 20:0:color,20:0.5:channel] [--show 12]
                                                                        전곡을 서로 견줘 가장 닮은 쌍을 적는다(특징값의 모양별로)
    .venv\\Scripts\\python.exe -I tools\\ban_jackets.py features         제품이 읽는 재킷 본 app\\runtime\\data\\ban-jackets.bin 을 만든다
곡 목록(catalog.json)을 바꾸면 fetch → check → features 를 다시 돌린다(새 곡의 재킷이 본에 없으면 그 곡은 밴 화면에서 읽히지 않는다).

자리
  곡 목록   app\\runtime\\data\\catalog.json (V-ARCHIVE 의 곡 번호 SourceId)
  재킷      data\\v130\\jackets\\<곡 번호>.jpg (git 밖. 배포본에는 넣지 않는다: 특징값과 출처만 싣는다)
  출처      https://v-archive.net/s3/images/jackets/<곡 번호>.jpg

특징값(제품의 app\\BanReader.cs 와 같은 셈)
  재킷을 grid×grid 칸으로 나눠 칸마다 평균색을 낸다(화면에서는 180×180 을 그대로 나눈다).
  밴한 카드의 X 가 덮는 가운데 칸은 뺀다. 남은 값에서 평균을 빼고 길이를 1 로 맞춘 뒤 내적으로 견준다
  (밝기가 고르게 낮아져도 값이 같다: 밴해서 흐려진 카드).
"""
import argparse
import concurrent.futures
import json
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CATALOG = ROOT / "app" / "runtime" / "data" / "catalog.json"
JACKETS = ROOT / "data" / "v130" / "jackets"
URL = "https://v-archive.net/s3/images/jackets/{}.jpg"
AGENT = "Mozilla/5.0"
LIMIT = 4 * 1024 * 1024
TAB = "\t"


def songs():
    return json.loads(CATALOG.read_text(encoding="utf-8"))["Songs"]


def is_jpeg(data: bytes) -> bool:
    return len(data) > 200 and data[:2] == b"\xff\xd8" and data.rstrip(b"\x00")[-2:] == b"\xff\xd9"


def fetch_one(number: int):
    path = JACKETS / f"{number}.jpg"
    if path.exists() and is_jpeg(path.read_bytes()):
        return number, "있음", path.stat().st_size
    last = ""
    for attempt in range(3):
        try:
            request = urllib.request.Request(URL.format(number), headers={"User-Agent": AGENT, "Accept": "image/jpeg,image/*"})
            with urllib.request.urlopen(request, timeout=30) as response:
                kind = response.headers.get("Content-Type", "")
                data = response.read(LIMIT + 1)
            if len(data) > LIMIT:
                return number, "너무 큼", len(data)
            if not is_jpeg(data):
                return number, f"JPEG 아님({kind})", len(data)
            path.write_bytes(data)
            return number, "받음", len(data)
        except urllib.error.HTTPError as e:
            last = f"HTTP {e.code}"
            if e.code in (403, 404):
                break
        except (urllib.error.URLError, TimeoutError, OSError) as e:
            last = type(e).__name__
        time.sleep(1.5 * (attempt + 1))
    return number, "실패 " + last, 0


def fetch(args):
    JACKETS.mkdir(parents=True, exist_ok=True)
    numbers = sorted(s["SourceId"] for s in songs())
    if args.only:
        numbers = [int(n) for n in args.only.split(",")]
    count, total, bad = {}, 0, []
    with concurrent.futures.ThreadPoolExecutor(args.workers) as pool:
        for i, (number, state, size) in enumerate(pool.map(fetch_one, numbers), 1):
            key = state.split(" ")[0].split("(")[0]
            count[key] = count.get(key, 0) + 1
            total += size
            if key not in ("받음", "있음"):
                bad.append((number, state))
            if i % 100 == 0 or i == len(numbers):
                print(f"{i}/{len(numbers)} {count} {total / 1e6:.1f}MB", flush=True)
    for number, state in bad[:40]:
        print(f"  {number}: {state}")
    return 1 if bad else 0


def check(args):
    from PIL import Image
    numbers = sorted(s["SourceId"] for s in songs())
    sizes, missing, broken, total = {}, [], [], 0
    for n in numbers:
        path = JACKETS / f"{n}.jpg"
        if not path.exists():
            missing.append(n)
            continue
        total += path.stat().st_size
        try:
            with Image.open(path) as im:
                im.load()
                sizes[(im.size, im.mode)] = sizes.get((im.size, im.mode), 0) + 1
        except Exception as e:  # 깨진 그림은 어떤 오류든 적고 넘어간다
            broken.append((n, type(e).__name__))
    print(f"곡 {len(numbers)}, 받은 것 {len(numbers) - len(missing)}, {total / 1e6:.1f}MB")
    print("크기와 색:", sorted(sizes.items(), key=lambda kv: -kv[1]))
    print("없는 것:", missing[:40], "깨진 것:", broken[:40])
    return 1 if missing or broken else 0


# ── 특징값 ──
def cells(rgb, grid):
    """그림(높이×너비×3)을 grid×grid 칸으로 나눈 칸마다의 평균색. 칸의 경계는 정수로 반올림한다(제품과 같다)."""
    import numpy as np
    h, w = rgb.shape[:2]
    ys = [round(i * h / grid) for i in range(grid + 1)]
    xs = [round(i * w / grid) for i in range(grid + 1)]
    out = np.empty((grid, grid, 3), dtype=np.float64)
    for i in range(grid):
        for j in range(grid):
            out[i, j] = rgb[ys[i]:ys[i + 1], xs[j]:xs[j + 1]].reshape(-1, 3).mean(axis=0)
    return out


def used(grid, hole):
    """쓰는 칸(참). 칸의 가운데가 그림 가운데의 hole 비율 안에 들면 뺀다(밴한 카드의 X 자리)."""
    import numpy as np
    c = (np.arange(grid) + 0.5) / grid
    inside = (c > 0.5 - hole / 2) & (c < 0.5 + hole / 2)
    return ~(inside[:, None] & inside[None, :])


def vector(cell, mask, how):
    """칸의 평균색에서 견줄 벡터를 만든다: 쓰는 칸만, 평균을 빼고 길이 1. how 는 color(색, 전체 평균을 뺀다: 제품이 또렷한 카드에 쓰는 것),
    channel(색, R·G·B 마다 평균을 뺀다: 제품이 밴한 카드에 쓰는 것), gray(밝기만)."""
    import numpy as np
    v = cell[mask]
    if how == "gray":
        v = v @ np.array([0.299, 0.587, 0.114])
    elif how == "channel":
        v = v - v.mean(axis=0)
    v = v.reshape(-1).astype(np.float64)
    v = v - v.mean()
    n = np.linalg.norm(v)
    return v / n if n > 1e-6 else v


def references(grid, hole, how):
    """곡 번호 차례의 (번호 목록, 벡터 행렬, 평탄한 그림의 번호)"""
    import numpy as np
    from PIL import Image
    numbers = sorted(s["SourceId"] for s in songs())
    mask, rows_, flat = used(grid, hole), [], []
    for n in numbers:
        with Image.open(JACKETS / f"{n}.jpg") as im:
            rgb = np.asarray(im.convert("RGB"))
        v = vector(cells(rgb, grid), mask, how)
        if not v.any():
            flat.append(n)
        rows_.append(v)
    return numbers, np.vstack(rows_), flat


def pairs(args):
    """전곡을 서로 견준다. 특징값의 모양(칸 수, 가운데를 빼는가, 색을 쓰는가)마다 가장 닮은 쌍과 곡마다 가장 닮은 다른 곡의 값."""
    import hashlib
    import numpy as np
    from PIL import Image
    name = {s["SourceId"]: s["Name"] for s in songs()}
    pack = {s["SourceId"]: s["Pack"] for s in songs()}
    numbers = sorted(name)
    # 파일이 똑같은 것, 그림 전체(120×120)로 견줘 사실상 같은 것
    digest = {}
    for n in numbers:
        digest.setdefault(hashlib.sha1((JACKETS / f"{n}.jpg").read_bytes()).hexdigest(), []).append(n)
    same = [g for g in digest.values() if len(g) > 1]
    print(f"곡 {len(numbers)}. 파일이 똑같은 묶음 {len(same)}: {[[(n, name[n]) for n in g] for g in same][:20]}")
    full = []
    for n in numbers:
        with Image.open(JACKETS / f"{n}.jpg") as im:
            g = np.asarray(im.convert("RGB").resize((60, 60), Image.BOX), dtype=np.float64).reshape(-1)
        g -= g.mean()
        full.append(g / max(np.linalg.norm(g), 1e-9))
    full = np.vstack(full)
    sim = full @ full.T
    np.fill_diagonal(sim, -1)
    top = np.argwhere(np.triu(sim, 1) >= args.near)
    print(f"\n그림 전체(60×60 색)로 견줘 {args.near} 이상인 쌍 {len(top)}")
    for i, j in sorted(top, key=lambda ij: -sim[ij[0], ij[1]])[:args.show]:
        print(f"  {sim[i, j]:.4f}  {numbers[i]} [{pack[numbers[i]]}] {name[numbers[i]]}  ↔  {numbers[j]} [{pack[numbers[j]]}] {name[numbers[j]]}")
    shapes = [(int(g), float(h), c) for g, h, c in (x.split(":") for x in args.shapes.split(","))]
    label = {"color": "색(전체 평균을 뺌)", "channel": "색(R·G·B 마다 평균을 뺌)", "gray": "회색"}
    print("\n특징값의 모양마다(칸 수 : 가운데 뺀 비율 : 색). 값은 서로 다른 두 곡의 닮음(1 이면 같다)")
    for grid, hole, how in shapes:
        _, m, flat = references(grid, hole, how)
        s = m @ m.T
        np.fill_diagonal(s, -1)
        nearest = s.max(axis=1)
        order = np.argsort(-nearest)
        dims = m.shape[1]
        print(f"\n[{grid}×{grid}, 가운데 {hole:.2f} 뺌, {label[how]}: 값 {dims}개]"
              f" 가장 닮은 다른 곡과의 값: 최대 {nearest.max():.4f}, 99% {np.quantile(nearest, .99):.4f}, 95% {np.quantile(nearest, .95):.4f}, 가운데 {np.median(nearest):.4f}"
              f" | 0.95 이상 {int((nearest >= .95).sum())}곡, 0.90 이상 {int((nearest >= .90).sum())}곡, 0.85 이상 {int((nearest >= .85).sum())}곡, 0.80 이상 {int((nearest >= .80).sum())}곡, 0.70 이상 {int((nearest >= .70).sum())}곡"
              + (f" | 평탄해서 벡터가 0 인 곡 {flat}" if flat else ""))
        shown = set()
        for i in order:
            j = int(s[i].argmax())
            key = (min(i, j), max(i, j))
            if key in shown:
                continue
            shown.add(key)
            if len(shown) > args.show:
                break
            print(f"  {s[i, j]:.4f}  {numbers[i]} [{pack[numbers[i]]}] {name[numbers[i]]}  ↔  {numbers[j]} [{pack[numbers[j]]}] {name[numbers[j]]}")
    return 0


GRID = 20          # 제품의 BanJackets.Grid 와 같아야 한다
MAGIC = b"BANJ"
FEATURES = ROOT / "app" / "runtime" / "data" / "ban-jackets.bin"


def features(args):
    """제품이 읽는 재킷 본(app\\runtime\\data\\ban-jackets.bin)을 만든다.
    곡마다 20×20 칸의 평균색에서 평균을 빼고 길이를 1 로 맞춘 값 1200개를 -127~127 로 줄여 싣는다(그림은 싣지 않는다).
    꼴: 'BANJ', int32 판 1, int32 칸 수, int32 곡 수, 곡마다 int32 곡 번호 + int8 × 칸²×3 (작은 끝)."""
    import struct
    import numpy as np
    from PIL import Image
    numbers = sorted(s["SourceId"] for s in songs())
    out = bytearray(MAGIC + struct.pack("<iii", 1, GRID, len(numbers)))
    mask = used(GRID, 0)
    for n in numbers:
        with Image.open(JACKETS / f"{n}.jpg") as im:
            rgb = np.asarray(im.convert("RGB"))
        if rgb.shape[:2] != (120, 120):
            raise SystemExit(f"{n}: 크기가 120×120 이 아니다 {rgb.shape}")
        v = vector(cells(rgb, GRID), mask, "color")
        if not v.any():
            raise SystemExit(f"{n}: 평탄한 그림이라 값이 없다")
        q = np.clip(np.rint(v / np.abs(v).max() * 127), -127, 127).astype(np.int8)
        out += struct.pack("<i", n) + q.tobytes()
    path = Path(args.out) if args.out else FEATURES
    path.write_bytes(bytes(out))
    print(f"{path}: 곡 {len(numbers)}, {len(out)}바이트")
    return 0


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("command", choices=["fetch", "check", "pairs", "features"])
    p.add_argument("--out", default="", help="features: 제품의 자료 파일 대신 다른 곳에 적는다")
    p.add_argument("--workers", type=int, default=3)
    p.add_argument("--only", default="")
    p.add_argument("--shapes", default="20:0:color,20:0.5:channel,20:0.5:color,20:0.5:gray,12:0:color,12:0.5:channel",
                   help="칸 수:가운데 뺀 비율:color|channel|gray 를 쉼표로. 앞의 둘이 제품이 쓰는 모양(또렷한 카드, 밴한 카드)")
    p.add_argument("--near", type=float, default=0.98)
    p.add_argument("--show", type=int, default=12)
    args = p.parse_args()
    return {"fetch": fetch, "check": check, "pairs": pairs, "features": features}[args.command](args)


if __name__ == "__main__":
    sys.exit(main())
