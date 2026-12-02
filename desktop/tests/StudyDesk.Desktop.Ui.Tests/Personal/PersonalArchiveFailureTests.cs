using System.IO;
using System.Reflection;
using Microsoft.Data.Sqlite;
using StudyDesk.Desktop.Personal;
using StudyDesk.Personal.Core;
using Xunit;

namespace StudyDesk.Desktop.Ui.Tests.Personal;

/// <summary>Feeds actual future-schema storage errors through production route/editor policy without constructing a Window.</summary>
public sealed class PersonalArchiveFailureTests
{
    /// <summary>A real future database leaves the previous route unpublished, local bytes intact and native error handling enabled.</summary>
    [Fact]
    public async Task FutureArchiveCannotPublishARouteOrResetTheDatabase()
    {
        using ArchiveFixture fixture = new();
        await fixture.CreateFutureArchiveAsync();
        byte[] original = await File.ReadAllBytesAsync(fixture.DatabasePath);
        using PersonalStudyStore personal = new(fixture.DirectoryPath);
        bool noteSaved = false, shown = false, read = false;
        Exception actual = await Assert.ThrowsAsync<InvalidDataException>(() => PersonalRouteSequence.OpenAsync(() => true,
            () => { noteSaved = true; return Task.CompletedTask; }, () => personal.InitializeAsync(),
            () => { read = true; return Task.CompletedTask; }, () => shown = true));
        Assert.True(noteSaved);
        Assert.False(read);
        Assert.False(shown);
        Assert.True(PersonalFailurePolicy.IsExpected(actual));
        Assert.False(actual is IOException);
        MethodInfo classifier = typeof(MainWindow).GetMethod("IsExpectedError", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.True((bool)classifier.Invoke(null, [actual])!);
        MethodInfo dialogClassifier = typeof(StudyDesk.Desktop.Dialogs.PersonalTaskDialog).BaseType!.GetMethod("IsFormError", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.True((bool)dialogClassifier.Invoke(null, [actual])!);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.DatabasePath));
    }

    /// <summary>The actual save failure cannot publish an editor close or replace the entered immutable draft.</summary>
    [Fact]
    public async Task FutureArchiveSaveKeepsTheDraftAndDoesNotPublishSuccess()
    {
        using ArchiveFixture fixture = new();
        await fixture.CreateFutureArchiveAsync();
        byte[] original = await File.ReadAllBytesAsync(fixture.DatabasePath);
        using PersonalStudyStore personal = new(fixture.DirectoryPath);
        PersonalTaskDraft entered = new(Guid.NewGuid(), "Unsaved synthetic title", "Unsaved synthetic notes", TaskPriority.High, new DateOnly(2026, 10, 25), PersonalTaskState.Open);
        PersonalTaskDraft before = entered;
        bool editorClosed = false;
        Exception? failure = await PersonalFailurePolicy.TryCompleteAsync(() => personal.SaveTaskAsync(entered, 0), () => editorClosed = true);
        Assert.IsType<InvalidDataException>(failure);
        Assert.False(editorClosed);
        Assert.Same(before, entered);
        Assert.Equal("personal.invalidArchiveForm", PersonalFailurePolicy.FormMessage(failure!));
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.DatabasePath));
    }

    private sealed class ArchiveFixture : IDisposable
    {
        private readonly string parent = Path.Combine(Path.GetTempPath(), "StudyDesk.Personal.Ui.Tests");
        internal string DirectoryPath { get; }
        internal string DatabasePath => Path.Combine(DirectoryPath, PersonalStudyStore.DatabaseFileName);
        internal ArchiveFixture() { DirectoryPath = Path.Combine(parent, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(DirectoryPath); }
        internal async Task CreateFutureArchiveAsync()
        {
            using (PersonalStudyStore store = new(DirectoryPath)) { await store.InitializeAsync(); }
            await using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
            await connection.OpenAsync();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version=2;";
            await command.ExecuteNonQueryAsync();
        }
        public void Dispose()
        {
            string resolved = Path.GetFullPath(DirectoryPath);
            if (!resolved.StartsWith(Path.GetFullPath(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            { throw new InvalidOperationException("The synthetic archive cleanup escaped its owner."); }
            Directory.Delete(resolved, recursive: true);
        }
    }
}
