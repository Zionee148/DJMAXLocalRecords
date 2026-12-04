"""새 기어의 녹화(LEFT·CENTER)에서 판독기 학습 자료를 만든다. RIGHT 는 만들지 않는다(처음 보는 자료로 남긴다).

270개의 학습 자료 도구(build_dataset → build_wide → build_full_train, 초기 학습 라벨)는 270개의 설정에 묶여 있어 새 녹화에는 그대로 쓸 수 없다.
여기서는 그 도구들이 만드는 것과 같은 종류의 조각을 새 녹화에서 한 번에 만든다. 라벨을 얻는 규칙은 그 도구들의 것을 그대로 쓴다.

라벨:
  - 통과한 프레임   : 모듈이 읽은 값이 규칙을 통과한 프레임은 그 값 (new_gear 의 채점이 남긴 keep. score_rules.verify_sequence)
  - 사이에 낀 프레임 : 앞뒤가 같은 값으로 통과한 프레임은 그 값 (build_full_train 과 같다). 연출·가려짐으로 가른 프레임과 빈 화면은 뺀다
  - 고정 전의 프레임 : 고정한 자리를 Python 판독기로 읽은 값이 규칙을 통과한 것 (new_gear 의 fkeep. 기준 영역 조각과 넓이를 달리한 조각에만 쓴다)
  - 직접 읽은 라벨   : --seeds 의 CSV(case, frame(1부터), value). 산식으로 나올 수 있는 값이고, 앞뒤로 가장 가까운 통과 값 사이에 있고,
                     그 값들과의 증가폭이 판정의 합으로 설명되는 것만 쓴다 (build_seed_full 과 같은 검사)
  그 밖의 프레임에는 라벨을 붙이지 않는다.

조각 (kinds):
  0  0.5초마다의 프레임, 기준 영역(모듈이 고정한 영역들을 모두 덮는 네모) + 여백            (build_dataset.cut 과 같은 모양)
  1  같은 프레임을 넓이를 달리해 다시 자른 것 두 장                                          (train_wide.variants 와 같은 흔들기)
  2  같은 프레임을 그 시각에 모듈이 쓰던 영역으로, 네 변을 3화소까지 흔들어 자른 것 두 장      (train_wide.located 와 같은 흔들기)
  3  모든 프레임에서: 통과한 프레임 8장에 1장과 사이에 낀 프레임을, 그 시각에 모듈이 쓰던 영역 그대로  (모듈이 판독기에 넣는 조각)
  9  직접 읽은 라벨의 프레임과 그림이 같은 이웃(앞뒤 두 장)을, 그 시각에 모듈이 쓰던 영역 그대로  (train_wide 가 초기 학습 라벨 반복 수만큼 넣는다)
화면 맨 아래 밖으로 나가는 줄은 모듈처럼 마지막 줄로 채운다(build_dataset.fill_below).

실행: .venv\\Scripts\\python.exe -m detector.new_gear_train <사례 표.tsv> <run 결과 폴더> <new_gear 채점 폴더> <출력 폴더> [--seeds 직접 읽은 라벨.csv]
출력: <출력 폴더>\\<사례>.npz (images, labels, frames, kinds), <사례 표 이름>.summary.json
      출력 폴더에는 새 기어들의 파일을 함께 둔다(train_wide 의 아홉째 인자가 그 폴더의 *.npz 를 모두 넣는다).
"""
import csv
import json
import sys
from pathlib import Path

import cv2
import numpy as np

from .build_dataset import MARGIN_X, MARGIN_Y, fill_below, letterbox, low_priority
from .fever import VIDEO_FPS
from .new_gear import frames, read_bin, read_cases
from .score_rules import lattice_m, step_ok
from .selftrain import BLANK_STD, TRAIN_POS, notes_of
from .train_wide import EXTRA_MAX, LOCATED_SHAKE, LOCATED_VARIANTS, VARIANTS

WIDE_X, WIDE_Y = 64, 20        # build_wide 와 같다
HALF = 30                      # 0.5초 = 프레임 30장
EVERY = 8                      # 통과한 프레임은 8장에 1장 (build_full_train)
SAME = 3.0                     # 이웃 프레임과의 밝기 차이(평균)가 이보다 작으면 같은 그림 (build_seed_full)
SCREEN = 1080


def crop(wide: np.ndarray, origin: tuple[int, int], xa: int, ya: int, xb: int, yb: int):
    """화면 좌표의 네모를 넓은 조각에서 자른다. 왼쪽·위·오른쪽 밖은 잘라 내고, 화면 맨 아래 밖은 마지막 줄로 채운다."""
    ox, oy = origin
    h, w = wide.shape[:2]
    part = wide[max(0, ya - oy):min(h, yb - oy), max(0, xa - ox):min(w, xb - ox)]
    return fill_below(part, yb - SCREEN) if oy + h >= SCREEN else part


def read_seeds(path: Path | None) -> dict[str, dict[int, int]]:
    out: dict[str, dict[int, int]] = {}
    if path is not None:
        with open(path, encoding="utf-8") as f:
            for r in csv.DictReader(f):
                out.setdefault(r["case"], {})[int(r["frame"]) - 1] = int(r["value"])
    return out


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    table, source, graded, out = Path(args[0]), Path(args[1]), Path(args[2]), Path(args[3])
    seeds = read_seeds(Path(sys.argv[sys.argv.index("--seeds") + 1]) if "--seeds" in sys.argv else None)
    low_priority()
    out.mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(0)
    rows = []
    for case in read_cases(table):
        cid = case["id"]
        if case["position"] not in TRAIN_POS:
            continue
        info = json.loads((source / f"{cid}.info.json").read_text(encoding="utf-8"))
        z, g = read_bin(source / f"{cid}.bin"), np.load(graded / f"{cid}.npz")
        n, notes = len(z["values"]), notes_of(cid)
        steps = [(float(s[0]), [float(v) for v in s[1:5]]) for s in info["steps"]]
        boxes = np.array([a for _, a in steps])
        area = (int(np.floor(boxes[:, 0].min())), int(np.floor(boxes[:, 1].min())), int(np.ceil(boxes[:, 2].max())), int(np.ceil(boxes[:, 3].max())))
        origin = (max(0, area[0] - WIDE_X), max(0, area[1] - WIDE_Y))
        wide = frames(case, (origin[0], origin[1], min(1920, area[2] + WIDE_X), min(SCREEN, area[3] + WIDE_Y)))
        if len(wide) != n:
            raise RuntimeError(f"{cid}: 모듈이 읽은 프레임 {n}장, 뽑은 프레임 {len(wide)}장")

        raw, keep, locked = g["raw"], g["keep"].astype(bool), z["locked"]
        blank = z["contrast"] < BLANK_STD
        order = np.arange(n)
        before = np.maximum.accumulate(np.where(keep, order, -1)); after = np.minimum.accumulate(np.where(keep, order, n)[::-1])[::-1]
        labels = {int(i): int(raw[i]) for i in np.where(keep)[0]}
        between = []
        for i in np.where(locked & ~keep & ~blank & ~g["fever"] & ~g["covered"])[0]:
            if before[i] >= 0 and after[i] < n and raw[before[i]] == raw[after[i]]:
                labels[int(i)] = int(raw[before[i]]); between.append(int(i))
        early = {int(i): int(g["fraw"][i]) for i in np.where(~locked & g["fkeep"].astype(bool))[0]}

        def at_time(i: int):
            """프레임 i 때 모듈이 쓰던 영역 (없으면 None)."""
            t = i / VIDEO_FPS
            return next((a for s, a in reversed(steps) if s <= t + 1e-9), None)

        def exact(i: int):
            a = at_time(i)
            return crop(wide[i], origin, int(round(a[0])) - MARGIN_X, int(round(a[1])) - MARGIN_Y, int(round(a[2])) + MARGIN_X, int(round(a[3])) + MARGIN_Y)

        images, values, where, kinds = [], [], [], []

        def add(part, value: int, i: int, kind: int):
            if part.shape[0] >= 16 and part.shape[1] >= 16:
                images.append(letterbox(np.ascontiguousarray(part))[0]); values.append(value); where.append(i); kinds.append(kind)

        for i in range(0, n, HALF):
            value = labels.get(i, early.get(i))
            if value is None:
                continue
            add(crop(wide[i], origin, area[0] - MARGIN_X, area[1] - MARGIN_Y, area[2] + MARGIN_X, area[3] + MARGIN_Y), value, i, 0)
            for _ in range(VARIANTS):
                left = 0 if rng.random() < 0.3 else int(rng.integers(0, EXTRA_MAX + 1))
                right = 0 if rng.random() < 0.3 else int(rng.integers(0, EXTRA_MAX + 1))
                up, down = int(rng.integers(-3, 11)), int(rng.integers(-3, 11))
                add(crop(wide[i], origin, area[0] - MARGIN_X - left, area[1] - MARGIN_Y - up, area[2] + MARGIN_X + right, area[3] + MARGIN_Y + down), value, i, 1)
            if i in labels and locked[i] and at_time(i) is not None:
                a = at_time(i)
                for _ in range(LOCATED_VARIANTS):
                    move = rng.integers(-LOCATED_SHAKE, LOCATED_SHAKE + 1, 4)
                    add(crop(wide[i], origin, int(round(a[0])) - MARGIN_X + int(move[0]), int(round(a[1])) - MARGIN_Y + int(move[1]),
                             int(round(a[2])) + MARGIN_X + int(move[2]), int(round(a[3])) + MARGIN_Y + int(move[3])), value, i, 2)
        passed = [int(i) for i in np.where(keep & locked)[0][::EVERY]]
        for i in sorted(set(passed) | set(between)):
            if at_time(i) is not None:
                add(exact(i), labels[i], i, 3)

        good, dropped, extra = {}, 0, 0
        for i, v in sorted(seeds.get(cid, {}).items()):
            a = int(raw[before[i]]) if before[i] >= 0 else None
            b = int(raw[after[i]]) if after[i] < n else None
            mv = lattice_m(v, notes)
            ok = mv is not None and a is not None and b is not None and a <= v <= b and locked[i] and at_time(i) is not None \
                and (v == a or step_ok(mv - lattice_m(a, notes))) and (v == b or step_ok(lattice_m(b, notes) - mv))
            if ok:
                good[i] = v
            else:
                dropped += 1; print(f"  탈락: {cid} #{i + 1} {v} (앞뒤 {a} .. {b})")
        for i, v in good.items():
            base = cv2.cvtColor(np.ascontiguousarray(exact(i)), cv2.COLOR_BGR2GRAY).astype(np.float32)
            for j in range(i - 2, i + 3):
                if j < 0 or j >= n or (j != i and (j in good or at_time(j) != at_time(i))):
                    continue
                part = exact(j)
                if j != i:
                    if float(np.abs(cv2.cvtColor(np.ascontiguousarray(part), cv2.COLOR_BGR2GRAY).astype(np.float32) - base).mean()) >= SAME:
                        continue
                    extra += 1
                add(part, v, j, 9)

        kinds_array = np.array(kinds, np.uint8)
        np.savez_compressed(out / f"{cid}.npz", images=np.stack(images), labels=np.array(values, np.int32), frames=np.array(where, np.int32) + 1, kinds=kinds_array)
        row = {"사례": cid, "프레임": n, "기준 영역": list(area), "통과한 프레임": int(keep.sum()), "사이에 낀 프레임": len(between), "고정 전 라벨": len(early),
               "기준 영역 조각": int((kinds_array == 0).sum()), "넓이를 달리한 조각": int((kinds_array == 1).sum()), "찾은 자리 조각": int((kinds_array == 2).sum()),
               "모든 프레임에서 고른 조각": int((kinds_array == 3).sum()), "직접 읽은 라벨": len(good), "탈락": dropped, "그림이 같은 이웃": extra,
               "직접 읽은 라벨 조각": int((kinds_array == 9).sum()), "합계": len(images)}
        rows.append(row)
        print(" | ".join(f"{k} {v}" for k, v in row.items()), flush=True)
        del wide
    (out / f"{table.stem}.summary.json").write_text(json.dumps(rows, ensure_ascii=False, indent=1), encoding="utf-8")


if __name__ == "__main__":
    main()
