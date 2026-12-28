using System;
using System.IO;
using NUnit.Framework;
using Rebellion.Modding;

namespace Rebellion.Tests.Sessions
{
    public sealed class CodeModTests
    {
        private string root;
        private string assembly;
        private ContentModDefinition first;
        private ContentModDefinition second;

        /// <summary>
        /// Creates a temporary assembly and two mod identities.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "Assemblies"));
            assembly = Path.Combine(root, "Assemblies", "Example.dll");
            File.WriteAllText(assembly, "test");
            var pack = new ContentPackDefinition { ID = "base", Version = "1" };
            first = ContentModDefinition.Create("first", "1", "First", pack);
            second = ContentModDefinition.Create("second", "1", "Second", pack);
        }

        /// <summary>
        /// Removes the fixture assembly.
        /// </summary>
        [TearDown]
        public void TearDown() => Directory.Delete(root, true);

        [Test]
        public void Identity_DifferentLoadOrder_RejectsMatch()
        {
            var a = new CodeMod(first, assembly);
            var b = new CodeMod(second, assembly);
            Assert.AreNotEqual(CodeMod.Identity(new[] { a, b }), CodeMod.Identity(new[] { b, a }));
        }

        [Test]
        public void Identity_ChangedBinaryWithSameVersion_RejectsMatch()
        {
            var original = new CodeMod(first, assembly);
            File.WriteAllText(assembly, "new");
            Assert.AreNotEqual(
                CodeMod.Identity(new[] { original }),
                CodeMod.Identity(new[] { new CodeMod(first, assembly) })
            );
        }

        [Test]
        public void Read_MultipleDlls_RejectsAmbiguousEntry()
        {
            File.WriteAllText(Path.Combine(root, "Assemblies", "Extra.DLL"), "extra");
            var resolver = new ContentFileResolver(
                root,
                root,
                new[] { Path.Combine(root, "Content") },
                new[] { first }
            );
            Assert.Throws<InvalidDataException>(() => CodeMod.Read(resolver));
        }

        [Test]
        public void Read_InvalidAssembly_ReportsTheModBeforeLoading()
        {
            var resolver = new ContentFileResolver(
                root,
                root,
                new[] { Path.Combine(root, "Content") },
                new[] { first }
            );
            var error = Assert.Throws<InvalidDataException>(() => CodeMod.Read(resolver));
            StringAssert.Contains(first.ID, error.Message);
        }

        [Test]
        public void Read_SameAssemblyUnderDifferentModIDs_RejectsSelectionBeforeLoading()
        {
            string other = Path.Combine(root, "copy");
            Directory.CreateDirectory(Path.Combine(other, "Assemblies"));
            File.Copy(typeof(CodeMod).Assembly.Location, assembly, true);
            File.Copy(assembly, Path.Combine(other, "Assemblies", "Renamed.dll"));
            var resolver = new ContentFileResolver(
                root,
                root,
                new[] { Path.Combine(root, "Content"), Path.Combine(other, "Content") },
                new[] { first, second }
            );

            var error = Assert.Throws<InvalidDataException>(() => CodeMod.Read(resolver));
            StringAssert.Contains("same assembly", error.Message);
        }

        [Test]
        public void Read_EnabledXmlOnlyMod_RequiresNoCodeApproval()
        {
            File.Delete(assembly);
            var resolver = new ContentFileResolver(
                root,
                root,
                new[] { Path.Combine(root, "Content") },
                new[] { first }
            );
            Assert.IsEmpty(CodeMod.Read(resolver));
        }

        [Test]
        public void Read_DisabledMod_IgnoresItsDll()
        {
            var resolver = new ContentFileResolver(root, root, availableMods: new[] { first });
            Assert.IsEmpty(CodeMod.Read(resolver));
        }
    }
}
