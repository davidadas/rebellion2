# Translating the game

Put one UTF-8 XML file per language in `Content/Localization`, alongside the `Packs` directory.
Restart the game, open **Options → UI → Language**, choose the language and select **Apply**.
In the Unity project the corresponding path is `Assets/Content/Localization`.

The [Polish sample](../../Tools/Modding/Localization/pl.xml) changes a few labels, a tutorial prompt,
the multiplayer game count, a fleet report and an encyclopedia entry. You can test the file in
the game without installing Unity.

```xml
<Localization Language="pl">
  <String Key="Tutorial.Skip">Czy chcesz pominąć samouczek?</String>
  <String Key="Status.Day">Dzień {0}</String>
  <String Key="{fleet} has arrived at {system}.">Do układu {system} przybywa {fleet}.</String>
  <Pack ID="classic-galactic-civil-war">
    <String Key="OFAL004.EncyclopediaDescription">Przykładowy opis postaci.</String>
  </Pack>
</Localization>
```

## Getting the English text

The [interface template](../../Tools/Modding/Localization/interface.xml) contains the shared labels and
prompts. To include a pack's reports, names and encyclopedia entries, run the following command
from the repository root with Python 3.9 or later. Replace the pack path with the folder containing
your `pack.xml`.

```shell
python Tools/Modding/Localization/export.py Assets/Content/Packs/ClassicGalacticCivilWar pl pl.xml
```

The exporter writes a new file and refuses to overwrite an existing translation. Run it again with
a different output name after a game update to compare the English text.

## Editing a translation

- Use a language code such as `pl` or `fr-CA`. The language menu uses its native name.
- Translate the text between the tags. Keep each `Key` exactly as written, including any spaces.
  Short labels and report sentences use their English wording as the key.
- Keep all placeholders, including `{0}`, `{system}` and `{fleet}`. You can change their order.
  Preserve line breaks and spaces that separate parts of a sentence.
- Omit untranslated entries. Unity checks the parent language first, then English. For example,
  a missing entry in `fr-CA` can come from `fr` if both are installed. If no file supplies the
  entry, the game uses the wording from the interface or active content pack.
- Put entries shared across packs directly under `Localization`. Use `Pack` for wording that only
  applies to one pack. A matching pack entry takes precedence. Use each key once per section.
- For a single unit, use its type ID followed by `.EncyclopediaDescription` or `.DisplayName`.
  Editing a description leaves all of the unit's stats and artwork in the installed pack.

## Translating counts

For numbered placeholders that hold a quantity, use Unity's
[plural formatter](https://docs.unity3d.com/Packages/com.unity.localization@1.5/manual/Smart/Plural-Formatter.html)
to supply the forms your language needs. In the Polish example below, `{0}` prints the count
and the second placeholder chooses the word for 1, 2 or 5 games.

```xml
<String Key="Online.FoundGames">Znaleziono {0} {0:plural:grę|gry|gier}</String>
```

Adjust the forms when translating the English template. For example, English uses two forms
for this message and Polish uses three. Named report placeholders such as `{fleet}` still take
the name supplied by the game.

## Saved games and multiplayer

Language files are local to each player. They do not change the selected mods or campaign settings.
The game saves finished report text. After loading a save, a report with values already filled in
keeps its stored wording unless that entire sentence has a translation. Text inside images and
videos requires separate artwork or media changes.
