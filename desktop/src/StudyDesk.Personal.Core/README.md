# StudyDesk Personal Core

[Italiano](README.it.md)

This standalone .NET 10 library implements personal tasks, calendar events and exam records in
`personal-study.sqlite3`. The host supplies its existing application data directory to
`PersonalStudyStore(string dataDirectory, TimeProvider? timeProvider = null)`. No new environment
variable is required. The directory must be absolute, must not contain traversal segments, and must
not traverse filesystem reparse points. The fixed personal database is separate from
`workspace.sqlite3`, shared page DTOs and the server protocol.

The desktop interface uses this library for all three tools. A separate opt-in owner-device
synchronization contract is implemented; existing page synchronization never transfers these
records. First association requires fresh private owner access and deliberate consent. There is no
central account or hosted service. See the
[personal protocol](../../../docs/PERSONAL_SYNC_DESIGN.md) for exact APIs, schema migration and
operating limits. Examination summaries remain indicative, not institution-approved academic
calculations.

## Public API

| Operation                                                      | Contract                                                                                                                                                |
| -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `InitializeAsync`                                              | Creates offline schema 1 or recognizes an explicitly migrated schema 2; it never automatically migrates existing v1 data.                               |
| `SaveTaskAsync(PersonalTaskDraft, expectedVersion)`            | Version 0 creates; an existing record requires its exact current version. Completion/reopening timestamps and transitions are assigned transactionally. |
| `SaveEventAsync(PersonalCalendarDraft, expectedVersion)`       | Applies the same CAS contract to an all-day or explicitly zoned timed schedule.                                                                         |
| `SaveExamAsync(PersonalExamDraft, expectedVersion)`            | Applies the same CAS contract to explicitly supplied exam data.                                                                                         |
| `GetTaskAsync`, `GetEventAsync`, `GetExamAsync`                | Returns a typed immutable snapshot, including its trash marker, or null. A kind collision is refused.                                                   |
| `GetTasksAsync`, `GetEventsAsync`, `GetExamsAsync`             | Returns active records by default; `includeTrashed: true` includes reversible trash.                                                                    |
| `SetTaskTrashAsync`, `SetEventTrashAsync`, `SetExamTrashAsync` | Requires the current version and retains content/revisions. Restore before editing trashed content. No hard-delete or retention policy is implemented.  |
| `GetTaskHistoryAsync`                                          | Returns every committed completion and reopening; reopening clears the current completion timestamp only.                                               |
| `GetRevisionsAsync`                                            | Returns full immutable local JSON snapshots for recovery, containing personal data.                                                                     |
| `GetExamSummaryAsync`                                          | Recalculates the indicative summary from current active persisted exams.                                                                                |
| `PersonalQueries.Tasks`                                        | Filters and orders snapshots without altering task state.                                                                                               |
| `PersonalQueries.EventsOnDate`                                 | Uses date-only all-day bounds and an explicitly selected display time zone for timed events.                                                            |
| `PersonalQueries.Exams`                                        | Recalculates a summary from supplied latest active snapshots.                                                                                           |

Store operations accept cancellation tokens. Stale writes throw `DBConcurrencyException`; invalid
input throws an argument exception; corrupt or unsupported persisted contracts throw
`InvalidDataException`. Await accepted operations before disposing the store. The host must map
technical errors into its localized interface without exposing personal snapshot JSON in
diagnostics.

## Task and calendar semantics

Tasks contain a required title, plain notes, priority `None/Low/Medium/High`, an optional `DateOnly`
deadline and state `Open/Completed`. Completion time is UTC. Editing a completed task preserves that
time; reopening clears it while append-only transition history remains.

`AllDaySchedule(Start, EndExclusive)` contains calendar dates only and requires an increasing span.
`TimedSchedule(LocalStart, LocalEnd, TimeZoneId, StartOffset, EndOffset)` requires unspecified local
date/time values. Both local and resulting UTC intervals must increase. New writes use installed
`TimeZoneInfo` rules for IANA or Windows identifiers: gaps are rejected, overlaps require explicitly
chosen matching offsets, and other supplied offsets must match actual rules. The store never moves
an invalid local time automatically. Saved offsets and computed UTC instants are retained on reads
even if installed rules later change or the old zone becomes unavailable. Editing still requires an
available zone with valid current rules. All-day intervals never acquire UTC instants.

Titles and time-zone identifiers are bounded to 200 UTF-16 units, notes to 10,000, and each
persisted snapshot to 128 KiB UTF-8. Invalid Unicode/control characters, unknown enum values,
duplicate JSON properties, missing/unknown fields, invalid dates and unsupported format versions are
rejected.

## Indicative exam calculations

CFU are explicit positive decimals. `Passed` requires a grade from 18 through 30 and is included in
the indicative average. Honors require grade 30 and do not invent grade 31. `PassFail` is ungraded.
`Recognized` may have an explicit grade, but `IncludeRecognizedInAverage` defaults to false and
requires a grade when selected. `Planned` and `Failed` grant no earned CFU and have no grade.

Earned CFU include active passed, pass/fail and recognized records. The weighted average is the sum
of included grade × CFU divided by included CFU, without early rounding. An empty denominator
returns null. Arithmetic is checked; totals that cannot be represented as decimals fail instead of
yielding invented results. Editing, trashing and restoring records changes subsequent summaries.
These rules are indicative application calculations, not official university regulations.

## Durability and verification

SQLite uses WAL, FULL synchronous mode, foreign keys and transactional item/revision/transition
writes. SQL CAS conditions and an immediate write transaction protect independent store instances.
Every successful change increments the local version and retains a full recovery revision. Reads
require the exact supported JSON/schema version. No background cleanup or fake retention is present.

The companion project is `desktop/tests/StudyDesk.Personal.Tests/StudyDesk.Personal.Tests.csproj`.
Its nonvisual tests cover restart persistence, competing writers, real SQL rollback after an item
upsert, unrelated-path/database refusal, strict contracts, reversible trash, preserved task history,
Rome DST gaps/overlaps, date-only boundaries and recomputed credit-weighted summaries. They use
transparent synthetic temporary directories and do not open WPF, Chromium or other windows.

## Bounded persisted reads

Lists, exact records, revisions and task transition times measure SQLite type and physical size
before requesting payload bytes in the same read snapshot. Strict decoding respects the existing
UTF-8/UTF-16le/UTF-16be encoding; logical UTF-8 quotas remain 128 KiB per snapshot and 64 bytes per
history timestamp. Exact valid text, UTC values and raw revision whitespace are retained. Malformed,
oversized or wrong-type storage is rejected without rewriting records or resetting the archive. Read
transactions are deferred; mutation paths retain their own transaction. These are per-record bounds,
not an aggregate archive or native SQLite memory bound. Schema and snapshot format remain 1; this
change does not activate personal synchronization or migration.

The only new reference is to the existing StudyDesk.Contracts project for its original BCL text
policy; no external library was added. The SQLite storage-encoding behavior is documented in the
[official CAST rules](https://sqlite.org/lang_expr.html#castexpr).
