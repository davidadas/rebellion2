# Building a gameplay mod

Open a working copy of a gameplay mod in the standalone editor. Choose **Code > Create C# project**
to generate `Source/RebellionMod.csproj` and `Source/Mod.cs`. Install the .NET SDK for compilation.
**Code > Open with** remembers the editor you select. Save source files in that editor before using
**Build** (Ctrl+B or Cmd+B), Validate, Test, Export, or Publish. Build errors link to the affected source.
**Clean** removes the generated DLL. If you only have an exported DLL, restore the source
project to edit it. Creating a starter project requires moving the existing DLL to a safe backup.

The toolkit compiles C# files from Source against the installed game and Harmony. It uses an
isolated project and skips bin, obj, links, and hidden directories. Custom MSBuild targets and
additional package references do not participate in toolkit builds. Only the compiled DLL in
`Assemblies/` is needed at runtime. Keep a separate copy of your sources before distributing a ZIP.

Provide one public, parameterless `IGameMod` implementation. The game calls
`Initialize(ModContext mod)` once on startup and applies the assembly's Harmony patches. The game
supplies Harmony. Register result observers during initialization. Each new or restored session
attaches them to its own result bus. Each callback receives the current `GameRoot` and the result.
Keep campaign state on the campaign or its nodes. Test Harmony patches after game updates,
especially when targeting internal methods.

Code runs with the player's file and network privileges. Only approve code from authors you trust.
Changed DLLs require fresh approval and a restart. Multiplayer checks the ordered gameplay DLL
hashes, mod IDs and mod versions alongside the gameplay content. Keep simulation changes deterministic.

## Saving mod data

Use the `ModContext` passed to `Initialize`. Its `Data` accessor scopes keys to the mod ID across
versions. Client-only mods cannot supply gameplay code.

```csharp
mod.Data.Set(game, "phase", "started");
mod.Data.Set(fighter, "origin", planet.InstanceID);
if (mod.Data.TryGet(fighter, "origin", out string origin) && origin == destination.InstanceID)
    mod.Data.Remove(fighter, "origin");
```

Keys are case-sensitive and must contain a non-whitespace character. Values are XML-safe
strings. An empty string is a stored value. A missing key returns `false` from `TryGet`.
The campaign and each scene node save their own values. Detached gameplay copies inherit
independent values. Fresh units created from templates and fog-of-war copies omit them.
