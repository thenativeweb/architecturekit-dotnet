namespace Pulse;

public abstract record Precondition;

public record IsSubjectPristinePrecondition(Subject Subject) : Precondition;

public record IsSubjectPopulatedPrecondition(Subject Subject) : Precondition;

public record IsSubjectOnEventIdPrecondition(Subject Subject, uint EventId) : Precondition;

public record AreEventTypesOnEventIdPrecondition(IEnumerable<Type> EventTypes, uint EventId) : Precondition;

public record IsEventQlQueryTruePrecondition(Subject Query) : Precondition;
