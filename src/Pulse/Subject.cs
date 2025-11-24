using System.Globalization;

namespace Pulse;

public class Subject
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
}
