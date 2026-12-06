namespace ArchitectureKit;

// Reads the subject of a command, as the store reads it before it reads anything. The fixture of
// ArchitectureKit.Testing reads it the same way, so that a test refuses a command without a
// subject exactly as the store does.
internal static class CommandSubjects
{
    // A command of a caller without nullable reference types may return null although its type
    // says otherwise, which names no subject to read or write.
    public static string Of(ICommand command) =>
        command.Subject ?? throw new PermanentException($"The command '{TypeNames.Of(command.GetType())}' has a subject that is null.");
}
