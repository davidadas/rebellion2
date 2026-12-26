import importlib.util
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location(
    "install_build_media", Path(__file__).parents[1] / "install_build_media.py"
)
stager = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(stager)


class InstallBuildMediaTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.media = self.root / "media checkout"
        self.assets = self.root / "game checkout/Assets"
        for name in stager.SCHEMAS:
            self.write(self.assets, stager.SCHEMA_ROOT / name, "engine schema")
        self.write(self.media, "Content/catalog.xml", "catalog")
        (self.media / "Content/Packs").mkdir(parents=True)
        (self.media / "UnityAssets").mkdir(parents=True)

    def test_install_build_media_mirrors_content_and_preserves_custom_files(self):
        self.write(self.media, "Content/Packs/pack.xml", "current content")
        self.write(
            self.media,
            "Content/Application/MainMenu/Models/citadel.glb",
            "current model",
        )
        self.write(self.assets, "Content/Packs/old.xml", "stale content")
        self.write(self.assets, "Art/Models/MainMenu/old/model.obj", "stale model")

        stager.install_build_media(self.media, self.assets)

        self.assertEqual(
            "current content", (self.assets / "Content/Packs/pack.xml").read_text()
        )
        self.assertEqual(
            "current model",
            (
                self.assets / "Content/Application/MainMenu/Models/citadel.glb"
            ).read_text(),
        )
        self.assertFalse((self.assets / "Content/Packs/old.xml").exists())
        self.assertEqual(
            "stale content", (self.backup() / "Content/Packs/old.xml").read_text()
        )
        self.assertTrue((self.assets / "Art/Models/MainMenu/old/model.obj").exists())

    def test_install_build_media_preserves_existing_metadata(self):
        self.write(self.media, "Content/pack.xml", "content")
        self.write(self.media, "Content/pack.xml.meta", "incoming metadata")
        self.write(self.assets, "Content/pack.xml.meta", "existing metadata")
        self.write(self.assets, "Content/removed/stale.xml", "stale content")
        self.write(self.assets, "Content/removed/stale.xml.meta", "retained metadata")

        stager.install_build_media(self.media, self.assets)

        self.assertEqual(
            "existing metadata", (self.assets / "Content/pack.xml.meta").read_text()
        )
        self.assertEqual(
            "retained metadata",
            (self.assets / "Content/removed/stale.xml.meta").read_text(),
        )
        self.assertFalse((self.assets / "Content/removed/stale.xml").exists())

    def test_install_build_media_overlays_unity_assets_with_metadata(self):
        self.write(self.media, "UnityAssets/Art/planet.asset", "new asset")
        self.write(self.media, "UnityAssets/Art/planet.asset.meta", "asset metadata")
        self.write(self.assets, "Art/planet.asset", "old asset")
        self.write(self.assets, "Art/unrelated.asset", "keep")

        stager.install_build_media(self.media, self.assets)

        self.assertEqual("new asset", (self.assets / "Art/planet.asset").read_text())
        self.assertEqual(
            "asset metadata", (self.assets / "Art/planet.asset.meta").read_text()
        )
        self.assertEqual("keep", (self.assets / "Art/unrelated.asset").read_text())

    def test_install_build_media_excludes_finder_files(self):
        for directory in ("Content", "UnityAssets/Art"):
            self.write(self.media, directory + "/.DS_Store", "finder")

        stager.install_build_media(self.media, self.assets)

        self.assertEqual([], list(self.assets.rglob(".DS_Store")))

    def test_install_build_media_retires_previous_icons_on_repeated_setup(self):
        icons = ("rebellion2_icon.png", "rebellion2_editor_icon.png")
        for name in icons:
            self.write(self.media, "UnityAssets/Art/Branding/" + name, name)
            self.write(
                self.media, "UnityAssets/Art/Branding/" + name + ".meta", "release guid"
            )
            self.write(self.assets, "GameIcon/" + name, name)
            self.write(self.assets, "GameIcon/" + name + ".meta", "release guid")
        self.write(self.assets, "GameIcon.meta", "previous folder guid")

        stager.install_build_media(self.media, self.assets)
        stager.install_build_media(self.media, self.assets)

        self.assertFalse((self.assets / "GameIcon").exists())
        self.assertFalse((self.assets / "GameIcon.meta").exists())
        self.assertEqual([], self.backups())
        for name in icons:
            self.assertEqual(name, (self.assets / "Art/Branding" / name).read_text())
            self.assertEqual(
                "release guid",
                (self.assets / "Art/Branding" / (name + ".meta")).read_text(),
            )

    def test_install_build_media_keeps_unrelated_files_in_previous_icon_folder(self):
        icon = "rebellion2_icon.png"
        self.write(self.media, "UnityAssets/Art/Branding/" + icon, "icon")
        self.write(self.assets, "GameIcon/" + icon, "icon")
        self.write(self.assets, "GameIcon/other.png", "keep")
        self.write(self.assets, "GameIcon.meta", "keep guid")

        stager.install_build_media(self.media, self.assets)

        self.assertEqual("keep", (self.assets / "GameIcon/other.png").read_text())
        self.assertEqual("keep guid", (self.assets / "GameIcon.meta").read_text())

    def test_install_build_media_saves_edited_icons_outside_assets(self):
        icon = "rebellion2_icon.png"
        self.write(self.media, "UnityAssets/Art/Branding/" + icon, "official")
        self.write(self.assets, "GameIcon/" + icon, "local edit")
        self.write(self.assets, "GameIcon/" + icon + ".meta", "locally generated guid")

        stager.install_build_media(self.media, self.assets)
        stager.install_build_media(self.media, self.assets)

        backup = self.backup() / "GameIcon"
        self.assertEqual("local edit", (backup / icon).read_text())
        self.assertEqual(
            "locally generated guid", (backup / (icon + ".meta")).read_text()
        )
        self.assertEqual("official", (self.assets / "Art/Branding" / icon).read_text())

    def test_staging_preserves_engine_schemas_with_legacy_and_current_media(self):
        path = stager.SCHEMA_ROOT / "game-events.xsd"
        self.write(self.media, path, "old media schema")
        stager.install_build_media(self.media, self.assets)
        self.assertEqual("engine schema", (self.assets / path).read_text())

        (self.media / path).unlink()
        stager.install_build_media(self.media, self.assets, ci=True)
        for name in stager.SCHEMAS:
            self.assertEqual(
                "engine schema", (self.assets / stager.SCHEMA_ROOT / name).read_text()
            )

    def test_install_build_media_rejects_missing_schema_before_changing_assets(self):
        (self.assets / "Content/Application/Schemas/game-config.xsd").unlink()
        self.write(self.assets, "Content/keep.xml", "existing")

        with self.assertRaises(FileNotFoundError):
            stager.install_build_media(self.media, self.assets)

        self.assertEqual("existing", (self.assets / "Content/keep.xml").read_text())

    def test_dry_run_lists_changes_without_touching_existing_content(self):
        self.write(self.media, "Content/a.png", "updated")
        self.write(self.assets, "Content/a.png", "custom")
        self.write(self.assets, "Content/extra.png", "local")

        with patch("builtins.print") as output:
            stager.install_build_media(self.media, self.assets, dry_run=True)

        output.assert_any_call(f"Replace {Path('Content/a.png')}")
        output.assert_any_call(f"Remove {Path('Content/extra.png')}")
        output.assert_any_call(f"Back up {Path('Content/a.png')}")
        self.assertEqual("custom", (self.assets / "Content/a.png").read_text())
        self.assertTrue((self.assets / "Content/extra.png").exists())
        self.assertFalse((self.assets.parent / "UserSettings").exists())

    def test_sync_saves_only_local_changes_and_their_metadata(self):
        self.write(self.media, "Content/model.glb", "model")
        self.write(self.media, "Content/old.png", "old")
        stager.install_build_media(self.media, self.assets)

        self.write(self.media, "Content/model.glb", "new")
        self.write(self.assets, "Content/model.glb", "edited")
        self.write(self.assets, "Content/model.glb.meta", "local import")
        (self.media / "Content/old.png").unlink()
        stager.install_build_media(self.media, self.assets)
        stager.install_build_media(self.media, self.assets)

        self.assertFalse((self.backup() / "Content/old.png").exists())
        self.assertEqual("edited", (self.backup() / "Content/model.glb").read_text())
        self.assertEqual(
            "local import", (self.backup() / "Content/model.glb.meta").read_text()
        )
        self.assertEqual("new", (self.assets / "Content/model.glb").read_text())

    def test_ci_mirrors_without_creating_local_state(self):
        self.write(self.assets, "Content/extra.png", "stale")
        stager.install_build_media(self.media, self.assets, ci=True)
        self.assertFalse((self.assets / "Content/extra.png").exists())
        self.assertFalse((self.assets.parent / "UserSettings").exists())

    def test_unresolved_lfs_pointer_aborts_before_mirroring(self):
        self.write(self.assets, "Content/extra.png", "local")
        self.write(
            self.media,
            "UnityAssets/Art/UI/Information.png",
            "version https://git-lfs.github.com/spec/v1",
        )
        with self.assertRaisesRegex(ValueError, "git lfs pull"):
            stager.install_build_media(self.media, self.assets)
        self.assertEqual("local", (self.assets / "Content/extra.png").read_text())
        self.assertFalse((self.assets / "Content/catalog.xml").exists())

    def test_duplicate_unity_guids_abort_before_mirroring(self):
        for name in ("old", "new"):
            self.write(
                self.media, "UnityAssets/Art/" + name + ".png.meta", "guid: shared"
            )
        with self.assertRaisesRegex(ValueError, "Duplicate Unity GUID"):
            stager.install_build_media(self.media, self.assets)
        self.assertFalse((self.assets / "Content/catalog.xml").exists())

    def test_overlay_cannot_replace_runtime_content(self):
        self.write(self.media, "UnityAssets/Content/catalog.xml", "other")
        with self.assertRaisesRegex(ValueError, "conflicts"):
            stager.install_build_media(self.media, self.assets)
        self.assertFalse((self.assets / "Content/catalog.xml").exists())

    def test_missing_overlay_aborts_before_mirroring(self):
        (self.media / "UnityAssets").rmdir()
        self.write(self.assets, "Content/extra.png", "local")
        with self.assertRaises(FileNotFoundError):
            stager.install_build_media(self.media, self.assets)
        self.assertTrue((self.assets / "Content/extra.png").exists())

    def test_interrupted_copy_keeps_previous_bytes_and_baseline(self):
        self.write(self.media, "Content/asset.png", "original")
        stager.install_build_media(self.media, self.assets)
        self.write(self.media, "Content/asset.png", "new")
        self.write(self.assets, "Content/local.xml", "local")

        with (
            patch.object(stager, "copy_atomic", side_effect=OSError("interrupted")),
            self.assertRaises(OSError),
        ):
            stager.install_build_media(self.media, self.assets)
        self.assertEqual("original", (self.assets / "Content/asset.png").read_text())
        self.assertTrue((self.assets / "Content/local.xml").exists())
        stager.install_build_media(self.media, self.assets)
        self.assertEqual("new", (self.assets / "Content/asset.png").read_text())
        for backup in self.backups():
            self.assertFalse((backup / "Content/asset.png").exists())

    def test_menu_upgrade_retires_known_targets_and_keeps_one_information_guid(self):
        for suffix, value in (("", "sprite"), (".meta", "guid: one")):
            self.write(self.media, "UnityAssets/Art/UI/Information.png" + suffix, value)
            self.write(self.assets, "Art/ContentEditor/Information.png" + suffix, value)
        self.write(self.assets, "Art/Models/MainMenu/XWing.renderTexture", "old")
        self.write(self.assets, "Art/Models/MainMenu/custom.glb", "custom")
        stager.install_build_media(self.media, self.assets)
        stager.install_build_media(self.media, self.assets)
        self.assertEqual(
            [self.assets / "Art/UI/Information.png.meta"],
            list(self.assets.rglob("Information.png.meta")),
        )
        self.assertFalse(
            (self.assets / "Art/Models/MainMenu/XWing.renderTexture").exists()
        )
        self.assertTrue((self.assets / "Art/Models/MainMenu/custom.glb").exists())
        self.assertEqual(
            "old",
            (self.backup() / "Art/Models/MainMenu/XWing.renderTexture").read_text(),
        )

    def test_archiving_textures_preserves_custom_import_settings_and_active_textures(
        self,
    ):
        folder = "MainMenu/Planet/Textures/"
        for name in ("NormalMap.png", "clouds_03.png"):
            self.write(self.media, "Source/" + folder + name, "original")
            self.write(self.media, "Source/" + folder + name + ".meta", "settings")
            self.write(self.assets, "Art/" + folder + name, "original")
            self.write(self.assets, "Art/" + folder + name + ".meta", "settings")
        self.write(self.assets, "Art/" + folder + "NormalMap.png.meta", "custom")
        self.write(self.assets, "Art/" + folder + "clouds_02.png", "keep")

        stager.install_build_media(self.media, self.assets)

        self.assertFalse((self.assets / "Art" / folder / "clouds_03.png").exists())
        self.assertFalse((self.backup() / "Art" / folder / "clouds_03.png").exists())
        self.assertEqual(
            "custom",
            (self.backup() / "Art" / folder / "NormalMap.png.meta").read_text(),
        )
        self.assertEqual(
            "original", (self.backup() / "Art" / folder / "NormalMap.png").read_text()
        )
        self.assertTrue((self.assets / "Art" / folder / "clouds_02.png").exists())

    def backups(self):
        return list((self.assets.parent / "UserSettings").glob("previous-media-*"))

    def backup(self):
        (backup,) = self.backups()
        return backup

    @staticmethod
    def write(root, relative, contents):
        path = root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(contents)
