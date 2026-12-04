"""녹화에서 HUD RATE 검사(앱의 --hud-rate-check)의 표본을 만들고, 그 결과를 요약한다.

--hud-rate-check 는 <폴더>\\labels.json 과 <폴더>\\<이름>\\f###.png (290x880 조각)를 받아, 조각을 빈 1920x1080 의 (190, 200)에 놓고
LEFT 자리로 RATE 를 읽는다. 이름 하나에 판독기 하나를 쓰므로(처음에 RATE 자리를 찾아 고정하고 그 뒤로는 그 자리만 읽는다) 앱이 한 판을 읽는 것과 같다.
여기서는 녹화의 한 판을 일정한 간격으로 잘라 그 모양으로 만든다. CENTER·RIGHT 는 가로로 640·1280 을 옮겨 자른다(앱의 IntegratedUiChecks 와 같다).

정답 라벨은 없다. labels.json 의 기대 값은 모두 -1 로 두고(검사의 correct 는 쓰지 않는다), 읽은 값을 report 가 만드는 그림으로 눈으로 대조한다.
RATE 는 조금씩만 바뀌므로, 앞뒤 값에서 크게 벗어난 값은 따로 뽑아 보여 준다.

실행: .venv\\Scripts\\python.exe tools\\hud_rate_video.py make <사례 표.tsv> <만들 폴더> --from 이름=영상 시각,… [--fps 5]
        (사례 표는 dotnet\\ModuleCheck 의 것과 같은 모양. --from: 자르기 시작할 영상 시각. 끝은 사례 표의 키 시각)
      <개인 기록이 없는 폴더에 복사한 Debug 빌드>\\DJMAXLocalRecords.exe --hud-rate-check <만들 폴더> <결과.json>
      .venv\\Scripts\\python.exe tools\\hud_rate_video.py report <만든 폴더> <결과.json> [--every 5] [--jump 0.3]
출력(report): <만든 폴더>\\report.tsv, <이름>-읽은값.png(--every 장마다 하나), <이름>-살펴볼것.png(못 읽음·튄 값)
"""
import json
import shutil
import subprocess
import sys
from pathlib import Path

import cv2
import numpy as np

SHIFT = {"LEFT": 0, "CENTER": 640, "RIGHT": 1280}
X0, Y0, W, H = 190, 200, 290, 880


def option(name: str, default: str) -> str:
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default


def make():
    table, out = Path(sys.argv[2]), Path(sys.argv[3])
    fps = float(option("--fps", "5"))
    begin = {k: float(v) for k, v in (p.split("=") for p in option("--from", "").split(",") if p)}
    labels, times = {}, {}
    for line in table.read_text(encoding="utf-8").splitlines():
        c = line.split("\t")
        if len(c) < 7 or not c[0]:
            continue
        name, position, video, press = c[0], c[1], c[2], float(c[5])
        start = begin.get(name, float(c[3]))
        folder = out / name
        if folder.exists():
            shutil.rmtree(folder)
        folder.mkdir(parents=True)
        command = [shutil.which("ffmpeg") or "ffmpeg", "-hide_banner", "-loglevel", "error", "-ss", str(start), "-i", video, "-t", str(press - start), "-an",
                   "-vf", f"fps={fps},crop={W}:{H}:{X0 + SHIFT[position]}:{Y0}:exact=1", str(folder / "f%03d.png")]
        subprocess.run(command, check=True)
        count = len(list(folder.glob("f*.png")))
        labels[name] = {str(k): -1 for k in range(1, count + 1)}
        times[name] = {"start": start, "fps": fps, "position": position}
        print(f"{name}: {count}장 ({start}~{press}초, 초당 {fps}장)")
    (out / "labels.json").write_text(json.dumps(labels), encoding="utf-8")
    (out / "times.json").write_text(json.dumps(times), encoding="utf-8")


def report():
    folder, result = Path(sys.argv[2]), Path(sys.argv[3])
    every, jump = int(option("--every", "5")), float(option("--jump", "0.3"))
    times = json.loads((folder / "times.json").read_text(encoding="utf-8"))
    rows = json.loads(result.read_text(encoding="utf-8-sig"))["results"]
    lines = ["이름\t번호\t영상 시각\t읽은 값\t자리\t걸린 ms\t살펴볼 까닭"]
    for name, info in times.items():
        mine = [r for r in rows if r["id"] == name]
        values = [None if r["actual"] is None else float(r["actual"]) for r in mine]
        areas = [r["area"] for r in mine]
        seen = [v for v in values if v is not None]
        # 앞뒤 값에서 벗어난 값: 앞뒤 세 개씩의 가운데 값과 jump 넘게 다르다
        odd = []
        for k, v in enumerate(values):
            near = [x for x in values[max(0, k - 3):k] + values[k + 1:k + 4] if x is not None]
            why = ""
            if v is None:
                why = "못 읽음"
            elif near and abs(v - float(np.median(near))) > jump:
                why = f"앞뒤 가운데 값 {np.median(near):.2f} 와 다름"
            odd.append(why)
            at = info["start"] + k / info["fps"]
            a = areas[k]
            lines.append(f"{name}\t{k + 1}\t{at:.2f}\t{'' if v is None else f'{v:.2f}'}\t{'' if not a else '{X},{Y},{Width},{Height}'.format(**a)}\t{mine[k]['ms']:.0f}\t{why}")
        first = next((k for k, v in enumerate(values) if v is not None), None)
        spots = sorted({"{X},{Y},{Width},{Height}".format(**a) for a in areas if a})
        print(f"{name}: 표본 {len(values)}장, 읽음 {len(seen)}, 못 읽음 {len(values) - len(seen)}"
              f"(첫 판독 전 {first if first is not None else len(values)}, 그 뒤 {sum(v is None for v in values[first or 0:]) if first is not None else 0}), "
              f"튄 값 {sum(bool(w) and w != '못 읽음' for w in odd)} | 값 {min(seen, default=0):.2f}~{max(seen, default=0):.2f}, 마지막 {seen[-1] if seen else ''} | 고정한 자리 {spots} "
              f"| 판독 ms 가운데 {np.median([r['ms'] for r in mine]):.0f}")

        def tile(k: int, wide: bool):
            image = cv2.imdecode(np.fromfile(str(folder / name / f"f{k + 1:03d}.png"), np.uint8), cv2.IMREAD_COLOR)
            a = areas[k] or next((x for x in areas if x), None)
            if a is None:
                piece = image[80:200, 0:W]                                   # 자리를 못 찾았으면 RATE 가 있을 법한 위쪽을 넓게
            else:
                x, y = a["X"] - X0, a["Y"] - Y0
                piece = image[max(0, y - 30):y + a["Height"] + 50, max(0, x - 70):x + a["Width"] + 30] if wide else image[max(0, y - 6):y + a["Height"] + 6, max(0, x - 70):x + a["Width"] + 30]
            piece = cv2.resize(piece, (356, 208 if wide or areas[k] is None and not any(areas) else 72), interpolation=cv2.INTER_CUBIC)
            head = np.zeros((22, 356, 3), np.uint8)
            text = "-" if values[k] is None else f"{values[k]:.2f}"
            cv2.putText(head, f"#{k + 1} {info['start'] + k / info['fps']:.1f}s read {text}", (3, 16), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (0, 255, 255), 1, cv2.LINE_AA)
            return np.vstack([head, piece])

        def sheet(picks: list[int], tag: str, wide: bool):
            if not picks:
                return
            tiles = [tile(k, wide) for k in picks]
            while len(tiles) % 6:
                tiles.append(np.zeros_like(tiles[0]))
            grid = np.vstack([np.hstack(tiles[k:k + 6]) for k in range(0, len(tiles), 6)])
            cv2.imencode(".png", grid)[1].tofile(str(folder / f"{name}-{tag}.png"))

        sheet(list(range(0, len(values), every)), "읽은값", False)       # RATE 줄만 좁게 (값을 눈으로 대조한다)
        sheet([k for k, w in enumerate(odd) if w][:60], "살펴볼것", True)   # 둘레까지 넓게 (무엇이 겹쳤는지 본다)
    (folder / "report.tsv").write_text("\n".join(lines) + "\n", encoding="utf-8")


if __name__ == "__main__":
    {"make": make, "report": report}[sys.argv[1]]()
