using Microsoft.Data.Sqlite;
using OpenNest.Data;

namespace OpenNest.Server;

// The part names and counts in each nest's current archive, kept beside the record at every
// archive write so finding the nests that hold a part never reopens an archive.
public sealed partial class NestDatabase
{
    // v24: one row per distinct drawing name of a nest's current archive.
    private const string PartSchema = """
        CREATE TABLE IF NOT EXISTS nest_parts (
            id       TEXT NOT NULL,
            name     TEXT NOT NULL,
            required INTEGER NOT NULL,
            nested   INTEGER NOT NULL,
            PRIMARY KEY (id, name)
        ) WITHOUT ROWID;
        """;

    private const string PartPredicate =
        "id IN (SELECT p.id FROM nest_parts p WHERE p.name LIKE $part ESCAPE '\\')";

    private static void AddPartParameter(SqliteCommand command, string part)
    {
        if (part.Length > 0)
            command.Parameters.AddWithValue("$part", ContainsPattern(part));
    }

    // Called only under _sync. The parts of each record that matched, in the records' order.
    private List<NestPartMatch> FindPartMatches(IEnumerable<NestRecord> records, string part)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT name, required, nested FROM nest_parts
            WHERE id = $id AND name LIKE $part ESCAPE '\'
            ORDER BY name
            """;
        var id = command.Parameters.Add("$id", SqliteType.Text);
        AddPartParameter(command, part);
        var matches = new List<NestPartMatch>();
        foreach (var record in records)
        {
            id.Value = record.Id.ToString();
            matches.Add(new NestPartMatch { NestId = record.Id, Parts = ReadPartCounts(command) });
        }
        return matches;
    }

    private static List<NestPartCount> ReadPartCounts(SqliteCommand command)
    {
        var parts = new List<NestPartCount>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            parts.Add(new NestPartCount
            {
                Name = reader.GetString(0),
                Required = reader.GetInt32(1),
                Nested = reader.GetInt32(2),
            });
        return parts;
    }

    // Called only under _sync with the caller's transaction, whenever a nest's archive changes.
    private void WriteParts(Guid id, byte[] file, SqliteTransaction transaction)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        ReplaceParts(command, id, NestArchive.ReadParts(file));
    }

    private static void ReplaceParts(
        SqliteCommand command, Guid id, IEnumerable<NestPartCount> parts)
    {
        command.CommandText = "DELETE FROM nest_parts WHERE id = $id";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();

        command.CommandText =
            "INSERT INTO nest_parts (id, name, required, nested) VALUES ($id, $name, $required, $nested)";
        var name = command.Parameters.Add("$name", SqliteType.Text);
        var required = command.Parameters.Add("$required", SqliteType.Integer);
        var nested = command.Parameters.Add("$nested", SqliteType.Integer);
        foreach (var sameName in parts.GroupBy(p => p.Name, StringComparer.Ordinal))
        {
            name.Value = sameName.Key;
            required.Value = Total(sameName.Select(p => p.Required));
            nested.Value = Total(sameName.Select(p => p.Nested));
            command.ExecuteNonQuery();
        }
        command.Parameters.Clear();
    }

    // Archive counts are untrusted; a total too large for an int must not fail later queries.
    private static long Total(IEnumerable<int> counts) =>
        System.Math.Clamp(counts.Sum(c => (long)c), int.MinValue, int.MaxValue);

    // v24: reads each current archive once, deleted ones too so a recovered nest keeps its parts.
    private static void AddParts(SqliteCommand command)
    {
        command.CommandText = PartSchema;
        command.ExecuteNonQuery();
        var nests = new List<(Guid Id, IReadOnlyList<NestPartCount> Parts)>();
        command.CommandText = "SELECT id, file FROM nest_files";
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var parts = NestArchive.ReadParts((byte[])reader.GetValue(1));
                nests.Add((Guid.Parse(reader.GetString(0)), parts));
            }
        }
        foreach (var (id, parts) in nests)
            ReplaceParts(command, id, parts);
        command.CommandText = "PRAGMA user_version=24";
        command.ExecuteNonQuery();
    }
}
