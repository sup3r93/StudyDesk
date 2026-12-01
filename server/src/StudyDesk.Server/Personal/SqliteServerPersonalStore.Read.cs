using Microsoft.Data.Sqlite;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Server.Personal;

public sealed partial class SqliteServerPersonalStore
{
    /// <summary>Reads a coherent bounded snapshot page, refusing every continuation after an archive mutation.</summary>
    public async Task<PersonalSnapshotChunk> SnapshotAsync(PersonalBinding expected, long offset, long? cursor,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0 || offset > PersonalSyncWire.Limits.MaximumStagedEntries || cursor < 0 || offset > 0 && cursor is null)
        { throw new PersonalProtocolException("invalid_position", 400); }
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        (PersonalBinding binding, long actual) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        RequireBinding(binding, expected);
        if (cursor is not null && cursor != actual) { throw new PersonalProtocolException("snapshot_changed"); }
        long count = await ScalarLongAsync(connection, transaction,
            "SELECT (SELECT count(*) FROM personal_heads)+(SELECT count(*) FROM personal_entries);", cancellationToken).ConfigureAwait(false);
        if (count > PersonalSyncWire.Limits.MaximumStagedEntries) { throw new PersonalProtocolException("archive_limit_exceeded"); }
        if (offset > count) { throw new PersonalProtocolException("invalid_position", 400); }
        List<(string Key, bool Head)> keys = [];
        await using (SqliteCommand command = Command(connection, transaction, """
            SELECT entry_key,is_head FROM (
                SELECT 'head:'||item_id AS entry_key,1 AS is_head FROM personal_heads
                UNION ALL SELECT entry_key,0 FROM personal_entries)
            ORDER BY entry_key COLLATE BINARY LIMIT 65 OFFSET $offset;
            """, ("$offset", offset)))
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        { while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { keys.Add((reader.GetString(0), reader.GetInt64(1) == 1)); } }
        List<PersonalSnapshotEntry> entries = [];
        foreach ((string key, bool head) in keys.Take(PersonalSyncWire.MaximumPageEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            PersonalSnapshotEntry entry = head
                ? new(key, await HeadAsync(connection, transaction, binding, Guid.Parse(key[5..]), cancellationToken).ConfigureAwait(false), null)
                : new(key, null, await EntryAsync(connection, transaction, binding, key, cancellationToken).ConfigureAwait(false));
            entries.Add(entry);
            if (!Fits(new PersonalSnapshotChunk(binding, actual, offset, offset + entries.Count, entries))) { entries.RemoveAt(entries.Count - 1); break; }
        }
        if (entries.Count == 0 && keys.Count > 0) { throw new PersonalProtocolException("entry_limit_exceeded"); }
        long consumed = checked(offset + entries.Count);
        return new(binding, actual, offset, consumed < count ? consumed : null, entries);
    }

    /// <summary>Reads immutable atomic change groups at a fixed high-water mark; later commits do not invalidate completed groups.</summary>
    public async Task<PersonalChanges> ChangesAsync(PersonalBinding expected, long afterCursor, long? throughCursor,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        (PersonalBinding binding, long cursor) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        RequireBinding(binding, expected);
        long through = throughCursor ?? cursor;
        if (afterCursor < 0 || through < afterCursor || through > cursor) { throw new PersonalProtocolException("invalid_position", 400); }
        List<(string Key, long Cursor)> keys = await EntryKeysAsync(connection, transaction,
            "SELECT entry_key,cursor FROM personal_entries WHERE cursor>$after AND cursor<=$through ORDER BY cursor LIMIT 65;",
            cancellationToken, ("$after", afterCursor), ("$through", through)).ConfigureAwait(false);
        List<PersonalChange> changes = [];
        foreach ((string key, long position) in keys.Take(PersonalSyncWire.MaximumPageEntries))
        {
            PersonalHistoryEntry? entry = await EntryAsync(connection, transaction, binding, key, cancellationToken).ConfigureAwait(false);
            changes.Add(new(position, new(key, null, entry)));
            if (!Fits(new PersonalChanges(binding, through, position, changes))) { changes.RemoveAt(changes.Count - 1); break; }
        }
        if (changes.Count == 0 && keys.Count > 0) { throw new PersonalProtocolException("entry_limit_exceeded"); }
        bool more = changes.Count < keys.Count;
        return new(binding, through, more ? changes[^1].Cursor : null, changes);
    }

    /// <summary>Returns an original device-bound receipt only after the caller's owner archive has been checked.</summary>
    public async Task<PersonalReceipt?> GetReceiptAsync(PersonalBinding expected, Guid deviceId, Guid operationId,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        (PersonalBinding binding, _) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        RequireBinding(binding, expected);
        return await ReceiptAsync(connection, transaction, binding, deviceId, operationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads one explicitly categorized bounded history page; current heads never carry unbounded transition arrays.</summary>
    public async Task<PersonalHistoryPage> HistoryAsync(PersonalBinding expected, Guid itemId, string category,
        long? throughCursor, long? beforeCursor, CancellationToken cancellationToken = default)
    {
        if (itemId == Guid.Empty || category is not ("accepted" or "legacy" or "recovery")) { throw new PersonalProtocolException("invalid_history", 400); }
        await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        (PersonalBinding binding, long cursor) = await IdentityAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        RequireBinding(binding, expected);
        long through = throughCursor ?? cursor;
        if (through < 0 || through > cursor || beforeCursor <= 0 || beforeCursor is not null && throughCursor is null)
        { throw new PersonalProtocolException("invalid_position", 400); }
        List<(string Key, long Cursor)> keys = await EntryKeysAsync(connection, transaction,
            "SELECT entry_key,cursor FROM personal_entries WHERE item_id=$id AND category=$category AND cursor<=$through AND ($before IS NULL OR cursor<$before) ORDER BY cursor DESC LIMIT 65;",
            cancellationToken, ("$id", Key(itemId)), ("$category", category), ("$through", through), ("$before", beforeCursor)).ConfigureAwait(false);
        List<PersonalHistoryEntry> entries = [];
        foreach ((string key, long position) in keys.Take(PersonalSyncWire.MaximumPageEntries))
        {
            entries.Add((await EntryAsync(connection, transaction, binding, key, cancellationToken).ConfigureAwait(false))!);
            if (!Fits(new PersonalHistoryPage(binding, through, position, entries))) { entries.RemoveAt(entries.Count - 1); break; }
        }
        if (entries.Count == 0 && keys.Count > 0) { throw new PersonalProtocolException("entry_limit_exceeded"); }
        return new(binding, through, entries.Count < keys.Count ? keys[entries.Count - 1].Cursor : null, entries);
    }

    private static async Task<PersonalHistoryEntry?> EntryAsync(SqliteConnection connection, SqliteTransaction transaction,
        PersonalBinding binding, string key, CancellationToken cancellationToken)
    {
        PersonalHistoryEntry? entry = await ReadJsonAsync<PersonalHistoryEntry>(connection, transaction,
            "SELECT typeof(payload),length(CAST(payload AS BLOB)) FROM personal_entries WHERE entry_key=$key;",
            "SELECT CAST(payload AS BLOB) FROM personal_entries WHERE entry_key=$key;", cancellationToken, ("$key", key)).ConfigureAwait(false);
        if (entry is not null)
        {
            try { PersonalSyncValidation.ValidateHistory(binding, entry); }
            catch (InvalidDataException) { throw new PersonalProtocolException("history_binding_mismatch"); }
        }
        return entry;
    }

    private static async Task<List<(string Key, long Cursor)>> EntryKeysAsync(SqliteConnection connection, SqliteTransaction transaction,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        List<(string, long)> result = [];
        await using SqliteCommand command = Command(connection, transaction, sql, parameters);
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { result.Add((reader.GetString(0), reader.GetInt64(1))); }
        return result;
    }
    private static bool Fits<T>(T response)
    {
        try { _ = PersonalSyncWire.Serialize(response); return true; }
        catch (InvalidDataException) { return false; }
    }
}
