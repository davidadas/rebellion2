using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Rebellion.Modding;

// Read metadata only. Never execute a mod or load it into the editor during validation.
var project = XDocument.Load("../Source/RebellionMod.csproj");
var references = project.Descendants("HintPath").Select(p => p.Value);
var framework = Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll");
var file = Path.GetFullPath(Directory.GetFiles("../Assemblies", "*.dll").Single());
using var metadata = new MetadataLoadContext(
    new PathAssemblyResolver(framework.Concat(references).Append(file))
);
var contract = metadata
    .LoadFromAssemblyName("Rebellion.Sessions")
    .GetType("Rebellion.Modding.IGameMod", true);
try
{
    ModEntryPoint.Find(metadata.LoadFromAssemblyPath(file), contract);
    return 0;
}
catch (Exception error)
{
    File.WriteAllText("entry-error.txt", error.Message);
    return 1;
}
