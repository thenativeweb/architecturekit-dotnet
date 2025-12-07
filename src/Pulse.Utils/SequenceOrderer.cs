using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit.Sdk;
using Xunit.v3;

namespace Pulse.Utils;

[AttributeUsage(AttributeTargets.Method)]
public class TestSequenceAttribute(
    int sequence
) : Attribute
{
    public int Sequence { get; } = sequence;
}

public class SequenceOrderer : ITestCaseOrderer
{
    private static TValue GetOrCreate<TKey, TValue>(
        SortedDictionary<TKey, TValue> dictionary,
        TKey key
    )
        where TValue : new() where TKey : notnull
    {
        if (dictionary.TryGetValue(key, out var result))
        {
            return result;
        }

        result = new TValue();
        dictionary[key] = result;

        return result;
    }

    public IReadOnlyCollection<TTestCase> OrderTestCases<TTestCase>(
        IReadOnlyCollection<TTestCase> testCases
    ) where TTestCase : ITestCase
    {
        var result = new List<TTestCase>();
        var sortedMethods = new SortedDictionary<int, List<IXunitTestCase>>();

        foreach (var testCase in testCases.Cast<IXunitTestCase>())
        {
            var priority = 0;
            var attr = testCase.TestMethod.Method.GetCustomAttributes<TestSequenceAttribute>().FirstOrDefault();
            if (attr is not null)
            {
                priority = attr.Sequence;
            }

            GetOrCreate(sortedMethods, priority).Add(testCase);
        }

        foreach (var list in sortedMethods.Keys.Select(priority => sortedMethods[priority]))
        {
            list.Sort((x, y) =>
                StringComparer.OrdinalIgnoreCase.Compare(x.TestMethod.Method.Name, y.TestMethod.Method.Name)
            );
            foreach (var t in list)
            {
                if (t is TTestCase tTestCase)
                {
                    result.Add(tTestCase);
                }
            }
        }

        return result;
    }
}

