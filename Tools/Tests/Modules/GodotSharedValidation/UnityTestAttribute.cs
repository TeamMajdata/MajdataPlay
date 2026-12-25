#nullable enable
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using NUnit.Framework.Internal.Commands;
using NUnit.Framework.Internal.Builders;
using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEngine.TestTools
{
    /// <summary>Discovers the original iterator tests and preserves NUnit setup and teardown.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class UnityTestAttribute : CombiningStrategyAttribute, IImplyFixture, ITestBuilder, IWrapTestMethod
    {
        /// <summary>Registers the same parameter sources as NUnit without a second implicit combinatorial test.</summary>
        public UnityTestAttribute() : base(new CombinatorialStrategy(), new ParameterDataSourceProvider())
        {
        }

        /// <inheritdoc/>
        IEnumerable<TestMethod> ITestBuilder.BuildFrom(IMethodInfo method, Test? suite)
        {
            var parameters = method.GetParameters();
            if (parameters.Length == 0)
            {
                yield return new TestMethod(method, suite);
                yield break;
            }
            var data = new ParameterDataSourceProvider();
            var values = new IEnumerable[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
            {
                values[i] = data.GetDataFor(parameters[i]);
            }
            var builder = new NUnitTestCaseBuilder();
            var combinations = new CombinatorialStrategy();
            foreach (var arguments in combinations.GetTestCases(values))
            {
                // NUnit validates the iterator signature. CoroutineCommand enumerates it and runs the assertions.
                var testCase = new TestCaseParameters(arguments) { ExpectedResult = null };
                yield return builder.BuildTestMethod(method, suite, testCase);
            }
        }

        /// <inheritdoc/>
        public TestCommand Wrap(TestCommand command)
        {
            return new CoroutineCommand(command);
        }
    }
}
