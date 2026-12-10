"""리절트 판독(리절트 등록, v1.3.0)의 영상 시험.

    .venv\\Scripts\\python.exe tools\\result_test.py templates          개발용 사례의 글자로 숫자 본(app\\runtime\\data\\result-digits.json)을 만든다
    .venv\\Scripts\\python.exe tools\\result_test.py run dev            개발용 사례(차례 번호가 3의 배수가 아닌 것)를 돌려 센다
    .venv\\Scripts\\python.exe tools\\result_test.py run held           떼어 둔 사례(3의 배수). 판독기 후보를 정한 뒤 한 번만 돌린다
    .venv\\Scripts\\python.exe tools\\result_test.py off                대상 화면 밖(밴 화면, 플레이 중 등)의 구간에서 누른 것을 센다
    .venv\\Scripts\\python.exe tools\\result_test.py sweep              영상을 처음부터 끝까지 읽어(떼어 둔 사례의 구간만 뺀다) 대상 화면 밖에서 읽힌 것을 센다
    .venv\\Scripts\\python.exe tools\\result_test.py score <이름>       이미 돌린 결과를 다시 센다

고르는 것(sweep 은 --fps --workers --only <영상 키> --chunk 600): --step 0.5(누름 간격) --phase 0(프레임을 푸는 시각을 이만큼 민다) --fps 10 --wait 8(요청의 기한. 제품의 MainForm.ResultWait 와 같게 둔다) --lead 7(최종값이 뜨기 몇 초 전부터 누르는가. 기한보다 짧아야 한다) --only <id 에 든 글자>
영상의 프레임은 dotnet\\ResultCheck(제품의 app\\ResultReader.cs 를 그대로 쓴다)가 읽고 요청도 거기서 흉내 낸다. 여기서는 구간을 정하고 정답과 견준다.
결과는 data\\v130\\result-test\\ 에 쓴다(git 밖)."""
import argparse
import collections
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
OUT = ROOT / "data" / "v130" / "result-test"
DIGITS = ROOT / "app" / "runtime" / "data" / "result-digits.json"
PROJECT = ROOT / "dotnet" / "ResultCheck" / "ResultCheck.csproj"
EXE = ROOT / "dotnet" / "ResultCheck" / "bin" / "Release" / "net9.0" / "ResultCheck.exe"
TAB = "\t"
CARD_X = {"2L": 470, "2R": 1451, "3L": 370, "3R": 1551}


def rows(name):
    return [l.rstrip("\n").split(TAB) for l in open(TRUTH / name, encoding="utf-8") if l.strip() and not l.startswith("#")]


def held(number):
    """마지막 시험으로 떼어 둔 사례인가(영상별 차례나 매치 번호가 3의 배수)"""
    return int(number) % 3 == 0


def spans(text):
    return [tuple(float(v) for v in part.split("~")) for part in text.split(";")]


def build():
    subprocess.run(["dotnet", "build", str(PROJECT), "-c", "Release", "-v", "q", "--nologo"], check=True, stdout=subprocess.DEVNULL)


def tool(*args):
    build()
    return subprocess.run([str(EXE), *[str(a) for a in args]], check=False).returncode


# ── 사례 ──
Case = collections.namedtuple("Case", "id group video t0 t1 side value spans press0 press1 paste note held")


def result_cases(lead, tail):
    out = []
    table = rows("results.tsv")
    donors = {}                                        # 합성에 쓸 조각: 같은 자리의 개발용 사례 가운데 점수가 다른 것
    for r in table:
        if r[2] in ("2L", "2R") and not held(r[1]):
            donors.setdefault(r[2], []).append(r)
    for r in table:
        video, n, kind, score, sp = r[0], r[1], r[2], int(r[8]), spans(r[6])
        t0, t1 = sp[0][0] - lead, sp[-1][1] + tail
        side = "R" if kind.endswith("R") else "L"
        base = dict(video=video, t0=t0, t1=t1, spans=sp, press0=t0, press1=sp[-1][1] + tail - 0.5, held=held(n), note=r[11] if len(r) > 11 else "")
        group = "프리스타일" if kind == "fs" else "프리매치 2인" if kind[0] == "2" else "프리매치 3인 이상"
        out.append(Case(id=f"res:{video}:{n}", group=group, side=side, value=score, paste="", **base))
        if kind == "fs":                               # 프리스타일은 쪽이 없다: 기어 RIGHT 로 두어도 같은 값이 나와야 한다
            out.append(Case(id=f"resR:{video}:{n}", group="프리스타일(기어 RIGHT 로 둠)", side="R", value=score, paste="", **base))
        elif kind[0] == "2":
            # 상대 칸에 다른 판의 점수 조각을 덮는다(합성). 본인 칸은 그대로 읽혀야 하고, 반대쪽으로 읽으면 덮은 점수가 읽혀 합성이 또렷함을 보인다.
            donor = next(d for d in donors[kind] if d[8] != r[8] and d[1] != n)
            dsp = spans(donor[6])[0]
            dt = min(dsp[0] + 0.35, (dsp[0] + dsp[1]) / 2)
            other = "2R" if kind == "2L" else "2L"
            paste = f"{VID[donor[0]]};{dt:.3f};{CARD_X[kind] - 180};718;360;114;{CARD_X[other] - 180};718"
            out.append(Case(id=f"syn:{video}:{n}", group="프리매치 2인(상대 칸 합성)", side=side, value=score, paste=paste, **base))
            out.append(Case(id=f"synX:{video}:{n}", group="프리매치 2인(합성한 상대 칸을 읽음)", side="L" if side == "R" else "R", value=int(donor[8]), paste=paste,
                            **{**base, "spans": [(t0, t1)]}))
        else:
            out.append(Case(id=f"opp:{video}:{n}", group="프리매치 3인 이상(반대쪽을 읽음)", side="L" if side == "R" else "R", value=None, paste="", **base))
    return out


def table_cases(lead, tail):
    out = []
    for r in rows("ladder-tables.tsv"):
        video, kind, scan, a, b, match, nrow, left, right = r[0], r[1], r[2], float(r[4]), float(r[5]), r[7], r[8], int(r[10]), int(r[11])
        again = len(r) > 13 and r[13] == "same"
        name = ("라운드 표" if kind == "round" else "최종 RESULT") + f" {nrow}줄" + (" (다시 뜬 것)" if again else "")
        base = dict(video=video, t0=a - lead, t1=b + tail, spans=[(a, b)], press0=a - lead, press1=b + tail - 0.5, held=held(match), paste="", note=f"m{match}")
        out.append(Case(id=f"tab:{video}:{scan}", group="래더 " + name, side="L", value=left, **base))
        out.append(Case(id=f"tabR:{video}:{scan}", group="래더(기어 RIGHT 로 둠) " + name, side="R", value=right, **base))
    return out


def off_cases(wait):
    """대상 화면 밖: 밴 화면 전부, 그리고 결과가 뜨기 한참 전의 플레이 구간. 기한 안에 대상 화면이 뜨지 않는 누름만 둔다."""
    out = []
    for r in rows("bans.tsv"):
        a, b = float(r[3]), float(r[4])
        for side in "LR":
            out.append(Case(id=f"ban{side}:{r[0]}:{r[1]}", group="밴 화면", video=r[0], t0=a - 2, t1=b + 2 + wait, side=side, value=None, spans=[], press0=a - 2, press1=b + 2, paste="", note="", held=False))
    for r in rows("results.tsv"):
        a = spans(r[6])[0][0]
        side = "R" if r[2].endswith("R") else "L"
        out.append(Case(id=f"play:{r[0]}:{r[1]}", group="플레이 중(결과가 뜨기 60~" + f"{20 + wait:.0f}초 전)", video=r[0], t0=a - 60, t1=a - 20, side=side, value=None, spans=[], press0=a - 60, press1=a - 20 - wait,
                        paste="", note="", held=False))
    for r in rows("ladder-tables.tsv"):
        if len(r) > 13 and r[13] == "same":
            continue
        # 표가 처음 보인 시각(scan_first)에서 잰다. settle_first 는 점수가 가장 길게 이어져 보인 구간의 처음이라, 메뉴를 열었다 닫은 판에서는
        # 표가 그보다 한참 먼저 떠 있다(ladder_yt:14249 는 22초): 거기서 재면 표가 떠 있는 동안이 "밖"에 든다
        a = float(r[2])
        out.append(Case(id=f"lplay:{r[0]}:{r[2]}", group="래더 플레이 중(표가 뜨기 60~" + f"{20 + wait:.0f}초 전)", video=r[0], t0=a - 60, t1=a - 20, side="L", value=None, spans=[], press0=a - 60,
                        press1=a - 20 - wait, paste="", note="", held=False))
    return out


# ── 돌리기 ──
def run(name, cases, args):
    OUT.mkdir(parents=True, exist_ok=True)
    plan = OUT / f"{name}.plan.tsv"
    with open(plan, "w", encoding="utf-8", newline="\n") as f:
        for c in cases:
            f.write(TAB.join([c.id, VID[c.video], f"{c.t0 + args.phase:.3f}", f"{c.t1 + args.phase:.3f}", c.side, f"{c.press0 + args.phase:.3f}", f"{c.press1 + args.phase:.3f}", f"{args.step}", c.paste]) + "\n")
    code = tool("run", DIGITS, plan, OUT / name, args.fps, args.wait, args.workers)
    if code:
        raise SystemExit(f"ResultCheck 가 {code} 로 끝났다")


def remain(sp, press):
    """누른 뒤에 최종값이 남아 보이는 시간(초)"""
    return sum(max(0.0, b - max(a, press)) for a, b in sp)


def score(name, cases, args, show=True):
    got = collections.defaultdict(list)
    for l in open(OUT / f"{name}.presses.tsv", encoding="utf-8"):
        if l.startswith("#"):
            continue
        cid, press, value, at, kind = l.rstrip("\n").split(TAB)
        got[cid].append((float(press) - args.phase, None if value == "-" else int(value), None if at == "-" else float(at) - args.phase))
    frames = {}                                        # 사례마다 실제로 풀린 프레임 수(영상이 구간보다 먼저 끝나면 적다)
    for l in open(OUT / f"{name}.sights.tsv", encoding="utf-8"):
        part = l.rstrip("\n").split(TAB)
        if len(part) > 2 and part[1] == "#frames":
            frames[part[0]] = int(part[2])
    detail = open(OUT / f"{name}.detail.tsv", "w", encoding="utf-8", newline="\n")
    detail.write(TAB.join(["#id", "group", "press", "class", "remain", "outcome", "value", "truth", "answered_after"]) + "\n")
    summary = collections.defaultdict(collections.Counter)
    wrong, early_miss, late, cut = [], [], collections.defaultdict(list), collections.Counter()
    for c in cases:
        end = c.t0 + (frames.get(c.id, 10 ** 9) - 1) / args.fps    # 영상이 끝난 시각. 그 뒤의 누름은 볼 화면이 없어 세지 않는다
        sp = [(a, min(b, end)) for a, b in c.spans if a <= end]
        case_fail = 0.0
        for press, value, at in got.get(c.id, []):
            if press > end + 1e-6:
                cut[c.group] += 1
                continue
            if c.value is None or not sp:
                cls = "밖"
            elif press <= sp[0][0] + 1e-6:
                cls = "뜨기 전·뜨는 순간"
            elif press <= sp[-1][1] + 1e-6:
                cls = "보이는 동안"
            else:
                cls = "사라진 뒤"
            left = remain(sp, press) if sp else 0.0
            outcome = "내지 않음" if value is None else "맞게 냄" if value == c.value else "틀리게 냄"
            if c.value is None and value is not None:
                outcome = "틀리게 냄"
            summary[c.group][(cls, outcome)] += 1
            detail.write(TAB.join([c.id, c.group, f"{press:.2f}", cls, f"{left:.2f}", outcome, "-" if value is None else str(value), "-" if c.value is None else str(c.value),
                                   "-" if at is None else f"{at - press:.2f}"]) + "\n")
            if outcome == "틀리게 냄":
                wrong.append((c, press, value))
            elif outcome == "내지 않음" and cls == "뜨기 전·뜨는 순간":
                early_miss.append((c, press))
            elif outcome == "내지 않음" and cls == "보이는 동안":
                case_fail = max(case_fail, left)
        if case_fail > 0:
            late[c.group].append((case_fail, c))
    detail.close()
    if not show:
        return summary, wrong, early_miss, late
    order = ["뜨기 전·뜨는 순간", "보이는 동안", "사라진 뒤", "밖"]
    print(f"\n== {name}: 사례 {len(cases)}, 누름 {sum(sum(v.values()) for v in summary.values())} ==")
    for group in sorted(summary):
        n = len([c for c in cases if c.group == group])
        parts = []
        for cls in order:
            a, b, w = (summary[group][(cls, o)] for o in ("맞게 냄", "내지 않음", "틀리게 냄"))
            if a + b + w:
                parts.append(f"{cls}: 맞게 {a} / 내지 않음 {b} / 틀리게 {w}")
        print(f"[{group}] 사례 {n} | " + " | ".join(parts))
    if cut:
        print("영상이 끝난 뒤라 세지 않은 누름: " + ", ".join(f"{g} {n}" for g, n in sorted(cut.items())))
    print(f"\n틀리게 낸 누름 {len(wrong)}")
    for c, press, value in wrong[:40]:
        print(f"  {c.id} 누름 {press:.2f} → {value} (정답 {c.value}) {c.note}")
    cases_missing = collections.OrderedDict()
    for c, press in early_miss:
        cases_missing.setdefault(c.id, [c, []])[1].append(press)
    print(f"뜨기 전·뜨는 순간에 눌러 내지 못한 사례 {len(cases_missing)} (누름 {len(early_miss)})")
    for cid, (c, presses) in cases_missing.items():
        print(f"  {cid} [{c.group}] 최종값 {c.spans[0][0]:.1f}~{c.spans[-1][1]:.1f} ({remain(c.spans, 0):.1f}초 보임) 못 낸 누름 {len(presses)}개: {presses[0]:.1f}~{presses[-1]:.1f} {c.note}")
    print("보이는 동안 눌러 내지 못한 누름 가운데, 남은 시간이 가장 길었던 것(사례마다 하나, 긴 것부터 다섯)")
    for group in sorted(late):
        top = sorted(late[group], key=lambda v: -v[0])[:5]
        print(f"  [{group}] " + ", ".join(f"{left:.1f}초({c.id.split(':', 1)[1]})" for left, c in top))
    return summary, wrong, early_miss, late


# ── 영상 전체 훑기(대상 화면 밖) ──
SWEEP_VIDEOS = ["freestyle", "fm2", "fm3", "ladder_yt", "ladder_chzzk"]      # 리절트·표의 정답이 있는 영상(ladder_old 는 표의 정답이 없어 뺀다)
MARGIN = 6.0                                                                # 대상 화면의 구간 앞뒤에 두는 여유(초)
READS, SPAN, GAP = 3, 0.18, 1.0                                             # app\ResultReader.cs 의 ResultWatch 와 같은 값


def windows():
    """영상마다 대상 화면이 떠 있는 구간(앞뒤로 MARGIN 초). 개발용 사례의 것과 떼어 둔 사례의 것을 따로 준다."""
    dev, hold = collections.defaultdict(list), collections.defaultdict(list)
    for r in rows("results.tsv"):
        sp = spans(r[6])
        (hold if held(r[1]) else dev)[r[0]].append((min(float(r[4]), sp[0][0]) - MARGIN, max(float(r[5]), sp[-1][1]) + MARGIN))
    for r in rows("ladder-tables.tsv"):
        (hold if held(r[7]) else dev)[r[0]].append((min(float(r[2]), float(r[4])) - MARGIN, max(float(r[3]), float(r[5])) + MARGIN))
    return dev, hold


def duration(video):
    out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", VID[video]], capture_output=True, text=True, check=True)
    return float(out.stdout.strip())


def candidates(sights):
    """수가 읽힌 장들(시각, 수, 종류)에서, 그 앞 어디서 눌렀든 후보가 되는 자리. ResultWatch 와 같은 규칙이다."""
    out, value, kind, count, first, last = [], None, None, 0, 0.0, 0.0
    for t, v, k in sights:
        if v != value or k != kind or t - last > GAP + 1e-9:
            value, kind, count, first, last = v, k, 1, t, t
            continue
        count, last = count + 1, t
        if count >= READS and last - first >= SPAN - 1e-9 and (not out or out[-1][0] != first):
            out.append((first, t, v, k))
    return out


def sweep(args):
    """떼어 둔 사례의 구간만 빼고 영상을 처음부터 끝까지 읽는다(양쪽 칸). 개발용 사례의 구간 밖에서 표가 보이거나 수가 읽힌 장을 센다."""
    import concurrent.futures
    name = args.name or "sweep"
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
        code = subprocess.run([str(EXE), "scan", str(DIGITS), VID[video], f"{a:.3f}", f"{b:.3f}", f"{args.fps}", str(path)], stdout=subprocess.DEVNULL).returncode
        return job, path, code

    seen, frames, done = [], collections.Counter(), 0
    with concurrent.futures.ThreadPoolExecutor(args.workers) as pool:
        for job, path, code in pool.map(one, jobs):
            if code:
                raise SystemExit(f"ResultCheck scan 이 {code} 로 끝났다: {job}")
            for l in open(path, encoding="utf-8"):
                p = l.rstrip("\n").split(TAB)
                if p[0] == "#frames":
                    frames[job[0]] += int(p[1])
                elif not l.startswith("#"):
                    seen.append((job[0], float(p[0]), *p[1:7]))
            done += 1
            if done % 20 == 0 or done == len(jobs):
                print(f"{done}/{len(jobs)}", flush=True)
    seen.sort()
    count = collections.defaultdict(collections.Counter)
    outside = collections.defaultdict(list)                # (영상, 쪽) → 구간 밖에서 수가 읽힌 장
    with open(OUT / f"{name}.sights.tsv", "w", encoding="utf-8", newline="\n") as f:
        f.write(TAB.join(["#video", "t", "where", "left_kind", "left_value", "left_note", "right_kind", "right_value", "right_note"]) + "\n")
        for video, t, lk, lv, ln, rk, rv, rn in seen:
            where = "dev" if any(a <= t <= b for a, b in dev[video]) else "밖"
            f.write(TAB.join([video, f"{t:.1f}", where, lk, lv, ln, rk, rv, rn]) + "\n")
            for side, kind, value, note in (("L", lk, lv, ln), ("R", rk, rv, rn)):
                if value != "-":
                    count[video][where + " 수"] += 1
                    if where == "밖":
                        outside[(video, side)].append((t, int(value), kind))
                elif kind != "None":
                    count[video][where + " 표"] += 1
                elif note in ("tag", "two"):
                    count[video][where + " 꼬리표 없음"] += 1
    print(f"\n== {name}: 읽은 구간 {len(jobs)}개, 장 {sum(frames.values())} ({sum(frames.values()) / args.fps / 3600:.2f}시간, 쪽마다) ==")
    for video in SWEEP_VIDEOS:
        if frames[video]:
            c = count[video]
            print(f"[{video}] 읽은 {frames[video] / args.fps:.0f}초, 떼어 둔 구간이라 건너뛴 {skipped[video]:.0f}초 | 개발용 구간 안: 수 {c['dev 수']} / 수 없는 표 {c['dev 표']} / 꼬리표 없어 버림 {c['dev 꼬리표 없음']}"
                  f" | 밖: 수 {c['밖 수']} / 수 없는 표 {c['밖 표']} / 꼬리표 없어 버림 {c['밖 꼬리표 없음']}")
    total = 0
    print("\n구간 밖에서 수가 읽힌 장(영상·쪽마다 이어진 것끼리)")
    for (video, side), sights in sorted(outside.items()):
        runs, start = [], 0
        for i in range(1, len(sights) + 1):
            if i == len(sights) or sights[i][0] - sights[i - 1][0] > GAP + 1e-9 or sights[i][1] != sights[i - 1][1]:
                runs.append(sights[start:i])
                start = i
        cands = candidates(sights)
        total += len(cands)
        print(f"  [{video} {side}] 장 {len(sights)}, 이어진 토막 {len(runs)}, 후보가 되는 자리 {len(cands)}")
        for run_ in runs[:30]:
            print(f"    {run_[0][0]:.1f}~{run_[-1][0]:.1f} {run_[0][2]} {run_[0][1]} ({len(run_)}장)")
    print(f"\n구간 밖에서 후보가 되는 자리 {total}")


def templates():
    OUT.mkdir(parents=True, exist_ok=True)
    lines = []
    for r in rows("results.tsv"):
        if held(r[1]):
            continue
        a, b = spans(r[6])[0]
        lines.append((VID[r[0]], f"{min(a + 0.35, (a + b) / 2):.3f}", r[2], r[8]))
    rounds = {(r[0], r[1], r[2]): (r[4], r[5]) for r in rows("ladder-rounds.tsv")}
    for r in rows("ladder-tables.tsv"):
        if held(r[7]):
            continue
        at = f"{(float(r[4]) + float(r[5])) / 2:.3f}"
        for k in range(int(r[8])):                    # 점수가 든 줄마다 두 칸
            left, right = rounds[(r[0], r[7], str(k + 1))]
            lines.append((VID[r[0]], at, f"{r[1]}:{k}:L", left))
            lines.append((VID[r[0]], at, f"{r[1]}:{k}:R", right))
    path = OUT / "template-samples.tsv"
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        for line in lines:
            f.write(TAB.join(line) + "\n")
    print(f"표본 줄 {len(lines)} (개발용 사례만)")
    return tool("build", DIGITS, path)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("what", choices=["templates", "run", "off", "sweep", "score"])
    p.add_argument("which", nargs="?", default="dev")
    p.add_argument("--step", type=float, default=0.5)
    p.add_argument("--phase", type=float, default=0.0)
    p.add_argument("--fps", type=float, default=10)
    p.add_argument("--wait", type=float, default=8)
    p.add_argument("--lead", type=float, default=7)
    p.add_argument("--tail", type=float, default=3)
    p.add_argument("--workers", type=int, default=4)
    p.add_argument("--only", default="")
    p.add_argument("--name", default="")
    p.add_argument("--chunk", type=float, default=600)
    args = p.parse_args()
    if args.what == "templates":
        raise SystemExit(templates())
    if args.what == "sweep":
        return sweep(args)
    if args.what == "off":
        cases = [c for c in off_cases(args.wait) if args.only in c.id]
        name = args.name or "off"
    else:
        which = args.which if args.what == "run" else args.which.split("-")[0]
        if which not in ("dev", "held", "all"):
            raise SystemExit("dev, held, all 가운데 하나")
        cases = [c for c in result_cases(args.lead, args.tail) + table_cases(args.lead, args.tail) if args.only in c.id and (which == "all" or c.held == (which == "held"))]
        name = args.name or (args.which if args.what == "score" else which + (f"-p{args.phase:g}" if args.phase else "") + (f"-s{args.step:g}" if args.step != 0.5 else "") + (f"-f{args.fps:g}" if args.fps != 10 else ""))
    if args.what != "score":
        run(name, cases, args)
    score(name, cases, args)


if __name__ == "__main__":
    try:
        main()
    except FileNotFoundError as e:  # 녹화·정답표·앞서 읽은 결과는 git 밖이라 공개 사본에는 없다
        raise SystemExit(f"필요한 파일이 없다: {e.filename}") from None
