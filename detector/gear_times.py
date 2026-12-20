"""새 기어 녹화에서 판마다의 시각을 모듈 없이 잰다: 기어가 뜬 때, 점수판이 보이는 구간, 최종 점수가 떠 있는 구간, 거기서 정한 키 시각.

점수판 테두리(가운데의 숫자 자리는 뺀다)와 기어 위쪽 테두리의 그림을 한 장면에서 떠서, 프레임마다 얼마나 닮았는지(상관)로 가린다.
최종 점수 구간은 점수판이 지기 0.5초 전의 숫자 그림과 같은 프레임이 이어지는 동안이다. 숫자를 읽지 않으므로 값은 결과 화면에서 따로 확인한다.
키 시각은 모듈을 돌리기 전에 여기서 정한다: 구간의 가운데 하나(사례 표)와 옮긴 넷(뜬 뒤 0.25초, 지기 0.55초 전, 지기 0.25초 전, 진 뒤 0.3초).
잴 영상은 60fps 고정 간격이어야 한다: 프레임 번호를 60으로 나눠 시각으로 쓰고, 구간을 가리는 길이도 60fps 의 프레임 수로 정해 두었다.
다른 간격의 영상이면 시각이 틀어지므로 아무것도 쓰지 않고 멈춘다. 프레임률이 60 으로 적힌 영상도 잴 구간에서 프레임이 빠졌으면 같다:
프레임마다의 실제 표시 시각을 60fps 로 센 시각과 견줘, 반 프레임 넘게 벗어나거나 구간의 첫 프레임이 시작 시각에서 한 프레임 넘게 늦으면 멈춘다.
받은 마지막 프레임이 구간 끝보다 한 프레임 넘게 이르고 영상의 그다음 프레임도 한 프레임 반 넘게 떨어져 있으면(구간 끝에서 빠짐) 멈춘다.
영상이 거기서 끝났거나 그다음 프레임이 바로 이어지면 잰다(시작이 프레임 경계에 맞지 않으면 ffmpeg 가 구간 끝에 걸친 프레임을 주지 않을 때가 있어
마지막 프레임이 구간 끝에서 한 프레임 넘게 떨어진다).
키 시각을 정하는 경계도 구간 안에서 봐야 한다: 점수판이 받은 마지막 프레임까지 보이거나(진 때를 못 봄),
최종 점수가 받은 첫 프레임부터 떠 있으면(뜬 때를 못 봄) 멈춘다.
잴 판이 없거나, 본을 뜰 장면의 프레임·점수판·최종 점수의 구간을 찾지 못해도 까닭을 알리고 아무것도 쓰지 않고 멈춘다.

실행: .venv\\Scripts\\python.exe -m detector.gear_times <계획.json> <출력 폴더>
계획.json: {"template": {"video": 본을 뜰 영상, "plate_at": 초, "up_at": 초, "x": 그 판의 가운데 x},
           "plate": [y, 너비, 높이, 숫자 자리의 너비], "up": [y, 너비, 높이],
           "video": 잴 영상, "plays": [{"id", "position", "x": 가운데 x, "start", "end", "expected", "notes"}]}
출력: <출력 폴더>\\times.json, cases.tsv, cases-press.tsv (ModuleCheck 와 detector.new_gear 가 읽는 사례 표)
"""
import json
import re
import subprocess
import sys
from pathlib import Path

import numpy as np

FPS = 60
PLATE_SAME, UP_SAME, DIGITS_SAME = 0.9, 0.8, 0.985
GAP = 0.2          # 점수판이 이보다 짧게 끊긴 것(노트 효과가 덮음)은 이어진 것으로 본다 (초)
STEADY = 0.5 / FPS # 프레임의 실제 시각이 60fps 로 센 시각에서 이보다 벗어나면 프레임이 빠졌거나 간격이 다른 것이다 (초)
LATE = 0.002       # 구간의 첫 프레임이 한 프레임에 더해 늦어도 되는 만큼: 시각을 밀리초로 적는 영상의 반올림 (초)


def frame_rates(video):
    """ffprobe 가 적는 표시 프레임률과 평균 프레임률(초당 장수). 읽지 못한 값은 0."""
    cmd = ["ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=r_frame_rate,avg_frame_rate",
           "-of", "default=noprint_wrappers=1:nokey=1", video]

    def value(text):
        a, _, b = text.partition("/")
        try:
            return float(a) / float(b or 1)
        except (ValueError, ZeroDivisionError):
            return 0.0
    return [value(v) for v in subprocess.run(cmd, stdout=subprocess.PIPE, check=True, text=True).stdout.split()]


def grab(video, x, y, w, h, start, length):
    """자른 프레임들과, 프레임마다의 실제 표시 시각(start 에서 지난 초. ffmpeg 의 showinfo 가 적는 값)."""
    cmd = ["ffmpeg", "-hide_banner", "-loglevel", "info", "-nostats", "-threads", "2", "-ss", str(start), "-i", video, "-t", str(length), "-an",
           "-vf", f"format=gray,crop={w}:{h}:{x - w // 2}:{y}:exact=1,showinfo=checksum=0", "-fps_mode", "passthrough",
           "-f", "rawvideo", "-pix_fmt", "gray", "-"]
    done = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if done.returncode:
        sys.exit(f"ffmpeg 가 실패했다(끝 코드 {done.returncode}): {video}\n" + done.stderr.decode("utf-8", "replace")[-1500:])
    frames = np.frombuffer(done.stdout, np.uint8).reshape(-1, h, w).astype(np.float32)
    times = [float(v) for v in re.findall(rb"\] n: *\d+ pts: *-?\d+ pts_time: *(-?\d[\d.]*)", done.stderr)]
    return frames, times


def next_frame(video, at):
    """at 초(grab 의 start 와 같은 셈) 뒤의 첫 프레임의 시각. 영상이 그 전에 끝났으면 None."""
    cmd = ["ffmpeg", "-hide_banner", "-loglevel", "info", "-nostats", "-threads", "2", "-ss", str(at), "-i", video, "-an",
           "-frames:v", "1", "-vf", "showinfo=checksum=0", "-f", "null", "-"]
    done = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    if done.returncode:
        sys.exit(f"ffmpeg 가 실패했다(끝 코드 {done.returncode}): {video}\n" + done.stderr.decode("utf-8", "replace")[-1500:])
    found = re.findall(rb"\] n: *\d+ pts: *-?\d+ pts_time: *(-?\d[\d.]*)", done.stderr)
    return at + float(found[0]) if found else None


def cut_short(video, start, span, times, count):
    """받은 프레임이 구간 끝보다 한 프레임 넘게 먼저 끝났고 영상의 그다음 프레임도 바로 이어지지 않는 까닭.
    영상이 끝났거나, 구간 끝까지 받았거나, 그다음 프레임이 바로 이어지면(구간 끝에 걸쳐 ffmpeg 가 주지 않은 것) 빈 글."""
    last = times[count - 1]
    if span - last <= 1 / FPS + LATE:
        return ""
    after = next_frame(video, start + last + 0.5 / FPS)
    if after is None or after - (start + last) <= 1 / FPS + STEADY:
        return ""
    return (f"받은 마지막 프레임({start + last:.3f}초) 뒤로 구간 끝({start + span:.3f}초)까지 프레임이 없는데 영상은 {after:.3f}초에 이어진다. "
            "구간 끝에서 프레임이 빠졌다.")


def uneven(times, count):
    """프레임의 실제 시각이 60fps 로 센 시각과 어긋난 까닭. 맞으면 빈 글. times 는 grab 이 준 시각, count 는 받은 프레임 수."""
    if count == 0:
        return "프레임이 없다."
    if len(times) < count:
        return f"프레임 시각을 다 읽지 못했다(프레임 {count}장, 읽은 시각 {len(times)}개)."
    if not -LATE <= times[0] <= 1 / FPS + LATE:
        return f"첫 프레임이 시작 시각에서 {times[0] * 1000:.0f}ms 떨어져 있다(그 사이의 프레임이 없다)."
    off = np.asarray(times[:count]) - times[0] - np.arange(count) / FPS
    bad = np.flatnonzero(np.abs(off) > STEADY)
    if len(bad):
        n = int(bad[0])
        return (f"{n}번째 프레임이 첫 프레임의 {times[n] - times[0]:.3f}초 뒤에 있다({FPS}fps 로 세면 {n / FPS:.3f}초, {off[n] * 1000:+.0f}ms). "
                "프레임이 빠졌거나 간격이 고르지 않다.")
    return ""


def alike(frames, template):
    a = frames.reshape(len(frames), -1)
    a = a - a.mean(1, keepdims=True)
    b = template.ravel() - template.mean()
    return (a @ b) / (np.linalg.norm(a, axis=1) * np.linalg.norm(b) + 1e-6)


def spans(mask, least=6, gap=0):
    edges = np.flatnonzero(np.diff(np.concatenate([[0], mask.astype(np.int8), [0]]))).reshape(-1, 2).tolist()
    joined = []
    for a, b in edges:
        if joined and a - joined[-1][1] <= gap:
            joined[-1][1] = b
        else:
            joined.append([a, b])
    return [(a, b) for a, b in joined if b - a >= least]


def main():
    plan = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
    if not plan["plays"]:
        sys.exit(f"잴 판이 없다(계획의 plays 가 비었다). 아무것도 쓰지 않았다: {sys.argv[1]}")
    rates = frame_rates(plan["video"])
    if len(rates) != 2 or any(abs(r - FPS) > 0.01 for r in rates):
        sys.exit(f"잴 영상이 {FPS}fps 고정 간격이 아니다(표시·평균 프레임률 {rates}): {plan['video']}\n"
                 f"프레임 번호를 {FPS} 으로 나눠 시각으로 쓰므로 이 영상으로는 시각이 틀어진다. 아무것도 쓰지 않았다.")
    out = Path(sys.argv[2])
    t, (py, pw, ph, hole), (uy, uw, uh) = plan["template"], plan["plate"], plan["up"]
    side = np.ones(pw, bool); side[pw // 2 - hole // 2:pw // 2 + hole // 2] = False

    def model(what, at, y, w, h):
        frames = grab(t["video"], t["x"], y, w, h, at, 0.1)[0]
        if not len(frames):
            sys.exit(f"본을 뜰 장면에서 프레임을 받지 못했다({what}, {at}초). 아무것도 쓰지 않았다: {t['video']}")
        return frames[0]

    plate = model("점수판", t["plate_at"], py, pw, ph)[:, side]
    up = model("기어 위쪽", t["up_at"], uy, uw, uh)
    report, cases, press = [], [], []
    for p in plan["plays"]:
        start, length = p["start"], p["end"] - p["start"]

        def timed(y, w, h, span):
            frames, times = grab(plan["video"], p["x"], y, w, h, start, span)
            why = uneven(times, len(frames)) or cut_short(plan["video"], start, span, times, len(frames))
            if why:
                sys.exit(f"{p['id']}: 잴 구간({p['start']}~{p['end']}초)의 {why}\n"
                         f"프레임 번호를 {FPS} 으로 나눠 시각으로 쓰므로 이 구간의 시각이 틀어진다. 아무것도 쓰지 않았다: {plan['video']}")
            return frames

        def unseen(why, then="구간을 넓혀 다시 잰다"):
            sys.exit(f"{p['id']}: 잴 구간({p['start']}~{p['end']}초)의 {why}\n"
                     f"키 시각을 정할 수 없다. {then}. 아무것도 쓰지 않았다: {plan['video']}")

        at = lambda n: round(start + n / FPS, 2)
        frames = timed(py, pw, ph, length)
        shown = spans(alike(frames[:, :, side], plate) > PLATE_SAME, gap=int(GAP * FPS))
        if not shown:
            unseen(f"받은 프레임({at(0)}~{at(len(frames) - 1)}초)에서 점수판을 찾지 못했다.", "구간과 계획의 점수판 자리를 확인한다")
        first, last = max(shown, key=lambda s: s[1] - s[0])
        if last >= len(frames):
            unseen(f"받은 마지막 프레임({at(len(frames) - 1)}초)까지 점수판이 보여, 점수판이 진 때를 보지 못했다.")
        k = last - FPS // 2
        if k < first:
            unseen(f"점수판이 보인 구간({at(first)}~{at(last)}초)이 0.5초보다 짧아, 최종 점수의 본을 뜰 장면(점수판이 지기 0.5초 전)이 없다.")
        above = spans(alike(timed(uy, uw, uh, min(length, last / FPS)), up) > UP_SAME)
        digits = frames[:, :, pw // 2 - hole // 2:pw // 2 + hole // 2]
        found = [s for s in spans(alike(digits, digits[k]) > DIGITS_SAME, gap=2) if s[0] <= k < s[1]]
        if not found:
            unseen(f"점수판이 지기 0.5초 전({at(k)}초)의 숫자와 같은 프레임이 이어지지 않아, 최종 점수가 떠 있는 구간을 찾지 못했다.",
                   "구간과 결과 화면을 확인한다")
        a, b = found[0]
        if a == 0:
            unseen(f"받은 첫 프레임({at(0)}초)부터 최종 점수가 떠 있어, 최종 점수가 뜬 때를 보지 못했다.")
        x, y = at(a), at(b)
        row = {"id": p["id"], "gear_up": at(above[0][0]) if above else None, "plate": [at(first), at(last)], "final": [x, y],
               "press": round((x + y) / 2, 2), "press_moved": [round(v, 2) for v in (x + .25, y - .55, y - .25, y + .3)]}
        report.append(row)
        line = lambda name, when: "\t".join([name, p["position"], plan["video"], str(p["start"]), str(p["end"]), f"{when:.2f}", str(p["expected"]), "", "", "", "", "0"])
        cases.append(line(p["id"], row["press"]))
        press += [line(f"{p['id']}-p{n}", when) for n, when in enumerate(row["press_moved"], 1)]
        print(json.dumps(row, ensure_ascii=False))
    out.mkdir(parents=True, exist_ok=True)
    (out / "times.json").write_text(json.dumps(report, ensure_ascii=False, indent=1), encoding="utf-8")
    (out / "cases.tsv").write_text("\n".join(cases) + "\n", encoding="utf-8", newline="\n")
    (out / "cases-press.tsv").write_text("\n".join(press) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
