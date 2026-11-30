using MagickCrop.Models.MeasurementControls;
using MagickCrop.Services;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MagickCrop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class WorkspaceStorageTests
{
    [TestMethod]
    public void CorruptRecoveryFileIsSkippedInOrphanListing()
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
            using var storage = new WorkspaceStorage(scratch);
            string recent = Path.Combine(fixtures, "calibration-source.png");
            storage.Remember(recent);

            CollectionAssert.AreEqual(new[] { readable }, storage.GetOrphanedRecoveries().Select(entry => entry.Path).ToArray());
            CollectionAssert.AreEqual(new[] { recent }, storage.GetRecents().Select(entry => entry.Path).ToArray());
            Assert.IsTrue(File.Exists(notZip) && File.Exists(noImage), "Damaged recovery data must stay on disk.");
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }

    }

    [TestMethod]
    public async Task RecoveryIsOnlyOfferedAfterItsOwnerReleasesTheLock()
    {
        string scratch = Directory.CreateTempSubdirectory("MagickCrop-RecoveryOwner-").FullName;
        try
        {
            using var owner = new WorkspaceStorage(scratch);
            using var observer = new WorkspaceStorage(scratch);
            await using var session = new EditorDocumentSession(null, "Photo", null);
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "V1", "calibration-v1.mcm");
            session.Initialize(MagickCropMeasurementPackage.ReadArchive(fixture, session.AllocateWorkingImage()),
                EditorDocumentSession.InitialState.Unsaved);
            await owner.RecoverAsync(session);
            string recovery = owner.RecoveryPath(session);

            Assert.IsTrue(File.Exists(recovery));
            Assert.IsEmpty(owner.GetOrphanedRecoveries());
            Assert.IsEmpty(observer.GetOrphanedRecoveries());
            Assert.IsFalse(observer.DiscardRecovery(recovery));
            Assert.IsTrue(File.Exists(recovery));

            owner.Dispose();
            Assert.AreEqual(recovery, observer.GetOrphanedRecoveries().Single().Path);
            Assert.IsTrue(observer.DiscardRecovery(recovery));
            Assert.IsFalse(File.Exists(recovery));
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    [TestMethod]
    public void RecentsUsePathsAndThumbnailsAndRemovalDoesNotTouchFilesOrLegacyIndex()
    {
        WpfTestDispatcher.Run(() =>
        {
            string scratch = Directory.CreateTempSubdirectory("MagickCrop-RecentFiles-").FullName;
            try
            {
                string project = Path.Combine(scratch, "plan.mcm");
                string photo = Path.Combine(scratch, "photo.png");
                string index = Path.Combine(scratch, "project_index.json");
                File.WriteAllText(project, "project");
                File.WriteAllText(photo, "image");
                string originalIndex = JsonSerializer.Serialize(new[]
                {
                    new Models.RecentProjectInfo { PackagePath = Path.Combine(scratch, ".", "plan.mcm"),
                        Name = "Legacy journal label", LastModified = DateTime.Now.AddDays(-1) }
                });
                File.WriteAllText(index, originalIndex);
                using var storage = new WorkspaceStorage(scratch, index);
                Assert.AreEqual(WorkspaceOpenKind.Recovery, storage.GetRecents().Single().Kind);

                var thumbnail = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4);
                thumbnail.Freeze();
                storage.Remember(project, thumbnail);
                storage.Remember(photo, thumbnail);
                string projectRecord = Directory.GetFiles(Path.Combine(scratch, "Recent"), "*.txt")
                    .Single(file => File.ReadAllText(file) == project);
                File.SetLastWriteTimeUtc(projectRecord, DateTime.UtcNow.AddMinutes(-1));

                var recents = storage.GetRecents();
                CollectionAssert.AreEqual(new[] { photo, project }, recents.Select(entry => entry.Path).ToArray());
                Assert.IsTrue(recents.All(entry => entry.Kind == WorkspaceOpenKind.File && entry.Thumbnail?.IsFrozen == true));
                var label = new Workspace.WorkspaceRecent(recents[1].Path, recents[1].Kind, recents[1].Thumbnail);
                Assert.AreEqual("plan.mcm", label.Label);
                Assert.AreEqual(scratch, label.Folder);

                storage.RemoveRecent(project);
                Assert.AreEqual(photo, storage.GetRecents().Single().Path);
                Assert.IsTrue(File.Exists(project));
                Assert.AreEqual(originalIndex, File.ReadAllText(index));
                storage.Remember(project, thumbnail);
                Assert.HasCount(2, storage.GetRecents());
            }
            finally
            {
                Directory.Delete(scratch, recursive: true);
            }
            return Task.CompletedTask;
        });
    }
}
