"""
把 Codex 画的"一排几对眼睛"的透明图切开，缩放到素材包里眼睛的大小，存成 extra_eyes/<名字>.png（512 宽，高度是内容高度）。
之后 compose_faces.py 会把它们和现有的嘴组合成整张脸。

运行：uv run --with pillow --with numpy python Tools/minion_faces/extract_eyes.py <透明图> 名字1[:宽度] 名字2[:宽度] ...
名字按从左到右的顺序给；宽度是这对眼睛缩放后的像素宽度（素材包里一对眼睛宽约 250–290，默认 270）。
"""
import os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
src = Image.open(os.path.expanduser(sys.argv[1])).convert("RGBA")
specs = [(s.split(":")[0], int(s.split(":")[1]) if ":" in s else 270) for s in sys.argv[2:]]
a = np.array(src)[:, :, 3] > 16
cols = a.sum(axis=0)
xs = np.nonzero(cols)[0]
# 找出最宽的 (n-1) 段空列，作为各对眼睛之间的分界
gaps, start = [], None
for x in range(xs[0], xs[-1] + 1):
    if cols[x] == 0:
        start = x if start is None else start
    elif start is not None:
        gaps.append((x - start, start, x - 1))
        start = None
gaps = sorted(sorted(gaps, reverse=True)[: len(specs) - 1], key=lambda g: g[1])
edges = [xs[0]] + [e for g in gaps for e in (g[1], g[2] + 1)] + [xs[-1] + 1]
for i, (name, width) in enumerate(specs):
    part = src.crop((edges[2 * i], 0, edges[2 * i + 1], src.height))
    part = part.crop(part.getbbox())
    h = round(part.height * width / part.width)
    part = part.resize((width, h), Image.LANCZOS)
    out = Image.new("RGBA", (512, h), (0, 0, 0, 0))
    out.alpha_composite(part, ((512 - width) // 2, 0))
    out.save(os.path.join(HERE, "extra_eyes", name + ".png"))
    print(name, "→", width, "x", h)
