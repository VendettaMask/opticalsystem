"""Check the scoped review, images, and frozen gallery reference identities."""
import hashlib
import json
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent
GALLERY = ROOT.parent / "all-output-visual-comparison" / "representative-six"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def main():
    inventory = read(ROOT / "inventory.json")
    audit = read(ROOT / "audit.json")
    expected = {x["index"]: x for x in inventory["outputs"] if x["group"] != "previously-fixed"}
    actual = {x["index"]: x for x in audit["items"]}
    assert len(actual) == len(audit["items"]) == 69 and actual.keys() == expected.keys()
    assert hashlib.sha256(Path(inventory["source"]).read_bytes()).hexdigest() == audit["sourceSha256"] == inventory["sourceSha256"]
    gallery = read(GALLERY / "gallery-data.json")
    lens = next(x for x in gallery["lenses"] if x["sha256"] == audit["sourceSha256"])
    images = set()
    new_images = []
    evidence_count = 0
    for index, item in actual.items():
        original = expected[index]
        assert item["key"] == original["key"] and item["group"] == original["group"]
        result = lens["results"][item["key"]]
        assert result["review"]["disposition"] == item["disposition"]
        assert result["review"]["id"] == f"afocal-remaining-{index:02d}"
        previous = original.get("originalCurrent") or original["current"]
        assert (GALLERY / (result.get("originalCurrent") or result["current"])).resolve() == (GALLERY / previous).resolve()
        assert result.get("native") == original.get("native")
        for side in (previous, original.get("native")):
            if side:
                images.add((GALLERY / side).resolve())
        for entry in item["evidence"]:
            path = (ROOT / entry).resolve()
            assert path.is_file() and path.stat().st_size > 0, path
            evidence_count += 1
        if item.get("updatedImage"):
            path = (ROOT / item["updatedImage"]).resolve()
            assert path == (GALLERY / result["current"]).resolve()
            images.add(path)
            new_images.append({"index": index, "key": item["key"], "path": item["updatedImage"],
                               "sha256": hashlib.sha256(path.read_bytes()).hexdigest()})
    for path in images:
        with Image.open(path) as image:
            image.verify()
    receipt = {"reviewedCount": len(actual), "sourceSha256": audit["sourceSha256"],
               "allReviewIdentitiesMatch": True, "allHistoricalImageReferencesPreserved": True,
               "allNativeImageReferencesPreserved": True, "declaredEvidenceFilesChecked": evidence_count,
               "distinctImagesDecoded": len(images), "updatedImages": new_images,
               "scope": "Scoped evidence integrity only; not an optical numerical certificate"}
    (ROOT / "image-and-review-verification.json").write_text(json.dumps(receipt, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({key: value for key, value in receipt.items() if key != "updatedImages"}, ensure_ascii=False))


if __name__ == "__main__":
    main()
