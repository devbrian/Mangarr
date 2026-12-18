using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Exceptions;
using NzbDrone.Core.Indexers.Gateway;
using NzbDrone.Core.Indexers.Gateway.Responses;
using NzbDrone.Core.Parser.Manga;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Indexers.Gateway
{
    /// <summary>
    /// Highest-value Wave-0 fixture for <see cref="GatewayParser"/> (lands in Plan 37-03 Task 2 —
    /// this references the NOT-YET-BUILT production type and compiles GREEN only after Task 2;
    /// intentional contract-first ordering per the Wave-0 convention).
    ///
    /// Coverage (the 6 VALIDATION.md load-bearing locks):
    /// - reconstructs_title_when_hints_complete (D-02): a complete-hint release reconstructs a
    ///   title that ROUND-TRIPS <see cref="MangaParser.ParseChapterTitle"/> to the right manga +
    ///   chapter (A1 — NOT a string-equals).
    /// - title_only_release_survives_verbatim (D-02b): an all-null-hints release surfaces VERBATIM
    ///   and is NEVER dropped (the UI-visible InteractiveSearch win).
    /// - decimal_chapter_title_precision (D-02 / Pitfall 3): 179.0 → 179 (no trailing .0), 12.5,
    ///   1.123 — each round-trips to the exact decimal.
    /// - maps_release_fields_and_dedupes_by_guid (GWIX-03): downloadHandle → DownloadUrl,
    ///   language → TranslatedLanguage, scanlationGroup preserved, PublishDate set,
    ///   DownloadProtocol.Http. The parser does NOT itself de-dup (Plan 04's Fetch via
    ///   CleanupReleases collapses the duplicate-guid row).
    /// - warning_records_failure_and_returns_releases (GWIX-04 / D-03a): each warnings[] entry →
    ///   RecordFailure(sourceKey) AND the good releases are still returned.
    /// - warning_never_throws (GWIX-04): ParseResponse never throws on a warning.
    /// </summary>
    [TestFixture]
    public class GatewayParserFixture : CoreTest<GatewayParser>
    {
        private string _searchJson;
        private string _recentJson;

        [SetUp]
        public void Setup()
        {
            _searchJson = File.ReadAllText("Files/Indexers/Gateway/search.json");
            _recentJson = File.ReadAllText("Files/Indexers/Gateway/recent.json");
        }

        [Test]
        public void reconstructs_title_when_hints_complete()
        {
            var releases = Subject.ParseResponse(MakeResponse(_searchJson));

            // The complete-hint row (mangaTitle "Solo Leveling", chapterNumber 179.0).
            var release = releases.Single(r => r.Guid == "comix.to:solo-leveling:179"
                                               && r.DownloadUrl.Contains("MTc5In0"));

            // A1 round-trip: the reconstructed Title MUST parse back to the right manga + chapter.
            var parsed = MangaParser.ParseChapterTitle(release.Title);
            parsed.Should().NotBeNull();
            parsed.MangaTitle.Should().Be("Solo Leveling");
            parsed.ChapterNumbers.Should().Contain(179m);
            parsed.ScanlationGroup.Should().Be("Team Lumikha");
            parsed.TranslatedLanguage.Should().Be("en");

            // search.json carries exactly 1 warnings[] entry → 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void title_only_release_survives_verbatim()
        {
            var releases = Subject.ParseResponse(MakeResponse(_searchJson));

            // The title-only row: mangaTitle == null && chapterNumber == null → NEVER dropped.
            var release = releases.SingleOrDefault(r => r.Guid == "comix.to:raw:v3-ch5");

            release.Should().NotBeNull("a title-only release must never be dropped (D-02b)");
            release.Title.Should().Be("Some Raw Release v3 ch 5", "the verbatim gateway title is preserved");

            // search.json carries exactly 1 warnings[] entry → 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void decimal_chapter_title_precision()
        {
            var releases = Subject.ParseResponse(MakeResponse(_searchJson));

            var c179 = releases.Single(r => r.Guid == "comix.to:solo-leveling:179"
                                            && r.DownloadUrl.Contains("MTc5In0"));
            var c125 = releases.Single(r => r.Guid == "comix.to:solo-leveling:12.5");
            var c1123 = releases.Single(r => r.Guid == "comix.to:solo-leveling:1.123");

            // 179.0 → no trailing .0.
            c179.Title.Should().Contain("179");
            c179.Title.Should().NotContain("179.0");

            // 12.5 + 1.123 → no precision loss.
            c125.Title.Should().Contain("12.5");
            c1123.Title.Should().Contain("1.123");

            // Each round-trips to the exact decimal.
            MangaParser.ParseChapterTitle(c179.Title).ChapterNumbers.Should().Contain(179m);
            MangaParser.ParseChapterTitle(c125.Title).ChapterNumbers.Should().Contain(12.5m);
            MangaParser.ParseChapterTitle(c1123.Title).ChapterNumbers.Should().Contain(1.123m);

            // search.json carries exactly 1 warnings[] entry → 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void maps_release_fields_and_dedupes_by_guid()
        {
            var releases = Subject.ParseResponse(MakeResponse(_searchJson));

            var release = releases.First(r => r.Guid == "comix.to:solo-leveling:179"
                                              && r.DownloadUrl.Contains("MTc5In0"));

            // downloadHandle → DownloadUrl (opaque R6 token, faithfully mapped).
            release.DownloadUrl.Should().Be("R6.eyJzb3VyY2UiOiJjb21peC50byIsImNoIjoiMTc5In0");

            // language → TranslatedLanguage.
            release.TranslatedLanguage.Should().Be("en");

            // scanlationGroup preserved.
            release.ScanlationGroup.Should().Be("Team Lumikha");

            // publishDate set.
            release.PublishDate.Should().Be(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc).ToUniversalTime());

            // PublishDate is normalized to UTC (DateTime.Should().Be(...) ignores Kind; the engine
            // treats ReleaseInfo.PublishDate as UTC, so an offset-style wire date must not leak as Local).
            release.PublishDate.Kind.Should().Be(DateTimeKind.Utc);

            // DownloadProtocol.Http for the gateway path.
            release.DownloadProtocol.Should().Be(DownloadProtocol.Http);

            // The parser itself does NOT de-dup — both duplicate-guid rows are present here.
            // (Plan 04's Fetch via CleanupReleases collapses them by Guid.)
            releases.Count(r => r.Guid == "comix.to:solo-leveling:179").Should().Be(2);

            // search.json carries exactly 1 warnings[] entry → 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void warning_records_failure_and_returns_releases()
        {
            var releases = Subject.ParseResponse(MakeResponse(_searchJson));

            // Each warnings[] entry → RecordFailure(sourceKey).
            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordFailure("comix.to", It.IsAny<TimeSpan>()), Times.Once());

            // The good releases are STILL returned (a warning never suppresses results).
            releases.Count.Should().BeGreaterThan(0);

            // Root cause #3: each warnings[] entry ALSO emits an NLog Warn so the per-source
            // soft failure reaches /system/events. search.json carries exactly 1 warning →
            // exactly 1 Warn; this consumes (and thereby asserts) it.
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void warning_never_throws()
        {
            // A response carrying warnings[] must never throw out of ParseResponse.
            var act = () => Subject.ParseResponse(MakeResponse(_searchJson));
            act.Should().NotThrow();

            // search.json carries exactly 1 warnings[] entry → 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void recent_feed_parses_without_warnings()
        {
            // recent.json has no warnings[] → no RecordFailure call, releases returned.
            var releases = Subject.ParseResponse(MakeResponse(_recentJson));

            releases.Count.Should().Be(2);
            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordFailure(It.IsAny<string>(), It.IsAny<TimeSpan>()), Times.Never());

            // Recovery path (atsumaru-stuck-unavailable): each healthy source in the feed
            // (comix.to + mangadex, neither warned) records a per-source SUCCESS so its
            // escalation ladder de-escalates and DisabledTill clears.
            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordSuccess("comix.to"), Times.Once());
            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordSuccess("mangadex"), Times.Once());
        }

        // ---- Recovery-path regression fixtures (atsumaru-stuck-unavailable) ---------------------

        [Test]
        public void healthy_source_records_per_source_success()
        {
            // ROOT CAUSE: the per-SourceKey IIndexerSourceStatusService.RecordSuccess(string) had
            // ZERO callers — only RecordFailure (from warnings[]) ever fired. A source that recovered
            // (returns data, no longer warned) stayed flagged "unavailable" by IndexerSourceFailureCheck
            // until its back-off timer naturally elapsed (up to 24h). The parser must now record a
            // per-source SUCCESS for a source that returned data and is NOT in warnings[].
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "atsumaru:solo-leveling:1",
                        Title = "Solo Leveling Chapter 1",
                        SourceKey = "atsumaru",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 1m,
                        Language = "en"
                    }
                }
            };

            Subject.ParseResponse(MakeResponse(response.ToJson()));

            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordSuccess("atsumaru"), Times.Once());
            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordFailure(It.IsAny<string>(), It.IsAny<TimeSpan>()), Times.Never());
        }

        [Test]
        public void multiple_releases_per_source_record_success_once_per_source()
        {
            // RecordSuccess is de-duped per SourceKey: two atsumaru releases + one mangadex release
            // → exactly one success per source, never one-per-release.
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease { Guid = "atsumaru:a:1", Title = "A Chapter 1", SourceKey = "atsumaru", DownloadHandle = "R6.t", PublishDate = DateTime.UtcNow, MangaTitle = "A", ChapterNumber = 1m, Language = "en" },
                    new GatewayRelease { Guid = "atsumaru:a:2", Title = "A Chapter 2", SourceKey = "atsumaru", DownloadHandle = "R6.t", PublishDate = DateTime.UtcNow, MangaTitle = "A", ChapterNumber = 2m, Language = "en" },
                    new GatewayRelease { Guid = "mangadex:b:1", Title = "B Chapter 1", SourceKey = "mangadex", DownloadHandle = "R6.t", PublishDate = DateTime.UtcNow, MangaTitle = "B", ChapterNumber = 1m, Language = "en" }
                }
            };

            Subject.ParseResponse(MakeResponse(response.ToJson()));

            Mocker.GetMock<IIndexerSourceStatusService>().Verify(s => s.RecordSuccess("atsumaru"), Times.Once());
            Mocker.GetMock<IIndexerSourceStatusService>().Verify(s => s.RecordSuccess("mangadex"), Times.Once());
        }

        [Test]
        public void warned_source_is_excluded_from_success_even_if_it_returned_data()
        {
            // The bug-report asymmetry: a source that is BOTH returning some data AND in warnings[]
            // (partial/degraded) must let FAILURE win — no RecordSuccess for it this fetch, otherwise
            // a flapping source would oscillate in/out of "unavailable".
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease { Guid = "mangafire:x:1", Title = "X Chapter 1", SourceKey = "mangafire", DownloadHandle = "R6.t", PublishDate = DateTime.UtcNow, MangaTitle = "X", ChapterNumber = 1m, Language = "en" }
                },
                Warnings = new List<GatewaySourceWarning>
                {
                    new GatewaySourceWarning { SourceKey = "mangafire", Code = "timeout", Message = "slow" }
                }
            };

            Subject.ParseResponse(MakeResponse(response.ToJson()));

            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordFailure("mangafire", It.IsAny<TimeSpan>()), Times.Once());
            Mocker.GetMock<IIndexerSourceStatusService>()
                .Verify(s => s.RecordSuccess(It.IsAny<string>()), Times.Never());

            // The warnings[] entry emits exactly 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void recovered_source_records_success_while_other_source_records_failure()
        {
            // End-to-end shape of the live incident: one fetch returns atsumaru data (recovered) and
            // a mangafire warning (still failing). atsumaru must de-escalate via RecordSuccess while
            // mangafire escalates via RecordFailure — the two paths are independent per source.
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease { Guid = "atsumaru:r:1", Title = "R Chapter 1", SourceKey = "atsumaru", DownloadHandle = "R6.t", PublishDate = DateTime.UtcNow, MangaTitle = "R", ChapterNumber = 1m, Language = "en" }
                },
                Warnings = new List<GatewaySourceWarning>
                {
                    new GatewaySourceWarning { SourceKey = "mangafire", Code = "timeout", Message = "down" }
                }
            };

            Subject.ParseResponse(MakeResponse(response.ToJson()));

            Mocker.GetMock<IIndexerSourceStatusService>().Verify(s => s.RecordSuccess("atsumaru"), Times.Once());
            Mocker.GetMock<IIndexerSourceStatusService>().Verify(s => s.RecordFailure("mangafire", It.IsAny<TimeSpan>()), Times.Once());
            Mocker.GetMock<IIndexerSourceStatusService>().Verify(s => s.RecordSuccess("mangafire"), Times.Never());

            // The mangafire warnings[] entry emits exactly 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        // ---- Code-review regression fixtures (Phase 37 REVIEW.md) -------------------------------

        [Test]
        public void missing_publish_date_yields_sane_non_minvalue_date()
        {
            // WR-03: a release whose wire `publishDate` is null/missing must NOT map to
            // DateTime.MinValue (which would make a brand-new release look ancient to age-based
            // decision specs / RSS watermark dedup). The parser substitutes "now".
            var before = DateTime.UtcNow.AddSeconds(-5);

            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:no-date:1",
                        Title = "Solo Leveling Chapter 1",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = null, // missing on the wire
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 1m,
                        Language = "en"
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            release.PublishDate.Should().NotBe(DateTime.MinValue);
            release.PublishDate.Kind.Should().Be(DateTimeKind.Utc);
            release.PublishDate.Should().BeOnOrAfter(before);
            release.PublishDate.Should().BeOnOrBefore(DateTime.UtcNow.AddSeconds(5));
        }

        [TestCase("[Pirate] Solo Leveling")]
        [TestCase("Solo Leveling - Chapter 9000")]
        [TestCase("Solo Leveling [en]")]
        public void adversarial_manga_title_never_silently_misparses(string adversarialMangaTitle)
        {
            // WR-04: an adversarial mangaTitle (leading [bracket], embedded " - Chapter ", trailing
            // [en] language tag) must NEVER produce a title that SILENTLY misparses to a different
            // manga / chapter. The emitted Title must satisfy exactly one of:
            //   (a) it round-trips via MangaParser.ParseChapterTitle to (adversarialMangaTitle, 7), OR
            //   (b) it is the verbatim gateway title (the D-02b fallback — never dropped).
            // What must NOT happen: a reconstructed title that parses to the WRONG manga/chapter.
            const string verbatim = "Definitely The Original Wire Title Ch 42";

            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:adversarial:1",
                        Title = verbatim,
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = adversarialMangaTitle,
                        ChapterNumber = 7m,
                        Language = "en"
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            if (release.Title == verbatim)
            {
                // (b) verbatim fallback — release survives, no misparse risk.
                return;
            }

            // (a) reconstruction was kept ONLY because it round-trips to the correct identity.
            var parsed = MangaParser.ParseChapterTitle(release.Title);
            parsed.Should().NotBeNull("a reconstructed (non-verbatim) title must be parseable");
            parsed.MangaTitle.Should().Be(adversarialMangaTitle,
                "a kept reconstruction must round-trip to the EXACT mangaTitle (never a different manga)");
            parsed.ChapterNumbers.Should().Contain(7m,
                "a kept reconstruction must round-trip to the EXACT chapter (never a different chapter)");
        }

        [Test]
        public void embedded_chapter_marker_in_manga_title_reconstructs_and_round_trips()
        {
            // debug session rezero-chapter-31-rejected (2026-07-09): a mangaTitle that itself embeds a
            // chapter token ("Solo Leveling - Chapter 9000", or the real MangaDex arc name
            // "Re:ZERO ...-, Chapter 2: A Week at the Mansion") reconstructs to
            // "X - Chapter Y - Chapter 7 [en]". MangaParser now anchors on the LAST chapter token, so
            // the reconstruction round-trips to (mangaTitle, chapter) correctly and is KEPT — it no
            // longer misparses to the WRONG chapter, so the WR-04 verbatim fallback is not triggered.
            const string embeddedMangaTitle = "Solo Leveling - Chapter 9000";

            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:embedded-chapter:1",
                        Title = "The Real Wire Title Ch 7",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = embeddedMangaTitle,
                        ChapterNumber = 7m,
                        Language = "en"
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            // Reconstruction is KEPT (not verbatim) and round-trips to the EXACT identity.
            release.Title.Should().Be("Solo Leveling - Chapter 9000 - Chapter 7 [en]");

            var parsed = MangaParser.ParseChapterTitle(release.Title);
            parsed.Should().NotBeNull("a kept reconstruction must be parseable");
            parsed.MangaTitle.Should().Be(embeddedMangaTitle,
                "a kept reconstruction must round-trip to the EXACT mangaTitle (never a different manga)");
            parsed.ChapterNumbers.Should().Contain(7m,
                "a kept reconstruction must round-trip to the EXACT chapter (never the arc-name's embedded chapter)");
        }

        [Test]
        public void clean_manga_title_still_reconstructs_and_round_trips()
        {
            // WR-04 guard: a CLEAN mangaTitle must still reconstruct (not regress to verbatim).
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:clean:1",
                        Title = "raw wire title that should NOT be used",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 200m,
                        Language = "en"
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            var parsed = MangaParser.ParseChapterTitle(release.Title);
            parsed.Should().NotBeNull();
            parsed.MangaTitle.Should().Be("Solo Leveling");
            parsed.ChapterNumbers.Should().Contain(200m);
        }

        [Test]
        public void null_wire_title_with_incomplete_hints_never_nres()
        {
            // IN-03: a null wire `title` with incomplete hints must surface as string.Empty (not null,
            // and never NRE downstream).
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:null-title:1",
                        Title = null, // null on the wire
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = null, // incomplete hints → verbatim path
                        ChapterNumber = null
                    }
                }
            };

            IList<NzbDrone.Core.Parser.Model.ReleaseInfo> releases = null;
            var act = () => releases = Subject.ParseResponse(MakeResponse(response.ToJson()));

            act.Should().NotThrow();
            releases.Single().Title.Should().Be(string.Empty);
        }

        [Test]
        public void external_links_round_trip_onto_releaseinfo()
        {
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:links:1",
                        Title = "Shaman Chapter 1",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Shaman",
                        ChapterNumber = 1m,
                        Language = "en",
                        ExternalLinks = new Dictionary<string, object>
                        {
                            { "mangaBaka", "5001" },
                            { "anilist", "77" }
                        }
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            var ids = NzbDrone.Core.Parser.Model.ReleaseSeriesIds.From(release);
            ids.MangaBakaId.Should().Be(5001);
            ids.AniListId.Should().Be(77);
        }

        [Test]
        public void ids_dict_round_trips_onto_releaseinfo_ids()
        {
            // RECON-04 / D-06 enabler: a release carrying a cross-source Ids dict
            // (mangadexId/malId/anilistId) must surface those Ids verbatim on the produced
            // ReleaseInfo.Ids so the synthesis attribution gate (Plan 03) can ID-match first.
            // The parser passes the dict through unchanged — no parsing/filtering here (T-40-05:
            // defensive value parsing lives in the synthesis service). This also proves the field
            // survives the same passthrough the Source field already survives (Assumption A3).
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:ids:1",
                        Title = "Solo Leveling Chapter 1",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 1m,
                        Language = "en",
                        Ids = new Dictionary<string, object>
                        {
                            { "mangadexId", "fb716acf-4257-4613-bf30-32d7c32dc199" },
                            { "malId", 12345 }
                        }
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            release.Ids.Should().NotBeNull("a release carrying cross-source Ids must surface them on ReleaseInfo.Ids");
            release.Ids.Should().ContainKey("mangadexId");
            release.Ids["mangadexId"].ToString().Should().Be("fb716acf-4257-4613-bf30-32d7c32dc199");
            release.Ids.Should().ContainKey("malId");
            release.Ids["malId"].ToString().Should().Be("12345");
        }

        [Test]
        public void null_ids_dict_yields_null_releaseinfo_ids()
        {
            // D-06 ordering: an absent/null Ids dict must leave ReleaseInfo.Ids null (NOT an empty
            // dict) so the synthesis attribution gate falls through to the exact-title match instead
            // of mis-treating "no IDs supplied" as "matched zero IDs".
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:no-ids:1",
                        Title = "Solo Leveling Chapter 2",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 2m,
                        Language = "en",
                        Ids = null
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            release.Ids.Should().BeNull("an absent Ids dict must fall through to the exact-title gate (D-06 ordering)");
        }

        [Test]
        public void votes_maps_onto_releaseinfo_votes()
        {
            // A gateway release carrying a numeric `votes` surfaces it verbatim on the produced
            // ReleaseInfo.Votes so a future highest-votes Custom Format spec can read it without
            // a re-plumb. Mirrors the Source/Ids passthrough.
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:votes:1",
                        Title = "Solo Leveling Chapter 1",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 1m,
                        Language = "en",
                        Votes = 42
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            release.Votes.Should().Be(42, "a present votes value flows through to ReleaseInfo.Votes");
        }

        [Test]
        public void absent_votes_defaults_to_zero()
        {
            // An older gateway that omits `votes` (null on the wire) must coalesce to 0 — never
            // NRE or 500. ReleaseInfo.Votes is a non-nullable int defaulting to 0 (absent-safe).
            var response = new GatewaySearchResponse
            {
                Releases = new List<GatewayRelease>
                {
                    new GatewayRelease
                    {
                        Guid = "comix.to:no-votes:1",
                        Title = "Solo Leveling Chapter 2",
                        SourceKey = "comix.to",
                        DownloadHandle = "R6.token",
                        PublishDate = DateTime.UtcNow,
                        MangaTitle = "Solo Leveling",
                        ChapterNumber = 2m,
                        Language = "en",
                        Votes = null
                    }
                }
            };

            var release = Subject.ParseResponse(MakeResponse(response.ToJson())).Single();

            release.Votes.Should().Be(0, "an absent/null votes value defaults to 0 (older gateway, absent-safe)");
        }

        [Test]
        public void search_error_envelope_with_auth_code_throws_apikey_exception()
        {
            // Codex P2 (parity with caps CR-02): a 2xx body wrapping a top-level error envelope
            // {"error":{"code":"auth"}} must route through the ladder, NOT be swallowed as 0 releases.
            var act = () => Subject.ParseResponse(MakeResponse("{\"error\":{\"code\":\"auth\",\"message\":\"bad key\"}}"));

            act.Should().Throw<ApiKeyException>();
        }

        [Test]
        public void search_error_envelope_with_rate_limited_code_throws_toomanyrequests()
        {
            var act = () => Subject.ParseResponse(MakeResponse("{\"error\":{\"code\":\"rate_limited\",\"message\":\"slow down\"}}"));

            act.Should().Throw<TooManyRequestsException>();
        }

        [Test]
        public void search_error_envelope_with_other_code_throws_indexer_exception()
        {
            var act = () => Subject.ParseResponse(MakeResponse("{\"error\":{\"code\":\"internal\",\"message\":\"boom\"}}"));

            act.Should().Throw<IndexerException>();
        }

        [Test]
        public void normal_response_with_warnings_is_not_treated_as_an_error_envelope()
        {
            // A per-source warnings[] entry is NOT a top-level error — it must NOT throw (D-03a),
            // it records failure and returns the good releases.
            var act = () => Subject.ParseResponse(MakeResponse(_searchJson));

            act.Should().NotThrow();

            // search.json carries exactly 1 warnings[] entry → 1 NLog Warn (root cause #3).
            ExceptionVerification.ExpectedWarns(1);
        }

        private IndexerResponse MakeResponse(string content)
        {
            // IndexerRequest has (string, HttpAccept) and (HttpRequest) ctors but no
            // (HttpRequest, HttpAccept) overload — mirror MangaDexParserFixture's helper.
            var req = new HttpRequest("https://gateway.local/search");
            var resp = new HttpResponse(req, new HttpHeader(), content);
            return new IndexerResponse(new IndexerRequest(req), resp);
        }
    }
}
