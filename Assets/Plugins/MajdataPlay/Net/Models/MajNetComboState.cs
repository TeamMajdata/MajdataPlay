#nullable enable
namespace MajdataPlay.Net.Models
{
    /// <summary>The combo codes accepted as names or numbers in online scores and rankings.</summary>
    public enum MajNetComboState
    {
        /// <summary>No full combo.</summary>
        None = 0,
        /// <summary>Full combo.</summary>
        FC = 1,
        /// <summary>Full combo plus.</summary>
        FCPlus = 2,
        /// <summary>All perfect.</summary>
        AP = 3,
        /// <summary>All perfect plus.</summary>
        APPlus = 4
    }
}
