"""Stage CI media on Windows and Unix hosts, preserving Unity metadata."""

import argparse
from filecmp import cmp
from pathlib import Path
import shutil
import tempfile


def excluded(path, exclude_metadata):
    return path.name == ".DS_Store" or (
        exclude_metadata and path.name.endswith(".meta")
    )


def remove_stale(path, exclude_metadata):
    if excluded(path, exclude_metadata):
        return
    if path.is_dir():
        for child in path.iterdir():
            remove_stale(child, exclude_metadata)
        if not any(path.iterdir()):
            path.rmdir()
    else:
        path.unlink()


def copy_tree(source, destination, *, mirror, exclude_metadata):
    destination.mkdir(parents=True, exist_ok=True)
    if mirror:
        for child in destination.iterdir():
            if not (source / child.name).exists():
                remove_stale(child, exclude_metadata)
    for child in source.iterdir():
        if excluded(child, exclude_metadata):
            continue
        target = destination / child.name
        if child.is_dir():
            copy_tree(
                child, target, mirror=mirror, exclude_metadata=exclude_metadata
            )
        else:
            shutil.copy2(child, target)


def retire_game_icons(media, assets):
    legacy = assets / "GameIcon"
    branding = assets / "Art/Branding"
    source = media / "UnityAssets/Art/Branding"
    if not legacy.is_dir() or not source.is_dir():
        return
    if legacy.resolve() != assets.resolve() / legacy.name:
        raise ValueError(f"Cannot migrate icons through a linked directory: {legacy}")

    backup = None
    for name in ("rebellion2_icon.png", "rebellion2_editor_icon.png"):
        if not (source / name).is_file():
            continue
        previous = [path for path in (legacy / name, legacy / (name + ".meta")) if path.is_file()]
        if all(
            (branding / path.name).is_file() and cmp(path, branding / path.name, shallow=False)
            for path in previous
        ):
            for path in previous:
                path.unlink()
        else:
            if backup is None:
                settings = assets.parent / "UserSettings"
                settings.mkdir(exist_ok=True)
                backup = Path(tempfile.mkdtemp(prefix="previous-game-icons-", dir=settings))
                print(f"Saving previous local icon files to {backup}")
            for path in previous:
                path.rename(backup / path.name)
    if not any(legacy.iterdir()):
        legacy.rmdir()
        legacy.with_suffix(".meta").unlink(missing_ok=True)


def install_build_media(media, assets):
    media, assets = Path(media), Path(assets)
    schema = media / "Content/Application/Schemas/game-config.xsd"
    if not schema.is_file():
        raise FileNotFoundError(f"Required build media is missing: {schema}")
    for source, destination, mirror, exclude_metadata in (
        (media / "Content", assets / "Content", True, True),
        (media / "Models/MainMenu", assets / "Art/Models/MainMenu", True, True),
        (media / "UnityAssets", assets, False, False),
    ):
        copy_tree(
            source, destination, mirror=mirror, exclude_metadata=exclude_metadata
        )
    retire_game_icons(media, assets)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("media", type=Path)
    parser.add_argument("assets", type=Path)
    args = parser.parse_args()
    install_build_media(args.media, args.assets)


if __name__ == "__main__":
    main()
