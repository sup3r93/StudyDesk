using System.Buffers.Binary;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;

namespace StudyDesk.Personal.Core;

public sealed partial class PersonalStudyStore
{
    private sealed record PersonalBaseline(string Sha256, int Items, int Revisions, int Intents);
    private sealed record PersonalSchemaObject(string Type, string Name, string Table, string? Sql);

    /// <summary>Explicitly migrates local data atomically; it neither associates a server nor authorizes any upload.</summary>
    public async Task EnableSynchronizationAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ValidateStorageLocation();
            await using SqliteConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            using SqliteTransaction transaction = connection.BeginTransaction();
            int version = await ExistingPersonalLayoutAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            await VerifyPersonalSchemaAsync(connection, transaction, version, cancellationToken).ConfigureAwait(false);
            SyncContext context = new(connection, transaction, await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false));
            if (version == PersonalDatabaseSchema.LegacyVersion)
            {
                await ExecuteAsync(connection, transaction, PersonalDatabaseSchema.CreateVersion2Sql, cancellationToken).ConfigureAwait(false);
                await SyncExecuteAsync(context, "INSERT INTO personal_sync_binding(singleton,replica_id,epoch,mode,cursor) VALUES(1,$replica,0,'unbound',0);",
                    cancellationToken, ("$replica", Guid.NewGuid().ToString("D"))).ConfigureAwait(false);
                await MigratePersonalLegacyAsync(context, cancellationToken).ConfigureAwait(false);
                await ExecuteAsync(connection, transaction, "PRAGMA user_version=2;", cancellationToken).ConfigureAwait(false);
                await VerifyPersonalSchemaAsync(connection, transaction, PersonalDatabaseSchema.SyncVersion, cancellationToken).ConfigureAwait(false);
            }
            _ = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            databaseVersion = PersonalDatabaseSchema.SyncVersion;
            initialized = true;
        }
        catch
        {
            // An uncertain commit is inspected again on the next access; never lower the persisted database version.
            initialized = false;
            databaseVersion = PersonalDatabaseSchema.LegacyVersion;
            throw;
        }
        finally { gate.Release(); }
    }

    /// <summary>Reads an existing archive without initialization, journaling changes, migration or server association.</summary>
    public async Task<PersonalBindingPreview> GetBindingPreviewAsync(PersonalSyncAuthority authority, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authority);
        ValidateAccess(authority.Access);
        string origin = NormalizeOrigin(authority.Origin);
        PersonalSyncAuthority canonical = authority with { Origin = origin };
        ObjectDisposedException.ThrowIf(disposed, this);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ValidateStorageLocation();
            if (!File.Exists(databasePath))
            {
                PersonalBaseline empty = EmptyPersonalBaseline();
                return new(Guid.NewGuid(), canonical, 0, empty.Sha256, 0, 0, 0);
            }
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder
            { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false, ForeignKeys = true, DefaultTimeout = 30 }.ToString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
            int version = await ExistingPersonalLayoutAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            await VerifyPersonalSchemaAsync(connection, transaction, version, cancellationToken).ConfigureAwait(false);
            SyncContext context = new(connection, transaction, await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false));
            long epoch = version == 2 ? (await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false)).Epoch : 0;
            PersonalBaseline baseline = await PersonalBaselineAsync(context, version == 2 ? SyncTables : LegacyTables, version, cancellationToken).ConfigureAwait(false);
            return new(Guid.NewGuid(), canonical, epoch, baseline.Sha256, baseline.Items, baseline.Revisions, baseline.Intents);
        }
        finally { gate.Release(); }
    }

    /// <summary>Confirms the reviewed logical baseline and explicit upload consent without relabeling operations from another authority.</summary>
    public Task<PersonalSyncSession> ConfirmBindingAsync(PersonalBindingPreview preview, bool includeExistingLocalData,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ValidateAccess(preview.Authority.Access);
        string origin = NormalizeOrigin(preview.Authority.Origin);
        return SyncAccessAsync(true, async context =>
        {
            BindingState state = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
            PersonalBaseline baseline = await PersonalBaselineAsync(context, SyncTables, 2, cancellationToken).ConfigureAwait(false);
            if (preview.PlanId == Guid.Empty || preview.Epoch != state.Epoch || preview.BaselineSha256 != baseline.Sha256
                || preview.LocalItemCount != baseline.Items || preview.LocalRevisionCount != baseline.Revisions || preview.PendingIntentCount != baseline.Intents)
            { throw new DBConcurrencyException("The personal data changed after association review; no upload was authorized."); }
            if (preview.RequiresUploadConsent && !includeExistingLocalData)
            { throw SyncInvalid("Explicit consent is required before existing personal content can be uploaded."); }
            PersonalAccess access = preview.Authority.Access;
            if (state.Session is not null)
            {
                if (state.Mode == "active" && state.Session.Origin == origin && state.Session.Binding == access.Binding && state.Session.DeviceId == access.AuthenticatedDeviceId)
                { return state.Session; }
                throw SyncInvalid("The existing personal archive association cannot be replaced or relabeled automatically.");
            }
            PersonalSyncSession session = new(checked(state.Epoch + 1), origin, access.Binding, access.AuthenticatedDeviceId);
            await SyncExecuteAsync(context, """
                UPDATE personal_sync_binding SET epoch=$epoch,mode='active',origin=$origin,server_id=$server,owner_archive_id=$archive,
                  personal_generation=$generation,device_id=$device,cursor=0 WHERE singleton=1 AND epoch=$previous AND mode='unbound';
                """, cancellationToken, ("$epoch", session.Epoch), ("$origin", origin), ("$server", session.Binding.ServerId.ToString("D")),
                ("$archive", session.Binding.OwnerArchiveId.ToString("D")), ("$generation", session.Binding.PersonalGeneration.ToString("D")),
                ("$device", session.DeviceId.ToString("D")), ("$previous", state.Epoch)).ConfigureAwait(false);
            BindingState bound = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
            await QueuePersonalBootstrapAsync(context, bound, cancellationToken).ConfigureAwait(false);
            return session;
        }, cancellationToken);
    }

    /// <summary>Returns all three modules and queue status from one coherent local read snapshot.</summary>
    public Task<PersonalSyncView> GetSyncViewAsync(CancellationToken cancellationToken = default) => AccessAsync(false, async (connection, transaction) =>
    {
        PersonalStoreTables tables = ActiveTables;
        IReadOnlyList<PersonalTask> tasks = await ReadMeasuredItemsAsync<PersonalTask>(connection, transaction!, PersonalItemKind.Task, true, tables, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<PersonalCalendarEvent> events = await ReadMeasuredItemsAsync<PersonalCalendarEvent>(connection, transaction!, PersonalItemKind.CalendarEvent, true, tables, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<PersonalExam> exams = await ReadMeasuredItemsAsync<PersonalExam>(connection, transaction!, PersonalItemKind.Exam, true, tables, cancellationToken).ConfigureAwait(false);
        if (databaseVersion == 1) { return new PersonalSyncView(1, 0, null, 0, tasks, events, exams, 0, 0, 0, 0, "local"); }
        SyncContext context = new(connection, transaction!, await ReadTextEncodingAsync(connection, transaction!, cancellationToken).ConfigureAwait(false));
        BindingState state = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
        const string unsettled = """
            NOT EXISTS(SELECT 1 FROM personal_sync_operations o JOIN personal_sync_receipts r
              ON r.owner_archive_id=o.owner_archive_id AND r.personal_generation=o.personal_generation AND r.device_id=o.device_id
              AND r.operation_id=o.operation_id AND r.operation_sha256=o.operation_sha256 WHERE o.intent_id=i.intent_id)
            """;
        int pending = checked((int)await SyncNumberAsync(context, "SELECT COUNT(*) FROM personal_sync_intents i WHERE " + unsettled + ";", cancellationToken).ConfigureAwait(false));
        int history = checked((int)await SyncNumberAsync(context, "SELECT COUNT(*) FROM personal_sync_intents i WHERE i.command='importLegacyRevision' AND " + unsettled + ";", cancellationToken).ConfigureAwait(false));
        int frozen = checked((int)await SyncNumberAsync(context, """
            SELECT COUNT(*) FROM personal_sync_operations o WHERE NOT EXISTS(SELECT 1 FROM personal_sync_receipts r
              WHERE r.owner_archive_id=o.owner_archive_id AND r.personal_generation=o.personal_generation AND r.device_id=o.device_id
              AND r.operation_id=o.operation_id AND r.operation_sha256=o.operation_sha256);
            """, cancellationToken).ConfigureAwait(false));
        int issues = checked((int)await SyncNumberAsync(context, "SELECT COUNT(*) FROM personal_sync_issues WHERE resolved_by_decision_id IS NULL;", cancellationToken).ConfigureAwait(false));
        long completed = await SyncNumberAsync(context, "SELECT COUNT(*) FROM personal_sync_downloads WHERE epoch=$epoch AND complete=1;", cancellationToken, ("$epoch", state.Epoch)).ConfigureAwait(false);
        string status = state.Mode == "unbound" ? "local" : state.Mode == "suspended" ? "suspended" : issues > 0 ? "conflict"
            : pending > 0 || completed == 0 ? "pending" : "synchronized";
        return new PersonalSyncView(2, state.Epoch, state.Mode == "active" ? state.Session : null, state.Cursor, tasks, events, exams, pending, frozen, issues, history, status);
    }, cancellationToken);

    /// <summary>Recognizes a previously migrated archive without performing migration or lowering its version.</summary>
    private async Task<bool> TryInitializeVersion2Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        if (await ScalarAsync(connection, null, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false) != 2) { return false; }
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        _ = await ExistingPersonalLayoutAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await VerifyPersonalSchemaAsync(connection, transaction, 2, cancellationToken).ConfigureAwait(false);
        SyncContext context = new(connection, transaction, await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false));
        _ = await ReadBindingStateAsync(context, cancellationToken).ConfigureAwait(false);
        databaseVersion = 2;
        initialized = true;
        return true;
    }

    private static async Task<int> ExistingPersonalLayoutAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        long application = await ScalarAsync(connection, transaction, "PRAGMA application_id;", cancellationToken).ConfigureAwait(false);
        long version = await ScalarAsync(connection, transaction, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false);
        if (application != PersonalDatabaseSchema.ApplicationId || version is not (1 or 2))
        { throw SyncInvalid("The personal database identity or schema version is unsupported."); }
        return (int)version;
    }

    private static async Task<PersonalBaseline> PersonalBaselineAsync(SyncContext context, PersonalStoreTables tables, int version, CancellationToken cancellationToken)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AddBaselineField(hash, "studydesk/personal/binding-review/v1");
        IReadOnlyList<string> keys = await SyncKeysAsync(context, tables.Items, "id", "ORDER BY id", 36, cancellationToken).ConfigureAwait(false);
        int revisions = 0;
        foreach (string key in keys)
        {
            Guid id = ParseGuid(key);
            PersonalItemRead metadata = await MeasureItemAsync(context.Connection, context.Transaction, id, context.Encoding, tables, cancellationToken).ConfigureAwait(false)
                ?? throw SyncInvalid("The personal baseline changed within its read snapshot.");
            string raw = await ReadMeasuredItemPayloadAsync(context.Connection, context.Transaction, metadata, context.Encoding, tables, cancellationToken).ConfigureAwait(false);
            IPersonalItem item = PersonalSnapshotCodec.Decode(metadata.Kind, raw);
            ValidateRow(item, key, metadata.Version, metadata.IsTrashed);
            AddBaselineField(hash, "item"); AddBaselineField(hash, ((int)metadata.Kind).ToString(CultureInfo.InvariantCulture)); AddBaselineField(hash, raw);
            foreach (PersonalRevision revision in await ReadMeasuredRevisionsAsync(context.Connection, context.Transaction, id, tables, cancellationToken).ConfigureAwait(false))
            {
                revisions = checked(revisions + 1);
                AddBaselineField(hash, "revision"); AddBaselineField(hash, revision.PayloadJson); AddBaselineField(hash, UtcText(revision.RecordedAtUtc));
            }
            if (metadata.Kind == PersonalItemKind.Task)
            {
                foreach (TaskTransition transition in await ReadMeasuredTaskHistoryAsync(context.Connection, context.Transaction, id, context.Encoding, tables, cancellationToken).ConfigureAwait(false))
                {
                    AddBaselineField(hash, "transition"); AddBaselineField(hash, transition.Version.ToString(CultureInfo.InvariantCulture));
                    AddBaselineField(hash, ((int)transition.Kind).ToString(CultureInfo.InvariantCulture)); AddBaselineField(hash, UtcText(transition.OccurredAtUtc));
                }
            }
        }
        int intents = version == 2 ? checked((int)await SyncNumberAsync(context, "SELECT COUNT(*) FROM personal_sync_intents;", cancellationToken).ConfigureAwait(false)) : 0;
        AddBaselineField(hash, "intents"); AddBaselineField(hash, intents.ToString(CultureInfo.InvariantCulture));
        return new(Convert.ToHexStringLower(hash.GetHashAndReset()), keys.Count, revisions, intents);
    }

    private static PersonalBaseline EmptyPersonalBaseline()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AddBaselineField(hash, "studydesk/personal/binding-review/v1"); AddBaselineField(hash, "intents"); AddBaselineField(hash, "0");
        return new(Convert.ToHexStringLower(hash.GetHashAndReset()), 0, 0, 0);
    }

    private static void AddBaselineField(IncrementalHash hash, string value)
    {
        byte[] bytes = new UTF8Encoding(false, true).GetBytes(value);
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(length, checked((uint)bytes.Length));
        hash.AppendData(length); hash.AppendData(bytes);
    }

    private static async Task MigratePersonalLegacyAsync(SyncContext context, CancellationToken cancellationToken)
    {
        foreach (string key in await SyncKeysAsync(context, LegacyTables.Items, "id", "ORDER BY id", 36, cancellationToken).ConfigureAwait(false))
        {
            Guid id = ParseGuid(key);
            PersonalItemRead metadata = await MeasureItemAsync(context.Connection, context.Transaction, id, context.Encoding, LegacyTables, cancellationToken).ConfigureAwait(false)
                ?? throw SyncInvalid("A personal legacy record is unavailable.");
            string raw = await ReadMeasuredItemPayloadAsync(context.Connection, context.Transaction, metadata, context.Encoding, LegacyTables, cancellationToken).ConfigureAwait(false);
            IPersonalItem head = PersonalSnapshotCodec.Decode(metadata.Kind, raw);
            ValidateRow(head, key, metadata.Version, metadata.IsTrashed);
            string updated = await SyncTextAsync(context, LegacyTables.Items, "updated_at", "id=$id", 64, cancellationToken, ("$id", key)).ConfigureAwait(false)
                ?? throw SyncInvalid("A personal legacy timestamp is unavailable.");
            if (ReadUtc(updated) != head.UpdatedAtUtc) { throw SyncInvalid("A personal legacy timestamp is inconsistent."); }
            IReadOnlyList<PersonalRevision> revisions = await ReadMeasuredRevisionsAsync(context.Connection, context.Transaction, id, LegacyTables, cancellationToken).ConfigureAwait(false);
            PersonalRevision current = revisions.SingleOrDefault(revision => revision.Version == head.Version)
                ?? throw SyncInvalid("A personal legacy head has no recovery revision.");
            if (current.PayloadJson != raw || revisions.Any(revision => revision.Kind != metadata.Kind || revision.Version > head.Version))
            { throw SyncInvalid("A personal legacy head and its history disagree."); }
            Dictionary<long, string> identities = [];
            foreach (PersonalRevision revision in revisions)
            {
                string identity = PersonalEventIdentity.LegacyRevision(id, revision.Kind, revision.Version, revision.RecordedAtUtc, revision.PayloadJson);
                identities.Add(revision.Version, identity);
                await AddEventAsync(context, identity, revision.Kind, revision.PayloadJson, "legacy", null, null, null, cancellationToken).ConfigureAwait(false);
            }
            string headRevision = identities[head.Version];
            await SyncExecuteAsync(context, """
                INSERT INTO personal_v2_items(id,kind,version,is_trashed,payload,updated_at,revision_id)
                  SELECT id,kind,version,is_trashed,payload,updated_at,$revision FROM personal_items WHERE id=$id;
                """, cancellationToken, ("$revision", headRevision), ("$id", key)).ConfigureAwait(false);
            foreach (PersonalRevision revision in revisions)
            {
                await SyncExecuteAsync(context, """
                    INSERT INTO personal_v2_revisions(item_id,kind,version,payload,recorded_at,revision_id)
                      SELECT item_id,kind,version,payload,recorded_at,$revision FROM personal_revisions WHERE item_id=$id AND version=$version;
                    """, cancellationToken, ("$revision", identities[revision.Version]), ("$id", key), ("$version", revision.Version)).ConfigureAwait(false);
            }
            if (metadata.Kind != PersonalItemKind.Task) { continue; }
            foreach (TaskTransition transition in await ReadMeasuredTaskHistoryAsync(context.Connection, context.Transaction, id, context.Encoding, LegacyTables, cancellationToken).ConfigureAwait(false))
            {
                if (!identities.TryGetValue(transition.Version, out string? revision)) { throw SyncInvalid("A legacy task action has no source revision."); }
                PersonalTask snapshot = (PersonalTask)PersonalSnapshotCodec.Decode(PersonalItemKind.Task, await EventRawAsync(context, revision, cancellationToken).ConfigureAwait(false));
                if (transition.OccurredAtUtc != snapshot.UpdatedAtUtc || (transition.Kind == TaskTransitionKind.Completed
                    ? snapshot.State != PersonalTaskState.Completed || snapshot.CompletedAtUtc != transition.OccurredAtUtc : snapshot.State != PersonalTaskState.Open))
                { throw SyncInvalid("A legacy task action disagrees with its original snapshot."); }
                string identity = PersonalEventIdentity.LegacyTransition(id, transition.Version, transition.Kind, transition.OccurredAtUtc, revision);
                PersonalTransition fact = new(identity, transition.Kind, transition.OccurredAtUtc);
                await AddTransitionEventAsync(context, revision, fact, null, cancellationToken).ConfigureAwait(false);
                await ProjectTransitionAsync(context, id, transition.Version, fact, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task QueuePersonalBootstrapAsync(SyncContext context, BindingState state, CancellationToken cancellationToken)
    {
        foreach (string key in await SyncKeysAsync(context, SyncTables.Items, "id", "ORDER BY id", 36, cancellationToken).ConfigureAwait(false))
        {
            Guid id = ParseGuid(key);
            PersonalItemRead metadata = await MeasureItemAsync(context.Connection, context.Transaction, id, context.Encoding, SyncTables, cancellationToken).ConfigureAwait(false)
                ?? throw SyncInvalid("A personal bootstrap head is unavailable.");
            // Native edits made while explicitly enabled but unbound already have one intent per real action.
            long authored = await SyncNumberAsync(context, "SELECT COUNT(*) FROM personal_sync_intents WHERE item_id=$id AND command!='importLegacyRevision';",
                cancellationToken, ("$id", key)).ConfigureAwait(false);
            string? baselineRaw = authored == 0
                ? await ReadMeasuredItemPayloadAsync(context.Connection, context.Transaction, metadata, context.Encoding, SyncTables, cancellationToken).ConfigureAwait(false)
                : await SyncTextAsync(context, LegacyTables.Items, "payload", "id=$id", MaximumSnapshotBytes, cancellationToken, ("$id", key)).ConfigureAwait(false);
            // A record created natively while unbound already has a valid create action; it must not be replaced by a synthetic seed.
            if (baselineRaw is null) { continue; }
            IPersonalItem baseline = PersonalSnapshotCodec.Decode(metadata.Kind, baselineRaw);
            Guid nonce = Guid.NewGuid();
            string seed = PersonalEventIdentity.NativeRevision(nonce, state.ReplicaId, id, metadata.Kind, baseline.Version, baseline.UpdatedAtUtc, baselineRaw);
            await AddEventAsync(context, seed, metadata.Kind, baselineRaw, "local", state.ReplicaId, state.Session!.DeviceId, nonce, cancellationToken).ConfigureAwait(false);
            Guid seedIntent = Guid.NewGuid();
            await SyncExecuteAsync(context, """
                INSERT INTO personal_sync_intents(intent_id,item_id,kind,revision_id,command,authored_epoch,base_server_version,created_at)
                  VALUES($intent,$id,$kind,$revision,'seedRecord',$epoch,0,$at);
                """, cancellationToken, ("$intent", seedIntent.ToString("D")), ("$id", key), ("$kind", (int)metadata.Kind),
                ("$revision", seed), ("$epoch", state.Epoch), ("$at", UtcText(baseline.UpdatedAtUtc))).ConfigureAwait(false);
            if (authored != 0)
            {
                // Preserve offline actions authored after migration. Their first base is the seeded original state, never the latest edited head.
                IReadOnlyList<string> first = await SyncKeysAsync(context, "personal_sync_intents", "intent_id",
                    "WHERE item_id=$id AND command!='importLegacyRevision' AND intent_id!=$seed ORDER BY sequence LIMIT 1", 36,
                    cancellationToken, ("$id", key), ("$seed", seedIntent.ToString("D"))).ConfigureAwait(false);
                if (first.Count != 1) { throw SyncInvalid("The personal bootstrap predecessor is unavailable."); }
                int changed = await SyncExecuteAsync(context, """
                    UPDATE personal_sync_intents SET predecessor_intent_id=$seed,base_server_version=NULL
                      WHERE intent_id=$first AND predecessor_intent_id IS NULL AND base_server_version=0
                      AND NOT EXISTS(SELECT 1 FROM personal_sync_operations o WHERE o.intent_id=$first);
                    """, cancellationToken, ("$seed", seedIntent.ToString("D")), ("$first", first[0])).ConfigureAwait(false);
                if (changed != 1) { throw SyncInvalid("A reviewed personal bootstrap already has an immutable or incompatible base."); }
            }
        }
        foreach (string revision in await SyncKeysAsync(context, "personal_revision_events", "revision_id", "WHERE provenance='legacy' ORDER BY item_id,source_version,revision_id", 64, cancellationToken).ConfigureAwait(false))
        {
            string raw = await EventRawAsync(context, revision, cancellationToken).ConfigureAwait(false);
            long kind = await SyncNumberAsync(context, "SELECT kind FROM personal_revision_events WHERE revision_id=$revision;", cancellationToken, ("$revision", revision)).ConfigureAwait(false);
            IPersonalItem item = PersonalSnapshotCodec.Decode((PersonalItemKind)kind, raw);
            await AddIntentAsync(context, state, (PersonalItemKind)kind, item.Id, revision, "importLegacyRevision", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Compares complete bounded schema objects against compiled DDL before running integrity checks.</summary>
    private static async Task VerifyPersonalSchemaAsync(SqliteConnection connection, SqliteTransaction transaction, int version, CancellationToken cancellationToken)
    {
        await using SqliteConnection model = new("Data Source=:memory:;Pooling=False");
        await model.OpenAsync(cancellationToken).ConfigureAwait(false);
        using (SqliteCommand create = model.CreateCommand())
        {
            create.CommandText = version == 1 ? PersonalDatabaseSchema.CreateLegacySql : PersonalDatabaseSchema.CreateVersion2Sql;
            await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        SqliteTextEncoding encoding = await ReadTextEncodingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        List<PersonalSchemaObject> actual = await ReadPersonalSchemaAsync(connection, transaction, encoding, cancellationToken).ConfigureAwait(false);
        List<PersonalSchemaObject> expected = await ReadPersonalSchemaAsync(model, null, SqliteTextEncoding.FromName("UTF-8"), cancellationToken).ConfigureAwait(false);
        if (!actual.SequenceEqual(expected)) { throw SyncInvalid("The personal database schema or legacy write fence is unsupported."); }
        using SqliteCommand check = connection.CreateCommand();
        check.Transaction = transaction;
        check.CommandText = "PRAGMA integrity_check(1);";
        if (await check.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string result || result != "ok")
        { throw SyncInvalid("The personal database integrity check failed."); }
        check.CommandText = "PRAGMA foreign_key_check;";
        using SqliteDataReader reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { throw SyncInvalid("The personal database has invalid revision references."); }
    }

    private static async Task<List<PersonalSchemaObject>> ReadPersonalSchemaAsync(SqliteConnection connection, SqliteTransaction? transaction,
        SqliteTextEncoding encoding, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT CASE WHEN typeof(type)='text' AND length(CAST(type AS BLOB)) BETWEEN 1 AND $type THEN CAST(type AS BLOB) END,
              CASE WHEN typeof(name)='text' AND length(CAST(name AS BLOB)) BETWEEN 1 AND $name THEN CAST(name AS BLOB) END,
              CASE WHEN typeof(tbl_name)='text' AND length(CAST(tbl_name AS BLOB)) BETWEEN 1 AND $name THEN CAST(tbl_name AS BLOB) END,
              sql IS NULL,CASE WHEN typeof(sql)='text' AND length(CAST(sql AS BLOB)) BETWEEN 1 AND $sql THEN CAST(sql AS BLOB) END
            FROM sqlite_schema ORDER BY type,name;
            """;
        command.Parameters.AddWithValue("$type", encoding.MaximumPhysicalBytes(16));
        command.Parameters.AddWithValue("$name", encoding.MaximumPhysicalBytes(128));
        command.Parameters.AddWithValue("$sql", encoding.MaximumPhysicalBytes(16384));
        using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        List<PersonalSchemaObject> result = [];
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (result.Count >= 128 || reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2) || (!reader.GetBoolean(3) && reader.IsDBNull(4)))
            { throw SyncInvalid("The personal schema metadata is invalid or exceeds its byte limit."); }
            result.Add(new(encoding.Decode(reader.GetFieldValue<byte[]>(0), 16), encoding.Decode(reader.GetFieldValue<byte[]>(1), 128),
                encoding.Decode(reader.GetFieldValue<byte[]>(2), 128), reader.GetBoolean(3) ? null : NormalizePersonalSql(encoding.Decode(reader.GetFieldValue<byte[]>(4), 16384))));
        }
        return result;
    }

    private static string NormalizePersonalSql(string sql)
    {
        StringBuilder normalized = new();
        bool quoted = false;
        for (int index = 0; index < sql.Length; index++)
        {
            char character = sql[index];
            if (character == '\'')
            {
                normalized.Append(character);
                if (quoted && index + 1 < sql.Length && sql[index + 1] == '\'') { normalized.Append(sql[++index]); }
                else { quoted = !quoted; }
            }
            else if (quoted || !char.IsWhiteSpace(character)) { normalized.Append(character); }
        }
        string value = normalized.ToString();
        const string prefix = "CREATETABLEIFNOTEXISTS";
        return value.StartsWith(prefix, StringComparison.Ordinal) ? "CREATETABLE" + value[prefix.Length..] : value;
    }
}
