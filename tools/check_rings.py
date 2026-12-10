"""The ring pictures, pixel by pixel (M3 step 5): the ring's outer edge is the picture's edge on all sides, it is round, gold inside a dark edge, and lightly filled."""
import math, pathlib, sys
from PIL import Image
ART = pathlib.Path(__file__).resolve().parent.parent / "art"


def problems(im):
    n = im.width; c = (n - 1) / 2; a = im.getchannel("A").load(); p = im.load(); bad = []
    if im.size != (n, n): bad.append("not square")
    # The outer edge (half of a solid line's alpha) along 720 directions, to parts of a pixel.
    def alpha(x, y):
        x0, y0 = math.floor(x), math.floor(y); fx, fy = x - x0, y - y0
        get = lambda i, j: a[i, j] if 0 <= i < n and 0 <= j < n else 0
        return (get(x0, y0) * (1 - fx) + get(x0 + 1, y0) * fx) * (1 - fy) + (get(x0, y0 + 1) * (1 - fx) + get(x0 + 1, y0 + 1) * fx) * fy
    radii = []
    for k in range(720):
        t = math.tau * k / 720; r = n / 2 + 1.5
        while r > 0 and alpha(c + r * math.cos(t), c + r * math.sin(t)) < 90: r -= 0.05
        radii.append(r)
    if max(abs(r - n / 2) for r in radii) > 1: bad.append(f"outer edge between {min(radii):.2f} and {max(radii):.2f}, not {n / 2}")
    if max(radii) - min(radii) > 1: bad.append("not round")
    gold = [p[x, n // 2] for x in range(0, max(6, n // 100 + 6))]
    if not any(r > 180 and g > 140 and al > 150 for r, g, b, al in gold): bad.append(f"no gold line: {gold}")
    if not 20 <= p[n // 2, n // 2][3] <= 40: bad.append(f"fill {p[n // 2, n // 2]}")
    if a[0, 0] or a[n - 1, 0]: bad.append("corners are not empty")
    return bad, sum(radii) / len(radii)


def pad(im, x, y=None):
    """A bad case: the ring shrunk inside its picture."""
    n = im.width; w, h = round(n * x), round(n * (y or x)); out = Image.new("RGBA", (n, n))
    out.paste(im.resize((w, h)), ((n - w) // 2, (n - h) // 2)); return out


if __name__ == "__main__":
    ok = True
    for size in (64, 128, 256, 512, 1024):
        im = Image.open(ART / f"BountyDossiersRing{size}.png").convert("RGBA")
        bad, mean = problems(im)
        good = not bad and im.width == size; ok &= good
        print("PASS" if good else "FAIL", f"ring {size}: outer edge {mean:.2f} of {size / 2}", *bad)
        for label, change in {"smaller": lambda i: pad(i, 0.95),
                              "squashed": lambda i: pad(i, 1, 0.95)}.items():
            caught = bool(problems(change(im))[0]); ok &= caught
            print("PASS" if caught else "FAIL", f"  control caught: {label}")
    print("ALL PASS" if ok else "FAILED"); sys.exit(0 if ok else 1)
