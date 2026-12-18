"""Refresh only the embedded WAVs and their index in the offline listening page."""
import base64
import json
import sys
import wave
from array import array
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
AUDIO = ROOT / "Assets/Holdem/Resources/Audio"
PAGE = ROOT / "Documents/德州扑克音效清单.html"
PREVIEWS = PAGE.parent / "Audio"

# Match TableAudio's resource keys. A shared clip gets one row even if several actions use it.
TABLE = [
    ("Applause", "提示", "获胜掌声", "你全下后净赢，或单手净赢至少 30 个大盲（300 筹码），派彩到账时播放一次"),
    ("Blinds", "筹码", "下盲注", "每手开始时投入小盲注和大盲注"),
    ("PitchA", "纸牌", "发底牌 A", "发底牌的第一声，随后与 B 交替"),
    ("PitchB", "纸牌", "发底牌 B", "发底牌的第二声，随后与 A 交替"),
    ("Flip", "纸牌", "翻面", "亮出底牌、翻开公共牌或结算摊牌"),
    ("Turn", "提示", "轮到你", "轮到你行动时，轻敲一声"),
    ("Check", "提示", "过牌敲桌", "玩家过牌时，连续敲桌两下"),
    ("Fold", "纸牌", "弃牌", "弃牌时，两张底牌滑回牌堆"),
    ("Slide", "筹码", "筹码滑出", "跟注、下注、加注或全下时推出筹码"),
    ("Small", "筹码", "小额落桌", "本次投入 1～20 枚筹码，未全下"),
    ("Stack", "筹码", "筹码堆落桌", "本次投入 21～149 枚筹码，未全下"),
    ("Push", "筹码", "大额推注", "投入至少 150 枚筹码，或全下（All in）"),
    ("Gather", "筹码", "筹码归池", "一轮下注结束，各家筹码汇入底池"),
    ("Deal", "纸牌", "摊开公共牌", "翻牌圈的三张公共牌向右摊开"),
    ("Sweep", "筹码", "派彩到账", "底池筹码到达赢家座位"),
    ("Return", "筹码", "退回筹码", "退回无人跟注的部分"),
    ("Win", "提示", "净赢提示", "普通净赢时响起两声，触发掌声时不叠加"),
    ("Clear", "纸牌", "收牌", "结算后收起桌上的牌"),
    ("Refill", "筹码", "补充筹码（已停用）", "仅保留试听样本，单机练习不再自动补码"),
]
LINES = [
    ("Check", "过牌"), ("Fold", "弃牌"), ("Call", "跟注"),
    ("Bet", "下注"), ("Raise", "加注"), ("Shove", "All in"),
]


def entries():
    for clip, category, name, scene in TABLE:
        yield f"Table/{clip}", category, name, scene
    # Adjacent takes make it easy to compare voices for the same action.
    for action, line in LINES:
        for voice, category, seats in [("Pine", "男声", "开桌时的偶数座位（含你）"), ("Jade", "女声", "开桌时的奇数座位")]:
            yield f"{voice}/{action}", category, line, f"{seats}报出「{line}」"


def encode(path, key, category, name, scene):
    with wave.open(str(path), "rb") as wav:
        if wav.getsampwidth() != 2:
            raise ValueError(f"{key}: expected 16-bit PCM")
        frames = wav.getnframes()
        ms = round(1000 * frames / wav.getframerate())
        samples = array("h", wav.readframes(frames))
        if sys.byteorder != "little":
            samples.byteswap()

    # The waveform shows the peak of each time bin. Only the display is normalized.
    width = 80
    peaks = [max(map(abs, samples[i * len(samples) // width:(i + 1) * len(samples) // width]), default=0)
             for i in range(width)]
    peak = max(peaks) or 1
    return dict(key=key, category=category, name=name, scene=scene, ms=ms,
                peaks=[round(15 * (p / peak) ** 0.65) for p in peaks],
                wav=base64.b64encode(path.read_bytes()).decode("ascii"))


def main():
    rows = list(entries())
    keys = {row[0] for row in rows}
    files = {}
    for root in (AUDIO, PREVIEWS):
        for path in root.rglob("*.wav"):
            key = path.relative_to(root).with_suffix("").as_posix()
            if key in files:
                # Retain the original audition copy, but embed the runtime clip only once.
                if key == "Table/Applause" and path.read_bytes() == files[key].read_bytes():
                    continue
                raise ValueError(f"Duplicate audio key {key} in {root} and {files[key]}")
            files[key] = path
    if len(rows) != len(keys) or keys != files.keys():
        raise ValueError(f"Check duplicate keys, missing WAVs {keys - files.keys()} or unlisted WAVs {files.keys() - keys}")
    page = PAGE.read_text(encoding="utf-8")
    marker = '<script id="clips" type="application/json">'
    start = page.index(marker) + len(marker)
    end = page.index("</script>", start)
    data = ",\n".join(json.dumps(encode(files[row[0]], *row), ensure_ascii=False) for row in rows)
    PAGE.write_bytes((page[:start] + "\n[\n" + data + "\n]\n" + page[end:]).encode("utf-8"))
    print(f"Updated sound catalog with {len(rows)} clips.")


if __name__ == "__main__":
    main()
