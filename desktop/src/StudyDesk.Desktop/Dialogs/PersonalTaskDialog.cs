using System.Windows;
using System.Windows.Controls;
using StudyDesk.Desktop.Personal;
using StudyDesk.Desktop.Study;
using StudyDesk.Personal.Core;

namespace StudyDesk.Desktop.Dialogs;

/// <summary>Edits explicit task fields while the store owns UTC completion times and append-only transitions.</summary>
internal sealed class PersonalTaskDialog : PersonalEditorDialog<PersonalTaskDraft, PersonalTask>
{
    private readonly ComboBox priority = new();
    private readonly ComboBox state = new();
    private readonly StudyDateInput due = new();
    internal PersonalTaskDialog(Window owner, PersonalTask? task, Func<PersonalTaskDraft, long, Task<PersonalTask>> save, Func<Guid, Task<PersonalTask?>> reload)
        : base(owner, task is null ? "personal.taskNew" : "personal.taskEdit", task, save, reload)
    {
        PersonalUi.EnumItems(priority, "personal.priority.", TaskPriority.None);
        PersonalUi.EnumItems(state, "personal.state.", PersonalTaskState.Open);
        PersonalUi.Pair(Form, "personal.priority", priority, "personal.state", state);
        Form.Children.Add(PersonalUi.Field("personal.dueOptional", due));
        CompleteForm(task);
    }
    protected override void LoadSpecific(PersonalTask item)
    {
        PersonalUi.EnumItems(priority, "personal.priority.", item.Priority);
        PersonalUi.EnumItems(state, "personal.state.", item.State);
        due.LoadDate(item.DueDate);
    }
    protected override bool TryRead(out PersonalTaskDraft? draft, out string errorKey)
    {
        draft = null;
        errorKey = "personal.invalidDue";
        if (!due.TryGetDate(out DateOnly? date)) { due.FocusText(); return false; }
        draft = new(ItemId, ItemTitle.Text, Notes.Text, PersonalUi.Selected(priority, TaskPriority.None), date, PersonalUi.Selected(state, PersonalTaskState.Open));
        return true;
    }
}
