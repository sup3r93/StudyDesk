using System.Runtime.CompilerServices;
using StudyDesk.Personal.Core;

// Existing binaries keep their original assembly-qualified type references after the shared-model extraction.
[assembly: TypeForwardedTo(typeof(PersonalSchema))]
[assembly: TypeForwardedTo(typeof(PersonalItemKind))]
[assembly: TypeForwardedTo(typeof(TaskPriority))]
[assembly: TypeForwardedTo(typeof(PersonalTaskState))]
[assembly: TypeForwardedTo(typeof(TaskTransitionKind))]
[assembly: TypeForwardedTo(typeof(ExamOutcome))]
[assembly: TypeForwardedTo(typeof(IPersonalItem))]
[assembly: TypeForwardedTo(typeof(CalendarSchedule))]
[assembly: TypeForwardedTo(typeof(AllDaySchedule))]
[assembly: TypeForwardedTo(typeof(TimedSchedule))]
[assembly: TypeForwardedTo(typeof(PersonalTaskDraft))]
[assembly: TypeForwardedTo(typeof(PersonalCalendarDraft))]
[assembly: TypeForwardedTo(typeof(PersonalExamDraft))]
[assembly: TypeForwardedTo(typeof(PersonalTask))]
[assembly: TypeForwardedTo(typeof(PersonalCalendarEvent))]
[assembly: TypeForwardedTo(typeof(PersonalExam))]
[assembly: TypeForwardedTo(typeof(PersonalRevision))]
[assembly: TypeForwardedTo(typeof(TaskTransition))]
[assembly: TypeForwardedTo(typeof(ExamSummary))]
