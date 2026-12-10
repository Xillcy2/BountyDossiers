#!/usr/bin/env python3
"""Every poster name in the game's own font against the width its box on the map gets (the NAME lines of the check program's `map` mode).
    python3 tools/check_names.py <map log> <the game's fonts folder>
A name must fit, and its box may be at most 25 pixels wider on each side (its tooltip covers the whole box). Scripts the font lacks are not judged."""
import os, sys
from PIL import ImageFont
FONT = ImageFont.truetype(os.path.join(sys.argv[2], "Exo2-SemiBold.ttf"), 25 * 40 / 72)   # Kenshi_StandardFont_Medium: 13.89 pixels
names = [l.rstrip("\r\n").split("|", 2)[1:] for l in open(sys.argv[1], encoding="utf8") if l.startswith("NAME|")]
def judge(width, name):
    real = FONT.getlength(name)
    return "does not fit" if real + 1 > width else "too wide" if (width - real) / 2 > 25 else None
bad = [(n, w, round(FONT.getlength(n), 1), why) for w, n in names if (why := judge(float(w), n))]
for b in bad: print("  ", b)
control = judge(len("The Iron Head") * 13 + 16, "The Iron Head") == "too wide" and judge(60, "The Iron Head") == "does not fit"
ok = len(names) > 50 and not bad and control
print(("PASS" if ok else "FAIL") + f" 12.9 {len(names)} names measured, {len(bad)} wrong; controls (the old width, and one too narrow) caught: {control}")
sys.exit(0 if ok else 1)
