using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Study;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Edits explicit CFU/outcomes and never invents a numeric grade for an ungraded or recognized exam.</summary>
internal sealed class PersonalExamDialog : PersonalEditorDialog<PersonalExamDraft, PersonalExam>
{
    private readonly TextBox credits = new() { MaxLength = 40 };
    private readonly ComboBox outcome = new();
    private readonly TextBox grade = new() { MaxLength = 2 };
    private readonly CheckBox honors = new();
    private readonly CheckBox recognizedAverage = new();
    private readonly StudyDateInput date = new();
    private readonly StackPanel gradeFields = new();
    internal PersonalExamDialog(Window owner, PersonalExam? exam, Func<PersonalExamDraft, long, Task<PersonalExam>> save, Func<Guid, Task<PersonalExam?>> reload)
        : base(owner, exam is null ? "personal.examNew" : "personal.examEdit", exam, save, reload)
    {
        PersonalUi.EnumItems(outcome, "personal.outcome.", ExamOutcome.Planned);
        PersonalUi.Pair(Form, "personal.credits", credits, "personal.outcome", outcome);
        Form.Children.Add(PersonalUi.Field("personal.examDate", date));
        gradeFields.Children.Add(PersonalUi.Field("personal.grade", grade));
        PersonalUi.SetCheckBoxCaption(honors, "personal.honors");
        honors.Margin = new Thickness(0, 0, 0, 12);
        gradeFields.Children.Add(honors);
        PersonalUi.SetCheckBoxCaption(recognizedAverage, "personal.includeRecognized");
        recognizedAverage.Margin = new Thickness(0, 0, 0, 12);
        gradeFields.Children.Add(recognizedAverage);
        Form.Children.Add(gradeFields);
        Form.Children.Add(PersonalUi.Caption("personal.examRules", 12, true));
        outcome.SelectionChanged += OutcomeChanged;
        CompleteForm(exam);
        UpdateOutcome();
    }
    private void OutcomeChanged(object sender, SelectionChangedEventArgs e) => UpdateOutcome();
    private void UpdateOutcome()
    {
        ExamOutcome value = PersonalUi.Selected(outcome, ExamOutcome.Planned);
        gradeFields.Visibility = value is ExamOutcome.Passed or ExamOutcome.Recognized ? Visibility.Visible : Visibility.Collapsed;
        recognizedAverage.Visibility = value == ExamOutcome.Recognized ? Visibility.Visible : Visibility.Collapsed;
    }
    protected override void LoadSpecific(PersonalExam item)
    {
        credits.Text = item.Credits.ToString(PersonalUi.Text.Culture);
        PersonalUi.EnumItems(outcome, "personal.outcome.", item.Outcome);
        grade.Text = item.Grade?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        honors.IsChecked = item.Honors;
        recognizedAverage.IsChecked = item.Outcome == ExamOutcome.Recognized && item.IncludeInAverage;
        date.LoadDate(item.ExamDate);
        UpdateOutcome();
    }
    protected override bool TryRead(out PersonalExamDraft? draft, out string errorKey)
    {
        draft = null;
        errorKey = "personal.invalidCredits";
        if (!PersonalInput.TryCredits(credits.Text, PersonalUi.Text.Culture, out decimal cfu)) { credits.Focus(); return false; }
        errorKey = "personal.invalidExamDate";
        if (!date.TryGetDate(out DateOnly? examDate)) { date.FocusText(); return false; }
        ExamOutcome result = PersonalUi.Selected(outcome, ExamOutcome.Planned);
        int? numeric = null;
        bool graded = result is ExamOutcome.Passed or ExamOutcome.Recognized;
        errorKey = "personal.invalidGrade";
        if (graded && !string.IsNullOrWhiteSpace(grade.Text))
        {
            if (!int.TryParse(grade.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value is < 18 or > 30) { grade.Focus(); return false; }
            numeric = value;
        }
        if (result == ExamOutcome.Passed && !numeric.HasValue) { grade.Focus(); return false; }
        errorKey = "personal.invalidHonors";
        if (graded && honors.IsChecked == true && numeric != 30) { grade.Focus(); return false; }
        errorKey = "personal.recognizedNeedsGrade";
        bool include = result == ExamOutcome.Recognized && recognizedAverage.IsChecked == true;
        if (include && !numeric.HasValue) { grade.Focus(); return false; }
        draft = new(ItemId, ItemTitle.Text, Notes.Text, cfu, result, examDate, numeric, graded && honors.IsChecked == true, include);
        return true;
    }
}
