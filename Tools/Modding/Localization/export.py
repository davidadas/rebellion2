"""Combine the interface template with the text of an installed game pack."""

import argparse
from pathlib import Path
import xml.etree.ElementTree as xml

LABELS = {
    "DisplayName", "Label", "SystemsText", "FleetsText", "ShipsText", "TroopsText",
    "PersonnelText", "TrueText", "FalseText", "DisplayOffLabel", "Subject", "Body",
    "Title", "UnattributedSubject", "UnattributedBody", "DetailListHeaderTemplate",
    "DetailListItemTemplate", "TargetJoinedTemplate", "TargetNeutralTemplate",
    "PersonnelReturningTemplate", "PersonnelLostTemplate",
}


def pack_strings(folder):
    """Use type IDs for biographies and the exact authored wording for shared labels."""
    for path in sorted(folder.rglob("*.xml")):
        root = xml.parse(path).getroot()
        for item in root.iter():
            if item.tag in {"SetDisplayStatus", "CreateOffMapLocation"}:
                value = item.get("Status") or item.get("DisplayName")
                if value:
                    yield value, value
            text = item.text
            if text and text.strip() and not len(item):
                if item.tag in LABELS or (item.tag == "Text" and path.name == "game-events.xml"):
                    if item.tag == "DisplayName" and path.name == "message-definitions.xml":
                        continue
                    yield text, text
            type_id = item.findtext("TypeID")
            if not type_id:
                continue
            description = item.findtext("EncyclopediaDescription") or item.findtext("Description")
            if description:
                yield type_id + ".EncyclopediaDescription", description
            for stat in item.findall(".//EncyclopediaEntryStat"):
                value = stat.findtext("Value")
                if value and any(c.isalpha() for c in value):
                    yield value, value


def export(folder, language, output):
    """Write a new file, preserving any translations already on disk."""
    if not (folder / "pack.xml").is_file():
        raise ValueError("Choose a game pack folder containing pack.xml")
    tree = xml.parse(Path(__file__).with_name("interface.xml"))
    root = tree.getroot()
    root.set("Language", language)
    keys = {node.attrib["Key"] for node in root.findall("String")}
    for key, value in pack_strings(folder):
        if key not in keys:
            xml.SubElement(root, "String", Key=key).text = value
            keys.add(key)
    xml.indent(tree, space="  ")
    with output.open("xb") as stream:
        tree.write(stream, encoding="utf-8", xml_declaration=True)
    print(f"Wrote {len(keys)} strings to {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pack", type=Path, help="Folder containing pack.xml")
    parser.add_argument("language", help="Language code such as pl or fr-CA")
    parser.add_argument("output", type=Path, help="New XML file to create")
    args = parser.parse_args()
    export(args.pack, args.language, args.output)
