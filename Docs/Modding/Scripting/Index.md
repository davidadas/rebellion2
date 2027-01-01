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

Provide one public, concrete subclass of `GameMod` with a public parameterless constructor.
The game keeps one instance across campaigns. Override only the methods your mod needs.

- `Initialize(ModContext context)` runs once at startup, before Harmony patches are applied.
  Register `context.Observe<T>((game, result) => ...)` here to receive settled gameplay results.
  Later registrations throw. The game reconnects observers when the campaign changes.
- `OnGameLoaded(GameRoot game)` runs after observers attach to a new campaign, a loaded save or a
  replacement during resync. Rebuild temporary state here. Avoid granting rewards again on reload.
- `OnGameUnloaded(GameRoot game)` runs after observers detach. Release campaign references here.
  `Context.Game` still refers to the outgoing campaign until cleanup finishes.

The inherited `Context` property is available from initialization onward. `Context.Game` is null
outside a campaign. `Context.Log(message)` logs at Info level and includes the mod ID. With
`using Rebellion.Util.Logging;`, use `Context.Log(message, GameLogger.LogLevel.Warning)` to
log a warning. You can also select Error or Debug.

The game supplies Harmony. Test patches after game updates, especially when targeting internal methods.

### Querying the active campaign

Type `Context.Queries.` in your IDE to browse the available queries, including `Movement`,
`Missions` and `SpaceCombat`. Each property returns the same instance the game UI uses.
Access them in `OnGameLoaded` or while playing. Fetch them again for each campaign.
Accessing an individual query during startup or unload throws.

```csharp
using Rebellion.Game;
using Rebellion.Modding;

public sealed class Mod : GameMod
{
    public override void OnGameLoaded(GameRoot game)
    {
        if (Context.Queries.Victory.IsConquestGame())
            Context.Log("Conquest objectives are active.");
    }
}
```

Some queries return live objects. Treat them as read-only. Use `FogOfWarQueries.BuildFactionView`
for a map limited to what a faction knows.

### Handling errors and approvals

Single-player callback errors are logged and later callbacks still run. Changes made before
the error remain in effect. In multiplayer, load and result errors propagate to the session
owner. Cleanup errors are logged in either mode. These safeguards apply only to these callbacks.

Code runs with the player's file and network privileges. Only approve code from authors you trust.
When you enable a mod in **Options > Mods** or the editor **Library**, the prompt names the
mod that contains executable code. Declining leaves the selection unchanged. The editor also checks
dependencies and asks before launching a test game with new code. XML-only mods need no approval.

The game and editor share approvals for each exact mod ID, version and DLL. Startup skips
unapproved releases and add-ons that require them. Enable the mod again to review changed code.
To disable a code mod, turn it off under **Options > Mods** and select **Apply**. Confirm to
save and quit. Restart the game to use the new selection.
Use **Options > Mods > Forget code approvals** to clear remembered choices. Loaded code
stays active until you quit.

Multiplayer checks the ordered gameplay DLL
hashes, mod IDs and mod versions alongside the gameplay content. Keep simulation changes deterministic.
Campaigns record which gameplay DLLs they used. Keep the exact build with your saves. Even when
the mod version is unchanged, a missing or different DLL prevents loading that campaign.

### Saving mod data

Use the inherited `Context` property. Its `Data` accessor scopes keys to the mod ID across
versions. Client-only mods cannot supply gameplay code.

For a working example, copy [LastArrival.cs](../../../Tools/Modding/Examples/LastArrival.cs)
over `Source/Mod.cs`. It records the last arrival and preserves it across reloads.

```csharp
Context.Data.Set(game, "phase", "started");
Context.Data.Set(fighter, "origin", planet.InstanceID);
if (Context.Data.TryGet(fighter, "origin", out string origin) && origin == destination.InstanceID)
    Context.Data.Remove(fighter, "origin");
```

Keys are case-sensitive and must contain a non-whitespace character. Values are XML-safe
strings. An empty string is a stored value. A missing key returns `false` from `TryGet`.
The campaign and each scene node save their own values. Detached gameplay copies inherit
independent values. Fresh units created from templates and fog-of-war copies omit them.
