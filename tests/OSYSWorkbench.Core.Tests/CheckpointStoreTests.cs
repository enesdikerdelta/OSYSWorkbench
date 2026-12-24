using OSYSWorkbench.Core.Models;
using OSYSWorkbench.Core.Services;

namespace OSYSWorkbench.Core.Tests;

public sealed class CheckpointStoreTests
{
    [Fact]
    public void Save_KeepsEachRepositoryAndBranchSeparate()
    {
        string directory = Directory.CreateTempSubdirectory("osys-checkpoints-").FullName;

        try
        {
            string repositoryA = Path.Combine(directory, "OSYSHub");
            string repositoryB = Path.Combine(directory, "IntegrationHub");
            var store = new CheckpointStore(Path.Combine(directory, "checkpoints.json"));
            var first = new DateTimeOffset(2026, 8, 1, 9, 0, 0, TimeSpan.FromHours(3));
            var second = new DateTimeOffset(2026, 8, 2, 9, 0, 0, TimeSpan.FromHours(3));

            store.Save(new BranchCheckpoint(repositoryA, "developer", "aaa", first));
            store.Save(new BranchCheckpoint(repositoryA, "feature/payments", "bbb", second));
            store.Save(new BranchCheckpoint(repositoryB, "developer", "ccc", second));
            store.Save(new BranchCheckpoint(repositoryA, "developer", "ddd", second));

            var reloaded = new CheckpointStore(store.FilePath);

            Assert.Equal("ddd", reloaded.Find(repositoryA, "developer")!.Commit);
            Assert.Equal("bbb", reloaded.Find(repositoryA, "feature/payments")!.Commit);
            Assert.Equal("ccc", reloaded.Find(repositoryB, "developer")!.Commit);
            Assert.Null(reloaded.Find(repositoryA, "release"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ImportMissing_DoesNotOverwriteAnExistingBranch()
    {
        string directory = Directory.CreateTempSubdirectory("osys-import-").FullName;

        try
        {
            string repository = Path.Combine(directory, "OSYSHub");
            var store = new CheckpointStore(Path.Combine(directory, "checkpoints.json"));
            var savedAt = DateTimeOffset.Now;
            store.Save(new BranchCheckpoint(repository, "developer", "local", savedAt));

            int added = store.ImportMissing(
            [
                new BranchCheckpoint(repository, "developer", "pars", savedAt),
                new BranchCheckpoint(repository, "release", "release-sha", savedAt)
            ]);

            Assert.Equal(1, added);
            Assert.Equal("local", store.Find(repository, "developer")!.Commit);
            Assert.Equal("release-sha", store.Find(repository, "release")!.Commit);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
