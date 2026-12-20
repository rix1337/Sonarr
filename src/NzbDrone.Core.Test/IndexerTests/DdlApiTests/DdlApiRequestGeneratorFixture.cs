using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.DdlApi;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.IndexerTests.DdlApiTests
{
    [TestFixture]
    public class DdlApiRequestGeneratorFixture : CoreTest<DdlApiRequestGenerator>
    {
        private Series _series;

        [SetUp]
        public void SetUp()
        {
            Subject.PageSize = 100;
            Subject.Settings = new DdlApiIndexerSettings
            {
                BaseUrl = "http://ddl.local:8080/",
                ApiKey = "secret",
                Categories = new[] { 5000 },
                AnimeCategories = new[] { 5070 }
            };

            _series = new Series { ImdbId = "tt0000001", SeriesType = SeriesTypes.Standard };
        }

        private static List<Uri> FirstPages(IndexerPageableRequestChain chain, int tier)
        {
            return chain.GetTier(tier).Select(pageable => pageable.First().Url.ToString()).Select(u => new Uri(u)).ToList();
        }

        private static Dictionary<string, string> Query(Uri uri)
        {
            return uri.Query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('='))
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        }

        [Test]
        public void should_request_recent_releases_for_all_categories()
        {
            var chain = Subject.GetRecentRequests();

            chain.Tiers.Should().Be(1);
            var request = chain.GetTier(0).First().First();
            request.Url.ToString().Should().StartWith("http://ddl.local:8080/api/v1/releases");
            request.HttpRequest.Headers.GetSingleValue("X-Api-Key").Should().Be("secret");

            var query = Query(new Uri(request.Url.ToString()));
            query["category"].Should().Be("5000,5070");
            query["offset"].Should().Be("0");
            query["limit"].Should().Be("100");
            query.Should().NotContainKey("imdb_id");
        }

        [Test]
        public void should_page_with_offsets()
        {
            var pages = Subject.GetRecentRequests().GetTier(0).First().Take(3).ToList();

            pages.Select(p => Query(new Uri(p.Url.ToString()))["offset"]).Should().Equal("0", "100", "200");
        }

        [Test]
        public void should_search_single_episode_by_imdb_id_season_and_episode()
        {
            var chain = Subject.GetSearchRequests(new SingleEpisodeSearchCriteria { Series = _series, SeasonNumber = 2, EpisodeNumber = 5 });

            var query = Query(FirstPages(chain, 0).Single());
            query["imdb_id"].Should().Be("tt0000001");
            query["season"].Should().Be("2");
            query["episode"].Should().Be("5");
            query["category"].Should().Be("5000");
            query["limit"].Should().Be("100");
        }

        [Test]
        public void should_search_season()
        {
            var chain = Subject.GetSearchRequests(new SeasonSearchCriteria { Series = _series, SeasonNumber = 3 });

            var query = Query(FirstPages(chain, 0).Single());
            query["season"].Should().Be("3");
            query.Should().NotContainKey("episode");
        }

        [Test]
        public void should_search_daily_episode_by_air_date()
        {
            var chain = Subject.GetSearchRequests(new DailyEpisodeSearchCriteria { Series = _series, AirDate = new DateTime(2024, 3, 5) });

            var query = Query(FirstPages(chain, 0).Single());
            query["air_date"].Should().Be("2024-03-05");
            query.Should().NotContainKey("season");
        }

        [Test]
        public void should_search_anime_by_absolute_and_standard_numbering_in_anime_categories()
        {
            _series.SeriesType = SeriesTypes.Anime;

            var chain = Subject.GetSearchRequests(new AnimeEpisodeSearchCriteria
            {
                Series = _series,
                AbsoluteEpisodeNumber = 104,
                SeasonNumber = 4,
                EpisodeNumber = 8
            });

            chain.Tiers.Should().Be(2);

            var absolute = Query(FirstPages(chain, 0).Single());
            absolute["absolute_episode"].Should().Be("104");
            absolute["category"].Should().Be("5070");
            absolute.Should().NotContainKey("season");

            var standard = Query(FirstPages(chain, 1).Single());
            standard["season"].Should().Be("4");
            standard["episode"].Should().Be("8");
        }

        [Test]
        public void should_use_standard_categories_for_anime_when_no_anime_categories_are_set()
        {
            Subject.Settings.AnimeCategories = Array.Empty<int>();
            _series.SeriesType = SeriesTypes.Anime;

            var chain = Subject.GetSearchRequests(new AnimeSeasonSearchCriteria { Series = _series, SeasonNumber = 1 });

            Query(FirstPages(chain, 0).Single())["category"].Should().Be("5000");
        }

        [Test]
        public void should_not_search_series_without_imdb_id()
        {
            _series.ImdbId = null;

            Subject.GetSearchRequests(new SingleEpisodeSearchCriteria { Series = _series, SeasonNumber = 1, EpisodeNumber = 1 })
                .GetAllTiers().Should().BeEmpty();
            Subject.GetSearchRequests(new AnimeEpisodeSearchCriteria { Series = _series, AbsoluteEpisodeNumber = 1 })
                .GetAllTiers().Should().BeEmpty();
        }

        [Test]
        public void should_not_search_specials()
        {
            Subject.GetSearchRequests(new SpecialEpisodeSearchCriteria { Series = _series })
                .GetAllTiers().Should().BeEmpty();
        }

        [Test]
        public void should_use_configured_api_path()
        {
            Subject.Settings.ApiPath = "/ddl/api";

            var request = Subject.GetRecentRequests().GetTier(0).First().First();

            request.Url.ToString().Should().StartWith("http://ddl.local:8080/ddl/api/releases?");
        }
    }
}
