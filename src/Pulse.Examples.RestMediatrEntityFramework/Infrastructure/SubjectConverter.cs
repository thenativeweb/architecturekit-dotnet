using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public class SubjectConverter() : ValueConverter<Subject, string>(
    subject => subject.ToString(),
    value => Subject.Parse(value, false)
);

