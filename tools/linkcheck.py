# Finds broken relative links in the repo's Markdown files. Run from the repo root: python tools/linkcheck.py
import glob
import os
import re
import sys

root = sys.argv[1] if len(sys.argv) > 1 else "."
bad = 0
for f in glob.glob(os.path.join(root, "**", "*.md"), recursive=True):
    norm = f.replace(os.sep, "/")
    if "/bin/" in norm or "/obj/" in norm:
        continue
    with open(f, encoding="utf-8") as fh:
        text = fh.read()
    for m in re.finditer(r"\]\(([^)#]+)(#[^)]*)?\)", text):
        target = m.group(1)
        if target.startswith(("http:", "https:", "mailto:")):
            continue
        path = os.path.normpath(os.path.join(os.path.dirname(f), target))
        if not os.path.exists(path):
            print("BROKEN", norm, "->", target)
            bad += 1
print("broken links:", bad)
sys.exit(1 if bad else 0)
