# -*- coding: utf-8 -*-
"""定稿：r=20 统一圆角，M 字形居中，出 SVG + PNG + ICO

放在 tools/ 而不是 build/：build/ 被 .gitignore 忽略，放那儿脚本会随构建产物一起丢。
路径一律相对脚本自身推导，换机器/换克隆位置都能跑（Edge 路径给了候选列表）。
依赖：Pillow、numpy；渲染用系统里的 Edge（找不到就退到 Chrome）。
"""
import math, os, shutil, subprocess
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets")
TMP = os.path.join(ROOT, "build", "_preview")
PROF = os.path.join(TMP, "_edgeprof")


def find_browser():
    """按候选路径找 Chromium 内核浏览器；也可以用环境变量 MDVIEWER_EDGE 指定。"""
    override = os.environ.get("MDVIEWER_EDGE")
    if override and os.path.exists(override):
        return override
    candidates = [
        r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Google\Chrome\Application\chrome.exe",
        r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    ]
    for path in candidates:
        if os.path.exists(path):
            return path
    for name in ("msedge", "chrome"):
        found = shutil.which(name)
        if found:
            return found
    raise SystemExit(
        "找不到 Edge/Chrome。用环境变量 MDVIEWER_EDGE 指定浏览器 exe 的完整路径。"
    )


EDGE = find_browser()
os.makedirs(OUT, exist_ok=True)
os.makedirs(TMP, exist_ok=True)

# 原始顶点（1056 画布）
PTS = [
    (178.0, 251.0), (360.4, 251.0), (527.0, 438.7), (693.6, 251.0), (877.0, 251.0),
    (877.0, 635.0), (961.0, 635.0), (803.5, 815.0), (646.0, 635.0), (730.0, 635.0),
    (730.0, 435.8), (527.0, 664.6), (327.0, 439.0), (327.0, 745.0), (178.0, 745.0),
]
ARROW = {6, 7, 8}

# 平移到画布中心
# 水平按 M 字母本体居中（箭头是外伸的装饰，不参与），垂直按整体居中
# 水平、垂直都按 M 字母本体居中，箭头是外伸装饰
body_x = [p[0] for i, p in enumerate(PTS) if i not in ARROW]
body_y = [p[1] for i, p in enumerate(PTS) if i not in ARROW]
dx = 528.0 - (min(body_x) + max(body_x)) / 2.0
dy = 528.0 - (min(body_y) + max(body_y)) / 2.0
PTS = [(x + dx, y + dy) for x, y in PTS]
print("shift dx=%.2f dy=%.2f" % (dx, dy))

def unit(dx_, dy_):
    l = math.hypot(dx_, dy_)
    return dx_ / l, dy_ / l, l

def rounded_path(pts, radius_of):
    n = len(pts); parts = []; first = None
    for i in range(n):
        prev, cur, nxt = pts[(i - 1) % n], pts[i], pts[(i + 1) % n]
        r0 = radius_of(i)
        ax, ay, l1 = unit(prev[0] - cur[0], prev[1] - cur[1])
        bx, by, l2 = unit(nxt[0] - cur[0], nxt[1] - cur[1])
        if r0 <= 0 or l1 < 1e-6 or l2 < 1e-6:
            p = (round(cur[0], 2), round(cur[1], 2))
            if first is None: first = p; parts.append("M %s %s" % p)
            else: parts.append("L %s %s" % p)
            continue
        cosang = max(-1.0, min(1.0, ax * bx + ay * by))
        half = math.acos(cosang) / 2.0
        t = r0 / math.tan(half)
        lim = min(l1, l2) * 0.48
        if t > lim:
            t = lim; r = t * math.tan(half)
        else:
            r = r0
        if r < 0.5:
            p = (round(cur[0], 2), round(cur[1], 2))
            if first is None: first = p; parts.append("M %s %s" % p)
            else: parts.append("L %s %s" % p)
            continue
        tin = (cur[0] + ax * t, cur[1] + ay * t)
        tout = (cur[0] + bx * t, cur[1] + by * t)
        cross = (cur[0] - prev[0]) * (nxt[1] - cur[1]) - (cur[1] - prev[1]) * (nxt[0] - cur[0])
        sweep = 1 if cross > 0 else 0
        pin = (round(tin[0], 2), round(tin[1], 2))
        if first is None: first = pin; parts.append("M %s %s" % pin)
        else: parts.append("L %s %s" % pin)
        parts.append("A %.2f %.2f 0 0 %d %s %s" % (r, r, sweep, round(tout[0], 2), round(tout[1], 2)))
    parts.append("Z")
    return " ".join(parts)

path = rounded_path(PTS, lambda i: 0 if i in ARROW else 20.0)

svg = (
    '<svg xmlns="http://www.w3.org/2000/svg" width="1056" height="1056" viewBox="0 0 1056 1056">\n'
    '  <rect width="1056" height="1056" rx="219" fill="#8484FC"/>\n'
    '  <path fill="#070C33" d="%s"/>\n'
    '</svg>' % path
)
svg_file = os.path.join(OUT, "mdviewer.svg")
open(svg_file, "w", encoding="utf-8").write(svg)
print("svg written")

render = os.path.join(TMP, "render_final.png")
subprocess.run([
    EDGE, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run",
    "--user-data-dir=" + PROF, "--window-size=1056,1056",
    "--default-background-color=00000000",
    "--screenshot=" + render, "file:///" + svg_file.replace("\\", "/")
], capture_output=True)

# 验证居中：量 ink bbox
import numpy as np
a = np.asarray(Image.open(render).convert("RGBA")).astype(int)
ink = (a[:, :, :3].sum(2) < 300) & (a[:, :, 3] > 128)
ys_, xs_ = np.where(ink)
print("ink bbox x=%d..%d y=%d..%d center=(%.1f, %.1f)" % (
    xs_.min(), xs_.max(), ys_.min(), ys_.max(),
    (xs_.min() + xs_.max()) / 2, (ys_.min() + ys_.max()) / 2))

# 出全套
big = Image.open(render).convert("RGBA")
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256, 1024]
for s in SIZES:
    big.resize((s, s), Image.LANCZOS).save(os.path.join(OUT, "mdviewer-%d.png" % s), "PNG")

frames = []
for s in SIZES:
    if s > 256: continue
    im = big.resize((s, s), Image.LANCZOS)
    tmpf = os.path.join(TMP, "_t%d.png" % s)
    im.save(tmpf, "PNG", optimize=True)
    frames.append((s, open(tmpf, "rb").read()))
    os.remove(tmpf)

def build_ico(frames, path_):
    n = len(frames)
    head = bytearray((0).to_bytes(2, "little") + (1).to_bytes(2, "little") + n.to_bytes(2, "little"))
    offset = 6 + 16 * n
    entries = bytearray(); data = bytearray()
    for s, blob in frames:
        w = 0 if s >= 256 else s
        entries += bytes([w, w, 0, 0]) + (1).to_bytes(2, "little") + (32).to_bytes(2, "little")
        entries += len(blob).to_bytes(4, "little") + offset.to_bytes(4, "little")
        offset += len(blob); data += blob
    open(path_, "wb").write(head + entries + data)

build_ico(frames, os.path.join(OUT, "mdviewer.ico"))

# 预览图
from PIL import ImageDraw
CW, CH = 860, 470
c = Image.new("RGBA", (CW, CH), (247, 248, 252, 255))
d = ImageDraw.Draw(c)
b2 = big.resize((220, 220), Image.LANCZOS)
c.paste(b2, (30, 60), b2)
d.text((30, 30), "mdviewer.ico   (actual icon)", fill=(40, 44, 60))
x = 300
for s in [16, 24, 32, 48, 64, 128]:
    im = big.resize((s, s), Image.LANCZOS)
    c.paste(im, (x, 60 + (128 - s) // 2), im)
    d.text((x, 60 + 128 + 8), "%dpx" % s, fill=(90, 94, 110))
    x += s + 30
c2 = Image.new("RGBA", (CW, 110), (32, 36, 52, 255))
x = 30
for s in [16, 24, 32, 48, 64]:
    im = big.resize((s, s), Image.LANCZOS)
    c2.paste(im, (x, 28), im)
    ImageDraw.Draw(c2).text((x, 28 + s + 8), "%d" % s, fill=(160, 168, 190))
    x += s + 34
c.paste(c2, (0, 350))
c.save(os.path.join(OUT, "mdviewer-preview.png"), "PNG")
print("all done")