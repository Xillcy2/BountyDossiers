#!/usr/bin/env python3
"""The text half of the window check (m2/rules-offline.md 4.5), and a rough picture of the window. Reads what BountyDossiersCheck's `window` mode wrote.
    python3 tools/check_text.py <window.json> [<folder for pictures>]
An ESTIMATE: the game's own font files at the game's size rule (size x 50 / 72 x scale), measured by Pillow."""
import json, os, re, sys
from PIL import Image, ImageDraw, ImageFont
data = json.load(open(sys.argv[1], encoding="utf8"))
def wsl(p): return "/mnt/" + p[0].lower() + p[2:].replace("\\", "/") if re.match(r"^[A-Za-z]:", p) else p
FONTS = wsl(data["fonts"]); ART = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "art")
xml = open(os.path.join(FONTS, "kenshi_fonts.xml"), encoding="utf8").read()
SPEC = {}
for m in re.finditer(r'<Resource type="ResourceTrueTypeFont" name="([^"]+)">(.*?)</Resource>', xml, re.S):
    get = lambda k, body=m.group(2): re.search(r'key="%s" value="([^"]+)"' % k, body).group(1)
    SPEC[m.group(1)] = (get("Source"), float(get("Size")) * float(get("Resolution")) / 72)
cache = {}
def font(name, scale):
    source, px = SPEC[name]; key = (name, round(px * scale, 2))
    if key not in cache: cache[key] = ImageFont.truetype(os.path.join(FONTS, source), key[1])
    return cache[key]
def plain(t): return re.sub(r"#[0-9A-Fa-f]{6}", "", t.replace("##", "\0")).replace("\0", "#")
def lines(text, f, width, wrap):
    out = []
    for para in plain(text).replace("\\n", "\n").replace("\r", "").split("\n"):
        if not wrap or f.getlength(para) <= width: out.append(para); continue
        line = ""
        for word in para.split(" "):
            t = word if not line else line + " " + word
            if f.getlength(t) <= width or not line: line = t
            else: out.append(line); line = word
        out.append(line)
    return out
def problem(c, scale):
    """Why a control's text does not fit, or None."""
    if not c["Text"].strip(): return None
    f = font(c["Font"], scale); up, down = f.getmetrics(); height = up + down
    ls = lines(c["Text"], f, c["Tw"], c["Wrap"]); wide = max(f.getlength(l) for l in ls)
    if wide > c["Tw"] + 1: return f"{wide:.0f} wide in {c['Tw']:.0f}"
    if not c["Scrolls"] and height * len(ls) > c["Th"] * (1.35 if len(ls) == 1 else 1) + 2: return f"{len(ls)} lines, {height * len(ls)} high in {c['Th']:.0f}"
    return None
def dark(c):
    """Too dark for the dark window. What stands on the bright picture is dark on purpose."""
    if not c["Text"].strip() or c["Name"] == "BdNoFigure" or not c["Name"].startswith("Bd") or c["Name"].startswith("BdRoot"): return False
    r, g, b = [float(v) for v in c["TextColour"].split()[:3]]
    return 0.2126 * r + 0.7152 * g + 0.0722 * b < 0.35
bad, small, checked, control, darks, darkControl = {}, {}, 0, None, {}, False
for a in data["arrangements"]:
    for c in a["Controls"]:
        why = problem(c, a["Scale"]); checked += 1 if c["Text"].strip() else 0
        if a["Page"].startswith("CONTROL"):
            if why and c["Name"] == "BdBuy": control = why
            if a["Page"] == "CONTROL dark" and dark(c): darkControl = True
            continue
        if dark(c) and (c["Enabled"] or c["Type"] != "Button"): darks.setdefault(c["Name"], f"{a['Screen']}, {a['Page']}: {c['TextColour']}")
        if why: (bad if a["Full"] else small).setdefault((c["Name"], c["Text"][:60]), []).append(f"{a['Screen']}, {a['Page']}: {why}")
for (n, t), w in sorted(bad.items()): print(f"DOES NOT FIT {n} '{t}' ({len(w)}): {w[0]}")
print(f"not judged (the screen is too small for the scale): {len(small)} different texts, in {sorted({x.split(',')[0] for w in small.values() for x in w})}")
for (n, t), w in sorted(small.items())[:30]: print(f"  {n} '{t[:40]}': {w[0]}")
for n, w in sorted(darks.items()): print(f"TOO DARK {n}: {w}")
ok = checked > 1000 and not bad and control is not None and not darks and darkControl
print(("FAIL" if darks else "PASS") + f" 4.6 {len(darks)} texts are too dark to read")
print(("PASS" if darkControl else "FAIL") + " 4.6 control: a scroll box's text without its own colour is caught")
print(("PASS" if not bad and checked > 1000 else "FAIL") + f" 4.5 {checked} texts measured, {len(bad)} do not fit at the window's full size")
print(("PASS" if control else "FAIL") + f" 4.5 control: the button with too many words is caught ({control})")
if len(sys.argv) > 2:
    os.makedirs(sys.argv[2], exist_ok=True)
    col = lambda t, d: tuple(int(float(v) * 255) for v in t.split()[:3]) if t and not t.startswith("#") else d
    for a in data["arrangements"]:
        if a["Screen"] != "1920x1080 at 100%" or a["Page"].startswith(("grey", "update", "CONTROL")): continue
        root = next(c for c in a["Controls"] if c["Name"] == "BdRoot"); ox, oy = root["X"], root["Y"]
        img = Image.new("RGBA", (int(root["W"]), int(root["H"])), (26, 24, 20, 255)); d = ImageDraw.Draw(img); d.rectangle((0, 0, img.width, 38), fill=(14, 12, 9, 255))
        for c in a["Controls"]:
            x, y, w, h = c["X"] - ox, c["Y"] - oy, c["W"], c["H"]
            path = os.path.join(ART, c["Image"]) if c["Image"] else ""
            if path and os.path.exists(path):
                p = Image.open(path).convert("RGBA").resize((max(1, int(w)), max(1, int(h))))
                if c["Colour"]:
                    k = [float(v) for v in c["Colour"].split()]; p = Image.merge("RGBA", [b.point(lambda v, m=m: int(v * m)) for b, m in zip(p.split(), k)])
                img.alpha_composite(p, (int(x), int(y))); d = ImageDraw.Draw(img)
            elif c["Image"]: d.ellipse((x + w * .35, y + h * .1, x + w * .65, y + h * .3), fill=(10, 10, 10)); d.rectangle((x + w * .3, y + h * .3, x + w * .7, y + h * .92), fill=(10, 10, 10))
            elif c["Name"] in ("BdPlace", "BdFight", "BdLooks"): d.rectangle((x, y, x + w, y + h), outline=(96, 86, 64))
            elif c["Type"] == "Button" and c["Name"].startswith("Bd"): d.rectangle((x, y, x + w, y + h), fill=(58, 50, 36) if c["Enabled"] else (36, 34, 30), outline=(150, 128, 80))
            if not c["Text"].strip(): continue
            f = font(c["Font"], a["Scale"]); up, down = f.getmetrics(); ls = lines(c["Text"], f, c["Tw"], c["Wrap"]); total = (up + down) * len(ls)
            tx, ty = c["Tx"] - ox, c["Ty"] - oy
            top = ty if "Top" in c["Align"] or c["Align"] == "Default" or c["Scrolls"] else ty + (c["Th"] - total) / 2
            for i, l in enumerate(ls):
                yy = top + i * (up + down)
                if c["Scrolls"] and yy + up > ty + c["Th"]: break
                free = c["Tw"] - f.getlength(l); xx = tx + (free if "Right" in c["Align"] else free / 2 if "Center" in c["Align"].replace("VCenter", "").replace("HCenter", "Center") else 0)
                d.text((xx, yy), l, font=f, fill=col(c["TextColour"], (224, 214, 189)) if c["Enabled"] else (115, 110, 97))
        img.convert("RGB").save(os.path.join(sys.argv[2], a["Page"].replace(" ", "-") + ".png"))
sys.exit(0 if ok else 1)
