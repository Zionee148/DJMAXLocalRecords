"""새 기어의 녹화를 지금 모듈로 읽은 결과(dotnet\\ModuleCheck 의 run)를 통과 기준대로 채점한다. 270개와는 다른 묶음이다.

270개의 채점 도구(import_net → fever → final_report)는 270개의 설정(all270.json, 기준 영역, 추출 목록)에 묶여 있어
새 녹화에는 그대로 쓸 수 없다. 여기서는 그 도구들의 규칙을 그대로 불러 쓴다(값을 바꾸지 않는다):
  - 규칙 통과: score_rules.verify_sequence          - 플레이 구간: full_summary.play_window
  - 연출 구간: fever.find_fever                      - 가려짐: fever.judge_visibility 와 fever.main 의 식(covered_of 로 옮김)
  - 정상 프레임: 플레이 구간 안, 연출 구간 밖, 가려지지 않음 (fever.normal_frames 와 같다)

270개의 집계가 세지 않던 것 하나를 더 센다: 틀리게 읽은 프레임.
  규칙을 통과한 값은 줄지 않으므로, 어떤 프레임의 참값은 [그 앞의 통과 값, 그 뒤의 통과 값] 안에 있다.
  확신 있게 읽었는데 규칙에 걸린 값을 "틀리게 읽음"으로 세고, 그 범위 밖인지, 맨 앞자리만 다른지를 가른다.
  규칙을 통과한 값이 틀렸는지는 정답 없이 알 수 없다. 대신 점수 자리를 고정해 놓고 Python 판독기로 한 번 더 읽어(자르는 자리가 다르다)
  둘이 다르게 읽은 통과 프레임을 센다.

점수 자리: 모듈이 고정한 영역들(info.json 의 steps)을 모두 덮는 네모에 여백(MARGIN_X, MARGIN_Y)을 둔 것.
시각: 프레임 번호 ÷ 60 (사례 구간의 시작부터. ModuleCheck 의 run 과 같은 ffmpeg 방식으로 뽑는다).

실행: .venv\\Scripts\\python.exe -m detector.new_gear <사례 표.tsv> <run 결과 폴더> <출력 폴더> [--reader v17] [--play 이름=영상 시각,…] [--notes 이름=노트 수,…] [--sheets]
      --play: 기어가 화면에 뜬 때(영상 시각, 초). 고정 시간을 그때부터로도 적는다.
      --notes: 사례의 노트 수(결과 화면의 판정 수를 모두 더한 값). 적지 않은 사례는 selftrain.notes_of 의 값을 쓴다.
      --sheets: 못 읽은 정상 프레임, 틀리게 읽은 프레임, 연출·가려짐으로 뺀 프레임의 넓은 그림을 출력 폴더에 만든다.
출력: <출력 폴더>\\result.json, result.tsv, <사례>.npz (프레임별 값과 가름), <사례>-*.png
"""
import json
import shutil
import subprocess
import sys
from pathlib import Path

import cv2
import numpy as np
import torch

from .build_dataset import MARGIN_X, MARGIN_Y, letterbox
from .fever import (BLURRY_TEMPLATES, HIGH, LOWEST_RATIO, ONE_DIGIT_DROP, VIDEO_FPS, WHITE_OUT, WHITE_SPREAD, WHOLE_ROW_RATIO,
                    episodes, find_fever, judge_visibility)
from .full_summary import play_window
from .model import decode
from .score_frames import READ_CONF
from .score_rules import MAX_SCORE, on_lattice, verify_sequence
from .selftrain import BLANK_STD, DEVICE, load_model, notes_of, to_tensor

WIDE_X, WIDE_UP = 48, 56       # 그림으로 볼 때 점수 자리 둘레에 더 보는 폭 (화소)


def read_cases(path: Path) -> list[dict]:
    out = []
    for line in path.read_text(encoding="utf-8").splitlines():
        c = line.split("\t")
        if len(c) >= 7 and c[0]:
            out.append({"id": c[0], "position": c[1], "video": c[2], "start": float(c[3]), "end": float(c[4]), "press": float(c[5]), "expected": int(c[6])})
    return out


def read_bin(path: Path) -> dict:
    """ModuleCheck run 의 프레임별 결과 (형식은 import_net 과 같다)."""
    raw = path.read_bytes()
    n = int(np.frombuffer(raw, "<i4", 1)[0]); at = 4
    values = np.frombuffer(raw, "<i4", n, at); at += 4 * n
    conf = np.frombuffer(raw, "<f4", n, at); at += 4 * n
    contrast = np.frombuffer(raw, "<f4", n, at); at += 4 * n
    locked = np.frombuffer(raw, np.uint8, n, at).astype(bool); at += n
    second = np.frombuffer(raw, np.uint8, n, at).astype(bool); at += n
    texts = np.array([raw[at + 8 * i:at + 8 * i + 8].decode("ascii").strip() for i in range(n)])
    return {"values": values, "conf": conf, "contrast": contrast, "locked": locked, "second": second, "texts": texts}


def frames(case: dict, box: tuple[int, int, int, int]) -> np.ndarray:
    """사례 구간의 모든 프레임에서 box(x0, y0, x1, y1)를 잘라 (n, h, w, 3) BGR 로 돌려준다."""
    x0, y0, x1, y1 = box
    w, h = x1 - x0, y1 - y0
    command = [shutil.which("ffmpeg") or "ffmpeg", "-hide_banner", "-loglevel", "error", "-ss", str(case["start"]), "-i", case["video"],
               "-t", str(case["end"] - case["start"]), "-an", "-vf", f"format=rgb24,crop={w}:{h}:{x0}:{y0}:exact=1",
               "-fps_mode", "passthrough", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"]
    data = subprocess.run(command, stdout=subprocess.PIPE, check=True).stdout
    return np.ascontiguousarray(np.frombuffer(data, np.uint8).reshape(-1, h, w, 3)[:, :, :, ::-1])


@torch.no_grad()
def read_fixed(parts: np.ndarray, reader):
    """고정한 자리를 Python 판독기로 읽는다 (full_frames.read_case 와 같은 방식)."""
    values, conf, texts, contrast = [], [], [], []
    for a in range(0, len(parts), 512):
        images = []
        for part in parts[a:a + 512]:
            image, std = letterbox(part)
            images.append(image); contrast.append(std)
        v, c, t = decode(reader(to_tensor(np.stack(images)).to(DEVICE)).cpu())
        values.extend(v); conf.extend(c); texts.extend(t)
    return np.array(values), np.array(conf, np.float32), np.array(texts), np.array(contrast, np.float32)


def covered_of(fever, unread, change, seen, middle, flat, white, info):
    """fever.main 의 가려짐 식 그대로."""
    judged = (fever | unread) & ~np.isnan(seen)
    usual_mid = info[4] if info else 1.0
    covered = judged & (((middle - seen) >= ONE_DIGIT_DROP) | (middle < usual_mid * WHOLE_ROW_RATIO)
                        | (seen < (info[1] if info else 1.0) * LOWEST_RATIO)
                        | ((white >= WHITE_OUT) & (flat < WHITE_SPREAD)))
    blurry = info is None or info[1] < BLURRY_TEMPLATES
    if blurry:
        covered = fever & (change >= HIGH)
    return covered, blurry


def is_subsequence(short: str, long: str) -> bool:
    it = iter(long)
    return all(ch in it for ch in short)


def kind_of_miss(text: str, before: int, after: int, notes: int) -> tuple[str, bool]:
    """틀리게 읽은 글자가 참값과 어떻게 다른가. 돌려주는 값: (종류, 다른 자리의 참 숫자가 모두 1 인가).

    참값은 모른다. 다만 [앞의 통과 값, 뒤의 통과 값] 안의 격자 값 가운데 하나다. 그 후보들 가운데 읽은 글자와 가장 가까운 것으로 가른다:
    맨 앞자리만 다른 후보가 있으면 "맨 앞자리만", 앞자리가 아닌 한 자리만 다른 후보가 있으면 "한 자리",
    후보에서 숫자 한두 개를 빼면 읽은 글자가 되면 "자리 빠짐", 읽은 글자에서 한두 개를 빼면 후보가 되면 "자리 늘어남", 그 밖은 "그 밖".
    범위가 넓으면(연출로 오래 못 읽은 틈) 후보가 많아 우연히 맞는 것이 섞인다: 종류는 어림이다.
    """
    lo, hi = (before if before > 0 else 0), (after if after > 0 else MAX_SCORE)
    den = notes * 100
    candidates = sorted({str((m * MAX_SCORE) // den) for m in range((lo * den) // MAX_SCORE, (hi * den) // MAX_SCORE + 2) if lo <= (m * MAX_SCORE) // den <= hi})
    same = [t for t in candidates if len(t) == len(text)]
    for t in same:
        if t[0] != text[0] and t[1:] == text[1:]:
            return "맨 앞자리만", t[0] == "1"
    for t in same:
        diff = [k for k in range(len(t)) if t[k] != text[k]]
        if len(diff) == 1:
            return "한 자리", t[diff[0]] == "1"
    for t in candidates:
        if 1 <= len(t) - len(text) <= 2 and is_subsequence(text, t):
            gone = list(t)
            for ch in text:
                gone.remove(ch)
            return "자리 빠짐", all(ch == "1" for ch in gone)
    for t in candidates:
        if 1 <= len(text) - len(t) <= 2 and is_subsequence(t, text):
            return "자리 늘어남", False
    return "그 밖", False


def sheet(path: Path, wide: np.ndarray, picks: list[int], labels: dict[int, str], start: float):
    """고른 프레임의 넓은 그림을 한 장으로 붙인다 (한 줄에 4장)."""
    if not picks:
        return
    tiles = []
    for i in picks:
        tile = cv2.resize(wide[i], None, fx=2, fy=2, interpolation=cv2.INTER_CUBIC)
        head = np.zeros((20, tile.shape[1], 3), np.uint8)
        cv2.putText(head, f"#{i + 1} {start + i / VIDEO_FPS:.2f}s {labels.get(i, '')}", (3, 14), cv2.FONT_HERSHEY_SIMPLEX, 0.4, (0, 255, 255), 1, cv2.LINE_AA)
        tiles.append(np.vstack([head, tile]))
    while len(tiles) % 4:
        tiles.append(np.zeros_like(tiles[0]))
    grid = np.vstack([np.hstack(tiles[k:k + 4]) for k in range(0, len(tiles), 4)])
    cv2.imencode(".png", grid)[1].tofile(str(path))


def spread(mask: np.ndarray, count: int) -> list[int]:
    idx = np.where(mask)[0]
    return [int(idx[k]) for k in sorted(set(np.linspace(0, len(idx) - 1, min(count, len(idx))).round().astype(int)))] if len(idx) else []


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    table, source, out = Path(args[0]), Path(args[1]), Path(args[2])
    run = sys.argv[sys.argv.index("--reader") + 1] if "--reader" in sys.argv else "v17"
    play = {}
    if "--play" in sys.argv:
        play = {k: float(v) for k, v in (p.split("=") for p in sys.argv[sys.argv.index("--play") + 1].split(","))}
    notes_by = {}
    if "--notes" in sys.argv:
        notes_by = {k: int(v) for k, v in (p.split("=") for p in sys.argv[sys.argv.index("--notes") + 1].split(","))}
    sheets = "--sheets" in sys.argv
    out.mkdir(parents=True, exist_ok=True)
    reader, _ = load_model(run); reader.eval()
    rows = []
    for case in read_cases(table):
        cid = case["id"]
        info = json.loads((source / f"{cid}.info.json").read_text(encoding="utf-8"))
        z = read_bin(source / f"{cid}.bin")
        n = len(z["values"])
        notes = notes_by.get(cid) or notes_of(cid)
        pts = (np.arange(n) / VIDEO_FPS).astype(np.float32)
        press = case["press"] - case["start"]
        row = {"사례": cid, "위치": case["position"], "프레임": n, "노트 수": notes, "고정": "예" if info["locked"] else "아니오"}
        if not info["locked"]:
            rows.append(row); continue
        steps = np.array([s[1:] for s in info["steps"]], np.float64)
        area = (int(np.floor(steps[:, 0].min())), int(np.floor(steps[:, 1].min())), int(np.ceil(steps[:, 2].max())), int(np.ceil(steps[:, 3].max())))
        box = (max(0, area[0] - MARGIN_X), max(0, area[1] - MARGIN_Y), min(1920, area[2] + MARGIN_X), min(1080, area[3] + MARGIN_Y))
        wide_box = (max(0, box[0] - WIDE_X), max(0, box[1] - WIDE_UP), min(1920, box[2] + WIDE_X), box[3])
        wide = frames(case, wide_box)
        if len(wide) != n:
            raise RuntimeError(f"{cid}: 모듈이 읽은 프레임 {n}장, 뽑은 프레임 {len(wide)}장")
        parts = wide[:, box[1] - wide_box[1]:, box[0] - wide_box[0]:box[2] - wide_box[0]]
        parts = [np.ascontiguousarray(p) for p in parts]
        grays = np.stack([cv2.cvtColor(p, cv2.COLOR_BGR2GRAY) for p in parts])

        # 모듈의 판독 (고정 뒤)
        raw = np.where(z["locked"] & (z["conf"] >= READ_CONF) & (z["contrast"] >= BLANK_STD) & (z["values"] > 0), z["values"], -1)
        keep = np.array(verify_sequence([int(v) for v in raw], notes), bool)
        zz = {"values": z["values"], "conf": z["conf"], "pts": pts, "press": np.float32(press)}
        start, stop = play_window(zz, raw, keep)
        inside = np.zeros(n, bool); inside[start:stop] = True

        # 자리를 고정해 Python 판독기로 읽은 것 (고정 전의 화면도 읽는다: 첫 점수가 뜬 때를 여기서 얻는다)
        fv, fc, ft, fstd = read_fixed(np.stack(parts), reader)
        fraw = np.where((fc >= READ_CONF) & (fstd >= BLANK_STD) & (fv > 0), fv, -1)
        fkeep = np.array(verify_sequence([int(v) for v in fraw], notes), bool)
        fz = {"values": fv, "conf": fc, "pts": pts, "press": np.float32(press)}
        fstart, _ = play_window(fz, fraw, fkeep) if fkeep.sum() >= 8 else (-1, -1)

        # 연출 구간과 가려짐 (fever.main 과 같은 차례)
        change, fever, still = find_fever(grays, start, stop)
        unread = inside & ~keep
        judge_visibility.flat = judge_visibility.white = None
        (seen, middle), usual = judge_visibility(parts, grays, fever, keep, raw, start, stop, reader, unread)
        flat = judge_visibility.flat if judge_visibility.flat is not None else np.full(n, np.nan, np.float32)
        white = judge_visibility.white if judge_visibility.white is not None else np.full(n, np.nan, np.float32)
        covered, blurry = covered_of(fever, unread, change, seen, middle, flat, white, usual)
        normal = inside & ~fever & ~covered

        # 프레임마다 앞뒤의 통과 값
        good = np.where(keep)[0]
        before = np.full(n, -1, np.int64); after = np.full(n, -1, np.int64)
        last = -1
        for i in range(n):
            if keep[i]:
                last = int(raw[i])
            before[i] = last
        last = -1
        for i in range(n - 1, -1, -1):
            if keep[i]:
                last = int(raw[i])
            after[i] = last
        wrong = inside & (raw > 0) & ~keep                       # 확신 있게 읽었는데 규칙에 걸림
        outside = wrong & ((raw < before) | ((after > 0) & (raw > after)))
        kinds = {int(i): kind_of_miss(str(z["texts"][i]), int(before[i]), int(after[i]), notes) for i in np.where(wrong)[0]}
        lead = np.zeros(n, bool); lead[[i for i, k in kinds.items() if k[0] == "맨 앞자리만"]] = True

        def tally(mask) -> str:
            got: dict[str, list[int]] = {}
            for i in np.where(mask & wrong)[0]:
                kind, one = kinds[int(i)]
                got.setdefault(kind, [0, 0]); got[kind][0] += 1; got[kind][1] += int(one)
            return ", ".join(f"{k} {v[0]}(참 숫자가 1: {v[1]})" for k, v in sorted(got.items(), key=lambda kv: -kv[1][0]))

        lead_list = [{"프레임": int(i) + 1, "영상 시각": round(case["start"] + int(i) / VIDEO_FPS, 2), "읽은 글자": str(z["texts"][i]), "확신도": round(float(z["conf"][i]), 2),
                      "앞의 통과 값": int(before[i]), "뒤의 통과 값": int(after[i]), "구분": "정상" if normal[i] else "연출·가려짐"} for i in np.where(lead)[0]]
        offgrid = np.array([bool(wrong[i]) and not on_lattice(int(raw[i]), notes) for i in range(n)])
        miss = inside & (raw < 0)                                 # 못 읽음(확신 없음·빈 화면)
        differ = inside & keep & (fraw > 0) & (fraw != raw)       # 통과 값인데 고정 자리 판독과 다름
        runs = episodes(fever)

        def count(mask):
            return int(mask.sum())

        lock_frame = int(np.argmax(z["locked"]))
        first_good = int(good[0]) if len(good) else -1
        row.update({
            "영역(모두 덮는 네모)": " ".join(str(v) for v in area), "영역 바뀜": len(info["steps"]) - 1,
            "고정 시각(구간 시작부터, 초)": round(float(info["lockAt"]), 2), "고정 시각(영상)": round(case["start"] + float(info["lockAt"]), 2),
            "기어가 뜬 때부터(초)": round(case["start"] + float(info["lockAt"]) - play[cid], 2) if cid in play else "",
            "첫 점수(영상, 고정 자리 판독)": round(case["start"] + fstart / VIDEO_FPS, 2) if fstart >= 0 else "",
            "첫 점수 뒤(초)": round(float(info["lockAt"]) - fstart / VIDEO_FPS, 2) if fstart >= 0 else "",
            "고정 전 프레임": lock_frame, "첫 통과 값(영상)": round(case["start"] + first_good / VIDEO_FPS, 2),
            "플레이 구간(프레임)": count(inside), "플레이 구간(영상)": f"{case['start'] + start / VIDEO_FPS:.2f}~{case['start'] + stop / VIDEO_FPS:.2f}",
            "견줄 자리 비율": round(still, 2), "연출 횟수": len(runs), "연출 프레임": count(fever),
            "가장 긴 연출(초)": round(max(((b - a) / VIDEO_FPS for a, b in runs), default=0.0), 2),
            "연출 밖 가려짐(제외)": count(covered & ~fever), "가른 방법": "달라짐만" if blurry else "숫자 본",
            "평소 닮음(아래 1%·가운데)": "" if usual is None else f"{usual[0]:.2f} {usual[1]:.2f}",
            "정상 프레임": count(normal), "정상: 맞게 읽음(규칙 통과)": count(normal & keep),
            "정상: 못 읽음": count(normal & miss), "정상: 틀리게 읽음": count(normal & wrong),
            "정상: 틀리게 읽음 가운데 범위 밖": count(normal & outside), "정상: 틀리게 읽음 가운데 맨 앞자리만": count(normal & lead),
            "정상: 틀리게 읽음 가운데 격자 밖": count(normal & offgrid), "정상: 틀리게 읽음의 종류": tally(normal),
            "연출·가려짐: 프레임": count(inside & ~normal), "연출·가려짐: 맞게 읽음": count(inside & ~normal & keep),
            "연출·가려짐: 못 읽음": count(inside & ~normal & miss), "연출·가려짐: 틀리게 읽음": count(inside & ~normal & wrong),
            "연출·가려짐: 틀리게 읽음 가운데 범위 밖": count(inside & ~normal & outside),
            "연출·가려짐: 틀리게 읽음 가운데 맨 앞자리만": count(inside & ~normal & lead), "연출·가려짐: 틀리게 읽음의 종류": tally(inside & ~normal),
            "맨 앞자리만 다른 판독": lead_list,
            "통과 값인데 고정 자리 판독과 다름": count(differ), "그 가운데 정상 프레임": count(differ & normal),
            "통과한 서로 다른 값": len({int(raw[i]) for i in good}), "마지막 통과 값": int(raw[good[-1]]) if len(good) else -1, "기대 점수": case["expected"],
            "최종 값이 보인 프레임(통과)": count(keep & (raw == case["expected"])),
            "최종 값이 처음·마지막으로 읽힌 때(영상)": "" if not (raw == case["expected"]).any() else
                f"{case['start'] + int(np.where(raw == case['expected'])[0][0]) / VIDEO_FPS:.2f}~{case['start'] + int(np.where(raw == case['expected'])[0][-1]) / VIDEO_FPS:.2f}",
        })
        rows.append(row)
        np.savez_compressed(out / f"{cid}.npz", raw=raw, keep=keep, conf=z["conf"], texts=z["texts"], locked=z["locked"], fraw=fraw, fkeep=fkeep, ftexts=ft, fconf=fc,
                            change=change, fever=fever, covered=covered, normal=normal, inside=inside, wrong=wrong, outside=outside, lead=lead, miss=miss, differ=differ,
                            seen=seen, middle=middle, before=before, after=after, window=np.array([start, stop]), box=np.array(box), wide_box=np.array(wide_box))
        if sheets:
            def label(i):
                return f"'{z['texts'][i]}' {z['conf'][i]:.2f} {'ok' if keep[i] else ('X' if raw[i] > 0 else '-')} [{before[i]}..{after[i]}] ch{change[i]:.0f}"
            every = lambda mask, cap: {i: label(i) for i in spread(mask, cap)}
            for tag, mask, cap in (("정상-못읽음", normal & miss, 48), ("정상-틀리게", normal & wrong, 48), ("연출가려짐-틀리게", inside & ~normal & wrong, 48),
                                   ("연출가려짐-못읽음", inside & ~normal & miss, 32), ("연출가려짐-읽음", inside & ~normal & keep, 16), ("정상-읽음", normal & keep, 16),
                                   ("통과-고정자리와다름", differ, 32)):
                picks = every(mask, cap)
                sheet(out / f"{cid}-{tag}.png", wide, list(picks), picks, case["start"])
        print(f"{cid}: 고정 {row['고정 시각(구간 시작부터, 초)']}초(첫 점수 뒤 {row['첫 점수 뒤(초)']}초) | 플레이 {count(inside)} | 연출 {len(runs)}번 {count(fever)}장, 연출 밖 가려짐 {count(covered & ~fever)} "
              f"| 정상 {count(normal)}: 통과 {count(normal & keep)}, 못 읽음 {count(normal & miss)}, 틀리게 {count(normal & wrong)}(범위 밖 {count(normal & outside)}, 앞자리 {count(normal & lead)}) "
              f"| 연출·가려짐 {count(inside & ~normal)}: 통과 {count(inside & ~normal & keep)}, 못 읽음 {count(inside & ~normal & miss)}, 틀리게 {count(inside & ~normal & wrong)}(범위 밖 {count(inside & ~normal & outside)}, 앞자리 {count(inside & ~normal & lead)}) "
              f"| 고정 자리 판독과 다른 통과 값 {count(differ)} | 마지막 통과 값 {row['마지막 통과 값']} (기대 {case['expected']})", flush=True)
        del wide, parts, grays
    (out / "result.json").write_text(json.dumps(rows, ensure_ascii=False, indent=1), encoding="utf-8")
    keys = list(max(rows, key=len))
    keys = [k for k in keys if k != "맨 앞자리만 다른 판독"]
    (out / "result.tsv").write_text("\n".join(["\t".join(keys)] + ["\t".join(str(r.get(k, "")) for k in keys) for r in rows]) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
