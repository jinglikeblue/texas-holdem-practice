"""Build the redistributable static game font with fontTools from Noto Sans SC VF.

Run after adding Chinese UI strings. No Python dependency is needed to build/play the game.
"""
from pathlib import Path
import sys
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

root = Path(__file__).resolve().parent.parent / "Assets" / "Holdem"
source = Path(sys.argv[1] if len(sys.argv) > 1 else "C:/Windows/Fonts/NotoSansSC-VF.ttf")
font = TTFont(source)
assert font["name"].getDebugName(1) == "Noto Sans SC"
chars = set("".join(chr(c) for c in range(32, 127)) + "，。！：？…·—–−×÷（）　、％～→←✓♠♥♣♦")
# Player names are entered at runtime. Keep the full basic Han range accepted by RoomProtocol.
chars.update(chr(c) for c in range(0x4e00, 0x9ff0))
# Room errors are rendered by the Unity client too. Exclude generated server files.
for filename in [*root.rglob("*.cs"), *(root.parents[1] / "Server").glob("*.cs")]:
    chars.update(c for c in filename.read_text(encoding="utf-8") if ord(c) > 127 and c != "\ufeff")

missing = sorted(c for c in chars if ord(c) not in font.getBestCmap())
if missing:
    print("Unmapped:", missing)
opts = subset.Options()
opts.name_IDs += [13, 14]
subsetter = subset.Subsetter(options=opts)
subsetter.populate(text="".join(sorted(chars)))
subsetter.subset(font)
instantiateVariableFont(font, {"wght": 480}, inplace=True)
# Use our own name to distinguish this limited, non-variable derivative.
for key, value in [(1, "Practice Sans"), (2, "Regular"), (3, "Practice Sans 1.0"),
                   (4, "Practice Sans"), (6, "PracticeSans-Regular"), (16, "Practice Sans"), (17, "Regular")]:
    font["name"].removeNames(nameID=key)
    font["name"].setName(value, key, 3, 1, 0x409)
font.save(root / "Resources" / "PracticeSans.ttf")
print(f"{len(font.getBestCmap())} mapped glyphs")
