"""유튜브의 HLS 형식(yt-dlp 의 -f 312 등)으로 받은 영상을 mkv 로 합칠 수 있게 시각을 바로잡는다.

그 형식의 영상(.ts)은 6초 조각마다 키프레임 바로 뒤의 프레임 하나에 시각(pts·dts)이 없다. 그래서 yt-dlp 의 합치기와
ffmpeg 의 `-c copy` 가 "Can't write packet with unknown timestamp" 로 실패한다. 그 프레임의 dts 는 앞 패킷 + 1프레임이고,
pts 는 그 조각에서 비어 있는 화면 칸 하나다. 패킷 목록에서 조각마다 그 칸을 찾아 ffmpeg 의 setts 필터에 넘길 식을 만든다.
다시 인코딩하지 않는다(화질 그대로).

차례(영상 v.ts, 소리 a.m4a 를 받아 둔 뒤):
  1. ffprobe -v error -select_streams v:0 -show_entries packet=pts_time,dts_time,size,flags -of csv=p=0 v.ts > src.txt
  2. python tools\\hls_timefix.py expr src.txt bsf.txt
  3. ffmpeg -i v.ts -i a.m4a -map 0:v:0 -map 1:a:0 -c copy -/bsf:v bsf.txt out.mkv
  4. 1 과 같은 ffprobe 를 out.mkv 에 돌려 out.txt 를 만들고  python tools\\hls_timefix.py check out.txt src.txt
     (빠진 칸 0, 겹친 칸 0, 차이의 종류가 한 프레임 안의 한두 값이면 온전하다)
"""
import sys

FPS = 60


def load(path):
    """(pts 칸, dts 칸, 키프레임인가)의 목록. 시각이 없으면 None"""
    rows = []
    for line in open(path, encoding="utf-8", errors="replace"):
        p = line.strip().split(",")
        if len(p) < 4:
            continue
        pts = None if p[0] == "N/A" else float(p[0])
        dts = None if p[1] == "N/A" else float(p[1])
        rows.append((pts, dts, "K" in p[3]))
    return rows


def group(terms, size=40):
    """ffmpeg 의 식은 100 겹쯤까지만 읽는다: 더하기를 한 줄로 늘이지 않고 묶음으로 겹친다"""
    while len(terms) > size:
        terms = ["(" + "+".join(terms[i:i + size]) + ")" for i in range(0, len(terms), size)]
    return "+".join(terms)


def expr(source, target):
    rows = [(None if p is None else round(p * FPS), None if d is None else round(d * FPS), k) for p, d, k in load(source)]
    keys = [i for i, r in enumerate(rows) if r[2]]
    terms, counts = [], {}
    for n, start in enumerate(keys):
        end = keys[n + 1] if n + 1 < len(keys) else len(rows)
        seg = rows[start:end]
        blanks = [i for i, r in enumerate(seg) if r[0] is None]
        have = [r[0] for r in seg if r[0] is not None]
        # 이 조각이 채울 칸: 제 첫 칸부터 다음 조각의 첫 칸 앞까지
        last = min(r[0] for r in rows[end:end + 400] if r[0] is not None) - 1 if end < len(rows) else max(have)
        missing = sorted(set(range(min(have), last + 1)) - set(have))
        if blanks != [1] or len(missing) != 1 or seg[0][1] is None or len(have) != len(set(have)):
            sys.exit(f"조각 {n}(패킷 {start})이 규칙과 다르다: 시각 없는 자리 {blanks[:4]}, 빈 칸 {missing[:4]}")
        off = missing[0] - (seg[0][1] + 1)      # 그 프레임의 pts - dts (프레임 수)
        if off < 1:
            sys.exit(f"조각 {n}: pts 가 dts 보다 앞선다({off})")
        counts[off] = counts.get(off, 0) + 1
        if off != 1:
            terms.append(f"eq(N\\,{start + 1})*{off - 1}")
    frame = f"/({FPS}*TB)"
    text = ("setts=dts=if(eq(DTS\\,NOPTS)\\,PREV_OUTDTS+1" + frame + "\\,DTS)"
            ":pts=if(eq(PTS\\,NOPTS)\\,PREV_OUTDTS+(2+" + (group(terms) if terms else "0") + ")" + frame + "\\,PTS)")
    open(target, "w", encoding="ascii", newline="").write(text)
    print(f"조각 {len(keys)} | pts-dts 의 분포 {sorted(counts.items())} | 식 {len(text)}자")


def check(merged, source=None):
    out = [p for p, _, _ in load(merged)]
    slots = [round(v * FPS) for v in out if v is not None]
    missing = sorted(set(range(min(slots), max(slots) + 1)) - set(slots))
    print(f"패킷 {len(out)} | 시각 없음 {sum(1 for v in out if v is None)} | 칸 {min(slots)}~{max(slots)}"
          f" | 빠진 칸 {len(missing)} {missing[:8]} | 겹친 칸 {len(slots) - len(set(slots))}")
    if source:
        src = [p for p, _, _ in load(source)]
        n = min(len(src), len(out))
        diff = sorted({round((out[i] - src[i]) * 1000) for i in range(n) if src[i] is not None and out[i] is not None})
        filled = sum(1 for i in range(n) if src[i] is None and out[i] is not None)
        print(f"원본과 견준 패킷 {n} | 차이(ms)의 종류 {diff[:8]} | 원본에 시각이 없던 패킷 가운데 시각을 받은 것 {filled}")


if __name__ == "__main__":
    if len(sys.argv) == 4 and sys.argv[1] == "expr":
        expr(sys.argv[2], sys.argv[3])
    elif len(sys.argv) in (3, 4) and sys.argv[1] == "check":
        check(*sys.argv[2:])
    else:
        sys.exit(__doc__)
