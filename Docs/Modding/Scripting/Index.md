# Game scripting

## XML events

Game scripts select game objects, bind values, test conditions, match simulation results, and perform ordered actions.

- [Bindings](Bindings.md) name selected objects and values.
- [Selectors](Selectors.md) find game objects.
- [Conditionals](Conditionals.md) test game state and bindings.
- [Triggers](Triggers.md) match simulation results and expose their arguments.
- [Actions](Actions.md) apply ordered changes.

[Game events](Events/Index.md) combine these scripting components with schedules and persistent activation history. This reference documents the existing event XML; other rule consumers are not yet exposed in content definitions.

Shared XML types are defined in `Content/Application/Schemas/game-scripting.xsd`. The event schema includes those types and defines event schedules and the `GameEvents` document.

## C# gameplay mods

Open a working copy of a gameplay mod in the standalone editor. Choose **Code > Create C# project**
to generate `Source/RebellionMod.csproj` and `Source/Mod.cs`. Install the .NET SDK for compilation.
**Code > Open with** remembers the editor you select. Save source files in that editor before using
**Build** (Ctrl+B or Cmd+B), Validate, Test, Export, or Publish. Build errors link to the affected source.
**Clean** removes the generated DLL. If you only have an exported DLL, restore the source
project to edit it. Creating a starter project requires moving the existing DLL to a safe backup.

The toolkit compiles C# files from Source against the installed game and Harmony. It uses an
isolated project and skips bin, obj, links, and hidden directories. Custom MSBuild targets and
additional package references do not participate in toolkit builds. The toolkit checks the
entry point before replacing `Assemblies/Mod.dll`. Building or cleaning in your IDE affects only
the IDE's output under `Source`. After moving the installation, reopen the project from the
toolkit to refresh `RebellionMod.references.props` without overwriting your project settings.

Keep a separate copy of your sources before distributing a ZIP. If you still have C# files but
lost `Source/RebellionMod.csproj`, restore it before testing or exporting. For a mod distributed
without source, the editor checks the packaged DLL's entry point without running it or requiring
the .NET SDK.

Provide one public, parameterless `IGameMod` implementation. The game calls
`Initialize(ModContext mod)` once on startup and applies the assembly's Harmony patches. The game
supplies Harmony. Test patches after game updates, especially when targeting internal methods.

Register callbacks only inside `Initialize`. Later registrations throw. At startup `mod.Game` is
null. The game manages subscriptions across campaign changes.

- `mod.OnGameLoaded(game => ...)` runs for a new campaign, a loaded save or a replacement
  during resync. Rebuild temporary state here. Avoid granting rewards again on reload.
- `mod.Observe<T>((game, result) => ...)` receives each settled result of type `T`.
- `mod.OnGameUnloaded(game => ...)` runs after observers detach. Release references here.
  `mod.Game` still refers to the outgoing campaign until cleanup finishes.
- `mod.Log(message)` logs at Info level and includes the mod ID. With
  `using Rebellion.Util.Logging;`, use `mod.Log(message, GameLogger.LogLevel.Warning)` to
  log a warning. You can also select Error or Debug.

Single-player callback errors are logged and later callbacks still run. Changes made before
the error remain in effect. In multiplayer, load and result errors propagate to the session
owner. Cleanup errors are logged in either mode. These safeguards apply only to these callbacks.

Code runs with the player's file and network privileges. Only approve code from authors you trust.
When you enable a code mod in **Options > Mods** or the editor **Library**, review its name,
version and DLL fingerprint. Declining leaves the selection unchanged. The editor also checks
dependencies and asks before launching a test game with new code. XML-only mods need no approval.

The game and editor share approvals for each exact mod ID, version and DLL. Startup skips
unapproved releases and add-ons that require them. Enable the mod again to review changed code.
Use **Options > Mods > Forget code approvals** to clear remembered choices. Loaded code stays
active until you quit.

Multiplayer checks the ordered gameplay DLL
hashes, mod IDs and mod versions alongside the gameplay content. Keep simulation changes deterministic.
Campaigns record which gameplay DLLs they used. Keep the exact build with your saves. Even when
the mod version is unchanged, a missing or different DLL prevents loading that campaign.

### Saving mod data

Use the `ModContext` passed to `Initialize`. Its `Data` accessor scopes keys to the mod ID across
versions. Client-only mods cannot supply gameplay code.

For a working example, copy [LastArrival.cs](../../../Tools/Modding/Examples/LastArrival.cs)
over `Source/Mod.cs`. It records the last arrival and preserves it across reloads.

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
