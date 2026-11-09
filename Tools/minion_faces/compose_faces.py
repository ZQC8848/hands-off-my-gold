"""
把素材包的 15 张脸切成"眼睛"和"嘴"，重新组合成新表情（含眨眼用的闭眼版）。
也可以用额外的眼睛图（例如 Codex 画的叉叉眼、金币眼），放在 extra_eyes/ 目录下，文件名就是眼睛的名字。

每张脸是 512x512 的透明图，眼睛在上、嘴在下，中间有一段全透明的空行，按这段空行切开。
组合时：眼睛和嘴之间的间距取两张原图间距的平均值，再把整张脸在图里上下居中（素材包原图就是这样摆的）。

运行：uv run --with pillow --with numpy python Tools/minion_faces/compose_faces.py
输出：Assets/Minions/Faces/<名字>.png，以及一张总览图 Docs/art-pipeline/faces-composed.png
"""
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC = os.path.join(ROOT, "Assets/Pack_PartyCharacters/Resources/Materials/Face Images")
EXTRA = os.path.join(os.path.dirname(os.path.abspath(__file__)), "extra_eyes")
OUT = os.path.join(ROOT, "Assets/Minions/Faces")
SHEET = os.path.join(ROOT, "Docs/art-pipeline/faces-composed.png")
SIZE = 512

# 新表情：名字 → (眼睛来源, 嘴来源)。数字是素材包的脸编号，字符串是 extra_eyes/ 里的文件名（不带扩展名）。
COMBOS = {
    # 眨眼用的闭眼版：6 号的闭眼 + 各自的嘴
    **{f"Blink_{n:02d}": (6, n) for n in (1, 2, 3, 4, 7, 8, 9, 10, 12, 15)},
    "EvilGrin": (2, 15),       # 凶眼 + 咧嘴：追车、偷到手
    "AngryShout": (2, 5),      # 凶眼 + 大喊：友军冲撞
    "DizzyScream": (13, 7),    # 螺旋眼 + 惨叫：眩晕时被打
    "KnockedOut": ("XEyes", 13),   # 叉叉眼 + 歪嘴吐舌：被打倒
    "CoinEyes": ("CoinEyes", 1),   # 金币眼 + 大笑：看到金币、偷到手
    "CoinEyesGrin": ("CoinEyes", 15),
    "Crying": ("TearEyes", 3),     # 泪眼 + 难过的嘴：罢工、欠薪
}


def split(n):
    """返回 (眼睛图, 嘴图, 两者间距)，都裁到各自的内容范围。"""
    im = Image.open(os.path.join(SRC, f"face {n}.png")).convert("RGBA")
    a = np.array(im)[:, :, 3]
    rows = (a > 8).sum(axis=1)
    ys = np.nonzero(rows)[0]
    top, bot = ys[0], ys[-1]
    best, start = (0, 0, 0), None
    for y in range(top, bot + 1):
        if rows[y] == 0:
            start = y if start is None else start
        elif start is not None:
            if y - start > best[0]:
                best = (y - start, start, y - 1)
            start = None
    gap, g0, g1 = best
    eyes = im.crop((0, top, SIZE, g0))
    mouth = im.crop((0, g1 + 1, SIZE, bot + 1))
    return eyes, mouth, gap


def load_eyes(src):
    if isinstance(src, int):
        e, _, g = split(src)
        return e, g
    path = os.path.join(EXTRA, src + ".png")
    if not os.path.exists(path):
        return None, None
    return Image.open(path).convert("RGBA"), None


def compose(eyes, mouth, gap):
    h = eyes.height + gap + mouth.height
    out = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    y = (SIZE - h) // 2
    out.alpha_composite(eyes, (0, y))
    out.alpha_composite(mouth, (0, y + eyes.height + gap))
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    made = []
    for name, (e_src, m_src) in COMBOS.items():
        eyes, e_gap = load_eyes(e_src)
        if eyes is None:
            print("跳过（缺眼睛图）:", name, e_src)
            continue
        _, mouth, m_gap = split(m_src)
        gap = m_gap if e_gap is None else (e_gap + m_gap) // 2
        gap = max(24, min(gap, 60))
        im = compose(eyes, mouth, gap)
        im.save(os.path.join(OUT, name + ".png"))
        made.append((name, im))
    # 总览图
    cols = 6
    rows = (len(made) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * 230, rows * 250), (205, 140, 90))
    font = ImageFont.truetype("/System/Library/Fonts/Supplemental/Arial.ttf", 20)
    for i, (name, im) in enumerate(made):
        t = im.crop(im.getbbox())
        t.thumbnail((200, 185))
        x, y = (i % cols) * 230, (i // cols) * 250
        sheet.paste(t, (x + (230 - t.width) // 2, y + 40 + (185 - t.height) // 2), t)
        ImageDraw.Draw(sheet).text((x + 8, y + 8), name, fill="white", font=font)
    sheet.save(SHEET)
    print("生成", len(made), "张:", ", ".join(n for n, _ in made))


if __name__ == "__main__":
    main()
