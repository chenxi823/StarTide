"""Refresh the bundled Chinese UI font after editing game text (requires fonttools)."""
import argparse
import os
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

assets = Path(__file__).resolve().parent.parent / "Assets"
output = assets / "Resources" / "StarTideSC.ttf"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("font", type=Path, nargs="?",
                    default=Path(os.environ.get("SystemRoot", "C:/Windows")) / "Fonts/NotoSansSC-VF.ttf")
parser.add_argument("--check", action="store_true", help="Check glyph coverage without modifying the font")
args = parser.parse_args()
font = TTFont(output if args.check else args.font, recalcTimestamp=False)
characters = set(range(32, 127))
for file in (assets / "StarTide").glob("*.cs"):
    characters.update(ord(c) for c in file.read_text(encoding="utf-8-sig") if ord(c) > 126)
missing = characters.difference(font.getBestCmap())
if missing:
    raise SystemExit("Missing characters: " + "".join(chr(c) for c in sorted(missing)))
if not args.check:
    copyright_text = font["name"].getDebugName(0)
    notice = output.with_name("StarTideSC-OFL.txt").read_text(encoding="utf-8")
    if font["name"].getDebugName(1) != "Noto Sans SC" or not copyright_text or copyright_text not in notice:
        raise SystemExit("Use the Noto Sans SC variable font matching StarTideSC-OFL.txt.")
    options = subset.Options()
    options.name_IDs = ["*"]
    options.name_languages = ["*"]
    options.layout_features = []
    options.hinting = False
    subsetter = subset.Subsetter(options=options)
    subsetter.populate(unicodes=characters)
    subsetter.subset(font)
    instantiateVariableFont(font, {"wght": 520}, inplace=True)
    names = {1: "StarTide SC", 2: "Regular", 3: "StarTide SC 1.0", 4: "StarTide SC Regular",
             6: "StarTideSC-Regular", 16: "StarTide SC", 17: "Regular"}
    for name in font["name"].names:
        if name.nameID in names:
            name.string = names[name.nameID].encode(name.getEncoding())
    font.save(output)
print(f"{output.name} covers all {len(characters)} required characters.")
