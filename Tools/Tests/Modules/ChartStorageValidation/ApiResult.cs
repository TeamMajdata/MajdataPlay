#nullable enable
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace MajdataNet.Client
{
    /// <summary>Represents the result of an offline changes query.</summary>
    /// <typeparam name="T">The optional response payload.</typeparam>
    internal sealed class ApiResult<T> where T : class
    {
        /// <summary>Gets the status of a server without the changes API.</summary>
        public HttpStatusCode? StatusCode { get; init; } = HttpStatusCode.NotFound;

        /// <summary>Gets the optional transport error.</summary>
        public (ApiErrorKind Kind, string Message)? Error { get; init; }

        /// <summary>Gets an optional changes payload.</summary>
        public T? Value { get; init; }

        /// <summary>Inspects the response without throwing for missing APIs.</summary>
        /// <param name="value">Receives the fixture payload.</param>
        /// <returns>Whether a payload was supplied.</returns>
        public bool TryGetValue([NotNullWhen(true)] out T? value)
        {
            value = Value;
            return value is not null;
        }
    }
}
