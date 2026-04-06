using System.Globalization;

namespace Pulse;

public sealed class Subject
{
    private readonly List<string> _levels;

    public Subject(string subject)
    {
        if (!subject.StartsWith('/'))
        {
            throw new ArgumentException("Subject must start with '/'.", nameof(subject));
        }

        _levels = [.. Split(subject)];
    }

    private Subject(params string[] parts)
    {
        _levels = [.. parts];
    }

    public override string ToString() => "/" + string.Join('/', _levels);

    public static Subject Parse(string subject, bool removePrefix = false)
    {
        var parts = removePrefix
            ? [.. Split(subject).Skip(1)]
            : Split(subject);

        return new Subject(parts);
    }

    private static string[] Split(string subject)
    {
        return subject.Split('/', StringSplitOptions.RemoveEmptyEntries);
    }

    public Guid GuidFromLevel(int index) => Guid.Parse(_levels[index]);

    public uint UintFromLevel(int index) => uint.Parse(_levels[index], CultureInfo.InvariantCulture);

    public string PrependPrefix(string? prefix)
    {
        if (prefix is null)
        {
            return this;
        }

        if (!prefix.StartsWith('/'))
        {
            prefix = '/' + prefix;
        }

        return prefix + this;
    }

    public static implicit operator string(Subject subject)
    {
        return subject.ToString();
    }

    public override bool Equals(object? obj)
    {
        if (obj is null)
        {
            return false;
        }

        if (ReferenceEquals(this, obj))
        {
            return true;
        }

        if (obj.GetType() != GetType())
        {
            return false;
        }

        return Equals((Subject)obj);
    }

    public bool Equals(Subject? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return ToString() == other.ToString();
    }

    public override int GetHashCode()
    {
        return ToString().GetHashCode();
    }

    public static bool operator ==(Subject? left, Subject? right)
    {
        if (left is null)
        {
            return right is null;
        }

        return left.Equals(right);
    }

    public static bool operator !=(Subject? left, Subject? right)
    {
        return !(left == right);
    }
}
