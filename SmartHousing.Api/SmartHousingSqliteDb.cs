using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace SmartHousing.Api;

public sealed class RouteHistoryEntry
{
    public long Id { get; set; }
    public string SchemeId { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Destination { get; set; } = "";
    public bool EmergencyMode { get; set; }
    public string Status { get; set; } = "";
    public double? DistanceMeters { get; set; }
    public string CreatedAtUtc { get; set; } = "";
}

public sealed class SmartHousingSqliteDb
{
    private readonly string _connectionString;

    public SmartHousingSqliteDb(string dbFilePath)
    {
        var dir = Path.GetDirectoryName(dbFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        _connectionString = $"Data Source={dbFilePath}";
        Initialize();
    }

    private void Initialize()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS route_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                scheme_id TEXT NOT NULL,
                origin TEXT NOT NULL,
                destination TEXT NOT NULL,
                emergency_mode INTEGER NOT NULL,
                status TEXT NOT NULL,
                distance_meters REAL NULL,
                created_at_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS blocked_roads (
                scheme_id TEXT NOT NULL,
                edge_id TEXT NOT NULL,
                PRIMARY KEY (scheme_id, edge_id)
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public void SaveRouteHistory(
        string schemeId,
        string origin,
        string destination,
        bool emergencyMode,
        string status,
        double? distanceMeters)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO route_history
                (scheme_id, origin, destination, emergency_mode, status, distance_meters, created_at_utc)
            VALUES
                ($schemeId, $origin, $destination, $emergencyMode, $status, $distanceMeters, $createdAtUtc);
            """;
        cmd.Parameters.AddWithValue("$schemeId", schemeId);
        cmd.Parameters.AddWithValue("$origin", origin);
        cmd.Parameters.AddWithValue("$destination", destination);
        cmd.Parameters.AddWithValue("$emergencyMode", emergencyMode ? 1 : 0);
        cmd.Parameters.AddWithValue("$status", status);
        cmd.Parameters.AddWithValue("$distanceMeters", (object?)distanceMeters ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$createdAtUtc", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public List<RouteHistoryEntry> GetRecentRoutes(int limit = 25)
    {
        var list = new List<RouteHistoryEntry>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, scheme_id, origin, destination, emergency_mode, status, distance_meters, created_at_utc
            FROM route_history
            ORDER BY id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new RouteHistoryEntry
            {
                Id = reader.GetInt64(0),
                SchemeId = reader.GetString(1),
                Origin = reader.GetString(2),
                Destination = reader.GetString(3),
                EmergencyMode = reader.GetInt32(4) != 0,
                Status = reader.GetString(5),
                DistanceMeters = reader.IsDBNull(6) ? null : reader.GetDouble(6),
                CreatedAtUtc = reader.GetString(7)
            });
        }
        return list;
    }

    public void SetBlockedRoad(string schemeId, string edgeId, bool blocked)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = blocked
            ? """
              INSERT OR IGNORE INTO blocked_roads (scheme_id, edge_id)
              VALUES ($schemeId, $edgeId);
              """
            : """
              DELETE FROM blocked_roads
              WHERE scheme_id = $schemeId AND edge_id = $edgeId;
              """;
        cmd.Parameters.AddWithValue("$schemeId", schemeId);
        cmd.Parameters.AddWithValue("$edgeId", edgeId);
        cmd.ExecuteNonQuery();
    }

    public List<string> GetBlockedRoads(string schemeId)
    {
        var list = new List<string>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT edge_id
            FROM blocked_roads
            WHERE scheme_id = $schemeId;
            """;
        cmd.Parameters.AddWithValue("$schemeId", schemeId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add(reader.GetString(0));

        return list;
    }
}