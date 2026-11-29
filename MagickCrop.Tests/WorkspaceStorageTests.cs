using MagickCrop.Services;
using System.IO;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorkspaceStorageTests
{
    [TestMethod]
    public void CorruptRecoveryFileIsSkippedInRecents()
    {
        string scratch = Directory.CreateTempSubdirectory("MagickCrop-Recents-").FullName;
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1");
        try
        {
            string recovery = Path.Combine(scratch, "Recovery");
            Directory.CreateDirectory(recovery);
            string notZip = Path.Combine(recovery, "broken.mcm");
            File.WriteAllText(notZip, "not a zip");
            string noImage = Path.Combine(recovery, "no-image.mcm");
            WorkspaceShellTests.WriteArchiveWithoutImage(noImage);
            string readable = Path.Combine(recovery, "readable.mcm");
            File.Copy(Path.Combine(fixtures, "calibration-v1.mcm"), readable);
            var storage = new WorkspaceStorage(scratch);
            string recent = Path.Combine(fixtures, "calibration-source.png");
            storage.Remember(recent);

            var recents = storage.GetRecents().ToList(); // must not throw

            CollectionAssert.AreEqual(new[] { readable, recent }, recents.Select(entry => entry.Path).ToArray());
            Assert.AreEqual(WorkspaceOpenKind.Recovery, recents[0].Kind);
            Assert.IsTrue(File.Exists(notZip) && File.Exists(noImage), "Damaged recovery data must stay on disk.");
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }
}
