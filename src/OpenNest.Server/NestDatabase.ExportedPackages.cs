using System.Globalization;
using Microsoft.Data.Sqlite;
using OpenNest.Data;

namespace OpenNest.Server;

/// <summary>
/// Exported packages with generic part names (<see cref="ExportedPackage"/>): what each part was
/// really called. Rows are only ever added. Times are stored as round-trip UTC text, which sorts.
/// </summary>
public sealed partial class NestDatabase
{
    // v21 -> v22. The tables start empty: earlier exports left no record.
    private const string ExportedPackageSchema = """
        CREATE TABLE IF NOT EXISTS exported_packages (
            id                  TEXT PRIMARY KEY,
            name                TEXT NOT NULL,
            exportedAt          TEXT NOT NULL,
            exportedBy          TEXT NOT NULL DEFAULT '',
            replacementCustomer TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_exported_packages_exportedAt ON exported_packages(exportedAt DESC);
        CREATE TABLE IF NOT EXISTS exported_package_parts (
            packageId    TEXT NOT NULL REFERENCES exported_packages(id),
            position     INTEGER NOT NULL,
            name         TEXT NOT NULL,
            originalName TEXT NOT NULL,
            customer     TEXT NOT NULL DEFAULT '',
            nests        TEXT NOT NULL DEFAULT '',
            material     TEXT NOT NULL DEFAULT '',
            thickness    TEXT NOT NULL DEFAULT '',
            quantity     INTEGER NOT NULL,
            PRIMARY KEY (packageId, position)
        );
        PRAGMA user_version=22;
        """;

    /// <summary>Stores a package; false when its id is already stored, which keeps the first (a resend).</summary>
    public bool AddExportedPackage(ExportedPackage package)
    {
        if (ExportedPackageRules.GetError(package) is { } error)
            throw new ArgumentException(error, nameof(package));
        lock (_sync)
        {
            using var transaction = _connection.BeginTransaction();
            using var command = _connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO exported_packages (id, name, exportedAt, exportedBy, replacementCustomer)
                VALUES ($id, $name, $exportedAt, $exportedBy, $replacementCustomer)
                """;
            command.Parameters.AddWithValue("$id", package.Id.ToString());
            command.Parameters.AddWithValue("$name", package.Name);
            command.Parameters.AddWithValue("$exportedAt", package.ExportedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$exportedBy", package.ExportedBy);
            command.Parameters.AddWithValue("$replacementCustomer", (object?)package.ReplacementCustomer ?? DBNull.Value);
            if (command.ExecuteNonQuery() == 0)
                return false;

            for (var position = 0; position < package.Parts.Count; position++)
            {
                var part = package.Parts[position];
                using var insert = _connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO exported_package_parts
                        (packageId, position, name, originalName, customer, nests, material, thickness, quantity)
                    VALUES ($packageId, $position, $name, $originalName, $customer, $nests, $material, $thickness, $quantity)
                    """;
                insert.Parameters.AddWithValue("$packageId", package.Id.ToString());
                insert.Parameters.AddWithValue("$position", position);
                insert.Parameters.AddWithValue("$name", part.Name);
                insert.Parameters.AddWithValue("$originalName", part.OriginalName);
                insert.Parameters.AddWithValue("$customer", part.Customer);
                insert.Parameters.AddWithValue("$nests", part.Nests);
                insert.Parameters.AddWithValue("$material", part.Material);
                insert.Parameters.AddWithValue("$thickness", part.Thickness);
                insert.Parameters.AddWithValue("$quantity", part.Quantity);
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
            return true;
        }
    }

    /// <summary>The newest packages matching <paramref name="search"/>, with all their parts; blank lists all.</summary>
    public ExportedPackagePage SearchExportedPackages(string? search, int limit)
    {
        if (ExportedPackageRules.GetSearchError(search, limit) is { } error)
            throw new ArgumentException(error, nameof(search));
        var text = ExportedPackageRules.NormalizeSearch(search);
        // The fields ExportedPackage.Matches reads.
        var where = text.Length == 0 ? "" : """
            WHERE name LIKE $pattern ESCAPE '\' OR id IN (
                SELECT packageId FROM exported_package_parts
                WHERE name LIKE $pattern ESCAPE '\' OR originalName LIKE $pattern ESCAPE '\'
                    OR customer LIKE $pattern ESCAPE '\' OR nests LIKE $pattern ESCAPE '\')
            """;
        lock (_sync)
        {
            using var count = _connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM exported_packages {where}";
            AddSearchParameter(count, text);
            var page = new ExportedPackagePage { Total = checked((int)(long)count.ExecuteScalar()!) };

            using (var command = _connection.CreateCommand())
            {
                command.CommandText = $"""
                    SELECT id, name, exportedAt, exportedBy, replacementCustomer FROM exported_packages {where}
                    ORDER BY exportedAt DESC, id LIMIT $limit
                    """;
                AddSearchParameter(command, text);
                command.Parameters.AddWithValue("$limit", limit);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    page.Items.Add(new ExportedPackage
                    {
                        Id = Guid.Parse(reader.GetString(0)),
                        Name = reader.GetString(1),
                        ExportedAt = ReadExportTime(reader.GetString(2)),
                        ExportedBy = reader.GetString(3),
                        ReplacementCustomer = reader.IsDBNull(4) ? null : reader.GetString(4),
                    });
            }

            foreach (var package in page.Items)
                package.Parts = ReadExportedParts(package.Id);
            return page;
        }
    }

    /// <summary>Every package name used, ignoring case, each with its latest use; latest first.</summary>
    public IReadOnlyList<ExportedPackageName> ListExportedPackageNames()
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            // SQLite takes the bare column from the row holding the MAX.
            command.CommandText = """
                SELECT name, MAX(exportedAt) AS latest FROM exported_packages
                GROUP BY name COLLATE NOCASE ORDER BY latest DESC
                """;
            using var reader = command.ExecuteReader();
            var names = new List<ExportedPackageName>();
            while (reader.Read())
                names.Add(new ExportedPackageName { Name = reader.GetString(0), ExportedAt = ReadExportTime(reader.GetString(1)) });
            return names;
        }
    }

    private List<ExportedPackagePart> ReadExportedParts(Guid packageId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT name, originalName, customer, nests, material, thickness, quantity
            FROM exported_package_parts WHERE packageId=$id ORDER BY position
            """;
        command.Parameters.AddWithValue("$id", packageId.ToString());
        using var reader = command.ExecuteReader();
        var parts = new List<ExportedPackagePart>();
        while (reader.Read())
            parts.Add(new ExportedPackagePart
            {
                Name = reader.GetString(0),
                OriginalName = reader.GetString(1),
                Customer = reader.GetString(2),
                Nests = reader.GetString(3),
                Material = reader.GetString(4),
                Thickness = reader.GetString(5),
                Quantity = reader.GetInt32(6),
            });
        return parts;
    }

    private static DateTimeOffset ReadExportTime(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
