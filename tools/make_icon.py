"""Draws the Elenchus program icon (src/Elenchus/app.ico). Needs Pillow: pip install pillow"""
from PIL import Image, ImageDraw

BIG = 1024
img = Image.new("RGBA", (BIG, BIG), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
d.rounded_rectangle([32, 32, BIG - 32, BIG - 32], radius=190, fill=(24, 38, 66, 255))
d.rounded_rectangle([32, 32, BIG - 32, BIG - 32], radius=190, outline=(70, 96, 140, 255), width=14)

# faint graph grid
for y in (300, 512, 724):
    d.line([(120, y), (BIG - 120, y)], fill=(48, 68, 104, 255), width=8)

# a trace that runs flat, then spikes (a fault), then settles
pts = [(110, 560), (330, 560), (400, 470), (450, 600), (520, 560), (600, 560),
       (650, 200), (730, 800), (790, 470), (830, 560), (914, 560)]
d.line(pts, fill=(60, 205, 120, 255), width=60, joint="curve")
for x, y in (pts[0], pts[-1]):
    d.ellipse([x - 30, y - 30, x + 30, y + 30], fill=(60, 205, 120, 255))

# red fault marker at the spike
d.ellipse([600, 128, 700, 228], fill=(226, 54, 54, 255))

sizes = [256, 128, 64, 48, 32, 24, 16]
frames = [img.resize((s, s), Image.LANCZOS) for s in sizes]
frames[0].save("src/Elenchus/app.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[1:])
img.resize((256, 256), Image.LANCZOS).save("/tmp/icon-preview.png")
