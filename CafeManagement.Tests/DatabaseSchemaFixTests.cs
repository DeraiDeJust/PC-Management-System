using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CafeManagement.Tests;

public class DatabaseSchemaFixTests
{
    [Fact]
    public void FixMissingColumnsInAllDatabases()
    {
        var dbPaths = new[]
        {
            Path.GetFullPath(@"..\..\..\..\CafeManagement.Server\cafemanagement.db"),
            Path.GetFullPath(@"..\..\..\..\Publish\Server\cafemanagement.db")
        };

        foreach (var dbPath in dbPaths)
        {
            if (!File.Exists(dbPath))
            {
                Console.WriteLine($"DB not found: {dbPath}");
                continue;
            }

            Console.WriteLine($"Checking DB: {dbPath}");
            using var conn = new SqliteConnection($"Data Source={dbPath}");
            conn.Open();

            // 1. Check existing columns in Users table
            var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(Users);";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var colName = reader["name"].ToString();
                    existingColumns.Add(colName);
                    Console.WriteLine($"  Existing Column: {colName}");
                }
            }

            // Columns to ensure exist
            var requiredColumns = new Dictionary<string, string>
            {
                { "PlainPassword", "TEXT NULL" },
                { "PhoneNumber", "TEXT NULL" },
                { "Profession", "TEXT NULL" },
                { "Education", "TEXT NULL" },
                { "Gender", "TEXT NULL" },
                { "LastDailyResetDate", "TEXT NULL" }
            };

            foreach (var kvp in requiredColumns)
            {
                if (!existingColumns.Contains(kvp.Key))
                {
                    Console.WriteLine($"  Adding missing column: {kvp.Key} {kvp.Value}");
                    using var alterCmd = conn.CreateCommand();
                    alterCmd.CommandText = $"ALTER TABLE Users ADD COLUMN {kvp.Key} {kvp.Value};";
                    alterCmd.ExecuteNonQuery();
                }
                else
                {
                    Console.WriteLine($"  Column already present: {kvp.Key}");
                }
            }

            // 2. Ensure admin and operator have valid PasswordHasher hashes and PlainPassword
            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<CafeManagement.Core.Entities.User>();
            var adminUser = new CafeManagement.Core.Entities.User { Username = "admin" };
            var adminHash = hasher.HashPassword(adminUser, "admin123");

            var operatorUser = new CafeManagement.Core.Entities.User { Username = "operator" };
            var operatorHash = hasher.HashPassword(operatorUser, "operator123");

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    UPDATE Users SET PasswordHash = @adminHash, PlainPassword = 'admin123', IsActive = 1 WHERE Username = 'admin';
                    UPDATE Users SET PasswordHash = @operatorHash, PlainPassword = 'operator123', IsActive = 1 WHERE Username = 'operator';
                ";
                cmd.Parameters.AddWithValue("@adminHash", adminHash);
                cmd.Parameters.AddWithValue("@operatorHash", operatorHash);
                cmd.ExecuteNonQuery();
            }

            conn.Close();
        }
    }

    [Fact]
    public void ClearMigrationsLock()
    {
        var dbPaths = new[]
        {
            Path.GetFullPath(@"..\..\..\..\CafeManagement.Server\cafemanagement.db"),
            Path.GetFullPath(@"..\..\..\..\Publish\Server\cafemanagement.db"),
            Path.GetFullPath(@"..\..\..\..\Publish\Client\cafemanagement.db"),
            Path.GetFullPath(@"cafemanagement.db")
        };

        foreach (var dbPath in dbPaths)
        {
            if (!File.Exists(dbPath)) continue;
            using var conn = new SqliteConnection($"Data Source={dbPath}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TABLE IF EXISTS __EFMigrationsLock;";
            cmd.ExecuteNonQuery();
            conn.Close();
        }
    }
}
