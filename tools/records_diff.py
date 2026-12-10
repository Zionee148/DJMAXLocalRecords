"""기록 파일(records.json, 형식 2) 둘을 견줘 바뀐 판을 곡 목록의 팩 코드마다 센다.

쓰는 법 (프로젝트 폴더에서):
    .venv\\Scripts\\python.exe tools\\records_diff.py <앞 records.json> <뒤 records.json>
    옵션: --category "RESPECT V"   게임의 카테고리 이름. app\\CollectionPacks.cs 의 표에서 팩 코드를 읽어
                                   그 밖의 팩에서 바뀐 것이 0건인지 본다(아니면 끝 값 1)
          --packs RV,R             팩 코드를 직접 준다(--category 와 함께 쓰지 않는다)
          --profile 기본           이 프로필에서만 바뀌어야 한다(다른 프로필이 바뀌었으면 끝 값 1)
          --list 20                바뀐 줄을 이만큼까지 적는다(기본 0)
          --catalog <catalog.json> 기본은 app\\runtime\\data\\catalog.json

컬렉션 팩별 가져오기의 실제 게임 확인(고른 범위 밖의 기록 변경 0건)에 쓴다. 두 파일은 읽기만 한다.
판은 (키, 점수, 출처)로 견준다(Seq 는 보지 않는다). 키는 '곡|버튼|패턴|판정'이다.
"""
import argparse
import collections
import io
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def load(path):
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def category_packs(name):
    text = (ROOT / "app" / "CollectionPacks.cs").read_text(encoding="utf-8-sig")
    table = {m.group(1): re.findall(r'"([^"]+)"', m.group(2))
             for m in re.finditer(r'new\("([^"]+)",new\[\]\{([^}]*)\}\)', text)}
    if name not in table:
        sys.exit(f"카테고리 '{name}' 이 app\\CollectionPacks.cs 의 표에 없다. 있는 것: {', '.join(table)}")
    return table[name]


def plays(profile):
    """키 → 정렬한 (점수, 출처) 목록."""
    out = collections.defaultdict(list)
    for play in profile.get("Plays") or []:
        out[play["Key"]].append((play.get("Score"), play.get("Source")))
    return {key: sorted(v, key=lambda x: (str(x[0]), str(x[1]))) for key, v in out.items()}


def main():
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("before")
    ap.add_argument("after")
    ap.add_argument("--category")
    ap.add_argument("--packs")
    ap.add_argument("--profile")
    ap.add_argument("--list", type=int, default=0)
    ap.add_argument("--catalog", default=str(ROOT / "app" / "runtime" / "data" / "catalog.json"))
    a = ap.parse_args()
    if a.category and a.packs:
        sys.exit("--category 와 --packs 는 하나만 준다.")
    scope = category_packs(a.category) if a.category else a.packs.split(",") if a.packs else None

    songs = {s["Id"]: s for s in load(a.catalog)["Songs"]}
    before, after = load(a.before), load(a.after)
    if before.get("Format") != 2 or after.get("Format") != 2:
        sys.exit(f"형식 2 의 기록 파일만 견준다(앞 {before.get('Format')}, 뒤 {after.get('Format')}).")
    old = {p["Id"]: p for p in before["Profiles"]}
    new = {p["Id"]: p for p in after["Profiles"]}

    bad = 0
    if set(old) != set(new):
        print(f"프로필이 다르다: 사라진 것 {len(set(old) - set(new))}, 생긴 것 {len(set(new) - set(old))}")
        bad += 1
    if before.get("ActiveId") != after.get("ActiveId"):
        print("고른 프로필(ActiveId)이 바뀌었다(견주는 데는 쓰지 않는다).")

    for pid in old:
        if pid not in new:
            continue
        name = new[pid].get("Name")
        was, now = plays(old[pid]), plays(new[pid])
        kinds = collections.OrderedDict((k, collections.Counter()) for k in ("새 기록", "점수 바뀜", "지워짐"))
        lines = []
        for key in sorted(set(was) | set(now)):
            x, y = was.get(key), now.get(key)
            if x == y:
                continue
            song = songs.get(key.split("|")[0])
            pack = song["Pack"] if song else "?"
            kind = "새 기록" if x is None else "지워짐" if y is None else "점수 바뀜"
            kinds[kind][pack] += 1
            lines.append((pack, kind, key, song["Name"] if song else "?", x, y))
        recent_was, recent_now = old[pid].get("Recent") or {}, new[pid].get("Recent") or {}
        recent = collections.Counter()
        for key in set(recent_was) | set(recent_now):
            if recent_was.get(key) != recent_now.get(key):
                song = songs.get(key.split("|")[0])
                recent[song["Pack"] if song else "?"] += 1
        total = len(lines)
        print(f"[{name}] 판 {sum(map(len, was.values()))} → {sum(map(len, now.values()))}, 바뀐 키 {total}"
              f", 최근 표시가 바뀐 키 {sum(recent.values())}, 되돌리기 {len(old[pid].get('Undo') or [])} → {len(new[pid].get('Undo') or [])}")
        for kind, count in kinds.items():
            if count:
                print(f"  {kind} {sum(count.values())}: " + ", ".join(f"{p} {n}" for p, n in sorted(count.items())))
        if recent:
            print("  최근 표시: " + ", ".join(f"{p} {n}" for p, n in sorted(recent.items())))
        if a.profile and name != a.profile and (total or recent):
            print(f"  FAIL: '{a.profile}' 이 아닌 프로필이 바뀌었다.")
            bad += 1
        if scope is not None:
            outside = [l for l in lines if l[0] not in scope]
            outside_recent = sum(n for p, n in recent.items() if p not in scope)
            ok = not outside and not outside_recent
            print(f"  {'PASS' if ok else 'FAIL'}: 범위({', '.join(scope)}) 밖에서 바뀐 키 {len(outside)}, 최근 표시 {outside_recent}")
            if not ok:
                bad += 1
                for pack, kind, key, title, x, y in outside[:20]:
                    print(f"    {pack} {kind} {key} {title}: {x} → {y}")
        if a.list and lines:
            print(f"  바뀐 줄(처음 {min(a.list, total)}개):")
        for pack, kind, key, title, x, y in lines[:a.list]:
            print(f"    {pack} {kind} {key} {title}: {x} → {y}")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
