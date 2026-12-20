using System.Collections.Generic;
using System.Reflection;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Indexers;
using NzbDrone.Test.Common;
using Sonarr.Api.V5.Profiles.Delay;
using Sonarr.Http.REST;

namespace NzbDrone.Api.Test.v5.Profiles
{
    [TestFixture]
    public class DelayProfileControllerFixture : TestBase<DelayProfileController>
    {
        private ResourceValidator<DelayProfileResource> GetValidator()
        {
            return (ResourceValidator<DelayProfileResource>)typeof(RestController<DelayProfileResource>)
                .GetProperty("SharedValidator", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(Subject);
        }

        [TestCase(DownloadProtocol.Usenet, true)]
        [TestCase(DownloadProtocol.Torrent, true)]
        [TestCase(DownloadProtocol.DirectDownload, false)]
        public void should_only_accept_usenet_or_torrent_as_preferred_protocol(DownloadProtocol preferredProtocol, bool valid)
        {
            var resource = new DelayProfileResource
            {
                Id = 1,
                Tags = new HashSet<int>(),
                EnableUsenet = true,
                EnableTorrent = true,
                EnableDirectDownload = true,
                PreferredProtocol = preferredProtocol
            };

            GetValidator().Validate(resource).IsValid.Should().Be(valid);
        }
    }
}
