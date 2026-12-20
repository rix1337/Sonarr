using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download.Pending;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Delay;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.Download.Pending.PendingReleaseServiceTests
{
    [TestFixture]
    public class PendingReleaseServiceFixture : CoreTest<PendingReleaseService>
    {
        private void GivenPendingRelease()
        {
            Mocker.GetMock<IPendingReleaseRepository>()
                              .Setup(v => v.All())
                              .Returns(new List<PendingRelease>
                                {
                                      new PendingRelease { Release = new ReleaseInfo { IndexerId = 1 } }
                                });
        }

        [Test]
        public void should_not_ignore_pending_items_from_available_indexer()
        {
            Mocker.GetMock<IIndexerStatusService>()
                .Setup(v => v.GetBlockedProviders())
                .Returns(new List<IndexerStatus>());

            GivenPendingRelease();

            var results = Subject.GetPending();

            results.Should().NotBeEmpty();
            Mocker.GetMock<IMakeDownloadDecision>()
                  .Verify(v => v.GetRssDecision(It.Is<List<ReleaseInfo>>(d => d.Count == 0), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_ignore_pending_items_from_unavailable_indexer()
        {
            Mocker.GetMock<IIndexerStatusService>()
                .Setup(v => v.GetBlockedProviders())
                .Returns(new List<IndexerStatus> { new IndexerStatus { ProviderId = 1, DisabledTill = DateTime.UtcNow.AddHours(2) } });

            GivenPendingRelease();

            var results = Subject.GetPending();

            results.Should().BeEmpty();
        }

        [TestCase(DownloadProtocol.Usenet, 60)]
        [TestCase(DownloadProtocol.Torrent, 60)]
        [TestCase(DownloadProtocol.DirectDownload, 0)]
        public void should_not_apply_minimum_age_to_direct_download_releases_in_queue(DownloadProtocol protocol, int expectedDelay)
        {
            var publishDate = DateTime.UtcNow;
            var series = new Series { Id = 1, Tags = new HashSet<int>(), QualityProfile = new QualityProfile { Items = Qualities.QualityFixture.GetDefaultQualities() } };
            var episode = new Episode { Id = 1 };

            Mocker.GetMock<IPendingReleaseRepository>()
                .Setup(v => v.All())
                .Returns(new List<PendingRelease>
                {
                    new PendingRelease
                    {
                        SeriesId = 1,
                        Title = "Series.Title.S01E01.720p.HDTV-Sonarr",
                        ParsedEpisodeInfo = new ParsedEpisodeInfo { SeasonNumbers = [1], EpisodeNumbers = new[] { 1 } },
                        Release = new ReleaseInfo { Title = "Series.Title.S01E01.720p.HDTV-Sonarr", PublishDate = publishDate, DownloadProtocol = protocol }
                    }
                });

            Mocker.GetMock<ISeriesService>()
                .Setup(v => v.GetSeries(It.IsAny<IEnumerable<int>>()))
                .Returns(new List<Series> { series });

            Mocker.GetMock<IParsingService>()
                .Setup(v => v.Map(It.IsAny<ParsedEpisodeInfo>(), series))
                .Returns(new RemoteEpisode { Episodes = new List<Episode> { episode } });

            Mocker.GetMock<IDelayProfileService>()
                .Setup(v => v.AllForTags(It.IsAny<HashSet<int>>()))
                .Returns(new List<DelayProfile> { new DelayProfile() });

            Mocker.GetMock<IDelayProfileService>()
                .Setup(v => v.BestForTags(It.IsAny<HashSet<int>>()))
                .Returns(new DelayProfile());

            Mocker.GetMock<IConfigService>()
                .SetupGet(v => v.MinimumAge)
                .Returns(60);

            Subject.Handle(new ApplicationStartedEvent());

            Subject.GetPendingQueue().Single().EstimatedCompletionTime.Should().Be(publishDate.AddMinutes(expectedDelay));
        }
    }
}
