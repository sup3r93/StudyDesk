using System.IO;
using StudyDesk.Contracts;
using StudyDesk.Contracts.PersonalSync;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop.Personal;

internal sealed record PersonalHistoryRow(string Label, string Detail);

/// <summary>Distinguishes accepted decisions, original business transitions and retained recovery without inventing task actions.</summary>
internal static class PersonalSyncHistoryPresentation
{
    internal static PersonalHistoryRow Create(PersonalBinding binding, PersonalHistoryEntry entry, LocalizationService text)
    {
        PersonalSyncValidation.ValidateHistory(binding, entry);
        string category = CategoryKey(entry.Category);
        string action = entry.Operation.Command switch
        {
            "resolveRecord" => text["personalSync.historyDecision"],
            "importLegacyRevision" => text["personalSync.historyLegacy"],
            "seedRecord" => text["personalSync.historySeed"],
            "writeRecord" when entry.Operation.Transition is { } transition => text["personal.transition." + transition.Kind],
            "writeRecord" when entry.Operation.WriteMode == "trash" => text[PersonalSnapshotCodec.Decode(entry.Operation.Kind, entry.Operation.SnapshotJson).IsTrashed
                ? "personalSync.historyTrashed" : "personalSync.historyRestored"],
            "writeRecord" => text["personalSync.historyEdit"],
            _ => throw new InvalidDataException("The personal history command is unsupported."),
        };
        List<string> detail = [text[category], action, text.Format("personalSync.historyRecorded", entry.RecordedAtUtc.ToString("u", System.Globalization.CultureInfo.InvariantCulture))];
        if (entry.Operation.Command == "resolveRecord") { detail.Add(text["personalSync.historyNoTaskAction"]); }
        if (entry.Operation.Transition is { } original)
        {
            detail.Add(text.Format("personalSync.historyOriginalAction", text["personal.transition." + original.Kind],
                original.OccurredAtUtc.ToString("u", System.Globalization.CultureInfo.InvariantCulture)));
        }
        detail.Add(PersonalSyncPresentation.RecordText(PersonalSnapshotCodec.Decode(entry.Operation.Kind, entry.Operation.SnapshotJson), text));
        return new(text[category] + " · " + action, string.Join(Environment.NewLine + Environment.NewLine, detail));
    }

    internal static string CategoryKey(string category) => category switch
    {
        "accepted" => "personalSync.historyAccepted",
        "legacy" => "personalSync.historyLegacy",
        "recovery" => "personalSync.historyRecovery",
        _ => throw new ArgumentException("The personal history category is invalid.", nameof(category)),
    };
}
