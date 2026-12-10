#!/usr/bin/env python3
"""Makes the mod's own pictures (art/*.png). Nothing here is from the game, NUE or any other mod.
    python3 tools/make_art.py        (from the mod's folder; the same files every time)"""
import os, random
from PIL import Image, ImageDraw, ImageFilter, ImageFont
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "art")
os.makedirs(OUT, exist_ok=True)
rnd = random.Random(20261201)

def backdrop(w=480, h=720):
    """Dust-coloured sky over a darker plain, with soft hills and a little grain."""
    img = Image.new("RGB", (w, h)); px = img.load()
    stops = [(0.0, (176, 160, 134)), (0.45, (196, 170, 128)), (0.62, (178, 138, 88)), (1.0, (120, 84, 48))]
    for y in range(h):
        t = y / (h - 1)
        for (a, ca), (b, cb) in zip(stops, stops[1:]):
            if a <= t <= b:
                k = (t - a) / (b - a); c = tuple(ca[i] + (cb[i] - ca[i]) * k for i in range(3)); break
        for x in range(w): px[x, y] = tuple(int(v) for v in c)
    for base, colour, step in ((0.60, (158, 124, 82), 60), (0.66, (138, 102, 62), 80)):
        shape = Image.new("L", (w, h), 0)   # blurred apart from its colour: blurring a coloured layer would mix in black at its edge
        pts = [(x, h * base + rnd.uniform(-14, 14)) for x in range(-step, w + 2 * step, step)]
        ImageDraw.Draw(shape).polygon(pts + [(w + step, h), (-step, h)], fill=150)
        img = Image.composite(Image.new("RGB", (w, h), colour), img, shape.filter(ImageFilter.GaussianBlur(7)))
    grain = Image.new("L", (w, h)); grain.putdata([128 + rnd.randint(-9, 9) for _ in range(w * h)])
    img = Image.blend(img, Image.merge("RGB", [grain.filter(ImageFilter.GaussianBlur(0.6))] * 3), 0.10)
    shade = Image.new("L", (w, h), 0); ImageDraw.Draw(shade).rectangle((26, 26, w - 26, h - 26), fill=255)
    shade = shade.filter(ImageFilter.GaussianBlur(48))
    return Image.composite(img, Image.eval(img, lambda v: int(v * 0.62)), shade)

def smudge(w=256, h=32):
    """One soft grey stroke. It is the same picture for every hidden line: there is nothing in it to read."""
    a = Image.new("L", (w, h), 0); ImageDraw.Draw(a).rounded_rectangle((12, 10, w - 12, h - 10), 6, fill=165)
    out = Image.new("RGBA", (w, h), (186, 176, 150, 0)); out.putalpha(a.filter(ImageFilter.GaussianBlur(4.5))); return out

def stamp(w=320, h=110):
    """IDENTIFIED, as a tilted rubber stamp."""
    big = Image.new("RGBA", (w * 2, h * 2), (0, 0, 0, 0)); d = ImageDraw.Draw(big)
    red = (142, 30, 26, 235)
    d.rounded_rectangle((70, 60, w * 2 - 70, h * 2 - 60), 8, outline=red, width=8, fill=(222, 204, 170, 110))
    font = None
    for path in ("/usr/share/fonts/truetype/ubuntu/Ubuntu-B.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"):
        if os.path.exists(path): font = ImageFont.truetype(path, 58); break
    if font is None: raise SystemExit("no bold font found: the stamp would be too small to read")
    d.text((w, h), "IDENTIFIED", font=font, fill=red, anchor="mm", stroke_width=3, stroke_fill=red)
    return big.rotate(7, resample=Image.BICUBIC).resize((w, h), Image.LANCZOS)

def state(words, w=512, h=234):
    """A state's stamp across the picture, tilted the other way from IDENTIFIED."""
    big = Image.new("RGBA", (w * 2, h * 2), (0, 0, 0, 0)); d = ImageDraw.Draw(big)
    red = (142, 30, 26, 235)
    d.rounded_rectangle((60, 140, w * 2 - 60, h * 2 - 140), 12, outline=red, width=12, fill=(222, 204, 170, 120))
    size = 130
    while True:
        font = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", size)
        if d.textlength(words, font=font) <= w * 2 - 190: break
        size -= 2
    d.text((w, h), words, font=font, fill=red, anchor="mm")
    return big.rotate(-8, resample=Image.BICUBIC).resize((w, h), Image.LANCZOS)

for name, words in (("Dead", "DEAD"), ("Captured", "CAPTURED"), ("Recruited", "RECRUITED"), ("NoBounty", "NO BOUNTY"), ("ColdTrail", "COLD TRAIL")):
    state(words).save(os.path.join(OUT, f"BountyDossiersStamp{name}.png"))

def ring(size):
    """A circle on the map: its outer edge is exactly the edge of the picture. A dark line, a gold one inside it, and a light fill."""
    k = 8 if size <= 256 else 4
    a = Image.new("RGBA", (size * k, size * k), (232, 189, 102, 0)); d = ImageDraw.Draw(a); end = size * k - 1
    def disc(inset, colour): d.ellipse((inset * k, inset * k, end - inset * k, end - inset * k), fill=colour)
    line = max(2.0, min(2.4, size / 128))   # thinner, the gold mixes with its dark edges and turns brown
    disc(0, (24, 18, 10, 200)); disc(line * 0.6, (232, 189, 102, 255)); disc(line * 1.6, (24, 18, 10, 200)); disc(line * 2.0, (232, 189, 102, 30))
    return a.resize((size, size), Image.BOX)

for size in (64, 128, 256, 512, 1024): ring(size).save(os.path.join(OUT, f"BountyDossiersRing{size}.png"))
backdrop().save(os.path.join(OUT, "BountyDossiersBackdrop.png"))
smudge().save(os.path.join(OUT, "BountyDossiersSmudge.png"))
stamp().save(os.path.join(OUT, "BountyDossiersStamp.png"))
Image.new("RGBA", (8, 8), (255, 255, 255, 255)).save(os.path.join(OUT, "BountyDossiersWhite.png"))
for f in sorted(os.listdir(OUT)): print(f, Image.open(os.path.join(OUT, f)).size, os.path.getsize(os.path.join(OUT, f)))
