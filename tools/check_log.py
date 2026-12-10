"""Rule 7.6 (m2/rules-offline.md): nothing the real mod logs, or puts in its health line, may come from a world or from an error's message.
Every value put into a log or health text must be on the list below. Anything new fails until someone has read it."""
import pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
ALLOWED = {
    "Trouble.Of(e)", "Core.Trouble.Of(e)",          # the kind and place of an error, never its message
    "problem",                                      # fixed words or an error's kind and place (DossierFile.Read), or a missing member's name
    "command.GetType().Name", "what", "where",      # the mod's own fixed words
    "missing", "name", "part", "string.Join(\", \", missing)", "hook.Name",
    "poster",                                       # a poster another mod uses: its own item id, not who it is about
    "e.GetBaseException().GetType().Name",          # its kind alone
    "e.GetType().Name", "c.Manifest.Version", "Data()", "Options.Current.Describe()", "Join(on)", "Join(off)", "s_health",
    "(Supported ? \"\" : \"; it is off for the rest of the session\")",
}


def sources(root):
    return {p.relative_to(root).as_posix(): p.read_text(encoding="utf-8-sig") for p in sorted(root.glob("*.cs")) + sorted(root.glob("Core/*.cs"))
            + sorted(root.glob("Game/*.cs")) + sorted(root.glob("Ui/*.cs"))}


def holes(text):
    """The { } parts of an interpolated text, nested braces and texts included."""
    out, depth, start = [], 0, 0
    for i, ch in enumerate(text):
        if ch == "{":
            depth += 1
            if depth == 1: start = i + 1
        elif ch == "}" and depth:
            depth -= 1
            if depth == 0: out.append(text[start:i].strip())
    return out


def problems(files):
    bad, seen = [], 0
    for name, text in files.items():
        for n, line in enumerate(text.splitlines(), 1):
            call = re.search(r"(?:\.Log|LogError|off\.Add|on\.Add)\((.*)\);", line) or re.search(r"(s_health = )(.*);", line)
            if not call or re.search(r"(?:\.Log|LogError|off\.Add|on\.Add)\($", line): 
                if re.search(r"(?:\.Log|LogError|Console\.Write\w*)\(", line) and not call: bad.append(f"{name}:{n}: not read: {line.strip()[:120]}")
                continue
            seen += 1
            argument = call.group(call.lastindex)
            if not argument.startswith(("$\"", "\"")) and argument not in ALLOWED: bad.append(f"{name}:{n}: not a fixed text: {argument[:100]}")
            if argument.startswith("$"):
                bad += [f"{name}:{n}: {h}" for h in holes(argument) if h not in ALLOWED]
            if ".Message" in argument: bad.append(f"{name}:{n}: an error's message")
    return bad, seen


if __name__ == "__main__":
    files = sources(ROOT)
    bad, seen = problems(files)
    print(f"{'PASS' if not bad and seen >= 12 else 'FAIL'} {seen} log and health lines in {len(files)} files: {len(bad)} not allowed", *bad, sep="\n  ")
    ok = not bad and seen >= 12
    where = "Game/Situation.cs"
    for label, line in {"a target's name": 'LogError($"{cold.Name} is here");', "an error's message": 'LogError($"x failed: {e.Message}");', "a whole error": 'LogError($"x: {e}");',
                        "text made elsewhere": "LogError(text);", "a line it cannot read": "Console.WriteLine(target"}.items():
        found = problems({**files, where: files[where] + "\n    BountyDossiersMod.Context?." * (not line.startswith("Console")) + "\n" * line.startswith("Console") + line})[0]
        caught = len(found) > len(bad)
        ok &= caught
        print("PASS" if caught else "FAIL", "control caught:", label)
    print("ALL PASS" if ok else "FAILED")
    sys.exit(0 if ok else 1)
