using System.Text.Json;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using Microsoft.Data.Sqlite;

namespace IlluminariumNG.Adapters.Files;

internal sealed class SqliteLuminaireCatalog(string path) : ILuminaireCatalogStore
{
    private sealed record PhotometryData(double[] Vertical, double[] Horizontal, double[][] Candela,
        PhotometricType Type = PhotometricType.C);

    public IReadOnlyList<CatalogModel> Load()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, manufacturer, photometry FROM models ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var models = new List<CatalogModel>();
        while (reader.Read())
        {
            var data = JsonSerializer.Deserialize<PhotometryData>(reader.GetString(3)) ??
                throw new InvalidDataException("В каталоге отсутствует фотометрия модели.");
            models.Add(new CatalogModel(Guid.Parse(reader.GetString(0)), reader.GetString(1),
                reader.GetString(2), new Photometry(data.Vertical, data.Horizontal, data.Candela, data.Type)));
        }

        return models;
    }

    public void Add(CatalogModel model)
    {
        var distribution = model.Distribution;
        var photometry = JsonSerializer.Serialize(
            new PhotometryData(distribution.Vertical, distribution.Horizontal, distribution.Candela, distribution.Type));
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO models (id, name, manufacturer, photometry)
            VALUES ($id, $name, $manufacturer, $photometry)
            """;
        command.Parameters.AddWithValue("$id", model.Id.ToString());
        command.Parameters.AddWithValue("$name", model.Name);
        command.Parameters.AddWithValue("$manufacturer", model.Manufacturer);
        command.Parameters.AddWithValue("$photometry", photometry);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "PRAGMA user_version";
            var version = (long)command.ExecuteScalar()!;
            if (version == 0)
            {
                command.CommandText = """
                    CREATE TABLE models (
                        id TEXT PRIMARY KEY NOT NULL,
                        name TEXT NOT NULL,
                        manufacturer TEXT NOT NULL,
                        photometry TEXT NOT NULL
                    );
                    PRAGMA user_version = 1;
                    """;
                command.ExecuteNonQuery();
            }
            else if (version != 1)
            {
                throw new InvalidDataException($"Версия каталога {version} не поддерживается.");
            }

            transaction.Commit();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
