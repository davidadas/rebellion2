"""Stage runtime content and Unity assets, preserving local changes outside Assets."""

import argparse
import hashlib
import json
import shutil
import stat
import tempfile
from pathlib import Path


SCHEMA_ROOT = Path("Content/Application/Schemas")
SCHEMAS = (
    "game-config.xsd",
    "game-events.xsd",
    "generation-config.xsd",
    "message-definitions.xsd",
)


def check_path(path):
    try:
        info = path.lstat()
    except FileNotFoundError:
        return
    if stat.S_ISLNK(info.st_mode) or (
        getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    ):
        raise ValueError(f"Cannot stage media through a linked path: {path}")


def files(root, *, metadata):
    check_path(root)
    for child in root.iterdir():
        if child.name == ".DS_Store" or (not metadata and child.suffix == ".meta"):
            continue
        check_path(child)
        if child.is_dir():
            yield from files(child, metadata=metadata)
        elif child.is_file():
            yield child


def fingerprint(path, *, source=False):
    with path.open("rb") as stream:
        if source and stream.read(48).startswith(
            b"version https://git-lfs.github.com/spec/"
        ):
            raise ValueError(f"Run git lfs pull before installing media: {path}")
        stream.seek(0)
        return hashlib.file_digest(stream, "sha256").hexdigest()


def is_engine_schema(relative):
    """Reserve the schema directory even when staging older media checkouts."""
    return relative.as_posix().casefold().startswith(SCHEMA_ROOT.as_posix().casefold() + "/")


def source_files(media):
    """Validate both inputs before updating either destination."""
    catalog = media / "Content/catalog.xml"
    if not catalog.is_file():
        raise FileNotFoundError(f"Required build media is missing: {catalog}")
    if not (media / "Content/Packs").is_dir():
        raise FileNotFoundError(f"Missing content packs: {media / 'Content/Packs'}")

    for path in files(media / "Content", metadata=False):
        relative = path.relative_to(media)
        if not is_engine_schema(relative):
            yield relative, path
    overlay = media / "UnityAssets"
    guids = {}
    for path in files(overlay, metadata=True):
        if path.suffix == ".meta":
            for line in path.read_text(encoding="utf-8-sig").splitlines():
                if line.startswith("guid:"):
                    guid = line.split(":", 1)[1].strip().lower()
                    if guid in guids:
                        raise ValueError(
                            f"Duplicate Unity GUID in {path} and {guids[guid]}"
                        )
                    guids[guid] = path
                    break
        relative = path.relative_to(overlay)
        if relative.parts[0].casefold() in ("content", "content.meta"):
            raise ValueError(f"Unity overlay conflicts with runtime content: {path}")
        yield relative, path


def retired_assets(media, incoming):
    """Return known old overlay paths only when their replacements are available."""
    for icon in ("rebellion2_icon.png", "rebellion2_editor_icon.png"):
        replacement = Path("Art/Branding") / icon
        if replacement in incoming:
            yield Path("GameIcon") / icon, media / "UnityAssets" / replacement
    info = Path("Art/UI/Information.png")
    if info in incoming:
        yield Path("Art/ContentEditor/Information.png"), media / "UnityAssets" / info

    textures = Path("MainMenu/Planet/Textures")
    for name in (
        "NormalMap",
        "clouds_03",
        "cloudscap_05",
        "terrestrialdetail_04_normal",
    ):
        old = Path("Art") / textures / (name + ".png")
        archived = media / "Source" / textures / old.name
        if old not in incoming and archived.is_file():
            yield old, archived

    for name in (
        "DeathStar",
        "Holocron",
        "HqCitadel",
        "Medallion_Empire",
        "Medallion_Rebel",
        "StarDestroyer",
        "XWing",
        "IconAtlas",
    ):
        yield Path("Art/Models/MainMenu") / (name + ".renderTexture"), None
    for name in ("Planet.renderTexture", "PlanetComposite.mat"):
        yield Path("Art/MainMenu/Planet/Generated") / name, None


def check_destination(assets, relative, directories):
    path = assets / relative
    check_path(path)
    for parent in relative.parents:
        if parent in directories:
            break
        directories.add(parent)
        directory = assets / parent
        check_path(directory)
        if directory.exists() and not directory.is_dir():
            raise NotADirectoryError(directory)
    if path.exists() and not path.is_file():
        raise IsADirectoryError(path)


def copy_atomic(source, target, temporary):
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, temporary)
    temporary.replace(target)


def plan_retirements(media, assets, incoming, directories, ci):
    """Keep a customized file and its Unity import settings together in the backup."""
    removals = set()
    backups = set()
    for old, replacement in retired_assets(media, incoming):
        if old in incoming:
            continue
        pair = set()
        changed = False
        for suffix in ("", ".meta"):
            relative = Path(str(old) + suffix)
            check_destination(assets, relative, directories)
            path = assets / relative
            if not path.is_file():
                continue
            pair.add(relative)
            if ci or changed:
                continue
            expected = Path(str(replacement) + suffix) if replacement else None
            changed = (
                not expected
                or not expected.is_file()
                or fingerprint(path) != fingerprint(expected)
            )
        removals.update(pair)
        if changed:
            backups.update(pair)
    return removals, backups


def plan_install(media, assets, previous, ci):
    """Compare both trees before copying or deleting any files."""
    incoming = set()
    directories = set()
    hashes = {}
    copies = {}
    backups = set()
    checked = set()
    for name in SCHEMAS:
        relative = SCHEMA_ROOT / name
        check_destination(assets, relative, directories)
        if not (assets / relative).is_file():
            raise FileNotFoundError(f"Required engine schema is missing: {assets / relative}")
    for relative, source in source_files(media):
        key = relative.as_posix().casefold()
        if key in checked:
            raise ValueError(f"Media paths differ only by case: {relative}")
        checked.add(key)
        incoming.add(relative)
        check_destination(assets, relative, directories)
        desired = fingerprint(source, source=True)
        hashes[relative.as_posix()] = desired
        target = assets / relative
        if target.exists():
            current = fingerprint(target)
            if current == desired:
                continue
            if not ci and previous.get(relative.as_posix()) != current:
                backups.add(relative)
        copies[relative] = source

    removals, retired_backups = plan_retirements(
        media, assets, incoming, directories, ci
    )
    backups.update(retired_backups)
    content = assets / "Content"
    if content.exists():
        for path in files(content, metadata=False):
            relative = path.relative_to(assets)
            if relative in incoming or is_engine_schema(relative):
                continue
            removals.add(relative)
            if not ci and previous.get(relative.as_posix()) != fingerprint(path):
                backups.add(relative)

    for relative in list(backups):
        sidecar = Path(str(relative) + ".meta")
        if relative.suffix != ".meta" and (assets / sidecar).is_file():
            check_destination(assets, sidecar, directories)
            backups.add(sidecar)

    return hashes, copies, removals, backups


def prune_empty_directories(assets, removals):
    directories = {p for path in removals for p in path.parents if p.parts}
    for relative in sorted(directories, key=lambda p: -len(p.parts)):
        directory = assets / relative
        if directory.is_dir() and not any(directory.iterdir()):
            directory.rmdir()
            if relative.as_posix() in (
                "GameIcon",
                "Art/Models",
                "Art/Models/MainMenu",
                "Art/MainMenu/Planet/Generated",
            ):
                directory.with_suffix(".meta").unlink(missing_ok=True)


def install_build_media(media, assets, *, dry_run=False, ci=False):
    media, assets = Path(media).absolute(), Path(assets).absolute()
    settings = assets.parent / "UserSettings"
    manifest = settings / "installed-media.json"
    if media.resolve().is_relative_to(
        assets.resolve()
    ) or assets.resolve().is_relative_to(media.resolve()):
        raise ValueError(
            "Keep the source media checkout outside the destination assets."
        )
    check_path(settings)
    check_path(manifest)
    previous = {}
    if not ci and manifest.is_file():
        previous = json.loads(manifest.read_text(encoding="utf-8"))

    hashes, copies, removals, backups = plan_install(media, assets, previous, ci)
    if dry_run:
        for relative in sorted(backups):
            print(f"Back up {relative}")
        for relative in sorted(removals):
            print(f"Remove {relative}")
        for relative in sorted(copies):
            action = "Replace" if (assets / relative).exists() else "Add"
            print(f"{action} {relative}")
        return

    if backups:
        settings.mkdir(parents=True, exist_ok=True)
        backup = Path(tempfile.mkdtemp(prefix="previous-media-", dir=settings))
        print(f"Saving previous local media to {backup}")
        for relative in sorted(backups):
            target = backup / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(assets / relative, target)

    # Publish each complete file atomically and only advance the baseline after a full run.
    assets.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=assets.parent) as staging:
        temporary = Path(staging) / "incoming"
        for relative, source in copies.items():
            copy_atomic(source, assets / relative, temporary)
        for relative in removals:
            (assets / relative).unlink(missing_ok=True)
        prune_empty_directories(assets, removals)
        if not ci:
            settings.mkdir(parents=True, exist_ok=True)
            temporary.write_text(json.dumps(hashes, sort_keys=True), encoding="utf-8")
            temporary.replace(manifest)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("media", type=Path)
    parser.add_argument("assets", type=Path)
    parser.add_argument(
        "--dry-run", action="store_true", help="Preview changes without writing files."
    )
    parser.add_argument(
        "--ci", action="store_true", help="Skip backups on disposable CI checkouts."
    )
    args = parser.parse_args()
    install_build_media(args.media, args.assets, dry_run=args.dry_run, ci=args.ci)


if __name__ == "__main__":
    main()
