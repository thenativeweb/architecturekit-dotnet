using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public class SubjectConverter() : ValueConverter<Subject, string>(
    subject => subject.ToString(),
    value => Subject.Parse(value, false)
);

