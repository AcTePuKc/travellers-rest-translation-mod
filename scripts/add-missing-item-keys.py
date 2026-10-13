#!/usr/bin/env python3
"""Add the item-name keys the recipe panel found missing.

The game names an item one of two ways, and which one applies is a per-item flag:

  * ``nameId``, a text key such as ``itemRosemary``
  * ``Items/item_name_<id>``, a numeric key such as ``item_name_171``

Both exist for many items but not for all, and the Bulgarian files were generated
from a dataset that carries only the numeric form. Items whose ``nameId`` has no
matching entry therefore fall back to the asset name, which on this game is a string
like ``171 - Rosemary``.

The panel reported exactly which keys it could not resolve, and this script adds
them. Ten of the sixteen already have a translation under the numeric key, so the
Bulgarian is copied across rather than invented; five more use wording already
present in the file for the same object; one, ``itemMug``, is a guess and is marked
as such below. A running game is still the authority on whether a translation reads
well.

Only the local label file is touched. The canonical Crowdin dataset is a separate
repository and is deliberately left alone: it is the source of truth, and editing it
from here would put the two out of step without the upload that normally reconciles
them.

Usage:
    python scripts/add-missing-item-keys.py
"""

from __future__ import annotations

import argparse
from pathlib import Path

# key -> (Bulgarian, provenance)
#
# Provenance is recorded because most of these are copies, not new translations, and
# a later reader needs to know which ones to trust.
ADDITIONS: dict[str, tuple[str, str]] = {
    "itemRosemary": ("Розмарин", "copied from item_name_171"),
    "itemTomato": ("Домат", "copied from item_name_3010"),
    "itemCorn": ("Царевица", "copied from item_name_3016"),
    "itemPorridge": ("Каша", "copied from item_name_190"),
    "itemRoastedFish": ("Печена риба", "copied from item_name_191"),
    "itemSavoryPie": ("Солен пай", "copied from item_name_315"),
    "itemCupofTea": ("Чаша чай", "copied from item_name_314"),
    "itemAgingBarrel": ("Бъчва за отлежаване", "copied from item_name_669"),
    "itemSmallTable": ("Малка маса", "copied from item_name_1132"),
    "itemStool": ("Табуретка", "copied from item_name_660"),
    "itemChest": ("Сандък", "matches encyclopedia_entry6.8_text, 'Сандъците са контейнери'"),
    "itemTable": ("Маса", "matches itemSingleTable, 'Единична маса'"),
    "itemBench": ("Пейка", "matches quest_description_21, 'Изработи {0} малки пейки'"),
    "itemBarrel": ("Бъчва", "matches itemEmptyKeg, 'Празно буре', and ageingBarrelPopUp"),
    "itemMaltHouse": ("Малцова къща", "follows itemMaltedRye, 'Малцова ръж'"),
    "itemMug": ("Халба", "GUESS: dialogue says 'една халба'; could be 'Чаша'"),
}


def read_lines(path: Path) -> list[str]:
    with path.open(encoding="utf-8", newline="") as handle:
        return handle.read().split("\n")


def key_of(line: str) -> str | None:
    """The key of a label line, or None for a comment or blank."""
    if not line or line.startswith("#") or "=" not in line:
        return None
    return line.split("=", 1)[0]


def insert(lines: list[str], key: str, value: str) -> tuple[list[str], bool]:
    """Inserts a key in sorted position. Returns the lines and whether it was added."""
    for index, line in enumerate(lines):
        existing = key_of(line)
        if existing is None:
            continue
        if existing == key:
            return lines, False          # already present, never overwritten
        if existing > key:
            lines.insert(index, f"{key}={value}")
            return lines, True

    lines.append(f"{key}={value}")
    return lines, True


def main() -> int:
    repo = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--file", default=str(repo / "translations" / "labels.bg.txt"))
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    path = Path(args.file)
    if not path.exists():
        print(f"label file not found: {path}")
        return 1

    lines = read_lines(path)
    added: list[str] = []
    already: list[str] = []

    for key, (value, provenance) in ADDITIONS.items():
        lines, was_added = insert(lines, key, value)
        if was_added:
            added.append(f"{key}={value}    ({provenance})")
        else:
            already.append(key)

    for entry in added:
        print(f"  added   {entry}")
    for key in already:
        print(f"  present {key}")

    if not added:
        print("nothing to add; the file already has every key")
        return 0

    if args.dry_run:
        print(f"dry run: would add {len(added)} key(s) to {path}")
        return 0

    # The file uses LF and already ends with a newline, so the split above leaves a
    # final empty element that must be preserved rather than dropped.
    with path.open("w", encoding="utf-8", newline="") as handle:
        handle.write("\n".join(lines))

    print(f"wrote {len(added)} key(s) to {path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
