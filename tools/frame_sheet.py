"""영상의 여러 시각에서 한 장씩 뽑아 작은 그림으로 이어 붙인다(화면 구성을 훑어보거나 한 자리만 잘라 볼 때).

쓰는 법: python tools\\frame_sheet.py <영상> <만들 그림> <초,초,...> [칸 너비=320] [한 줄에 몇 칸=5] [자를 자리 x,y,w,h]
  - 칸마다 왼쪽 위에 시각을 적는다. 자를 자리를 주면 원본 크기에서 그 자리만 잘라 칸 너비로 맞춘다.
"""
import io
import subprocess
import sys

from PIL import Image, ImageDraw


def sheet(video, out, times, width=320, cols=5, crop=""):
    cut = ""
    if crop:
        x, y, w, h = crop.split(",")
        cut = f"crop={w}:{h}:{x}:{y},"
    tiles = []
    for t in times:
        raw = subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-ss", str(t), "-i", video, "-frames:v", "1",
                              "-vf", f"{cut}scale={width}:-2", "-f", "image2pipe", "-vcodec", "png", "-"],
                             capture_output=True).stdout
        if not raw:
            print("못 뽑음", t)
            continue
        img = Image.open(io.BytesIO(raw)).convert("RGB")
        label = f"{int(t) // 3600}:{int(t) % 3600 // 60:02d}:{int(t) % 60:02d}"
        d = ImageDraw.Draw(img)
        d.rectangle((0, 0, 8 * len(label) + 6, 14), fill=(0, 0, 0))
        d.text((3, 1), label, fill=(255, 255, 0))
        tiles.append(img)
    if not tiles:
        sys.exit("한 장도 못 뽑았다")
    w, h = tiles[0].size
    rows = (len(tiles) + cols - 1) // cols
    page = Image.new("RGB", (w * min(cols, len(tiles)), h * rows), (0, 0, 0))
    for i, img in enumerate(tiles):
        page.paste(img, ((i % cols) * w, (i // cols) * h))
    page.save(out, quality=85)
    print("ok", page.size, len(tiles))


if __name__ == "__main__":
    if len(sys.argv) < 4:
        sys.exit(__doc__)
    sheet(sys.argv[1], sys.argv[2], [float(t) for t in sys.argv[3].split(",")],
          int(sys.argv[4]) if len(sys.argv) > 4 else 320, int(sys.argv[5]) if len(sys.argv) > 5 else 5,
          sys.argv[6] if len(sys.argv) > 6 else "")
