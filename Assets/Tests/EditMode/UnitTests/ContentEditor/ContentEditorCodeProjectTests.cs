using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Rebellion.Tests.ContentEditor
{
    public sealed class ContentEditorCodeProjectTests : ContentPackEditorTestBase
    {
        [Test]
        public void Create_ExistingSources_PreservesUserEdits()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            File.WriteAllText(code.ProjectPath, "user edits");
            Assert.Throws<IOException>(() => code.Create());
            Assert.AreEqual("user edits", File.ReadAllText(code.ProjectPath));
        }

        [Test]
        public async Task WriteSnapshotAsync_CodeProject_IncludesOnlyRuntimeFilesAsync()
        {
            using var mod = CreateMod();
            var code = new ContentEditorCodeProject(mod);
            code.Create();
            Directory.CreateDirectory(Path.GetDirectoryName(code.Output));
            File.WriteAllText(code.Output, "test");
            string snapshot = Path.Combine(contentRoot, "snapshot");
            await ContentPackEditorExporter.WriteSnapshotAsync(
                mod,
                snapshot,
                CancellationToken.None
            );
            Assert.IsTrue(
                File.Exists(Path.Combine(snapshot, "Assemblies", Path.GetFileName(code.Output)))
            );
            Assert.IsFalse(Directory.Exists(Path.Combine(snapshot, "Source")));
        }

        [Test]
        public void Diagnostics_RepeatedCompilerFailure_OpensSourceOnceAtLineAndColumn()
        {
            string file = Path.Combine(contentRoot, "Mod.cs");
            File.WriteAllText(file, "broken");
            string message = "Mod.cs(12,4): error CS1002: ; expected\n";
            var errors = ContentEditorCodeProject.Diagnostics(
                message + message,
                contentRoot,
                contentRoot
            );
            Assert.AreEqual(1, errors.Count);
            Assert.AreEqual(file, errors[0].DocumentAddress);
            Assert.AreEqual((12, 4), errors[0].XmlLocation);
        }

        /// <summary>
        /// Creates a working gameplay mod beside the test installation.
        /// </summary>
        /// <returns>The editable project.</returns>
        private ContentPackEditorProject CreateMod() =>
            ContentPackEditorStorage.CreateInFolder(
                contentRoot,
                "base-pack",
                Path.Combine(Directory.GetParent(contentRoot).FullName, "mod"),
                "raid",
                "Raid",
                "1.0.0",
                asMod: true
            );
    }
}
