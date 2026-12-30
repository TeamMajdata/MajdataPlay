#nullable enable
namespace MajdataPlay.Net.Models
{
    /// <summary>Exposes only the fields used by storage after catalog conversion.</summary>
    internal sealed class MajnetSongDetail
    {
        /// <summary>Gets the input retained by the test song parser.</summary>
        public ChartFixture Fixture { get; }

        /// <summary>Gets the stable catalog identity in the production string format.</summary>
        public string Id => Fixture.Id.ToString("D");

        /// <summary>Gets the separately addressable chart content hash.</summary>
        public string Hash => Fixture.Hash;

        /// <summary>Gets or sets the coauthor names supplied by optional chart information.</summary>
        public string[] CoauthorNames { get; set; } = [];

        /// <summary>Wraps the chart returned by the fixture.</summary>
        /// <param name="fixture">The catalog entry.</param>
        public MajnetSongDetail(ChartFixture fixture)
        {
            Fixture = fixture;
        }
    }
}
