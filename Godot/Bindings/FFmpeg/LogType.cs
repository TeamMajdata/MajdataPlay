#nullable enable
namespace UnityEngine
{
    /// <summary>Unity severity names consumed by the two original diagnostic writers.</summary>
    internal enum LogType
    {
        /// <summary>A failure reported by an engine service.</summary>
        Error,
        /// <summary>A recoverable problem.</summary>
        Warning,
        /// <summary>Informational or diagnostic output.</summary>
        Log,
        /// <summary>A managed exception.</summary>
        Exception
    }
}
