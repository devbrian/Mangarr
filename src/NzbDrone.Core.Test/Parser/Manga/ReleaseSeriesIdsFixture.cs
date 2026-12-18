using System;
using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Test.MangaParserTests
{
    [TestFixture]
    public class ReleaseSeriesIdsFixture
    {
        private static readonly Guid MangaDexId = Guid.Parse("fb716acf-4257-4613-bf30-32d7c32dc199");

        private static ReleaseInfo Release(Dictionary<string, object> links = null, Dictionary<string, object> ids = null)
        {
            return new ReleaseInfo { Title = "Shaman - Chapter 1", ExternalLinks = links, Ids = ids };
        }

        [Test]
        public void reads_tracker_ids_from_external_links()
        {
            var ids = ReleaseSeriesIds.From(Release(new Dictionary<string, object>
            {
                { "mangaBaka", "864" },
                { "mangaDex", MangaDexId.ToString() },
                { "anilist", 105398L },
                { "myAnimeList", "121496" },
                { "kitsu", "ignored" }
            }));

            ids.MangaBakaId.Should().Be(864);
            ids.MangaDexId.Should().Be(MangaDexId);
            ids.AniListId.Should().Be(105398);
            ids.MalId.Should().Be(121496);
            ids.HasAny.Should().BeTrue();
        }

        [Test]
        public void reads_series_ids_from_the_ids_map()
        {
            var ids = ReleaseSeriesIds.From(Release(ids: new Dictionary<string, object>
            {
                { "mangadexMangaId", MangaDexId.ToString() },
                { "mangadexChapterId", Guid.NewGuid().ToString() },
                { "anilistId", 5 },
                { "malId", "7" }
            }));

            ids.MangaDexId.Should().Be(MangaDexId);
            ids.AniListId.Should().Be(5);
            ids.MalId.Should().Be(7);
            ids.MangaBakaId.Should().BeNull();
        }

        [Test]
        public void ignores_malformed_values_without_throwing()
        {
            var ids = ReleaseSeriesIds.From(Release(new Dictionary<string, object>
            {
                { "mangaBaka", "not-a-number" },
                { "mangaDex", "not-a-guid" },
                { "anilist", null },
                { "myAnimeList", "0" }
            }));

            ids.HasAny.Should().BeFalse();
        }

        [Test]
        public void release_without_ids_has_none()
        {
            ReleaseSeriesIds.From(Release()).HasAny.Should().BeFalse();
            ReleaseSeriesIds.From(null).HasAny.Should().BeFalse();
        }

        [Test]
        public void the_strongest_shared_id_kind_decides()
        {
            var ids = ReleaseSeriesIds.From(Release(new Dictionary<string, object> { { "mangaBaka", "864" }, { "anilist", "1" } }));

            var sameMangaBaka = new NzbDrone.Core.Manga.Manga { MangaBakaId = 864, AniListId = 2 };
            ids.Matches(sameMangaBaka).Should().BeTrue();
            ids.ConflictsWith(sameMangaBaka).Should().BeFalse();

            var sameAniListOnly = new NzbDrone.Core.Manga.Manga { MangaBakaId = 2703, AniListId = 1 };
            ids.Matches(sameAniListOnly).Should().BeFalse("a matching AniList id never overrides a differing MangaBaka id");
            ids.ConflictsWith(sameAniListOnly).Should().BeTrue();

            ids.Matches(new NzbDrone.Core.Manga.Manga { AniListId = 1 }).Should().BeTrue("AniList decides when it is the only shared kind");
        }

        [Test]
        public void conflicts_when_the_same_kind_of_id_differs()
        {
            var ids = ReleaseSeriesIds.From(Release(new Dictionary<string, object> { { "mangaBaka", "864" } }));
            var other = new NzbDrone.Core.Manga.Manga { MangaBakaId = 2703 };

            ids.Matches(other).Should().BeFalse();
            ids.ConflictsWith(other).Should().BeTrue();
        }

        [Test]
        public void does_not_conflict_when_no_kind_of_id_is_shared()
        {
            var ids = ReleaseSeriesIds.From(Release(new Dictionary<string, object> { { "anilist", "55" } }));
            var mangaBakaOnly = new NzbDrone.Core.Manga.Manga { MangaBakaId = 2703 };

            ids.Matches(mangaBakaOnly).Should().BeFalse();
            ids.ConflictsWith(mangaBakaOnly).Should().BeFalse("an ID only one side carries proves nothing");
        }
    }
}
