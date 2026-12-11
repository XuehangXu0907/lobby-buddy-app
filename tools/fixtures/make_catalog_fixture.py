"""Build tests/fixtures/catalog/en_US.json (LCU cherry-augments shape) from the montage augment catalog.

Usage: python -I tools/fixtures/make_catalog_fixture.py [source_catalog.json] [output.json]
The source is read-only. Icon paths are dropped.
"""
import json
import pathlib
import sys

DEFAULT_SOURCE = r"E:\VideoForCreate\.montage-cache\augments\catalog.json"
DEFAULT_OUT = pathlib.Path(__file__).resolve().parents[2] / "tests" / "fixtures" / "catalog" / "en_US.json"


def main() -> None:
    src = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else DEFAULT_SOURCE)
    out = pathlib.Path(sys.argv[2]) if len(sys.argv) > 2 else DEFAULT_OUT
    data = json.loads(src.read_text(encoding="utf-8"))
    entries = [
        {
            "id": a["id"],
            "nameTRA": a["name"],
            "rarity": a["rarity"],
            # Mayhem (ARAM) augment ids are 1000 or more; lower ids are Arena augments.
            "augmentNameId": f"ARAM_{a['id']}" if a["id"] >= 1000 else f"Arena_{a['id']}",
        }
        for a in data["augments"]
    ]
    # Synthetic Arena duplicates: same names as ARAM entries, so Match must prefer the ARAM id.
    entries.append({"id": 90001, "nameTRA": "Mystic Punch", "rarity": "kSilver", "augmentNameId": "Arena_MysticPunch"})
    entries.append({"id": 90002, "nameTRA": "Dual Wield", "rarity": "kSilver", "augmentNameId": "Arena_DualWield"})
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(entries, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"wrote {len(entries)} entries to {out}")


if __name__ == "__main__":
    main()
