using OpenNest.Data;
using static OpenNest.Server.Tests.TestDatabase;

namespace OpenNest.Server.Tests;

/// <summary>
/// Current archives live in <c>nest_files</c>, apart from the <c>nests</c> rows that list
/// queries scan, and follow every write that changes the current revision.
/// </summary>
public sealed class NestFileStorageTests
{
    [Fact]
    public void NestsTable_HoldsNoArchives()
    {
        using var factory = new ServerFactory();
        using (var database = new NestDatabase(factory.DatabasePath, pooling: false))
            database.Insert(Guid.NewGuid(), new NestRecord { Name = "N26-0001" }, TestNests.Archive(1, 2));

        Assert.Equal(0L, Scalar(factory.DatabasePath, "SELECT COUNT(*) FROM pragma_table_info('nests') WHERE name='file'"));
        Assert.Equal(1L, Scalar(factory.DatabasePath, "SELECT COUNT(*) FROM nest_files"));
        Assert.Equal(1L, Scalar(factory.DatabasePath, "SELECT COUNT(*) FROM pragma_index_list('nests') WHERE name='ix_nests_savedAt'"));
    }

    [Fact]
    public void CurrentArchive_FollowsUpdateRestoreAndDelete()
    {
        using var factory = new ServerFactory();
        using var database = new NestDatabase(factory.DatabasePath, pooling: false);
        var id = Guid.NewGuid();
        var first = TestNests.Archive(1);
        var second = TestNests.Archive(2, 3);

        var record = database.Insert(id, new NestRecord { Name = "N26-0001" }, first);
        record = database.Update(id, record, second, record.Revision)!;
        Assert.Equal(second, database.GetFile(id));
        Assert.Equal(second.LongLength, database.Get(id)!.FileSize);
        Assert.Equal(first, database.GetRevisionFile(id, 1));

        record = database.Restore(id, 1, record.Revision)!;
        Assert.Equal(first, database.GetFile(id));
        Assert.Equal(first, database.GetRevisionFile(id, record.Revision));

        record = database.SetDeleted(id, deleted: true, record.Revision)!;
        Assert.Null(database.GetFile(id));
        Assert.Equal(first, database.GetFile(id, deleted: true));
        Assert.Equal(first, database.GetRevisionFile(id, record.Revision, deleted: true));

        database.SetDeleted(id, deleted: false, record.Revision);
        Assert.Equal(first, database.GetFile(id));
        Assert.Equal(1L, Scalar(factory.DatabasePath, "SELECT COUNT(*) FROM nest_files"));
    }

    [Fact]
    public void V22Upgrade_MovesArchivesOutOfNestsRowsReferencedByReleases()
    {
        using var factory = new ServerFactory();
        var id = Guid.NewGuid();
        var archive = TestNests.Archive(4, 5, 6);
        using (var database = new NestDatabase(factory.DatabasePath, pooling: false))
            database.Insert(id, new NestRecord { Name = "N26-0001" }, archive);
        // A release referencing the nest, then the archive back in its row as before v23.
        Execute(factory.DatabasePath, $"""
            INSERT INTO releases (id, releasedAt) VALUES ('r1', '2026-01-02T03:04:05');
            INSERT INTO release_nests (releaseId, position, nestId, kind, revisionAfter, thickness, units, cutType)
                VALUES ('r1', 0, '{id}', 'Created', 1, 0.25, 'Inches', 'Laser');
            PRAGMA foreign_keys=OFF;
            ALTER TABLE nests ADD COLUMN file BLOB;
            UPDATE nests SET file = (SELECT file FROM nest_files WHERE nest_files.id = nests.id);
            DROP TABLE nest_files;
            PRAGMA user_version=22;
            """);

        using (var database = new NestDatabase(factory.DatabasePath, pooling: false))
        {
            Assert.Equal(archive, database.GetFile(id));
            Assert.Equal(archive, database.GetRevisionFile(id, 1));
        }

        Assert.Equal(24L, Scalar(factory.DatabasePath, "PRAGMA user_version"));
        Assert.Equal(0L, Scalar(factory.DatabasePath, "SELECT COUNT(*) FROM pragma_table_info('nests') WHERE name='file'"));
        Assert.Equal(1L, Scalar(factory.DatabasePath, "SELECT COUNT(*) FROM release_nests"));
        Assert.Null(Scalar(factory.DatabasePath, "PRAGMA foreign_key_check"));
    }
}
