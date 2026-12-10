"""밴 화면 읽기(밴 점수표, v1.3.0)의 영상 시험.

    .venv\\Scripts\\python.exe tools\\ban_test.py probe              개발용 화면(차례 번호가 3의 배수가 아닌 것)의 띠와 재킷에서 잰 숫자를 그대로 적고 정답별로 모아 보인다(문턱을 정할 때)
    .venv\\Scripts\\python.exe tools\\ban_test.py run dev            개발용 화면을 돌려 센다
    .venv\\Scripts\\python.exe tools\\ban_test.py run held           떼어 둔 화면(3의 배수). 판독기 후보를 정한 뒤 한 번만 돌린다
    .venv\\Scripts\\python.exe tools\\ban_test.py score <이름>       이미 돌린 결과를 다시 센다
    .venv\\Scripts\\python.exe tools\\ban_test.py sweep              영상을 처음부터 끝까지 읽어(떼어 둔 화면의 구간만 뺀다) 밴 화면 밖에서 읽힌 것을 센다(--chunk 600 --only <영상 키>)
    .venv\\Scripts\\python.exe tools\\ban_test.py off                sweep 이 읽은 장에 누름을 흉내 낸다: 밴 화면 밖에서 눌렀을 때 점수표가 열리는가

고르는 것: --fps 10 --workers 4 --only <id 에 든 글자> --step 0.5(누름 간격) --phase 0(프레임을 푸는 시각을 이만큼 민다) --wait 2(누른 뒤 이 시간 안에 보인 값을 센다. 제품의 BanWatch.Wait 와 같게 둔다)
--lead 3(다섯이 다 뜨기 몇 초 전부터 누르는가) --tail 5(사라진 뒤 몇 초까지 읽는가) --strips(재킷 없이 버튼·패턴만 읽고 견준다) --show 20(목록을 몇 줄까지 보이는가)
--via 1600x900(run·probe·probe-report 만. 장을 그 크기로 줄였다가 앱처럼 1920×1080 으로 키워 읽는다: 다른 크기의 게임 화면 흉내. 결과 이름 끝에 -via1600x900 이 붙는다)
누름은 다섯이 다 뜨기 lead 초 전부터 사라지고 1.5초 뒤까지 step 간격이다. 칸마다 맞게 냄 / 비움 / 틀리게 냄으로 센다.
영상의 프레임은 dotnet\\BanCheck(제품의 app\\BanReader.cs 를 그대로 쓴다)가 읽는다. 여기서는 구간을 정하고 정답과 견준다.
떼어 둔 화면(3의 배수)은 판독기 후보를 정한 뒤 한 번만 돌린다: 그 전에는 어떤 명령도 그 구간을 읽지 않는다.
결과는 data\\v130\\ban-test\\ 에 쓴다(git 밖)."""
import argparse
import collections
import os
import statistics
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "truth" / "v130" / "tools"))


class _Videos:
    """시험 영상의 목록(truth\\v130\\tools\\videos.py)은 영상을 여는 명령에서만 불러온다.
    목록이 없어도 --help 와 이미 읽은 결과를 세는 명령은 돈다."""

    def __getitem__(self, key):
        try:
            from videos import VID as found
        except ModuleNotFoundError:
            raise SystemExit("시험 영상의 목록(truth\\v130\\tools\\videos.py)이 없다: 이 명령은 공개하지 않는 녹화로 돈다") from None
        return found[key]


VID = _Videos()

TRUTH = ROOT / "truth" / "v130"
OUT = ROOT / "data" / "v130" / "ban-test"
PROJECT = ROOT / "dotnet" / "BanCheck" / "BanCheck.csproj"
EXE = ROOT / "dotnet" / "BanCheck" / "bin" / "Release" / "net9.0-windows" / "BanCheck.exe"
TAB = "\t"


def rows(name):
    return [l.rstrip("\n").split(TAB) for l in open(TRUTH / name, encoding="utf-8") if l.strip() and not l.startswith("#")]


def held(number):
    """마지막 시험으로 떼어 둔 화면인가(영상별 차례가 3의 배수)"""
    return int(number) % 3 == 0


def via(args):
    """--via 를 준 결과의 이름 끝(다른 크기의 게임 화면 흉내. 주지 않으면 빈 글)"""
    return f"-via{args.via}" if args.via else ""


def build():
    subprocess.run(["dotnet", "build", str(PROJECT), "-c", "Release", "-v", "q", "--nologo"], check=True, stdout=subprocess.DEVNULL)


def tool(*args):
    build()
    return subprocess.run([str(EXE), *[str(a) for a in args]], check=False).returncode


# ── 화면 ──
Screen = collections.namedtuple("Screen", "id video n scan full0 full1 pre0 pre1 cards held note")
Card = collections.namedtuple("Card", "song button pattern title")


def screens():
    """bans.tsv 의 화면과 그 후보 다섯(ban-candidates.tsv)"""
    cards = collections.defaultdict(dict)
    for r in rows("ban-candidates.tsv"):
        cards[(r[0], r[1])][int(r[2])] = Card(song=int(r[7].split(":")[1]), button=int(r[5]), pattern=r[6], title=r[4])
    out = []
    for r in rows("bans.tsv"):
        five = cards[(r[0], r[2])]
        assert sorted(five) == [1, 2, 3, 4, 5], (r[0], r[2])
        out.append(Screen(id=f"{r[0]}:{r[1]}", video=r[0], n=int(r[1]), scan=r[2], full0=float(r[3]), full1=float(r[4]), pre0=float(r[6]) if r[6] else None, pre1=float(r[7]) if r[7] else None,
                          cards=[five[i] for i in range(1, 6)], held=held(r[1]), note=r[11] if len(r) > 11 else ""))
    return out


def pick(args, want_held):
    return [s for s in screens() if s.held == want_held and (not args.only or args.only in s.id)]


# ── 띠의 숫자 ──
PROBE = "id t slot button hue sat val flat text_hue text_sat text_val back first last count edge_hue edge_sat edge_val dim best distance gap".split()


def probe(args):
    OUT.mkdir(parents=True, exist_ok=True)
    chosen = pick(args, False)
    plan, out = OUT / f"probe-dev{via(args)}.plan.tsv", OUT / f"probe-dev{via(args)}.tsv"
    with open(plan, "w", encoding="utf-8", newline="\n") as f:
        for s in chosen:
            f.write(TAB.join([s.id, VID[s.video], f"{s.full0 - 2:.3f}", f"{s.full1 + 2:.3f}"]) + "\n")
    if tool("probe", plan, out, args.fps, args.workers):
        raise SystemExit("BanCheck 가 실패했다")
    probe_report(args)


def probe_report(args):
    by = {s.id: s for s in pick(args, False)}
    seen = collections.defaultdict(list)
    lines = []
    for l in open(OUT / f"probe-dev{via(args)}.tsv", encoding="utf-8"):
        if l.startswith("#"):
            continue
        v = dict(zip(PROBE, l.rstrip("\n").split(TAB)))
        s = by.get(v["id"])
        if s is None or s.pre0 is None:
            continue
        lines.append((s, float(v["t"]), int(v["slot"]), v))
    clear = collections.defaultdict(list)                   # 그 칸이 또렷할 때의 띠 밝기
    for s, t, slot, v in lines:
        if s.pre0 + 0.15 <= t <= s.pre1 - 0.15:             # 다섯이 또렷한 구간의 안쪽만
            card = s.cards[slot - 1]
            seen[("버튼", card.button)].append(v)
            seen[("패턴", card.pattern)].append(v)
            clear[(s.id, slot)].append(float(v["val"]))
    for s, t, slot, v in lines:                             # 밴한 뒤: 띠가 또렷할 때의 0.75배보다 어두운 칸(흐려진 카드)
        if s.pre1 + 0.6 <= t <= s.full1 - 0.3 and float(v["val"]) < 0.75 * statistics.median(clear[(s.id, slot)]):
            card = s.cards[slot - 1]
            seen[("흐린 버튼", card.button)].append(v)
            seen[("흐린 패턴", card.pattern)].append(v)

    def spread(values):
        values = sorted(values)
        n = len(values)
        return f"{values[0]:g} / {values[n // 100]:g} / {statistics.median(values):g} / {values[-1 - n // 100]:g} / {values[-1]:g}"
    print("개발용 화면, 다섯이 또렷한 구간의 안쪽. 값은 최소 / 1% / 가운데 / 99% / 최대")
    for key in sorted(seen, key=str):
        vs = seen[key]
        button = key[0].endswith("버튼")
        names = ["hue", "sat", "val", "flat"] if button else ["text_hue", "text_sat", "text_val", "back", "first", "last", "count", "edge_hue", "edge_sat", "edge_val"]
        print(f"== {key[0]} {key[1]}  ({len(vs)}칸·장)" + (f"  색상 투표가 다른 버튼인 것 {sum(1 for v in vs if v['button'] not in ('0', str(key[1])))}" if button else ""))
        for name in names:
            print(f"   {name:9s} {spread([float(v[name]) for v in vs])}")

    # 재킷: 가장 닮은 곡이 정답인가, 그 거리(0 이면 같다)와 둘째와의 틈. 문턱은 제품의 BanJackets(Near, Apart, DimApart)와 같게 둔다
    near, apart, dim_apart = 0.30, 0.10, 0.15
    if not any(v.get("best", "-") != "-" for _, _, _, v in lines):
        return
    zones = collections.defaultdict(list)
    for s, t, slot, v in lines:
        if v.get("best", "-") == "-":
            continue
        if s.pre0 + 0.15 <= t <= s.pre1 - 0.15:
            zones["다섯이 또렷한 구간"].append((s, t, slot, v))
        elif s.pre1 + 0.6 <= t <= s.full1 - 0.3 and float(v["val"]) < 0.75 * statistics.median(clear[(s.id, slot)]):
            zones["밴한 뒤의 흐려진 칸"].append((s, t, slot, v))

    def given(d, g, v):
        return d <= near and g >= (dim_apart if v["dim"] == "1" else apart)
    print(f"\n재킷 대조(띠가 읽혔는지와 상관없이 그 자리의 재킷을 견준 값). 낼 조건: 거리 {near:g} 이하, 틈 {apart:g} 이상(밴한 카드로 본 칸은 {dim_apart:g})")
    for zone, items in zones.items():
        right = [(float(v["distance"]), float(v["gap"]), v) for s, t, slot, v in items if int(v["best"]) == s.cards[slot - 1].song]
        wrong = [(float(v["distance"]), float(v["gap"]), s, t, slot, v) for s, t, slot, v in items if int(v["best"]) != s.cards[slot - 1].song]
        print(f"== {zone}  ({len(items)}칸·장, 밴한 카드로 본 것 {sum(1 for *_, v in items if v['dim'] == '1')})")
        if right:
            print(f"   가장 닮은 곡이 정답: {len(right)}, 그 가운데 낼 조건에 드는 것 {sum(1 for d, g, v in right if given(d, g, v))}")
            print(f"     거리 {spread([d for d, g, v in right])}")
            print(f"     틈   {spread([g for d, g, v in right])}")
        print(f"   가장 닮은 곡이 정답이 아님: {len(wrong)}, 그 가운데 낼 조건에 드는 것(틀리게 낼 것) {sum(1 for d, g, s, t, slot, v in wrong if given(d, g, v))}"
              + (f", 거리 최소 {min(w[0] for w in wrong):g}" if wrong else ""))
        for d, g, s, t, slot, v in sorted(wrong, key=lambda w: w[0])[:args.show]:
            print(f"     {s.id} {t:.1f} 칸 {slot}: 거리 {d:g}, 틈 {g:g}, 가장 닮은 곡 {v['best']}, 정답 {s.cards[slot - 1].song} {s.cards[slot - 1].title}")


# ── 누름 시험 ──
PHASES = ["뜨기 전·뜨는 중", "밴하기 전(다섯이 또렷)", "밴한 뒤", "사라진 뒤"]


def phase(s, press):
    if s.pre0 is None:                                  # 처음부터 한 카드가 흐린 화면(유튜브 8809초): 밴하기 전 구간이 없다
        return PHASES[0] if press < s.full0 else PHASES[2] if press <= s.full1 else PHASES[3]
    return PHASES[0] if press < s.pre0 else PHASES[1] if press <= s.pre1 else PHASES[2] if press <= s.full1 else PHASES[3]


def run(args):
    want_held = args.target == "held"
    name = args.target + ("-strips" if args.strips else "") + via(args)
    OUT.mkdir(parents=True, exist_ok=True)
    plan = OUT / f"{name}.plan.tsv"
    with open(plan, "w", encoding="utf-8", newline="\n") as f:
        for s in pick(args, want_held):
            t0, t1 = s.full0 - args.lead + args.phase, s.full1 + args.tail + args.phase
            f.write(TAB.join([s.id, VID[s.video], f"{t0:.3f}", f"{t1:.3f}", f"{t0:.3f}", f"{s.full1 + 1.5 + args.phase:.3f}", f"{args.step}"]) + "\n")
    if tool("run", plan, OUT / name, args.fps, args.workers, *(["strips"] if args.strips else [])):
        raise SystemExit("BanCheck 가 실패했다")
    score(args, name)


def shown(text, limit):
    """칸의 기록(값@시각 > 값@시각 …)에서 limit 까지 보인 값들"""
    if text == "-":
        return []
    out = []
    for part in text.split(">"):
        value, at = part.rsplit("@", 1)
        if float(at) <= limit + 1e-9:
            out.append(tuple(value.split("|")))
    return out


def score(args, name=None):
    name = name or args.target
    strips = name.endswith("-strips")
    by = {s.id: s for s in screens()}
    count = collections.defaultdict(lambda: collections.Counter())
    lists = collections.defaultdict(list)
    delay = []
    for l in open(OUT / f"{name}.presses.tsv", encoding="utf-8"):
        if l.startswith("#"):
            continue
        r = l.rstrip("\n").split(TAB)
        s, press = by[r[0]], float(r[1])
        ph = phase(s, press - args.phase)
        c = count[ph]
        c["누름"] += 1
        good = 0
        for i, card in enumerate(s.cards):
            want = (str(card.button), card.pattern) + (() if strips else (str(card.song),))
            values = [v[:len(want)] for v in shown(r[4 + i], press + args.wait)]
            # 틀린 값은 닫힐 때까지 보인 것을 모두 센다(열린 점수표는 그 뒤에도 칸을 채운다). 맞게·비움은 누른 뒤 wait 초까지로 가른다
            later = [v[:len(want)] for v in shown(r[4 + i], float("inf"))]
            if any(v != want for v in later):
                c["틀리게"] += 1
                late = "" if any(v != want for v in values) else " (누른 뒤 {:g}초 지나 채운 값)".format(args.wait)
                lists["틀리게 낸 칸"].append(f"{s.id} 누름 {press:.1f} 칸 {i + 1}: 정답 {'|'.join(want)} 읽음 {r[4 + i]}{late}")
            elif not values:
                c["비움"] += 1
                c["그 뒤 맞게 채움"] += bool(later)
                if ph == PHASES[1]:
                    lists["밴하기 전에 눌렀는데 비운 칸"].append(f"{s.id} 누름 {press:.1f} 칸 {i + 1} ({card.button}B {card.pattern} {card.title})")
            else:
                c["맞게"] += 1
                good += 1
        if r[2] != "-" and float(r[2]) <= press + args.wait + 1e-9:
            c["열림"] += 1
            if ph == PHASES[1]:
                delay.append(float(r[2]) - press)
        c["다섯 다 맞게"] += good == 5
        if ph == PHASES[3] and r[2] != "-" and press - args.phase > s.full1 + 1.0:
            lists["사라지고 1초 넘게 지나 눌렀는데 열림"].append(f"{s.id} 누름 {press:.1f} 열림 {r[2]}")
        if r[2] != "-" and not r[3].startswith("close"):
            lists["열린 뒤 구간 끝까지 닫히지 않음"].append(f"{s.id} 누름 {press:.1f} 열림 {r[2]} 끝 {r[3]}")
    print(f"[{name}] 화면 {len({l.split(TAB)[0] for l in open(OUT / f'{name}.presses.tsv', encoding='utf-8') if not l.startswith('#')})}"
          + ("  (곡 없이 버튼·패턴만 견줌)" if strips else ""))
    for ph in PHASES:
        c = count[ph]
        print(f"  {ph}: 누름 {c['누름']}, 열림 {c['열림']}, 다섯 다 맞게 {c['다섯 다 맞게']} | 칸: 맞게 {c['맞게']}, 비움 {c['비움']}(그 뒤 닫히기 전에 맞게 채움 {c['그 뒤 맞게 채움']}), 틀리게 {c['틀리게']}(닫힐 때까지)")
    if delay:
        delay.sort()
        print(f"  밴하기 전에 누른 것이 열리기까지: 가운데 {statistics.median(delay):.2f}초, 가장 긴 {delay[-1]:.2f}초")
    for key, items in lists.items():
        print(f"  {key}: {len(items)}")
        for item in items[:args.show]:
            print("    " + item)


# ── 훑기 ──
SWEEP_VIDEOS = ["ladder_yt", "ladder_chzzk", "ladder_old", "freestyle", "fm2", "fm3", "collection"]
MARGIN = 3.0                                            # 밴 화면의 구간(다섯이 다 뜬 때부터 사라질 때까지) 앞뒤에 두는 여유(초)


def windows():
    """영상마다 밴 화면이 떠 있는 구간(앞뒤로 MARGIN 초). 개발용 화면의 것과 떼어 둔 화면의 것을 따로 준다."""
    dev, hold = collections.defaultdict(list), collections.defaultdict(list)
    for s in screens():
        (hold if s.held else dev)[s.video].append((s.full0 - MARGIN, s.full1 + MARGIN))
    return dev, hold


def duration(video):
    out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", VID[video]], capture_output=True, text=True, check=True)
    return float(out.stdout.strip())


def sweep(args):
    """떼어 둔 화면의 구간만 빼고 영상을 처음부터 끝까지 읽는다. 밴 화면의 구간 밖에서 띠(와 곡)가 읽힌 장을 센다."""
    import concurrent.futures
    name = "sweep"
    parts = OUT / (name + ".parts")
    parts.mkdir(parents=True, exist_ok=True)
    dev, hold = windows()
    jobs, skipped = [], collections.Counter()
    for video in SWEEP_VIDEOS:
        if args.only and args.only not in video:
            continue
        end, at = duration(video), 0.0
        for a, b in sorted(hold[video]) + [(end, end)]:
            while at < min(a, end) - 1e-6:
                stop = min(at + args.chunk, a, end)
                jobs.append((video, at, stop))
                at = stop
            skipped[video] += max(0.0, min(b, end) - max(at, a))
            at = max(at, b)
    build()

    def one(job):
        video, a, b = job
        path = parts / f"{video}-{a:09.1f}.tsv"
        code = subprocess.run([str(EXE), "scan", VID[video], f"{a:.3f}", f"{b:.3f}", f"{args.fps}", str(path)], stdout=subprocess.DEVNULL).returncode
        return job, path, code

    seen, frames, done = [], collections.Counter(), 0
    with concurrent.futures.ThreadPoolExecutor(args.workers) as pool:
        for job, path, code in pool.map(one, jobs):
            if code:
                raise SystemExit(f"BanCheck scan 이 {code} 로 끝났다: {job}")
            for l in open(path, encoding="utf-8"):
                p = l.rstrip("\n").split(TAB)
                if p[0] == "#frames":
                    frames[job[0]] += int(p[1])
                elif not l.startswith("#"):
                    seen.append((job[0], float(p[0]), p[1:6]))
            done += 1
            if done % 20 == 0 or done == len(jobs):
                print(f"{done}/{len(jobs)}", flush=True)
    seen.sort()
    count = collections.defaultdict(collections.Counter)
    outside = collections.defaultdict(list)
    with open(OUT / f"{name}.sights.tsv", "w", encoding="utf-8", newline="\n") as f:
        f.write(TAB.join(["#video", "t", "where", "s1", "s2", "s3", "s4", "s5"]) + "\n")
        for video, t, cards in seen:
            where = "dev" if any(a <= t <= b for a, b in dev[video]) else "밖"
            f.write(TAB.join([video, f"{t:.1f}", where, *cards]) + "\n")
            strips = sum(1 for c in cards if "-" not in c.split("|")[:2])
            whole = sum(1 for c in cards if "-" not in c.split("|"))
            c = count[video]
            c[where + " 무엇이든"] += 1
            c[where + " 띠 한 칸 이상"] += strips >= 1
            c[where + " 띠 세 칸 이상"] += strips >= 3
            c[where + " 곡까지 한 칸 이상"] += whole >= 1
            if where == "밖" and strips >= 1:
                outside[video].append((t, strips, whole, cards))
    print(f"\n== {name}: 읽은 구간 {len(jobs)}개, 장 {sum(frames.values())} ({sum(frames.values()) / args.fps / 3600:.2f}시간) ==")
    for video in SWEEP_VIDEOS:
        if frames[video]:
            c = count[video]
            print(f"[{video}] 읽은 {frames[video] / args.fps:.0f}초, 떼어 둔 구간이라 건너뛴 {skipped[video]:.0f}초"
                  f" | 개발용 구간 안: 띠 한 칸 이상 {c['dev 띠 한 칸 이상']}장, 세 칸 이상 {c['dev 띠 세 칸 이상']}장, 곡까지 한 칸 이상 {c['dev 곡까지 한 칸 이상']}장"
                  f" | 밖: 버튼이나 패턴 하나라도 {c['밖 무엇이든']}장, 띠 한 칸 이상 {c['밖 띠 한 칸 이상']}장, 세 칸 이상 {c['밖 띠 세 칸 이상']}장, 곡까지 한 칸 이상 {c['밖 곡까지 한 칸 이상']}장")
    print("\n밴 화면의 구간 밖에서 띠가 읽힌 장(영상마다 이어진 것끼리)")
    for video, sights in sorted(outside.items()):
        runs, start = [], 0
        for i in range(1, len(sights) + 1):
            if i == len(sights) or sights[i][0] - sights[i - 1][0] > 1.0 + 1e-9:
                runs.append(sights[start:i])
                start = i
        print(f"  [{video}] 장 {len(sights)}, 이어진 토막 {len(runs)}")
        for run_ in runs[:args.show]:
            print(f"    {run_[0][0]:.1f}~{run_[-1][0]:.1f} ({len(run_)}장) 띠가 가장 많이 읽힌 장 {max(r[1] for r in run_)}칸, 곡까지 {max(r[2] for r in run_)}칸  {' '.join(run_[0][3])}")


def off(args):
    """밴 화면 밖의 모든 시각에 step 간격으로 눌렀다고 보고, sweep 이 읽은 장으로 요청을 흉내 낸다(제품의 BanWatch). 누른 뒤 기다리는 동안이 밴 화면의 구간(앞뒤 MARGIN 초)에 걸치는 누름은 뺀다:
    그 누름은 run 이 센다(떼어 둔 화면의 것은 run held)."""
    dev, hold = windows()
    plan, out = OUT / "off.plan.tsv", OUT / "off.opened.tsv"
    count = collections.Counter()
    with open(plan, "w", encoding="utf-8", newline="\n") as f:
        for video in SWEEP_VIDEOS:
            spans = dev[video] + hold[video]
            end, k = duration(video), 0
            while k * args.step <= end - args.wait:
                t = k * args.step
                k += 1
                if any(a <= t + args.wait and t <= b for a, b in spans):
                    count[video + " 뺌"] += 1
                    continue
                count[video] += 1
                f.write(f"{video}{TAB}{t:.1f}\n")
    if tool("replay", OUT / "sweep.sights.tsv", plan, out):
        raise SystemExit("BanCheck 가 실패했다")
    opened = [l.rstrip("\n").split(TAB) for l in open(out, encoding="utf-8") if not l.startswith("#")]
    print(f"[off] 밴 화면 밖의 누름 {sum(count[v] for v in SWEEP_VIDEOS)} (간격 {args.step}초), 열림 {len(opened)}")
    for video in SWEEP_VIDEOS:
        print(f"  {video}: 누름 {count[video]}, 밴 화면에 걸쳐 뺀 누름 {count[video + ' 뺌']}, 열림 {sum(1 for o in opened if o[0] == video)}")
    for o in opened[:args.show]:
        print("    열림: " + " ".join(o))
    # 대조: 같은 방법으로 개발용 화면의 밴하기 전 구간에서 누르면 열려야 한다(누름 흉내가 제대로 도는지 본다)
    control, inside = OUT / "off.control.tsv", 0
    with open(control, "w", encoding="utf-8", newline="\n") as f:
        for s in screens():
            if s.held or s.pre0 is None:
                continue
            t = s.pre0
            while t <= s.pre1 - 0.5:
                f.write(f"{s.video}{TAB}{t:.1f}\n")
                inside += 1
                t += args.step
    if tool("replay", OUT / "sweep.sights.tsv", control, OUT / "off.control.opened.tsv"):
        raise SystemExit("BanCheck 가 실패했다")
    opened_in = sum(1 for l in open(OUT / "off.control.opened.tsv", encoding="utf-8") if not l.startswith("#"))
    print(f"  대조(개발용 화면의 밴하기 전 구간에서 같은 방법으로 누름): 누름 {inside}, 열림 {opened_in}")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("command", choices=["probe", "probe-report", "run", "score", "sweep", "off"])
    p.add_argument("target", nargs="?", default="dev")
    p.add_argument("--fps", type=float, default=10)
    p.add_argument("--workers", type=int, default=4)
    p.add_argument("--only", default="")
    p.add_argument("--step", type=float, default=0.5)
    p.add_argument("--phase", type=float, default=0.0)
    p.add_argument("--wait", type=float, default=2.0)
    p.add_argument("--lead", type=float, default=3.0)
    p.add_argument("--tail", type=float, default=5.0)
    p.add_argument("--strips", action="store_true")
    p.add_argument("--show", type=int, default=20)
    p.add_argument("--chunk", type=float, default=600)
    p.add_argument("--via", default="")
    args = p.parse_args()
    if args.via:
        if args.command not in ("probe", "probe-report", "run"):
            raise SystemExit("--via 는 run·probe·probe-report 에만 쓴다")
        w, h = (int(v) for v in args.via.lower().split("x"))
        args.via = f"{w}x{h}"
        os.environ["BAN_VIA"] = args.via                  # BanCheck 가 읽는다
    if args.command == "run" and args.target not in ("dev", "held"):
        raise SystemExit("run dev | run held")
    {"probe": probe, "probe-report": probe_report, "run": run, "score": score, "sweep": sweep, "off": off}[args.command](args)


if __name__ == "__main__":
    try:
        main()
    except FileNotFoundError as e:  # 녹화·정답표·앞서 읽은 결과는 git 밖이라 공개 사본에는 없다
        raise SystemExit(f"필요한 파일이 없다: {e.filename}") from None
