"""
Build data/names.json: display names for the item IDs the bot reads from game memory.

  - weapons, armor, talismans, ashes: copied from the stat calculator's public/saveItems.json
    (weapons are keyed by base ID, without affinity and upgrade level; they include arrows and bolts)
  - goods: EquipParamGoods ID -> name, only for spells (IDs with a row in Magic.param),
    Great Runes and Physick tears (by name: contains "Great Rune" or ends with "tear", see is_wanted)

Usage (dev only; the output is committed and embedded in the exe):
  python3 -I scripts/build_names.py <stat-calculator dir> <ELDEN RING Game dir> <Paramdex ER dir>

<Game> must be unpacked with WitchyBND (regulation-bin/*.param, msg/engus/*-msgbnd-dcx).
"""

import json
import os
import sys


def main():
    calc_dir, game_dir, paramdex_dir = sys.argv[1:4]
    sys.path.insert(0, os.path.join(calc_dir, "scripts"))
    from build_buff_data import read_names
    from build_save_data import REGULATION_VERSION
    from extract_param import read_param

    with open(os.path.join(calc_dir, "public", "saveItems.json")) as f:
        data = json.load(f)

    _, magic_rows, _ = read_param(
        os.path.join(game_dir, "regulation-bin", "Magic.param"),
        os.path.join(paramdex_dir, "Defs", "MagicParam.xml"),
        REGULATION_VERSION,
    )
    spell_ids = {row["id"] for row in magic_rows}
    goods_names = read_names(game_dir, "GoodsName")

    def is_wanted(goods_id, name):
        if goods_id in spell_ids:
            return True
        return "Great Rune" in name or name.lower().endswith("tear")  # Crystal/Cracked Tear, Hardtear, Bubbletear

    data["goods"] = {
        str(i): name
        for i, name in sorted(goods_names.items())
        if name and name != "[ERROR]" and is_wanted(i, name)
    }

    out = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data", "names.json")
    with open(out, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, separators=(",", ":"), sort_keys=True)
    print(f"Wrote {out}: " + ", ".join(f"{len(v)} {k}" for k, v in data.items()))


if __name__ == "__main__":
    main()
