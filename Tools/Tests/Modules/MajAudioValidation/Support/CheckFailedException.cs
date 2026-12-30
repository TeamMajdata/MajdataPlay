using System;

namespace MajAudioValidation.Support
{
    /// <summary>Ends a check whose expectation was not met.</summary>
    internal sealed class CheckFailedException : Exception
    {
        /// <summary>Creates the exception.</summary>
        /// <param name="message">The expectation and what was found instead.</param>
        internal CheckFailedException(string message) : base(message)
        {
        }
    }
}
