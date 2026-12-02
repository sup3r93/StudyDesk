using System.Data;
using System.Globalization;
using System.IO;
using System.Net.Http;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Synchronization;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Personal;

/// <summary>Maps personal state and safe failure classes independently from note save status.</summary>
internal static class PersonalSyncPresentation
{
    internal static string StatusKey(PersonalSyncView? view, bool running, string? notice) =>
        PersonalSyncStatusPolicy.Select(view?.State, view?.PendingCount ?? 0, view?.FrozenCount ?? 0, view?.IssueCount ?? 0, view?.PendingHistoryCount ?? 0, running, notice);

    internal static string ErrorKey(Exception error) => error switch
    {
        PersonalCompatibilityException { AssociationChanged: true } => "personalSync.associationChanged",
        PersonalCompatibilityException => "personalSync.unsupported",
        PersonalTransportException { Reason: PersonalTransportFailure.NotFound } => "personalSync.unsupported",
        PersonalTransportException { Reason: PersonalTransportFailure.Unauthorized or PersonalTransportFailure.Forbidden } => "personalSync.notAuthorized",
        PersonalTransportException { Reason: PersonalTransportFailure.Conflict } => "personalSync.remoteChanged",
        PersonalTransportException { Reason: PersonalTransportFailure.LimitExceeded } => "personalSync.limitExceeded",
        PersonalTransportException { Reason: PersonalTransportFailure.InvalidResponse } => "personalSync.invalidResponse",
        DBConcurrencyException => "personalSync.reviewChanged",
        InvalidDataException => "personalSync.invalidResponse",
        OperationCanceledException => "personalSync.cancelled",
        HttpRequestException or IOException => "personalSync.offline",
        _ => "personalSync.failed",
    };

    /// <summary>Identifies the original rejected proposal without exposing notes, protocol identifiers or inferred task actions.</summary>
    internal static string IssueLabel(PersonalSyncIssue issue, LocalizationService text)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(text);
        PersonalOperation operation = issue.LocalOperation;
        ArgumentNullException.ThrowIfNull(operation);
        IPersonalItem item = PersonalSnapshotCodec.Decode(issue.Kind, operation.SnapshotJson);
        if (item.Id != issue.ItemId || operation.ItemId != issue.ItemId || operation.Kind != issue.Kind || operation.OperationId != issue.OperationId)
        { throw new InvalidDataException("The rejected personal proposal has inconsistent identity metadata."); }
        string title = item switch
        {
            PersonalTask task => task.Title,
            PersonalCalendarEvent calendar => calendar.Title,
            PersonalExam exam => exam.Title,
            _ => throw new InvalidDataException("The rejected personal proposal kind is unsupported."),
        };
        string reasonKey = issue.Outcome switch
        {
            "conflict" => "personalSync.issueReasonConflict",
            "blocked" => "personalSync.issueReasonBlocked",
            "invalid" => "personalSync.issueReasonInvalid",
            _ => throw new InvalidDataException("The personal issue is not a rejected proposal."),
        };
        if (operation.Transition is { } transition && (item is not PersonalTask || operation.Command is not ("writeRecord" or "importLegacyRevision")
            || !Enum.IsDefined(transition.Kind) || transition.OccurredAtUtc == default || transition.OccurredAtUtc.Offset != TimeSpan.Zero))
        { throw new InvalidDataException("The rejected personal proposal has an unsupported original action."); }
        List<string> lines = [title, text["personalSync.issueLocalProposal"]];
        string? state = item switch
        {
            PersonalTask task => text["personal.state." + task.State],
            PersonalExam exam => text["personal.outcome." + exam.Outcome],
            _ => null,
        };
        if (state is not null) { lines.Add(text.Format("personalSync.issueState", state)); }
        if (item.IsTrashed) { lines.Add(text["personalSync.trashed"]); }
        string action = operation.Command switch
        {
            "resolveRecord" => text["personalSync.historyDecision"],
            "seedRecord" => text["personalSync.historySeed"],
            "importLegacyRevision" => text["personalSync.historyLegacy"],
            "writeRecord" when operation.Transition is { } original => text.Format("personalSync.historyOriginalAction",
                text["personal.transition." + original.Kind], original.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture)),
            "writeRecord" when operation.WriteMode == "trash" => text[item.IsTrashed ? "personalSync.historyTrashed" : "personalSync.historyRestored"],
            "writeRecord" => text["personalSync.historyEdit"],
            _ => throw new InvalidDataException("The rejected personal proposal command is unsupported."),
        };
        lines.Add(action);
        if (operation.Command == "importLegacyRevision" && operation.Transition is { } legacyAction)
        {
            lines.Add(text.Format("personalSync.historyOriginalAction", text["personal.transition." + legacyAction.Kind], legacyAction.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture)));
        }
        lines.Add(text.Format("personalSync.issueOriginalVersion", item.Version.ToString(CultureInfo.InvariantCulture), item.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture)));
        lines.Add(text[reasonKey]);
        if (issue.DecisionPending) { lines.Add(text["personalSync.issuePending"]); }
        return string.Join(Environment.NewLine, lines);
    }
    /// <summary>Shows every whole-head domain field without parsing display clocks into stored values or inferring task state from history.</summary>
    internal static string RecordText(IPersonalItem item, LocalizationService text)
    {
        CultureInfo culture = text.Culture;
        List<string> lines = [];
        switch (item)
        {
            case PersonalTask task:
                lines.Add(task.Title);
                lines.Add(text["personal.state." + task.State] + " · " + text["personal.priority." + task.Priority]);
                lines.Add(task.DueDate is DateOnly due ? text.Format("personal.dueRow", due.ToString("d", culture)) : text["personal.noDue"]);
                if (task.CompletedAtUtc.HasValue) { lines.Add(text.Format("personalSync.completedAt", task.CompletedAtUtc.Value.ToString("u", CultureInfo.InvariantCulture))); }
                lines.Add(task.Notes);
                break;
            case PersonalCalendarEvent calendar:
                lines.Add(calendar.Title);
                if (calendar.Schedule is AllDaySchedule dates)
                {
                    lines.Add(text.Format("personal.allDayRow", dates.Start.ToString("d", culture), dates.EndExclusive.AddDays(-1).ToString("d", culture)));
                }
                else if (calendar.Schedule is TimedSchedule timed)
                {
                    lines.Add(text.Format("personalSync.originalClock", timed.LocalStart.ToString("g", culture), PersonalInput.OffsetText("", timed.StartOffset!.Value),
                        timed.LocalEnd.ToString("g", culture), PersonalInput.OffsetText("", timed.EndOffset!.Value), timed.TimeZoneId));
                    lines.Add(text.Format("personalSync.originalUtc", calendar.StartUtc!.Value.ToString("u", CultureInfo.InvariantCulture), calendar.EndUtc!.Value.ToString("u", CultureInfo.InvariantCulture)));
                }
                lines.Add(calendar.Notes);
                break;
            case PersonalExam exam:
                lines.Add(exam.Title);
                lines.Add(text.Format("personal.examRow", exam.Credits.ToString(culture), text["personal.outcome." + exam.Outcome],
                    exam.Grade is int grade ? grade.ToString(culture) + (exam.Honors ? " " + text["personal.honorsShort"] : "") : text["personal.ungraded"],
                    text[exam.IncludeInAverage ? "personal.inAverage" : "personal.outAverage"]));
                if (exam.ExamDate is DateOnly date) { lines.Add(text.Format("personalSync.examDate", date.ToString("d", culture))); }
                lines.Add(exam.Notes);
                break;
            default: throw new InvalidDataException("The personal comparison contains an unsupported record.");
        }
        if (item.IsTrashed) { lines.Add(text["personalSync.trashed"]); }
        lines.Add(text.Format("personalSync.updatedAt", item.UpdatedAtUtc.ToString("u", CultureInfo.InvariantCulture)));
        return string.Join(Environment.NewLine + Environment.NewLine, lines.Where(line => !string.IsNullOrEmpty(line)));
    }
}
