using System.Runtime.CompilerServices;

// Synthetic tests inspect bounded journals and crash boundaries without public test-only security bypasses.
[assembly: InternalsVisibleTo("StudyDesk.Maintenance.Tests")]

// The offline publisher reuses the same bounded parser, path policy and no-follow file checks.
[assembly: InternalsVisibleTo("StudyDesk.PackageTool")]

// The offline backup engine shares the bounded ZIP reader and no-follow file operations.
[assembly: InternalsVisibleTo("StudyDesk.Backup.Core")]
