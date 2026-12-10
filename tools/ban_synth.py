"""밴 화면 읽기의 합성 시험.
전곡의 재킷을 실제 밴 화면의 다섯 자리에 넣고 제품의 판독기(dotnet\\BanCheck 가 app\\BanReader.cs 를 그대로 쓴다)로 읽는다.
받아 둔 재킷(data\\v130\\jackets, tools\\ban_jackets.py fetch)을 읽으므로 -I 로 돌린다.

    .venv\\Scripts\\python.exe -I -X utf8 tools\\ban_synth.py templates   개발용 화면에서 바탕 화면, 띠, X 표시를 떼어 본으로 둔다(떼어 둔 화면은 읽지 않는다)
    .venv\\Scripts\\python.exe -I -X utf8 tools\\ban_synth.py run         합성한 장을 읽고 센다
    .venv\\Scripts\\python.exe -I -X utf8 tools\\ban_synth.py score       이미 읽은 결과를 다시 센다

고르는 것: --name synth(결과 이름) --quality 30(거친 합성의 JPEG 품질) --show 30(목록을 몇 줄까지 보이는가)
--via 1600x900(run·score 만. 합성한 장을 그 크기로 줄였다가 앱처럼 1920×1080 으로 키워 읽는다. 이름을 주지 않으면 synth-via1600x900)
합성하는 것: 곡마다 다섯 자리에 한 번씩(847곡 × 5자리), 상태 둘(또렷 / 밴: 개발용 화면에서 잰 대로 절반으로 어둡게 하고 X 를 덮는다),
모양 둘(깨끗 / 거침: 재킷의 밝기를 조금 바꾸고 JPEG 로 뭉갠다. 띠는 그대로 둔다).
띠는 그 곡에 있는 버튼·패턴을 돌아가며 붙인다. 자료에 있는 일곱 조합(4B 의 넷, 5B·6B·8B 의 SC)은 실제 화면에서 뗀 띠를 쓰고,
없는 아홉 조합(5B·6B·8B 의 NORMAL·HARD·MAXIMUM)은 그 버튼의 SC 띠에 4B 의 그 패턴 상자를 옮겨 붙인다.
띠의 본은 판독기가 제자리에서 제 값으로 읽은 것만 쓴다(커서에 가린 띠를 본으로 쓰지 않으려는 것. templates 가 걸러 낸 것을 적는다).
결과는 data\\v130\\ban-test\\ 에 쓴다(git 밖). 이 숫자는 모두 합성이다.
통과는 '곡을 틀리게 낸 칸'이 0 일 때다. run·score 는 그 수를 찍기만 하고 정상 종료하므로 통과인지는 출력에서 본다."""
import argparse
import collections
import io
import json
import os
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
import ban_test as bt  # noqa: E402

JACKETS = ROOT / "data" / "v130" / "jackets"
CATALOG = ROOT / "app" / "runtime" / "data" / "catalog.json"
OUT = bt.OUT
TEMPLATES = OUT / "synth-templates.npz"
W, H = 1920, 1080
LEFT = [230, 550, 870, 1190, 1510]          # 제품의 BanScreen.Left
TOP, SIZE = 410, 180                        # 재킷
STRIP0, STRIP1 = 590, 622                   # 띠의 행
BOX0, BOX1 = 89, 171                        # 띠에서 패턴 상자가 차지하는 열(재킷의 왼쪽 끝에서)
BAND = (slice(596, 617), 44, 87)            # 띠의 바탕(밝기를 잴 때)
BUTTONS, PATTERNS = [4, 5, 6, 8], ["NORMAL", "HARD", "MAXIMUM", "SC"]
STATES, SHAPES = ["또렷", "밴"], ["깨끗", "거침"]
TAB = "\t"


def catalog():
    data = json.loads(CATALOG.read_text(encoding="utf-8-sig"))
    return {s["SourceId"]: (s["Name"], [(c["Button"], c["Pattern"]) for c in s["Charts"]]) for s in data["Songs"]}


def grab(video, t):
    """영상의 한 장(BGRA)"""
    out = subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-ss", f"{t:.3f}", "-i", bt.VID[video], "-an", "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "bgra", "-"],
                         capture_output=True, check=True).stdout
    assert len(out) == W * H * 4, (video, t, len(out))
    return np.frombuffer(out, np.uint8).reshape(H, W, 4)


def band(frame, x):
    rows, a, b = BAND
    return float(frame[rows, x + a:x + b, :3].max(axis=2).mean())


def jacket(number):
    """재킷을 화면의 크기(180×180)로. RGB"""
    return np.asarray(Image.open(JACKETS / f"{number}.jpg").convert("RGB").resize((SIZE, SIZE), Image.BICUBIC), dtype=np.uint8)


# ── 본 ──
def templates(args):
    OUT.mkdir(parents=True, exist_ok=True)
    chosen = [s for s in bt.screens() if not s.held and s.pre0 is not None]
    bases, found, seen_video = [], [], set()
    obs, ref = [], []
    for k, s in enumerate(chosen):
        clear = grab(s.video, (s.pre0 + s.pre1) / 2)
        if s.video not in seen_video:                               # 영상마다 바탕 화면 하나
            seen_video.add(s.video)
            bases.append(clear.copy())
        for slot, card in enumerate(s.cards):
            found.append((f"{card.button}|{card.pattern}", f"{s.id} 칸 {slot + 1}", clear[STRIP0:STRIP1, LEFT[slot]:LEFT[slot] + SIZE].copy()))
        # 밴한 카드: 밴한 뒤의 장에서 띠가 또렷할 때의 0.42~0.60배인 칸
        if s.full1 - s.pre1 > 2.5:
            later = grab(s.video, (s.pre1 + s.full1) / 2)
            for slot, card in enumerate(s.cards):
                x = LEFT[slot]
                r = band(later, x) / max(band(clear, x), 1.0)
                if 0.42 <= r <= 0.60:
                    obs.append(later[TOP:TOP + SIZE, x:x + SIZE, 2::-1].astype(np.float32))    # RGB
                    ref.append(jacket(card.song).astype(np.float32))
        print(f"{k + 1}/{len(chosen)} {s.id} 밴한 카드 {len(obs)}", flush=True)
    # 띠의 본은 판독기가 제자리에서 제 값으로 읽은 것만 쓴다(그 장에서 커서나 방송 장식에 가린 띠는 다른 띠와 합쳐도 읽히지 않는다). 조합마다 여섯 개까지
    bt.build()
    check = OUT / "synth-templates.check.tsv"
    proc = subprocess.Popen([str(bt.EXE), "frames", str(check), "strips"], stdin=subprocess.PIPE)
    for a in range(0, len(found), 5):
        frame = bases[0].copy()
        for slot, (_, _, strip) in enumerate(found[a:a + 5]):
            frame[STRIP0:STRIP1, LEFT[slot]:LEFT[slot] + SIZE] = strip
        proc.stdin.write(frame.tobytes())
    proc.stdin.close()
    if proc.wait():
        raise SystemExit("BanCheck 가 실패했다")
    good = {}
    for l in open(check, encoding="utf-8"):
        if not l.startswith("#"):
            p = l.split(TAB)
            good[int(p[0]) * 5 + int(p[1]) - 1] = f"{p[2]}|{p[3]}"
    strips = collections.defaultdict(list)
    for i, (key, source, strip) in enumerate(found):
        if good[i] != key:
            print(f"  본으로 쓰지 않는 띠: {source} ({key} 인데 {good[i]} 로 읽힘)")
        elif len(strips[key]) < 6:
            strips[key].append(strip)
    obs, ref = np.stack(obs), np.stack(ref)
    # 밴한 재킷 = 원래 재킷 × gain + offset 위에 X 를 덮은 것. gain·offset 은 가운데를 뺀 자리에서 카드마다 재고 가운데 값을 쓴다
    c = (np.arange(SIZE) + 0.5) / SIZE
    inside = (c > 0.2) & (c < 0.8)
    rim = ~(inside[:, None] & inside[None, :])
    fits = np.array([np.polyfit(r[rim].ravel(), o[rim].ravel(), 1) for o, r in zip(obs, ref)])
    gain, offset = float(np.median(fits[:, 0])), float(np.median(fits[:, 1]))
    dark = ref * fits[:, 0, None, None, None] + fits[:, 1, None, None, None]
    xcolor = np.median(obs[:, 86:94, 86:94].reshape(-1, 3), axis=0)
    num = ((obs - dark) * (xcolor - dark)).sum(axis=(0, 3))
    den = ((xcolor - dark) ** 2).sum(axis=(0, 3))
    alpha = np.clip(num / np.maximum(den, 1e-6), 0, 1).astype(np.float32)
    alpha[alpha < 0.08] = 0
    alpha[rim & (alpha < 0.5)] = 0
    ys, xs = np.where(alpha > 0.5)
    print(f"밴한 카드 {len(obs)}장: 밝기 ×{gain:.3f} +{offset:.1f} (카드마다 ×{fits[:, 0].min():.3f}~{fits[:, 0].max():.3f}) | X 의 색(R,G,B) {[int(v) for v in xcolor]}"
          f" | X 가 덮는 화소 {int((alpha > 0.5).sum())}, 행 {ys.min()}~{ys.max()} 열 {xs.min()}~{xs.max()} (재킷 180 눈금)")
    for key in sorted(strips):
        print(f"  띠 {key}: {len(strips[key])}개")
    np.savez_compressed(TEMPLATES, bases=np.stack(bases), alpha=alpha, xcolor=xcolor.astype(np.float32), gain=gain, offset=offset,
                        strip_keys=np.array([k for k in sorted(strips) for _ in strips[k]]), strips=np.stack([v for k in sorted(strips) for v in strips[k]]))
    print("본:", TEMPLATES)


def load_templates():
    t = np.load(TEMPLATES)
    strips = collections.defaultdict(list)
    for key, strip in zip(t["strip_keys"], t["strips"]):
        strips[str(key)].append(strip[:, :, :3])                    # BGR
    return t["bases"], strips, t["alpha"], t["xcolor"], float(t["gain"]), float(t["offset"])


def strip_for(strips, button, pattern, pick):
    """그 버튼·패턴의 띠(BGR)와, 실제 화면에서 뗀 것인지"""
    key = f"{button}|{pattern}"
    if key in strips:
        return strips[key][pick % len(strips[key])], True
    base = strips[f"{button}|SC"]
    box = strips[f"4|{pattern}"]
    out = base[pick % len(base)].copy()
    out[:, BOX0:BOX1] = box[pick % len(box)][:, BOX0:BOX1]
    return out, False


# ── 합성해서 읽기 ──
def run(args):
    songs = catalog()
    order = sorted(songs)
    bases, strips, alpha, xcolor, gain, offset = load_templates()
    pictures = {n: jacket(n) for n in order}
    rng = np.random.default_rng(20261208)
    bt.build()
    out = OUT / f"{args.name}.frames.tsv"
    proc = subprocess.Popen([str(bt.EXE), "frames", str(out)], stdin=subprocess.PIPE)
    truth, frames = [], 0
    for state in STATES:
        for shape in SHAPES:
            for f in range(len(order)):
                frame = bases[f % len(bases)].copy()
                for slot in range(5):
                    n = order[(f + 169 * slot) % len(order)]
                    charts = songs[n][1]
                    button, pattern = charts[(f + slot) % len(charts)]
                    strip, real = strip_for(strips, button, pattern, f + slot)
                    picture = pictures[n][:, :, ::-1].astype(np.float32)                           # BGR
                    strip = strip.astype(np.float32)
                    if state == "밴":
                        picture = picture * gain + offset
                        picture = picture * (1 - alpha[..., None]) + xcolor[::-1] * alpha[..., None]
                        strip = strip * 0.5
                    if shape == "거침":                                                             # 재킷만 뭉갠다: 띠는 실제 화면에서 뗀 것이라 이미 영상의 압축을 거쳤다
                        picture = picture * (1 + rng.uniform(-.08, .08)) + rng.uniform(-6, 6)
                        buf = io.BytesIO()
                        Image.fromarray(np.clip(np.rint(picture), 0, 255).astype(np.uint8)[:, :, ::-1]).save(buf, "JPEG", quality=args.quality, subsampling=2)
                        picture = np.asarray(Image.open(io.BytesIO(buf.getvalue())).convert("RGB"), dtype=np.float32)[:, :, ::-1]
                    x = LEFT[slot]
                    frame[TOP:STRIP1, x:x + SIZE, :3] = np.clip(np.rint(np.concatenate([picture, strip])), 0, 255).astype(np.uint8)
                    truth.append((frames, slot + 1, state, shape, n, button, pattern, int(real)))
                proc.stdin.write(frame.tobytes())
                frames += 1
            print(f"{state} / {shape}: {frames}장", flush=True)
    proc.stdin.close()
    if proc.wait():
        raise SystemExit("BanCheck 가 실패했다")
    with open(OUT / f"{args.name}.truth.tsv", "w", encoding="utf-8", newline="\n") as f:
        f.write(TAB.join(["#frame", "slot", "state", "shape", "song", "button", "pattern", "real_strip"]) + "\n")
        for row in truth:
            f.write(TAB.join(str(v) for v in row) + "\n")
    score(args)


def score(args):
    songs = catalog()
    read = {}
    for l in open(OUT / f"{args.name}.frames.tsv", encoding="utf-8"):
        if not l.startswith("#"):
            p = l.rstrip("\n").split(TAB)
            read[(int(p[0]), int(p[1]))] = p[2:]
    count = collections.defaultdict(collections.Counter)
    combos = collections.defaultdict(collections.Counter)
    lists = collections.defaultdict(list)
    own, gaps = collections.defaultdict(list), collections.defaultdict(list)
    missed = collections.defaultdict(lambda: collections.defaultdict(list))
    for l in open(OUT / f"{args.name}.truth.tsv", encoding="utf-8"):
        if l.startswith("#"):
            continue
        frame, slot, state, shape, song, button, pattern, real = l.rstrip("\n").split(TAB)
        b, p, s, note, dim, best, distance, gap = read[(int(frame), int(slot))]
        key = (state, shape)
        c = count[key]
        c["칸"] += 1
        combo = combos[(button, pattern, real)]
        combo["칸"] += 1
        strip_ok = b == button and p == pattern
        strip_wrong = (b != "-" and b != button) or (p != "-" and p != pattern)
        combo["맞게"] += strip_ok
        combo["틀리게"] += strip_wrong
        combo["비움"] += not strip_ok and not strip_wrong
        where = f"{state}/{shape} 장 {frame} 칸 {slot}: {songs[int(song)][0]} ({button}B {pattern})"
        if strip_wrong:
            c["틀리게"] += 1
            lists["버튼·패턴을 틀리게 읽은 칸"].append(f"{where} → {b}|{p}")
        elif s != "-" and s != song:
            c["틀리게"] += 1
            lists["곡을 틀리게 낸 칸"].append(f"{where} → {songs[int(s)][0]} (거리 {distance}, 틈 {gap})")
        elif s == song and strip_ok:
            c["맞게"] += 1
        else:
            c["비움"] += 1
            c["비움: " + ("띠" if not strip_ok else "재킷" if note == "jacket" else note)] += 1
            if strip_ok:
                missed[key][int(song)].append((int(best), float(distance), float(gap), int(dim)))
            else:
                lists["띠를 읽지 못한 칸"].append(f"{where} → {b}|{p} ({note})")
        if strip_ok and int(best) == int(song):
            own[key].append(float(distance))
            gaps[key].append(float(gap))
        c["밴한 카드로 봄"] += dim == "1"
    print(f"[{args.name}] 합성. 칸마다 곡·버튼·패턴을 모두 맞게 냄 / 비움 / 틀리게 냄")
    for state in STATES:
        for shape in SHAPES:
            c = count[(state, shape)]
            if not c["칸"]:
                continue
            o, g = sorted(own[(state, shape)]), sorted(gaps[(state, shape)])
            extra = ", ".join(f"{k} {v}" for k, v in sorted(c.items()) if k.startswith("비움: "))
            print(f"  {state} / {shape}: 칸 {c['칸']}, 맞게 {c['맞게']}, 비움 {c['비움']}{' (' + extra + ')' if extra else ''}, 틀리게 {c['틀리게']} | 밴한 카드로 본 칸 {c['밴한 카드로 봄']}"
                  + (f" | 맞는 곡이 1등인 칸의 거리 가운데 {o[len(o) // 2]:.4f}, 99% {o[len(o) * 99 // 100]:.4f}, 최대 {o[-1]:.4f} / 둘째와의 틈 최소 {g[0]:.4f}, 1% {g[len(g) // 100]:.4f}" if o else ""))
    print("  띠 조합마다(버튼·패턴 읽기만): 실제 화면에서 뗀 띠 / 합쳐 만든 띠")
    for button in BUTTONS:
        for pattern in PATTERNS:
            for real in ("1", "0"):
                c = combos[(str(button), pattern, real)]
                if c["칸"]:
                    print(f"    {button}B {pattern:8s} {'뗀 띠' if real == '1' else '만든 띠'}: 칸 {c['칸']}, 맞게 {c['맞게']}, 비움 {c['비움']}, 틀리게 {c['틀리게']}")
    for key, items in lists.items():
        print(f"  {key}: {len(items)}")
        for item in items[:args.show]:
            print("    " + item)
    for state in STATES:
        for shape in SHAPES:
            m = missed[(state, shape)]
            if not m:
                continue
            print(f"  [{state} / {shape}] 띠는 읽혔는데 곡을 내지 못한 곡 {len(m)} (다섯 자리 가운데 못 낸 수, 가장 닮은 곡, 거리, 둘째와의 틈)")
            for song, rows in sorted(m.items(), key=lambda kv: (-len(kv[1]), kv[0]))[:args.show]:
                best, distance, gap, dim = rows[0]
                print(f"    {songs[song][0]} ({song}): {len(rows)}/5 | 가장 닮은 곡 {songs[best][0]}{'' if best != song else '(제 곡)'}, 거리 {distance:.3f}, 틈 {gap:.3f}")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("command", choices=["templates", "run", "score"])
    p.add_argument("--name", default="synth")
    p.add_argument("--quality", type=int, default=30)
    p.add_argument("--show", type=int, default=30)
    p.add_argument("--via", default="")
    args = p.parse_args()
    if args.via:
        if args.command not in ("run", "score"):
            raise SystemExit("--via 는 run·score 에만 쓴다")
        w, h = (int(v) for v in args.via.lower().split("x"))
        args.via = f"{w}x{h}"
        os.environ["BAN_VIA"] = args.via                  # BanCheck 가 읽는다
        if args.name == "synth":
            args.name = f"synth-via{args.via}"
    {"templates": templates, "run": run, "score": score}[args.command](args)


if __name__ == "__main__":
    try:
        main()
    except FileNotFoundError as e:  # 녹화·정답표·앞서 읽은 결과는 git 밖이라 공개 사본에는 없다
        raise SystemExit(f"필요한 파일이 없다: {e.filename}") from None
