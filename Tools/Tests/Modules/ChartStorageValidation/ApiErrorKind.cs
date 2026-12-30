#nullable enable
namespace MajdataNet.Client
{
    /// <summary>Names failures that make storage skip the subsequent list request.</summary>
    internal enum ApiErrorKind
    {
        /// <summary>The endpoint could not be reached.</summary>
        Transport,
        /// <summary>The request exceeded its timeout.</summary>
        Timeout
    }
}
