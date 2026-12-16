using Microsoft.Data.Sqlite;
using OpenCnc.Core;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OpenCnc.Infrastructure;

public sealed class SqliteStore : IProfileStore
{
    private readonly string connectionString;
    public SqliteStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        connectionString = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS profiles (id TEXT PRIMARY KEY, json TEXT NOT NULL); CREATE TABLE IF NOT EXISTS history (id TEXT PRIMARY KEY, machine TEXT NOT NULL, started TEXT NOT NULL, json TEXT NOT NULL); CREATE INDEX IF NOT EXISTS history_machine ON history(machine, started); CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);";
        cmd.ExecuteNonQuery();
    }
    private SqliteConnection Open() { var db = new SqliteConnection(connectionString); db.Open(); return db; }
    public Task<IReadOnlyList<MachineProfile>> LoadAsync() => Task.Run<IReadOnlyList<MachineProfile>>(() =>
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT json FROM profiles ORDER BY rowid";
        using var reader = cmd.ExecuteReader(); List<MachineProfile> result = [];
        while (reader.Read()) { var p = JsonSerializer.Deserialize<MachineProfile>(reader.GetString(0), ProfileJson.Options)!; p.Validate(); result.Add(p); }
        return result;
    });
    public Task SaveAsync(MachineProfile profile) => Task.Run(() =>
    {
        using var db = Open();
        SaveProfile(db, profile);
    });
    private static void SaveProfile(SqliteConnection db, MachineProfile profile, SqliteTransaction? transaction = null)
    {
        profile.Validate(); using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO profiles VALUES ($id,$json) ON CONFLICT(id) DO UPDATE SET json=excluded.json";
        cmd.Parameters.AddWithValue("$id", profile.Id.ToString()); cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(profile, ProfileJson.Options)); cmd.ExecuteNonQuery();
    }
    public Task DeleteAsync(Guid id) => Task.Run(() => { using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "DELETE FROM profiles WHERE id=$id"; cmd.Parameters.AddWithValue("$id", id.ToString()); cmd.ExecuteNonQuery(); });
    public Task RecordAsync(TransferHistory history) => Task.Run(() =>
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "INSERT INTO history VALUES($id,$machine,$started,$json)";
        cmd.Parameters.AddWithValue("$id", history.Id.ToString()); cmd.Parameters.AddWithValue("$machine", history.MachineId.ToString()); cmd.Parameters.AddWithValue("$started", history.Started.ToString("O")); cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(history)); cmd.ExecuteNonQuery();
    });
    public Task<IReadOnlyList<TransferHistory>> HistoryAsync(Guid? machineId = null) => Task.Run<IReadOnlyList<TransferHistory>>(() =>
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT json FROM history WHERE ($machine IS NULL OR machine=$machine) ORDER BY started DESC LIMIT 1000";
        cmd.Parameters.AddWithValue("$machine", machineId?.ToString() ?? (object)DBNull.Value);
        using var reader = cmd.ExecuteReader(); List<TransferHistory> result = []; while (reader.Read()) result.Add(JsonSerializer.Deserialize<TransferHistory>(reader.GetString(0))!); return result;
    });
    public string GetSetting(string key, string fallback = "")
    {
        using var db = Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT value FROM settings WHERE key=$key"; cmd.Parameters.AddWithValue("$key", key); return cmd.ExecuteScalar() as string ?? fallback;
    }
    public void SetSetting(string key, string value)
    {
        using var db = Open();
        SaveSetting(db, key, value);
    }
    private static void SaveSetting(SqliteConnection db, string key, string value, SqliteTransaction? transaction = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT INTO settings VALUES($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.ExecuteNonQuery();
    }
    public void ApplyConfiguration(ConfigurationImport import, Action<bool> applyStartup)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        foreach (var change in import.Machines) SaveProfile(db, change.Profile, transaction);
        foreach (var (key, value) in import.Settings) SaveSetting(db, key, value, transaction);
        if (import.LaunchAtSignIn is bool startup) applyStartup(startup);
        transaction.Commit();
    }
}

[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialStore(string directory) : ICredentialStore
{
    private string FileFor(Guid id) => Path.Combine(directory, id + ".credential");
    public void Save(Guid id, string password)
    {
        Directory.CreateDirectory(directory);
        var bytes = Encoding.UTF8.GetBytes(password);
        try { File.WriteAllBytes(FileFor(id), ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public string Load(Guid id)
    {
        if (!File.Exists(FileFor(id))) return "";
        var clear = ProtectedData.Unprotect(File.ReadAllBytes(FileFor(id)), null, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); } finally { CryptographicOperations.ZeroMemory(clear); }
    }
    public void Delete(Guid id) => File.Delete(FileFor(id));
}
