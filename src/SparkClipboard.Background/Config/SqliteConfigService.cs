using Microsoft.Data.Sqlite;

namespace SparkClipboard.Background.Config;

public sealed class SqliteConfigService(string databasePath) : IConfigService
{
    private const string LegacyDefaultCaptureFormatNames = "[\"CF_TEXT\",\"Rich Text Format\",\"CF_UNICODETEXT\",\"CF_HDROP\",\"CF_DIB\",\"HTML Format\",\"PNG\"]";
    public event EventHandler<ConfigEntry>? Changed;
    private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        await using var c = new SqliteConnection(ConnectionString); await c.OpenAsync(ct);
        await using (var cmd = c.CreateCommand()) { cmd.CommandText = "CREATE TABLE IF NOT EXISTS config (key TEXT PRIMARY KEY NOT NULL, config_group TEXT NOT NULL, value TEXT, default_value TEXT); CREATE INDEX IF NOT EXISTS idx_config_group ON config(config_group);"; await cmd.ExecuteNonQueryAsync(ct); }
        foreach (var e in ConfigCatalog.Entries) { await using var cmd = c.CreateCommand(); cmd.CommandText = "INSERT OR IGNORE INTO config(key,config_group,value,default_value) VALUES($k,$g,NULL,$d)"; cmd.Parameters.AddWithValue("$k",e.Key); cmd.Parameters.AddWithValue("$g",e.Group); cmd.Parameters.AddWithValue("$d",(object?)e.DefaultValue ?? DBNull.Value); await cmd.ExecuteNonQueryAsync(ct); }
        // This was a product default rather than an explicit user selection. Upgrade only
        // untouched databases to all materializable formats; explicit user values remain filters.
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "UPDATE config SET default_value = '[]' WHERE key = 'capture.raw_format_names' AND value IS NULL AND default_value = $legacy";
            cmd.Parameters.AddWithValue("$legacy", LegacyDefaultCaptureFormatNames);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // The product default for the panel anchor is caret-anchored (with a
        // pointer -> restored -> primary-center fallback chain). Upgrade only
        // untouched databases; explicit user selections remain unchanged.
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "UPDATE config SET default_value = 'caret' WHERE key = 'clipboard.presentation.position_mode' AND value IS NULL AND default_value = 'pointer'";
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
    public async Task<string?> GetAsync(string key, CancellationToken ct = default) => (await GetEntryAsync(key, ct))?.EffectiveValue;
    public async Task<ConfigEntry?> GetEntryAsync(string key, CancellationToken ct = default) { await using var c=new SqliteConnection(ConnectionString); await c.OpenAsync(ct); await using var cmd=c.CreateCommand(); cmd.CommandText="SELECT key,config_group,value,default_value FROM config WHERE key=$k"; cmd.Parameters.AddWithValue("$k",key); await using var r=await cmd.ExecuteReaderAsync(ct); return await r.ReadAsync(ct) ? new ConfigEntry(r.GetString(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.IsDBNull(3)?null:r.GetString(3)) : null; }
    public async Task<IReadOnlyList<ConfigEntry>> GetGroupAsync(string group, CancellationToken ct = default) { var list=new List<ConfigEntry>(); await using var c=new SqliteConnection(ConnectionString); await c.OpenAsync(ct); await using var cmd=c.CreateCommand(); cmd.CommandText="SELECT key,config_group,value,default_value FROM config WHERE config_group=$g"; cmd.Parameters.AddWithValue("$g",group); await using var r=await cmd.ExecuteReaderAsync(ct); while(await r.ReadAsync(ct)) list.Add(new(r.GetString(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.IsDBNull(3)?null:r.GetString(3))); return list; }
    public Task SetAsync(string key,string value,CancellationToken ct=default)=>WriteAsync("UPDATE config SET value=$v WHERE key=$k",key,value,ct);
    public Task ResetAsync(string key,CancellationToken ct=default)=>WriteAsync("UPDATE config SET value=NULL WHERE key=$k",key,null,ct);
    public async Task ResetGroupAsync(string group,CancellationToken ct=default) { foreach(var e in await GetGroupAsync(group,ct)) await ResetAsync(e.Key,ct); }
    public async Task ResetAllAsync(CancellationToken ct=default) { await using var c=new SqliteConnection(ConnectionString); await c.OpenAsync(ct); await using var cmd=c.CreateCommand(); cmd.CommandText="UPDATE config SET value=NULL"; await cmd.ExecuteNonQueryAsync(ct); }
    private async Task WriteAsync(string sql,string key,string? value,CancellationToken ct) { await using var c=new SqliteConnection(ConnectionString); await c.OpenAsync(ct); await using var cmd=c.CreateCommand(); cmd.CommandText=sql; cmd.Parameters.AddWithValue("$k",key); if(sql.Contains("$v")) cmd.Parameters.AddWithValue("$v",value!); await cmd.ExecuteNonQueryAsync(ct); var e=await GetEntryAsync(key,ct); if(e is not null) Changed?.Invoke(this,e); }
}
