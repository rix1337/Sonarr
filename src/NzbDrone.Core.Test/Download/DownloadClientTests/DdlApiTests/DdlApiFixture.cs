using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients;
using NzbDrone.Core.Download.Clients.DdlApi;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Localization;
using NzbDrone.Test.Common;
using DdlApiClient = NzbDrone.Core.Download.Clients.DdlApi.DdlApi;

namespace NzbDrone.Core.Test.Download.DownloadClientTests.DdlApiTests
{
    [TestFixture]
    public class DdlApiFixture : DownloadClientFixtureBase<DdlApiClient>
    {
        private const string ReleaseId = "r1.AbCdEf-_123";
        private const string DownloadId = "d-0123456789abcdef";

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            Subject.Definition = new DownloadClientDefinition
            {
                Id = 3,
                Name = "DDL API",
                Implementation = "DdlApi",
                Settings = new DdlApiDownloadClientSettings
                {
                    Host = "ddl.local",
                    Port = 8080,
                    ApiKey = "secret",
                    TvCategory = "tv"
                }
            };

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.AddDownload(It.IsAny<DdlApiConnection>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(new DdlApiDownload { Id = DownloadId, State = "queued" });
        }

        private void GivenDownloads(params DdlApiDownload[] downloads)
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), "tv"))
                .Returns(downloads.ToList());
        }

        private static DdlApiDownload Download(string state, Action<DdlApiDownload> configure = null)
        {
            var download = new DdlApiDownload
            {
                Id = DownloadId,
                Title = "Series.Title.S01E01.German.1080p.WEB.h264-GROUP",
                Category = "tv",
                State = state,
                Progress = new DdlApiProgress { TotalBytes = 1000, DownloadedBytes = 250, EtaSeconds = 30 }
            };

            configure?.Invoke(download);

            return download;
        }

        private static DdlApiDownload Captcha()
        {
            return Download("awaiting_interaction", d =>
            {
                d.InteractionRequired = true;
                d.Interaction = new DdlApiInteraction
                {
                    Type = "captcha",
                    Url = "http://ddl.local:8080/captcha?id=" + DownloadId,
                    AutomaticSolving = "unavailable"
                };
            });
        }

        private void GivenServer()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetInfo(It.IsAny<DdlApiConnection>()))
                .Returns(new DdlApiInfo
                {
                    Api = "ddl",
                    ApiVersion = "1.0.0",
                    Capabilities = new DdlApiCapabilities { Downloads = new DdlApiDownloadCapabilities { Create = true } }
                });
        }

        [Test]
        public async Task should_grab_release_by_its_server_release_id()
        {
            var remoteEpisode = CreateRemoteEpisode();
            remoteEpisode.Release.DownloadUrl = "http://ddl.local:8080/api/v1/releases/" + ReleaseId;

            var id = await Subject.Download(remoteEpisode, null);

            id.Should().Be("3:" + DownloadId);
            Mocker.GetMock<IDdlApiProxy>()
                .Verify(s => s.AddDownload(It.Is<DdlApiConnection>(c => c.ApiUrl == "http://ddl.local:8080/api/v1" && c.ApiKey == "secret"), ReleaseId, "tv"), Times.Once());
        }

        [Test]
        public async Task should_use_configured_url_base_and_api_path()
        {
            var settings = (DdlApiDownloadClientSettings)Subject.Definition.Settings;
            settings.UrlBase = "/ddl";
            settings.ApiPath = "/custom/v1";

            var remoteEpisode = CreateRemoteEpisode();
            remoteEpisode.Release.DownloadUrl = "http://ddl.local:8080/ddl/custom/v1/releases/" + ReleaseId;

            await Subject.Download(remoteEpisode, null);

            Mocker.GetMock<IDdlApiProxy>()
                .Verify(s => s.AddDownload(It.Is<DdlApiConnection>(c => c.ApiUrl == "http://ddl.local:8080/ddl/custom/v1"), ReleaseId, "tv"), Times.Once());
        }

        [Test]
        public void should_decline_releases_from_other_indexers()
        {
            var remoteEpisode = CreateRemoteEpisode();

            Assert.ThrowsAsync<DownloadClientException>(async () => await Subject.Download(remoteEpisode, CreateIndexer()));

            remoteEpisode.Release.DownloadUrl = "http://ddl.local:8080/api/v1/releases/" + ReleaseId;
            Assert.ThrowsAsync<DownloadClientException>(async () => await Subject.Download(remoteEpisode, CreateIndexer()));

            Mocker.GetMock<IDdlApiProxy>()
                .Verify(s => s.AddDownload(It.IsAny<DdlApiConnection>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [TestCase("http://other.local:8080/api/v1/releases/")]
        [TestCase("http://ddl.local:9090/api/v1/releases/")]
        [TestCase("http://ddl.local:8080/other/v1/releases/")]
        public void should_decline_releases_from_another_server(string releasesUrl)
        {
            var remoteEpisode = CreateRemoteEpisode();
            remoteEpisode.Release.DownloadUrl = releasesUrl + ReleaseId;

            Assert.ThrowsAsync<DownloadClientException>(async () => await Subject.Download(remoteEpisode, null));

            Mocker.GetMock<IDdlApiProxy>()
                .Verify(s => s.AddDownload(It.IsAny<DdlApiConnection>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [TestCase("http://ddl.local:8080/api/v1/releases/r1.abc", "r1.abc")]
        [TestCase("https://example.invalid/ddl/custom/releases/r1.abc", "r1.abc")]
        [TestCase("http://ddl.local:8080/api/v1/releases/", null)]
        [TestCase("http://ddl.local:8080/download/?payload=abc", null)]
        [TestCase("http://ddl.local:8080/api/v1/releases/r1.abc?apikey=x", null)]
        [TestCase("not a url", null)]
        public void should_read_release_ids_from_download_urls(string url, string expected)
        {
            DdlApiClient.TryGetReleaseId(url, out var releaseId).Should().Be(expected != null);
            releaseId.Should().Be(expected);
        }

        [Test]
        public void should_map_unknown_release_to_release_unavailable()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.AddDownload(It.IsAny<DdlApiConnection>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.NotFound, "release_not_found", "Release identifier is invalid or expired"));

            var remoteEpisode = CreateRemoteEpisode();
            remoteEpisode.Release.DownloadUrl = "http://ddl.local:8080/api/v1/releases/" + ReleaseId;

            Assert.ThrowsAsync<ReleaseUnavailableException>(async () => await Subject.Download(remoteEpisode, null));
        }

        [Test]
        public void should_map_unavailable_and_authentication_errors()
        {
            var remoteEpisode = CreateRemoteEpisode();
            remoteEpisode.Release.DownloadUrl = "http://ddl.local:8080/api/v1/releases/" + ReleaseId;

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.AddDownload(It.IsAny<DdlApiConnection>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.ServiceUnavailable, "downloader_unavailable", "The downloader is not connected"));
            Assert.ThrowsAsync<DownloadClientUnavailableException>(async () => await Subject.Download(remoteEpisode, null));

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.AddDownload(It.IsAny<DdlApiConnection>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.Forbidden, "forbidden", "Invalid API key"));
            Assert.ThrowsAsync<DownloadClientAuthenticationException>(async () => await Subject.Download(remoteEpisode, null));
        }

        [Test]
        public void should_report_pending_captcha_as_warning_not_failure()
        {
            GivenDownloads(Captcha());

            var item = Subject.GetItems().Single();

            VerifyIdentifiable(item);
            item.Status.Should().Be(DownloadItemStatus.Warning);
            item.Message.Should().Contain("CAPTCHA");
            item.Message.Should().Contain("http://ddl.local:8080/captcha?id=" + DownloadId);
            item.Title.Should().Be("Series.Title.S01E01.German.1080p.WEB.h264-GROUP");
        }

        [Test]
        public void should_report_awaiting_interaction_state_as_warning()
        {
            GivenDownloads(Download("awaiting_interaction"));

            Subject.GetItems().Single().Status.Should().Be(DownloadItemStatus.Warning);
        }

        [Test]
        public void should_resolve_relative_interaction_url_against_server()
        {
            var settings = (DdlApiDownloadClientSettings)Subject.Definition.Settings;
            settings.UrlBase = "/ddl";

            GivenDownloads(Download("awaiting_interaction", d =>
            {
                d.InteractionRequired = true;
                d.Interaction = new DdlApiInteraction { Type = "captcha", Url = "/captcha?id=" + DownloadId };
            }));

            Subject.GetItems().Single().Message.Should().EndWith(": http://ddl.local:8080/captcha?id=" + DownloadId);
        }

        [TestCase("queued", DownloadItemStatus.Queued)]
        [TestCase("downloading", DownloadItemStatus.Downloading)]
        [TestCase("extracting", DownloadItemStatus.Downloading)]
        [TestCase("paused", DownloadItemStatus.Paused)]
        [TestCase("verifying_archives", DownloadItemStatus.Queued)]
        public void should_map_download_state(string state, DownloadItemStatus status)
        {
            GivenDownloads(Download(state));

            var item = Subject.GetItems().Single();

            item.Status.Should().Be(status);
            item.RemainingSize.Should().Be(750);
            item.RemainingTime.Should().Be(TimeSpan.FromSeconds(30));
        }

        [Test]
        public void should_report_completed_download_ready_for_import()
        {
            GivenDownloads(Download("completed", d =>
            {
                d.ImportReady = true;
                d.OutputPath = "/downloads/Series.Title.S01E01";
                d.Progress.DownloadedBytes = 1000;
            }));

            var item = Subject.GetItems().Single();

            item.Status.Should().Be(DownloadItemStatus.Completed);
            item.OutputPath.Should().Be(new OsPath("/downloads/Series.Title.S01E01"));
            item.RemainingSize.Should().Be(0);
            item.CanMoveFiles.Should().BeTrue();
            item.CanBeRemoved.Should().BeTrue();
        }

        [Test]
        public void should_not_import_completed_download_without_output_path()
        {
            GivenDownloads(Download("completed", d => d.ImportReady = false));

            Subject.GetItems().Single().Status.Should().Be(DownloadItemStatus.Warning);
        }

        [Test]
        public void should_report_failures_with_server_message()
        {
            GivenDownloads(Download("failed", d => d.Error = new DdlApiError { Code = "link_resolution_failed", Message = "No links found" }));

            var item = Subject.GetItems().Single();

            item.Status.Should().Be(DownloadItemStatus.Failed);
            item.Message.Should().Be("No links found");
        }

        [TestCase(HttpStatusCode.ServiceUnavailable, "downloader_unavailable")]
        [TestCase(HttpStatusCode.InternalServerError, "internal_error")]
        [TestCase(HttpStatusCode.ServiceUnavailable, DdlApiException.UnreachableCode)]
        public void should_keep_last_queue_while_server_is_temporarily_unavailable(HttpStatusCode status, string code)
        {
            GivenDownloads(Download("downloading"));
            Subject.GetItems().Should().ContainSingle();

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Throws(new DdlApiException(status, code, "temporarily unavailable"));

            var items = Subject.GetItems().ToList();

            items.Should().ContainSingle();
            items.Single().DownloadId.Should().Be("3:" + DownloadId);
            ExceptionVerification.IgnoreWarns();
        }

        [TestCase("completed")]
        [TestCase("failed")]
        public void should_not_act_on_finished_downloads_while_server_is_temporarily_unavailable(string state)
        {
            GivenDownloads(Download(state, d =>
            {
                d.ImportReady = true;
                d.OutputPath = "/downloads/Series.Title.S01E01";
            }));
            Subject.GetItems().Single().Status.Should().Be(state == "completed" ? DownloadItemStatus.Completed : DownloadItemStatus.Failed);

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.ServiceUnavailable, DdlApiException.UnreachableCode, "connection refused"));

            var item = Subject.GetItems().Single();

            item.Status.Should().Be(DownloadItemStatus.Warning);
            item.Message.Should().Contain("last known state: " + state);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_return_removed_download_while_server_is_temporarily_unavailable()
        {
            GivenDownloads(Download("completed"));
            Subject.GetItems().Should().ContainSingle();

            Subject.RemoveItem(new DownloadClientItem { DownloadId = DownloadId, Title = "x" }, false);

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.ServiceUnavailable, DdlApiException.UnreachableCode, "connection refused"));

            Subject.GetItems().Should().BeEmpty();
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_only_forget_removed_download_for_this_client()
        {
            GivenDownloads(Download("completed"));

            Subject.GetItems().Should().ContainSingle();

            Subject.Definition.Id = 4;
            Subject.GetItems().Should().ContainSingle();

            Subject.Definition.Id = 3;
            Subject.RemoveItem(new DownloadClientItem { DownloadId = DownloadId, Title = "x" }, false);

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.ServiceUnavailable, DdlApiException.UnreachableCode, "connection refused"));

            Subject.GetItems().Should().BeEmpty();

            Subject.Definition.Id = 4;
            Subject.GetItems().Should().ContainSingle(i => i.DownloadId == "4:" + DownloadId);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_remove_download_by_its_server_id()
        {
            Subject.RemoveItem(new DownloadClientItem { DownloadId = "3:" + DownloadId, Title = "x" }, true);

            Mocker.GetMock<IDdlApiProxy>()
                .Verify(s => s.RemoveDownload(It.IsAny<DdlApiConnection>(), DownloadId, true), Times.Once());
        }

        [Test]
        public void should_not_return_download_removed_while_queue_was_being_read()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Returns(() =>
                {
                    Subject.RemoveItem(new DownloadClientItem { DownloadId = "3:" + DownloadId, Title = "x" }, false);

                    return new List<DdlApiDownload> { Download("downloading") };
                });

            Subject.GetItems().Should().BeEmpty();
        }

        [TestCase(DdlApiException.UnreachableCode)]
        [TestCase(DdlApiException.DownloaderUnavailableCode)]
        public void should_throw_unavailable_while_unavailable_without_earlier_queue(string code)
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.ServiceUnavailable, code, "temporarily unavailable"));

            Assert.Throws<DownloadClientUnavailableException>(() => Subject.GetItems().ToList());
        }

        [Test]
        public void should_throw_when_api_key_is_rejected()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetDownloads(It.IsAny<DdlApiConnection>(), It.IsAny<string>()))
                .Throws(new DdlApiException(HttpStatusCode.Forbidden, "forbidden", "Invalid API key"));

            Assert.Throws<DownloadClientAuthenticationException>(() => Subject.GetItems().ToList());
        }

        [Test]
        [TestCase(true)]
        [TestCase(false)]
        public void should_let_server_remove_download_and_its_data(bool deleteData)
        {
            Subject.RemoveItem(new DownloadClientItem { DownloadId = DownloadId, Title = "x", OutputPath = new OsPath("/downloads/shared") }, deleteData);

            Mocker.GetMock<IDdlApiProxy>()
                .Verify(s => s.RemoveDownload(It.IsAny<DdlApiConnection>(), DownloadId, deleteData), Times.Once());

            Mocker.GetMock<IDiskProvider>()
                .Verify(v => v.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_fail_test_for_unsupported_api_version()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetInfo(It.IsAny<DdlApiConnection>()))
                .Returns(new DdlApiInfo { Api = "ddl", ApiVersion = "2.0.0", Server = new DdlApiServer { Name = "Example" } });

            var result = Subject.Test();

            result.IsValid.Should().BeFalse();
            Mocker.GetMock<ILocalizationService>()
                .Verify(v => v.GetLocalizedString("DownloadClientDdlApiValidationUnsupportedVersion", It.Is<Dictionary<string, object>>(d => (string)d["version"] == "2.0.0")), Times.Once());
        }

        [Test]
        public void should_fail_test_for_server_that_is_not_ddl_api()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetInfo(It.IsAny<DdlApiConnection>()))
                .Returns(new DdlApiInfo { Api = "other", ApiVersion = "1.0.0" });

            var result = Subject.Test();

            result.IsValid.Should().BeFalse();
        }

        [Test]
        public void should_fail_test_for_wrong_api_key()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetInfo(It.IsAny<DdlApiConnection>()))
                .Throws(new DdlApiException(HttpStatusCode.Unauthorized, "unauthorized", "Missing API key"));

            var result = Subject.Test();

            result.Errors.Should().Contain(e => e.PropertyName == "ApiKey");
        }

        [Test]
        public void should_pass_test_while_server_is_unavailable_but_fail_for_unknown_category()
        {
            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetInfo(It.IsAny<DdlApiConnection>()))
                .Returns(new DdlApiInfo
                {
                    Api = "ddl",
                    ApiVersion = "1.0.0",
                    Server = new DdlApiServer { Name = "Example" },
                    Capabilities = new DdlApiCapabilities { Downloads = new DdlApiDownloadCapabilities { Create = true } }
                });

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetHealth(It.IsAny<DdlApiConnection>()))
                .Returns(new DdlApiHealth { Status = "unavailable" });

            Subject.Test().Errors.Should().BeEmpty();
            ExceptionVerification.ExpectedWarns(1);

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetCategories(It.IsAny<DdlApiConnection>()))
                .Returns(new DdlApiCategories { Download = new List<string> { "movies" } });

            var result = Subject.Test();
            result.Errors.Should().Contain(e => e.PropertyName == "TvCategory");
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_fail_test_if_categories_cannot_be_read()
        {
            GivenServer();

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetCategories(It.IsAny<DdlApiConnection>()))
                .Throws(new DdlApiException(HttpStatusCode.OK, DdlApiException.InvalidResponseCode, "unreadable"));

            Subject.Test().IsValid.Should().BeFalse();
            ExceptionVerification.IgnoreErrors();
        }

        [Test]
        public void should_fail_test_on_api_key_if_categories_reject_it()
        {
            GivenServer();

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetCategories(It.IsAny<DdlApiConnection>()))
                .Throws(new DdlApiException(HttpStatusCode.Forbidden, "forbidden", "Invalid API key"));

            Subject.Test().Errors.Should().ContainSingle(e => e.PropertyName == "ApiKey");
        }

        [Test]
        public void should_pass_test_if_categories_are_temporarily_unavailable()
        {
            GivenServer();

            Mocker.GetMock<IDdlApiProxy>()
                .Setup(s => s.GetCategories(It.IsAny<DdlApiConnection>()))
                .Throws(new DdlApiException(HttpStatusCode.ServiceUnavailable, DdlApiException.UnreachableCode, "timed out"));

            Subject.Test().Errors.Should().BeEmpty();
        }
    }
}
