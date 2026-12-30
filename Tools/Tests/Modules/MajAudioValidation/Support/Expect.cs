using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace MajAudioValidation.Support
{
    /// <summary>States what a check expects.</summary>
    internal static class Expect
    {
        /// <summary>Requires a condition.</summary>
        /// <param name="condition">The condition.</param>
        /// <param name="message">What was expected.</param>
        /// <exception cref="CheckFailedException">The condition is false.</exception>
        internal static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new CheckFailedException(message);
            }
        }

        /// <summary>Requires two equal values.</summary>
        /// <typeparam name="T">The type of the values.</typeparam>
        /// <param name="expected">The expected value.</param>
        /// <param name="actual">The value that was found.</param>
        /// <param name="message">What is compared.</param>
        /// <exception cref="CheckFailedException">The values differ.</exception>
        internal static void Equal<T>(T expected, T actual, string message)
        {
            True(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}: expected {expected}, found {actual}");
        }

        /// <summary>Requires a number close to another.</summary>
        /// <param name="expected">The expected number.</param>
        /// <param name="actual">The number that was found.</param>
        /// <param name="tolerance">The largest accepted difference.</param>
        /// <param name="message">What is compared.</param>
        /// <exception cref="CheckFailedException">The numbers differ by more.</exception>
        internal static void Near(double expected, double actual, double tolerance, string message)
        {
            True(Math.Abs(expected - actual) <= tolerance, $"{message}: expected {expected} within {tolerance}, found {actual}");
        }

        /// <summary>Requires an exception.</summary>
        /// <typeparam name="TException">The expected type, or a base class of it.</typeparam>
        /// <param name="action">The action that has to throw.</param>
        /// <param name="message">What is attempted.</param>
        /// <returns>The exception.</returns>
        /// <exception cref="CheckFailedException">Nothing or something else was thrown.</exception>
        internal static TException Throws<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException exception)
            {
                return exception;
            }
            catch (Exception exception)
            {
                throw new CheckFailedException($"{message}: expected {typeof(TException).Name}, caught {exception}");
            }
            throw new CheckFailedException($"{message}: expected {typeof(TException).Name}, nothing was thrown");
        }

        /// <summary>Waits for something that another thread does.</summary>
        /// <param name="condition">The condition to wait for.</param>
        /// <param name="message">What was expected.</param>
        /// <exception cref="CheckFailedException">The condition is still false after five seconds.</exception>
        internal static void Soon(Func<bool> condition, string message)
        {
            var started = Stopwatch.StartNew();
            while (!condition())
            {
                True(started.Elapsed.TotalSeconds < 5, message);
                Thread.Sleep(1);
            }
        }
    }
}
