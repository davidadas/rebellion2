using System;
using System.IO;
using NUnit.Framework;

namespace Rebellion.Tests.Managers
{
    public sealed class CodeModApprovalTests
    {
        [Test]
        public void PrepareTest_ApprovedSnapshot_OnlyTransfersMatchingCodeToTheTestProfile()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string profile = Path.Combine(root, "Profile");
            string path = Path.Combine(UserDataPaths.GameRoot, "approved-gameplay-code.txt");
            string previous = File.Exists(path) ? File.ReadAllText(path) : null;
            try
            {
                ContentPack pack = TestPackFixture.WithCodeMod(
                    TestPackFixture.Install(Path.Combine(root, "Content"))
                );
                string dll = Path.Combine(
                    ContentFileResolver.ResolveModsRootPath(pack.ContentRootPath),
                    "raid",
                    "Assemblies",
                    "raid.dll"
                );
                TestPackFixture.WriteAssembly(dll, Guid.NewGuid().ToString("N"));
                CodeModApproval pending = CodeModApproval.PrepareTest(pack, profile);
                Assert.IsNotNull(pending);
                Assert.IsFalse(Directory.Exists(profile));
                pending.Approve();
                Assert.IsNull(CodeModApproval.PrepareTest(pack, profile));
                var isolated = new CodeModApprovals(profile);
                Assert.IsNull(isolated.Pending(pack.CodeMods));
                var replacement = TestPackFixture.WithCodeMod(pack);
                Assert.IsNotNull(isolated.Pending(replacement.CodeMods));
            }
            finally
            {
                if (previous == null)
                    File.Delete(path);
                else
                    File.WriteAllText(path, previous);
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }
    }
}
