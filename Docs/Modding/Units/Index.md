# Editing units

Create and edit units in the content pack editor. Use **Starting setup** to place units in a
new campaign.

In scripts, `TypeID` identifies a design to spawn. An officer's `InstanceID` identifies that
character in events and starting assignments. Keep these IDs stable so existing references work.

Start a new campaign to test changes to unit stats and starting forces. Existing units load
their saved stats.

## Officer settings in XML

Use the officer's **Advanced** tab for these settings.

- `<AIBehavior Type="HoldPosition" />` keeps new AI mission assignments on the officer's current
  planet. Add `Conditionals` to limit when the rule applies.
- `ForceDiscoveryConditionals` adds requirements for discovering that officer's Force abilities.
  `$discoverer` refers to the officer doing the scan.

[Conditionals reference](../Scripting/Conditionals.md)
