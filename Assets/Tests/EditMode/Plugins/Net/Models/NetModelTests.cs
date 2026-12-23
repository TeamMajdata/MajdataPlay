using MajdataPlay.Net.Models;
using Newtonsoft.Json;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Plugins.Net.Models
{
    /// <summary>Covers the persisted cabinet settings and cached chart metadata.</summary>
    public class NetModelTests
    {
        /// <summary>Checks the default machine description.</summary>
        [Test]
        public void MachineInfo_HasDefaultName()
        {
            var info = new MachineInfo();

            Assert.That(info.Name, Is.EqualTo("Private arcade"));
            Assert.That(info.Description, Is.Null);
        }

        /// <summary>Checks that the online song detail metadata defaults its tag lists to empty arrays.</summary>
        [Test]
        public void MajnetSongDetail_DefaultsTagsToEmpty()
        {
            var detail = JsonConvert.DeserializeObject<MajnetSongDetail>("{\"id\":\"x\",\"title\":\"t\",\"hash\":\"h\"}");

            Assert.That(detail, Is.Not.Null);
            Assert.That(detail!.Id, Is.EqualTo("x"));
            Assert.That(detail.Title, Is.EqualTo("t"));
            Assert.That(detail.Tags, Is.Empty);
            Assert.That(detail.PublicTags, Is.Empty);
        }

        /// <summary>Checks that the fields the server leaves out keep empty values instead of null.</summary>
        [Test]
        public void MajnetSongDetail_OmittedFields_AreEmpty()
        {
            var detail = JsonConvert.DeserializeObject<MajnetSongDetail>("{}");

            Assert.That(detail, Is.Not.Null);
            Assert.That(detail!.Id, Is.Empty);
            Assert.That(detail.Title, Is.Empty);
            Assert.That(detail.Artist, Is.Empty);
            Assert.That(detail.Designer, Is.Empty);
            Assert.That(detail.Description, Is.Empty);
            Assert.That(detail.Uploader, Is.Empty);
            Assert.That(detail.Hash, Is.Empty);
            Assert.That(detail.Levels, Is.Empty);
        }
    }
}
