using System;
using System.Collections.Generic;
using System.Net;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Download.Clients.DdlApi;
using NzbDrone.Core.Indexers.Exceptions;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Indexers.DdlApi
{
    public class DdlApiParser : IParseIndexerResponse
    {
        private static readonly Logger Logger = NzbDroneLogger.GetLogger(typeof(DdlApiParser));

        private readonly DdlApiIndexerSettings _settings;

        public DdlApiParser(DdlApiIndexerSettings settings)
        {
            _settings = settings;
        }

        public IList<ReleaseInfo> ParseResponse(IndexerResponse indexerResponse)
        {
            var response = indexerResponse.HttpResponse;

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new ApiKeyException("The DDL API server rejected the API key");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new TooManyRequestsException(indexerResponse.HttpRequest, response);
            }

            try
            {
                DdlApiProxy.EnsureSuccess(response);
            }
            catch (DdlApiException ex) when (ex.IsTransient && DdlApi.IsFirstPage(indexerResponse.Request))
            {
                // Don't mark the indexer as failed while the server is temporarily unavailable
                Logger.Warn("The DDL API server could not search right now ({0}): {1}", ex.Code, ex.Message);

                return new DdlApiReleasePage();
            }
            catch (DdlApiException ex)
            {
                throw new IndexerException(indexerResponse, "DDL API search failed ({0}): {1}", ex.Code, ex.Message);
            }

            DdlApiReleaseList releaseList;

            try
            {
                releaseList = Json.Deserialize<DdlApiReleaseList>(indexerResponse.Content);
            }
            catch (Exception ex)
            {
                throw new IndexerException(indexerResponse, "The DDL API server returned an unreadable search response: {0}", ex.Message);
            }

            if (releaseList?.Items == null)
            {
                throw new IndexerException(indexerResponse, "The DDL API server returned a search response without items");
            }

            if (releaseList.Complete == false)
            {
                Logger.Debug("The DDL API server stopped waiting for slow sources, results may be partial");
            }

            var releases = new DdlApiReleasePage { HasMore = releaseList.HasMore };
            var apiUrl = new DdlApiConnection(_settings.BaseUrl, _settings.ApiPath, _settings.ApiKey).ApiUrl;

            foreach (var release in releaseList.Items)
            {
                // Skipped instead of guessed, blocklist and pending releases rely on a stable identity
                if (release.Id.IsNullOrWhiteSpace() || release.Title.IsNullOrWhiteSpace() || release.PublishedAt == null)
                {
                    Logger.Debug("Skipping DDL API release without ID, title or publish date: {0}", release.Title);

                    continue;
                }

                releases.Add(new ReleaseInfo
                {
                    Guid = "DdlApi-" + release.Id,
                    Title = release.Title,
                    Size = release.SizeBytes ?? 0,
                    DownloadUrl = apiUrl + Download.Clients.DdlApi.DdlApi.ReleasePathSegment + Uri.EscapeDataString(release.Id),
                    ImdbId = release.ImdbId,
                    PublishDate = release.PublishedAt.Value.ToUniversalTime(),
                    DownloadProtocol = DownloadProtocol.DirectDownload
                });
            }

            return releases;
        }
    }
}
