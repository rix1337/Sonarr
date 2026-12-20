using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Download.Clients.DdlApi;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Indexers.DdlApi
{
    public class DdlApiRequestGenerator : IIndexerRequestGenerator
    {
        private const int MaxPages = 10;

        public DdlApiIndexerSettings Settings { get; set; }
        public int PageSize { get; set; }

        public virtual IndexerPageableRequestChain GetRecentRequests()
        {
            var chain = new IndexerPageableRequestChain();

            chain.Add(GetPagedRequests(Settings.Categories.Concat(Settings.AnimeCategories), new Dictionary<string, object>()));

            return chain;
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(SingleEpisodeSearchCriteria searchCriteria)
        {
            return Search(searchCriteria, new Dictionary<string, object>
            {
                { "season", searchCriteria.SeasonNumber },
                { "episode", searchCriteria.EpisodeNumber }
            });
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(SeasonSearchCriteria searchCriteria)
        {
            return Search(searchCriteria, new Dictionary<string, object>
            {
                { "season", searchCriteria.SeasonNumber }
            });
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(DailyEpisodeSearchCriteria searchCriteria)
        {
            return Search(searchCriteria, new Dictionary<string, object>
            {
                { "air_date", searchCriteria.AirDate.ToString("yyyy-MM-dd") }
            });
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(DailySeasonSearchCriteria searchCriteria)
        {
            return Search(searchCriteria, new Dictionary<string, object>
            {
                { "season", searchCriteria.Year }
            });
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(AnimeEpisodeSearchCriteria searchCriteria)
        {
            var chain = new IndexerPageableRequestChain();

            if (searchCriteria.Series?.ImdbId.IsNullOrWhiteSpace() ?? true)
            {
                return chain;
            }

            var categories = GetCategories(searchCriteria.Series);

            if (searchCriteria.AbsoluteEpisodeNumber > 0)
            {
                chain.Add(GetPagedRequests(categories, new Dictionary<string, object>
                {
                    { "imdb_id", searchCriteria.Series.ImdbId },
                    { "absolute_episode", searchCriteria.AbsoluteEpisodeNumber }
                }));
            }

            if (searchCriteria.SeasonNumber > 0 && searchCriteria.EpisodeNumber > 0)
            {
                // Fallback for sources without absolute numbering
                chain.AddTier();
                chain.Add(GetPagedRequests(categories, new Dictionary<string, object>
                {
                    { "imdb_id", searchCriteria.Series.ImdbId },
                    { "season", searchCriteria.SeasonNumber },
                    { "episode", searchCriteria.EpisodeNumber }
                }));
            }

            return chain;
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(AnimeSeasonSearchCriteria searchCriteria)
        {
            return Search(searchCriteria, new Dictionary<string, object>
            {
                { "season", searchCriteria.SeasonNumber }
            });
        }

        public virtual IndexerPageableRequestChain GetSearchRequests(SpecialEpisodeSearchCriteria searchCriteria)
        {
            return new IndexerPageableRequestChain();
        }

        private IndexerPageableRequestChain Search(SearchCriteriaBase searchCriteria, Dictionary<string, object> parameters)
        {
            var chain = new IndexerPageableRequestChain();

            if (searchCriteria.Series?.ImdbId.IsNullOrWhiteSpace() ?? true)
            {
                return chain;
            }

            parameters["imdb_id"] = searchCriteria.Series.ImdbId;

            chain.Add(GetPagedRequests(GetCategories(searchCriteria.Series), parameters));

            return chain;
        }

        private IEnumerable<int> GetCategories(Series series)
        {
            if (series?.SeriesType == SeriesTypes.Anime && Settings.AnimeCategories.Any())
            {
                return Settings.AnimeCategories;
            }

            return Settings.Categories;
        }

        private IEnumerable<IndexerRequest> GetPagedRequests(IEnumerable<int> categories, Dictionary<string, object> parameters)
        {
            var categoryList = categories.Distinct().ToList();

            if (categoryList.Empty())
            {
                yield break;
            }

            var connection = new DdlApiConnection(Settings.BaseUrl, Settings.ApiPath, Settings.ApiKey);

            for (var page = 0; page < MaxPages; page++)
            {
                var requestBuilder = DdlApiProxy.BuildRequest(connection, "releases")
                    .AddQueryParam("category", string.Join(",", categoryList));

                foreach (var parameter in parameters)
                {
                    requestBuilder.AddQueryParam(parameter.Key, parameter.Value);
                }

                requestBuilder.AddQueryParam("offset", page * PageSize)
                    .AddQueryParam("limit", PageSize);

                yield return new IndexerRequest(requestBuilder.Build());
            }
        }
    }
}
