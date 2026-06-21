namespace EventSourcingKit;

public abstract record Precondition;

public record IsSubjectPristinePrecondition(Subject Subject) : Precondition;
public record IsSubjectPopulatedPrecondition(Subject Subject) : Precondition;
public record IsSubjectOnEventIdPrecondition(Subject Subject, uint EventId) : Precondition;
public record IsEventQlQueryTruePrecondition(string Query) : Precondition;
