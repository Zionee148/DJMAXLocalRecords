"""새 기어 녹화에서 판마다의 시각을 모듈 없이 잰다: 기어가 뜬 때, 점수판이 보이는 구간, 최종 점수가 떠 있는 구간, 거기서 정한 키 시각.

점수판 테두리(가운데의 숫자 자리는 뺀다)와 기어 위쪽 테두리의 그림을 한 장면에서 떠서, 프레임마다 얼마나 닮았는지(상관)로 가린다.
최종 점수 구간은 점수판이 지기 0.5초 전의 숫자 그림과 같은 프레임이 이어지는 동안이다. 숫자를 읽지 않으므로 값은 결과 화면에서 따로 확인한다.
키 시각은 모듈을 돌리기 전에 여기서 정한다: 구간의 가운데 하나(사례 표)와 옮긴 넷(뜬 뒤 0.25초, 지기 0.55초 전, 지기 0.25초 전, 진 뒤 0.3초).
잴 영상은 60fps 고정 간격이어야 한다: 프레임 번호를 60으로 나눠 시각으로 쓰고, 구간을 가리는 길이도 60fps 의 프레임 수로 정해 두었다.
다른 간격의 영상이면 시각이 틀어지므로 아무것도 쓰지 않고 멈춘다.

실행: .venv\\Scripts\\python.exe -m detector.gear_times <계획.json> <출력 폴더>
계획.json: {"template": {"video": 본을 뜰 영상, "plate_at": 초, "up_at": 초, "x": 그 판의 가운데 x},
           "plate": [y, 너비, 높이, 숫자 자리의 너비], "up": [y, 너비, 높이],
           "video": 잴 영상, "plays": [{"id", "position", "x": 가운데 x, "start", "end", "expected", "notes"}]}
출력: <출력 폴더>\\times.json, cases.tsv, cases-press.tsv (ModuleCheck 와 detector.new_gear 가 읽는 사례 표)
"""
import json
import subprocess
import sys
from pathlib import Path

import numpy as np

FPS = 60
PLATE_SAME, UP_SAME, DIGITS_SAME = 0.9, 0.8, 0.985
GAP = 0.2          # 점수판이 이보다 짧게 끊긴 것(노트 효과가 덮음)은 이어진 것으로 본다 (초)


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
    cmd = ["ffmpeg", "-hide_banner", "-loglevel", "error", "-threads", "2", "-ss", str(start), "-i", video, "-t", str(length), "-an",
           "-vf", f"format=gray,crop={w}:{h}:{x - w // 2}:{y}:exact=1", "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "gray", "-"]
    return np.frombuffer(subprocess.run(cmd, stdout=subprocess.PIPE, check=True).stdout, np.uint8).reshape(-1, h, w).astype(np.float32)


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
    rates = frame_rates(plan["video"])
    if len(rates) != 2 or any(abs(r - FPS) > 0.01 for r in rates):
        sys.exit(f"잴 영상이 {FPS}fps 고정 간격이 아니다(표시·평균 프레임률 {rates}): {plan['video']}\n"
                 f"프레임 번호를 {FPS} 으로 나눠 시각으로 쓰므로 이 영상으로는 시각이 틀어진다. 아무것도 쓰지 않았다.")
    out = Path(sys.argv[2]); out.mkdir(parents=True, exist_ok=True)
    t, (py, pw, ph, hole), (uy, uw, uh) = plan["template"], plan["plate"], plan["up"]
    side = np.ones(pw, bool); side[pw // 2 - hole // 2:pw // 2 + hole // 2] = False
    plate = grab(t["video"], t["x"], py, pw, ph, t["plate_at"], 0.1)[0][:, side]
    up = grab(t["video"], t["x"], uy, uw, uh, t["up_at"], 0.1)[0]
    report, cases, press = [], [], []
    for p in plan["plays"]:
        start, length = p["start"], p["end"] - p["start"]
        frames = grab(plan["video"], p["x"], py, pw, ph, start, length)
        shown = spans(alike(frames[:, :, side], plate) > PLATE_SAME, gap=int(GAP * FPS))
        first, last = max(shown, key=lambda s: s[1] - s[0])
        above = spans(alike(grab(plan["video"], p["x"], uy, uw, uh, start, min(length, last / FPS)), up) > UP_SAME)
        digits = frames[:, :, pw // 2 - hole // 2:pw // 2 + hole // 2]
        k = last - FPS // 2
        a, b = next(s for s in spans(alike(digits, digits[k]) > DIGITS_SAME, gap=2) if s[0] <= k < s[1])
        at = lambda n: round(start + n / FPS, 2)
        x, y = at(a), at(b)
        row = {"id": p["id"], "gear_up": at(above[0][0]) if above else None, "plate": [at(first), at(last)], "final": [x, y],
               "press": round((x + y) / 2, 2), "press_moved": [round(v, 2) for v in (x + .25, y - .55, y - .25, y + .3)]}
        report.append(row)
        line = lambda name, when: "\t".join([name, p["position"], plan["video"], str(p["start"]), str(p["end"]), f"{when:.2f}", str(p["expected"]), "", "", "", "", "0"])
        cases.append(line(p["id"], row["press"]))
        press += [line(f"{p['id']}-p{n}", when) for n, when in enumerate(row["press_moved"], 1)]
        print(json.dumps(row, ensure_ascii=False))
    (out / "times.json").write_text(json.dumps(report, ensure_ascii=False, indent=1), encoding="utf-8")
    (out / "cases.tsv").write_text("\n".join(cases) + "\n", encoding="utf-8", newline="\n")
    (out / "cases-press.tsv").write_text("\n".join(press) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
