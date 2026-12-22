using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public sealed class DataFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lm-data-").FullName;

    private string Earlier => Path.Combine(_root, "LinkManager");
    private string Current => Path.Combine(_root, "aelbak", "LinkManager");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void InstallEarlierVersion()
    {
        Directory.CreateDirectory(Path.Combine(Earlier, "current"));
        File.WriteAllText(Path.Combine(Earlier, "Update.exe"), "program");
        File.WriteAllText(Path.Combine(Earlier, "session.dat"), "session");
        File.WriteAllText(Path.Combine(Earlier, "cache.db-wal"), "changes");
    }

    [Fact]
    public void ANewInstallationHasItsDataOutOfTheProgram()
    {
        DataFolder.MigrateIn(_root);
        Assert.Equal(Current, DataFolder.PathIn(_root));
        Assert.True(Directory.Exists(Current));
    }

    [Fact]
    public void WhatAnEarlierVersionKeptMovesAndTheProgramStays()
    {
        InstallEarlierVersion();
        Assert.Equal(Earlier, DataFolder.PathIn(_root));
        DataFolder.MigrateIn(_root);
        Assert.Equal(Current, DataFolder.PathIn(_root));
        Assert.Equal(["cache.db-wal", "session.dat"], Directory.GetFiles(Current).Select(Path.GetFileName).Order());
        Assert.Equal(["Update.exe"], Directory.GetFiles(Earlier).Select(Path.GetFileName));
        Assert.True(Directory.Exists(Path.Combine(Earlier, "current")));
    }

    [Fact]
    public void WhatIsKeptAlreadyIsNotReplacedByAnEarlierVersionInstalledAgain()
    {
        Directory.CreateDirectory(Current);
        File.WriteAllText(Path.Combine(Current, "session.dat"), "newer");
        InstallEarlierVersion();
        DataFolder.MigrateIn(_root);
        Assert.Equal("newer", File.ReadAllText(Path.Combine(DataFolder.PathIn(_root), "session.dat")));
    }

    [Fact]
    public void AMoveThatFailsHalfwayLeavesTheEarlierFolderAsTheGoodOne()
    {
        InstallEarlierVersion();
        using (File.Open(Path.Combine(Earlier, "session.dat"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => DataFolder.MigrateIn(_root));
        Assert.Equal(Earlier, DataFolder.PathIn(_root));
        DataFolder.MigrateIn(_root);
        Assert.Equal("session", File.ReadAllText(Path.Combine(DataFolder.PathIn(_root), "session.dat")));
    }
}
