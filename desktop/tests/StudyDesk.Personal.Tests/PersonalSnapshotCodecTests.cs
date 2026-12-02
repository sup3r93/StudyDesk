using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using StudyDesk.Contracts;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Personal.Tests;

/// <summary>Locks the shared persisted codec to the previous v1 JSON and type identities before synchronization activation.</summary>
public sealed class PersonalSnapshotCodecTests
{
    private static readonly Guid ItemId = new("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset At = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);

    /// <summary>The original typed serializer shape remains byte-identical for every persisted personal kind.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SharedCodecRetainsGoldenFormatOneJson(int kind)
    {
        IPersonalItem item = Snapshot(kind);
        string expected = kind switch
        {
            1 => "{\"id\":\"11111111-1111-1111-1111-111111111111\",\"formatVersion\":1,\"version\":3,\"isTrashed\":false,\"updatedAtUtc\":\"2030-01-02T03:04:05+00:00\",\"title\":\"Synthetic\",\"notes\":\"Notes\",\"priority\":\"High\",\"dueDate\":\"2028-02-29\",\"state\":\"Open\",\"completedAtUtc\":null}",
            2 => "{\"id\":\"11111111-1111-1111-1111-111111111111\",\"formatVersion\":1,\"version\":3,\"isTrashed\":false,\"updatedAtUtc\":\"2030-01-02T03:04:05+00:00\",\"title\":\"Synthetic\",\"notes\":\"Notes\",\"schedule\":{\"scheduleKind\":\"allDay\",\"start\":\"2028-02-29\",\"endExclusive\":\"2028-03-01\"},\"startUtc\":null,\"endUtc\":null}",
            3 => "{\"id\":\"11111111-1111-1111-1111-111111111111\",\"formatVersion\":1,\"version\":3,\"isTrashed\":false,\"updatedAtUtc\":\"2030-01-02T03:04:05+00:00\",\"title\":\"Synthetic\",\"notes\":\"Notes\",\"credits\":6.25,\"outcome\":\"Passed\",\"examDate\":\"2028-02-29\",\"grade\":30,\"honors\":true,\"includeInAverage\":true}",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        Assert.Equal(expected, PersonalSnapshotCodec.Encode(item));
        Assert.Equal(item, PersonalSnapshotCodec.Decode((PersonalItemKind)kind, expected));
        Assert.Equal(expected, PersonalSnapshotCodec.Encode(PersonalSnapshotCodec.Decode((PersonalItemKind)kind, " \n" + expected + "\n")));
    }

    /// <summary>Old assembly-qualified names resolve to the shared definitions through actual exported-type forwarders.</summary>
    [Fact]
    public void FormerAssemblyQualifiedTypesRemainResolvable()
    {
        Assembly original = typeof(PersonalStudyStore).Assembly;
        Assert.Equal("StudyDesk.Personal.Core", original.GetName().Name);
        Assert.Equal("StudyDesk.Contracts", typeof(PersonalTask).Assembly.GetName().Name);
        Type[] forwarded = original.GetForwardedTypes();
        Assert.Equal(19, forwarded.Length);
        Assert.Contains(typeof(PersonalTask), forwarded);
        Assert.Contains(typeof(CalendarSchedule), forwarded);
        Assert.Contains(typeof(PersonalRevision), forwarded);
        Assert.All(forwarded, type => Assert.Same(type, Type.GetType(type.FullName + ", StudyDesk.Personal.Core", throwOnError: true)));
    }

    /// <summary>Only local Version is omitted; format, identities, timestamps and every domain value remain part of the state digest.</summary>
    [Theory]
    [InlineData("id")]
    [InlineData("title")]
    [InlineData("notes")]
    [InlineData("priority")]
    [InlineData("dueDate")]
    [InlineData("state")]
    [InlineData("isTrashed")]
    [InlineData("updatedAtUtc")]
    public void StateHashExcludesOnlyLocalVersion(string field)
    {
        string raw = PersonalSnapshotCodec.Encode(Snapshot(1));
        string baseline = PersonalSnapshotCodec.StateSha256(PersonalItemKind.Task, raw);
        JsonObject value = JsonNode.Parse(raw)!.AsObject();
        value["version"] = 999;
        Assert.Equal(baseline, PersonalSnapshotCodec.StateSha256(PersonalItemKind.Task, value.ToJsonString()));
        switch (field)
        {
            case "id": value[field] = Guid.NewGuid(); break;
            case "title": value[field] = "Different"; break;
            case "notes": value[field] = "Different"; break;
            case "priority": value[field] = "Low"; break;
            case "dueDate": value[field] = "2028-03-01"; break;
            case "state": value[field] = "Completed"; value["completedAtUtc"] = At.ToString("O", CultureInfo.InvariantCulture); break;
            case "isTrashed": value[field] = true; break;
            case "updatedAtUtc": value[field] = At.AddMinutes(1).ToString("O", CultureInfo.InvariantCulture); break;
        }
        Assert.NotEqual(baseline, PersonalSnapshotCodec.StateSha256(PersonalItemKind.Task, value.ToJsonString()));
        Assert.Equal(64, baseline.Length);
        Assert.All(baseline, character => Assert.True(character is >= '0' and <= '9' or >= 'a' and <= 'f'));
    }

    /// <summary>The shared validator preserves stored timezone provenance without invoking machine timezone resolution.</summary>
    [Fact]
    public void StoredUnavailableTimezoneUsesOnlyExplicitOffsetArithmetic()
    {
        DateTime start = new(2030, 1, 2, 10, 0, 0, DateTimeKind.Unspecified);
        TimeSpan offset = TimeSpan.FromHours(1);
        PersonalCalendarEvent item = new(ItemId, 1, 3, false, At, "Synthetic", "Notes",
            new TimedSchedule(start, start.AddHours(1), "Synthetic/Unavailable", offset, offset),
            new DateTimeOffset(start, offset).ToUniversalTime(), new DateTimeOffset(start.AddHours(1), offset).ToUniversalTime());
        PersonalSnapshotCodec.Validate(item);
        Assert.Equal(item, PersonalSnapshotCodec.Decode(PersonalItemKind.CalendarEvent, PersonalSnapshotCodec.Encode(item)));
        Assert.Throws<InvalidDataException>(() => PersonalSnapshotCodec.Validate(item with { StartUtc = item.StartUtc!.Value.AddMinutes(1) }));
    }

    /// <summary>Strict format-one parsing does not gain unknown fields, aliases, duplicate fields or invalid domain values during extraction.</summary>
    [Theory]
    [InlineData("version")]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("null")]
    [InlineData("enum")]
    public void InvalidSnapshotsRemainInvalid(string mutation)
    {
        string raw = PersonalSnapshotCodec.Encode(Snapshot(1));
        string invalid = mutation switch
        {
            "version" => raw.Replace("\"formatVersion\":1", "\"formatVersion\":2", StringComparison.Ordinal),
            "unknown" => raw.Insert(1, "\"unexpected\":true,"),
            "duplicate" => raw.Insert(1, "\"title\":\"Duplicate\","),
            "null" => raw.Replace("\"title\":\"Synthetic\"", "\"title\":null", StringComparison.Ordinal),
            "enum" => raw.Replace("\"priority\":\"High\"", "\"priority\":3", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation)),
        };
        Assert.Throws<InvalidDataException>(() => PersonalSnapshotCodec.Decode(PersonalItemKind.Task, invalid));
    }

    /// <summary>The closed v2 DDL can be created without activating it, while the default store keeps schema one.</summary>
    [Fact]
    public async Task SharedSchemaContractDoesNotActivateDefaultStore()
    {
        using PersonalFixture fixture = new();
        using PersonalStudyStore store = fixture.Open();
        await store.SaveTaskAsync(new(Guid.NewGuid(), "Synthetic", "", TaskPriority.None, null, PersonalTaskState.Open), 0);
        await using Microsoft.Data.Sqlite.SqliteConnection connection = new(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        { DataSource = fixture.DatabasePath, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        Assert.Equal(PersonalDatabaseSchema.LegacyVersion, Convert.ToInt32(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
        Assert.Equal(1, PersonalSchema.CurrentVersion);
    }

    private static IPersonalItem Snapshot(int kind) => kind switch
    {
        1 => new PersonalTask(ItemId, 1, 3, false, At, "Synthetic", "Notes", TaskPriority.High, new(2028, 2, 29), PersonalTaskState.Open, null),
        2 => new PersonalCalendarEvent(ItemId, 1, 3, false, At, "Synthetic", "Notes", new AllDaySchedule(new(2028, 2, 29), new(2028, 3, 1)), null, null),
        3 => new PersonalExam(ItemId, 1, 3, false, At, "Synthetic", "Notes", 6.25m, ExamOutcome.Passed, new(2028, 2, 29), 30, true, true),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
