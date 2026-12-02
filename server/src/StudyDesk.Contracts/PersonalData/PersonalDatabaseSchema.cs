namespace StudyDesk.Contracts;

/// <summary>Defines the closed personal database DDL shared by migration and offline backup validation without a SQLite dependency.</summary>
public static class PersonalDatabaseSchema
{
    /// <summary>Identifies the personal SQLite file independently of snapshot or protocol versions.</summary>
    public const int ApplicationId = 1398034481;
    /// <summary>Identifies the unchanged offline-only database layout.</summary>
    public const int LegacyVersion = 1;
    /// <summary>Identifies the explicitly activated synchronization layout.</summary>
    public const int SyncVersion = 2;

    /// <summary>Creates the exact legacy tables without changing identity, schema version or user data.</summary>
    public const string CreateLegacySql = """
        CREATE TABLE IF NOT EXISTS personal_items (
            id TEXT PRIMARY KEY, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            version INTEGER NOT NULL CHECK(version>0), is_trashed INTEGER NOT NULL CHECK(is_trashed IN(0,1)),
            payload TEXT NOT NULL, updated_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS personal_revisions (
            item_id TEXT NOT NULL REFERENCES personal_items(id), kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            version INTEGER NOT NULL CHECK(version>0), payload TEXT NOT NULL, recorded_at TEXT NOT NULL,
            PRIMARY KEY(item_id,version));
        CREATE TABLE IF NOT EXISTS task_transitions (
            task_id TEXT NOT NULL, version INTEGER NOT NULL CHECK(version>0),
            transition_kind INTEGER NOT NULL CHECK(transition_kind IN(0,1)), occurred_at TEXT NOT NULL,
            PRIMARY KEY(task_id,version), FOREIGN KEY(task_id,version) REFERENCES personal_revisions(item_id,version));
        """;

    /// <summary>Creates the complete version-two model and nine legacy DML fences without migrating data or setting PRAGMA versions.</summary>
    public const string CreateVersion2Sql = CreateLegacySql + "\n" + """
        CREATE TABLE IF NOT EXISTS personal_revision_events (
            revision_id TEXT PRIMARY KEY CHECK(length(revision_id)=64 AND revision_id NOT GLOB '*[^0-9a-f]*'),
            item_id TEXT NOT NULL, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            source_version INTEGER NOT NULL CHECK(source_version>0), snapshot_json TEXT NOT NULL,
            snapshot_sha256 TEXT NOT NULL CHECK(length(snapshot_sha256)=64 AND snapshot_sha256 NOT GLOB '*[^0-9a-f]*'),
            recorded_at TEXT NOT NULL, source_replica_id TEXT, source_device_id TEXT, nonce TEXT,
            provenance TEXT NOT NULL CHECK(provenance IN('legacy','local','accepted','recovery')));
        CREATE TABLE IF NOT EXISTS personal_transition_events (
            transition_id TEXT PRIMARY KEY CHECK(length(transition_id)=64 AND transition_id NOT GLOB '*[^0-9a-f]*'),
            revision_id TEXT NOT NULL UNIQUE REFERENCES personal_revision_events(revision_id), task_id TEXT NOT NULL,
            source_version INTEGER NOT NULL CHECK(source_version>0),
            transition_kind INTEGER NOT NULL CHECK(transition_kind IN(0,1)), occurred_at TEXT NOT NULL, nonce TEXT);
        CREATE TABLE IF NOT EXISTS personal_v2_items (
            id TEXT PRIMARY KEY, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            version INTEGER NOT NULL CHECK(version>0), is_trashed INTEGER NOT NULL CHECK(is_trashed IN(0,1)),
            payload TEXT NOT NULL, updated_at TEXT NOT NULL,
            revision_id TEXT NOT NULL REFERENCES personal_revision_events(revision_id));
        CREATE TABLE IF NOT EXISTS personal_v2_revisions (
            item_id TEXT NOT NULL REFERENCES personal_v2_items(id), kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            version INTEGER NOT NULL CHECK(version>0), payload TEXT NOT NULL, recorded_at TEXT NOT NULL,
            revision_id TEXT NOT NULL UNIQUE REFERENCES personal_revision_events(revision_id),
            PRIMARY KEY(item_id,version));
        CREATE TABLE IF NOT EXISTS personal_v2_task_transitions (
            task_id TEXT NOT NULL, version INTEGER NOT NULL CHECK(version>0),
            transition_kind INTEGER NOT NULL CHECK(transition_kind IN(0,1)), occurred_at TEXT NOT NULL,
            transition_id TEXT NOT NULL UNIQUE REFERENCES personal_transition_events(transition_id),
            PRIMARY KEY(task_id,version), FOREIGN KEY(task_id,version) REFERENCES personal_v2_revisions(item_id,version));
        CREATE TABLE IF NOT EXISTS personal_sync_binding (
            singleton INTEGER PRIMARY KEY CHECK(singleton=1), replica_id TEXT NOT NULL,
            epoch INTEGER NOT NULL CHECK(epoch>=0), mode TEXT NOT NULL CHECK(mode IN('unbound','active','suspended')),
            origin TEXT, server_id TEXT, owner_archive_id TEXT, personal_generation TEXT, device_id TEXT,
            cursor INTEGER NOT NULL CHECK(cursor>=0),
            CHECK((mode='unbound' AND origin IS NULL AND server_id IS NULL AND owner_archive_id IS NULL AND personal_generation IS NULL AND device_id IS NULL)
                OR (mode IN('active','suspended') AND origin IS NOT NULL AND server_id IS NOT NULL AND owner_archive_id IS NOT NULL AND personal_generation IS NOT NULL AND device_id IS NOT NULL)));
        CREATE TABLE IF NOT EXISTS personal_sync_intents (
            sequence INTEGER PRIMARY KEY AUTOINCREMENT, intent_id TEXT NOT NULL UNIQUE,
            item_id TEXT NOT NULL, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            revision_id TEXT NOT NULL REFERENCES personal_revision_events(revision_id),
            command TEXT NOT NULL CHECK(command IN('seedRecord','writeRecord','importLegacyRevision','resolveRecord')),
            authored_epoch INTEGER NOT NULL CHECK(authored_epoch>=0),
            base_server_version INTEGER CHECK(base_server_version>=0), predecessor_intent_id TEXT REFERENCES personal_sync_intents(intent_id),
            expected_remote_revision_id TEXT, chosen_revision_id TEXT, decision_id TEXT, created_at TEXT NOT NULL,
            CHECK(base_server_version IS NULL OR predecessor_intent_id IS NULL));
        CREATE TABLE IF NOT EXISTS personal_sync_operations (
            operation_id TEXT PRIMARY KEY, intent_id TEXT NOT NULL UNIQUE REFERENCES personal_sync_intents(intent_id),
            epoch INTEGER NOT NULL CHECK(epoch>0), origin TEXT NOT NULL, server_id TEXT NOT NULL,
            owner_archive_id TEXT NOT NULL, personal_generation TEXT NOT NULL, device_id TEXT NOT NULL,
            operation_json TEXT NOT NULL,
            operation_sha256 TEXT NOT NULL CHECK(length(operation_sha256)=64 AND operation_sha256 NOT GLOB '*[^0-9a-f]*'));
        CREATE TABLE IF NOT EXISTS personal_sync_receipts (
            owner_archive_id TEXT NOT NULL, personal_generation TEXT NOT NULL, device_id TEXT NOT NULL, operation_id TEXT NOT NULL,
            operation_sha256 TEXT NOT NULL CHECK(length(operation_sha256)=64 AND operation_sha256 NOT GLOB '*[^0-9a-f]*'),
            outcome TEXT NOT NULL, receipt_json TEXT NOT NULL, recorded_at TEXT NOT NULL,
            PRIMARY KEY(owner_archive_id,personal_generation,device_id,operation_id));
        CREATE TABLE IF NOT EXISTS personal_server_shadow (
            item_id TEXT PRIMARY KEY, kind INTEGER NOT NULL CHECK(kind IN(1,2,3)),
            server_version INTEGER NOT NULL CHECK(server_version>0),
            revision_id TEXT NOT NULL CHECK(length(revision_id)=64 AND revision_id NOT GLOB '*[^0-9a-f]*'),
            record_json TEXT NOT NULL,
            state_sha256 TEXT NOT NULL CHECK(length(state_sha256)=64 AND state_sha256 NOT GLOB '*[^0-9a-f]*'),
            change_cursor INTEGER NOT NULL CHECK(change_cursor>=0));
        CREATE TABLE IF NOT EXISTS personal_sync_issues (
            issue_id TEXT PRIMARY KEY, operation_id TEXT NOT NULL UNIQUE REFERENCES personal_sync_operations(operation_id),
            item_id TEXT NOT NULL, outcome TEXT NOT NULL, original_remote_json TEXT,
            original_remote_version INTEGER CHECK(original_remote_version>=0), original_remote_revision_id TEXT,
            resolved_by_decision_id TEXT, resolved_at TEXT);
        CREATE TABLE IF NOT EXISTS personal_event_states (
            revision_id TEXT PRIMARY KEY REFERENCES personal_revision_events(revision_id),
            state TEXT NOT NULL CHECK(state IN('legacy','pending','accepted','recovery')),
            server_version INTEGER CHECK(server_version>0), operation_id TEXT, change_cursor INTEGER CHECK(change_cursor>=0));
        CREATE TABLE IF NOT EXISTS personal_sync_downloads (
            download_id TEXT PRIMARY KEY, epoch INTEGER NOT NULL CHECK(epoch>0), origin TEXT NOT NULL,
            server_id TEXT NOT NULL, owner_archive_id TEXT NOT NULL, personal_generation TEXT NOT NULL, device_id TEXT NOT NULL,
            download_kind TEXT NOT NULL CHECK(download_kind IN('snapshot','changes')),
            cursor INTEGER NOT NULL CHECK(cursor>=0), next_offset INTEGER CHECK(next_offset>=0),
            complete INTEGER NOT NULL CHECK(complete IN(0,1)), byte_count INTEGER NOT NULL CHECK(byte_count>=0));
        CREATE TABLE IF NOT EXISTS personal_sync_download_chunks (
            download_id TEXT NOT NULL REFERENCES personal_sync_downloads(download_id) ON DELETE CASCADE,
            ordinal INTEGER NOT NULL CHECK(ordinal>=0), chunk_json TEXT NOT NULL,
            chunk_sha256 TEXT NOT NULL CHECK(length(chunk_sha256)=64 AND chunk_sha256 NOT GLOB '*[^0-9a-f]*'),
            PRIMARY KEY(download_id,ordinal));
        CREATE TRIGGER IF NOT EXISTS personal_items_v2_block_insert BEFORE INSERT ON personal_items BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS personal_items_v2_block_update BEFORE UPDATE ON personal_items BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS personal_items_v2_block_delete BEFORE DELETE ON personal_items BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS personal_revisions_v2_block_insert BEFORE INSERT ON personal_revisions BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS personal_revisions_v2_block_update BEFORE UPDATE ON personal_revisions BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS personal_revisions_v2_block_delete BEFORE DELETE ON personal_revisions BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS task_transitions_v2_block_insert BEFORE INSERT ON task_transitions BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS task_transitions_v2_block_update BEFORE UPDATE ON task_transitions BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        CREATE TRIGGER IF NOT EXISTS task_transitions_v2_block_delete BEFORE DELETE ON task_transitions BEGIN SELECT RAISE(ABORT,'The personal database requires a compatible synchronization client.'); END;
        """;
}
