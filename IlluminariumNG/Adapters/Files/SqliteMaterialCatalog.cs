using IlluminariumNG.Application;
using Microsoft.Data.Sqlite;

namespace IlluminariumNG.Adapters.Files;

internal sealed class SqliteMaterialCatalog(string path) : IMaterialCatalogStore
{
    public IReadOnlyList<CatalogMaterial> Load()
    {
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT name, red, green, blue FROM materials ORDER BY rowid";
            using var reader = command.ExecuteReader();
            var materials = new List<CatalogMaterial>();
            while (reader.Read())
            {
                materials.Add(new CatalogMaterial(reader.GetString(0),
                    new(reader.GetDouble(1), reader.GetDouble(2), reader.GetDouble(3))));
            }

            return materials;
        }
        catch (SqliteException error)
        {
            throw new IOException($"Ошибка чтения каталога материалов. {error.Message}", error);
        }
    }

    public bool Add(CatalogMaterial material)
    {
        if (string.IsNullOrWhiteSpace(material.Name) || !material.Reflectance.IsValid)
            throw new ArgumentException("Для материала требуются имя и коэффициенты RGB от 0 до 1.", nameof(material));

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO materials (name, red, green, blue) VALUES ($name, $red, $green, $blue)
                ON CONFLICT (name, red, green, blue) DO NOTHING
                """;
            command.Parameters.AddWithValue("$name", material.Name);
            command.Parameters.AddWithValue("$red", material.Reflectance.R);
            command.Parameters.AddWithValue("$green", material.Reflectance.G);
            command.Parameters.AddWithValue("$blue", material.Reflectance.B);
            return command.ExecuteNonQuery() != 0;
        }
        catch (SqliteException error)
        {
            throw new IOException($"Ошибка записи каталога материалов. {error.Message}", error);
        }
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
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS materials (
                    name TEXT COLLATE BINARY NOT NULL,
                    red REAL NOT NULL CHECK (red BETWEEN 0 AND 1),
                    green REAL NOT NULL CHECK (green BETWEEN 0 AND 1),
                    blue REAL NOT NULL CHECK (blue BETWEEN 0 AND 1),
                    UNIQUE (name, red, green, blue)
                ) STRICT
                """;
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
