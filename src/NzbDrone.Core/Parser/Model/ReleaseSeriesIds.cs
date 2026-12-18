using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NzbDrone.Core.Parser.Model
{
    /// <summary>
    /// The series-level tracker IDs a release carries, read from the gateway's
    /// <c>externalLinks</c> map (<c>mangaBaka</c> / <c>mangaDex</c> / <c>anilist</c> /
    /// <c>myAnimeList</c>) and from its <c>ids</c> map (<c>mangadexMangaId</c>, plus the legacy
    /// <c>mangadexId</c> / <c>anilistId</c> / <c>malId</c> keys).
    ///
    /// <para>
    /// These IDs are what tells two series with the same title apart, so they are compared
    /// before any title match. Parsing is defensive: the gateway is an untrusted upstream, a
    /// malformed value is ignored and never throws.
    /// </para>
    /// </summary>
    public class ReleaseSeriesIds
    {
        public static readonly ReleaseSeriesIds None = new ReleaseSeriesIds();

        public int? MangaBakaId { get; private set; }
        public Guid? MangaDexId { get; private set; }
        public int? AniListId { get; private set; }
        public int? MalId { get; private set; }

        public bool HasAny => MangaBakaId.HasValue || MangaDexId.HasValue || AniListId.HasValue || MalId.HasValue;

        public static ReleaseSeriesIds From(ReleaseInfo release)
        {
            if (release == null || (release.ExternalLinks == null && release.Ids == null))
            {
                return None;
            }

            var links = release.ExternalLinks;
            var ids = release.Ids;

            return new ReleaseSeriesIds
            {
                MangaBakaId = ParseInt(Get(links, "mangaBaka")) ?? ParseInt(Get(ids, "mangaBakaId")),
                MangaDexId = ParseGuid(Get(links, "mangaDex")) ?? ParseGuid(Get(ids, "mangadexMangaId")) ?? ParseGuid(Get(ids, "mangadexId")),
                AniListId = ParseInt(Get(links, "anilist")) ?? ParseInt(Get(ids, "anilistId")),
                MalId = ParseInt(Get(links, "myAnimeList")) ?? ParseInt(Get(ids, "malId"))
            };
        }

        /// <summary>
        /// True when the release names the same series as <paramref name="manga"/>. The strongest
        /// kind of ID both sides carry decides (MangaBaka, then MangaDex, AniList, MyAnimeList):
        /// sources sometimes link two same-titled series to one AniList/MAL entry, so a weaker
        /// ID never overrides a stronger one that disagrees.
        /// </summary>
        public bool Matches(NzbDrone.Core.Manga.Manga manga)
        {
            return Compare(manga) == true;
        }

        /// <summary>
        /// True when the release names a different series than <paramref name="manga"/>: the
        /// strongest kind of ID both sides carry differs. IDs only one side carries prove
        /// nothing and are ignored.
        /// </summary>
        public bool ConflictsWith(NzbDrone.Core.Manga.Manga manga)
        {
            return Compare(manga) == false;
        }

        // true = same series, false = different series, null = no kind of ID on both sides.
        private bool? Compare(NzbDrone.Core.Manga.Manga manga)
        {
            if (manga == null)
            {
                return null;
            }

            if (MangaBakaId.HasValue && manga.MangaBakaId.HasValue)
            {
                return MangaBakaId == manga.MangaBakaId;
            }

            if (MangaDexId.HasValue && manga.MangaDexId.HasValue)
            {
                return MangaDexId == manga.MangaDexId;
            }

            if (AniListId.HasValue && manga.AniListId.HasValue)
            {
                return AniListId == manga.AniListId;
            }

            if (MalId.HasValue && manga.MalId.HasValue)
            {
                return MalId == manga.MalId;
            }

            return null;
        }

        public override string ToString()
        {
            var parts = new List<string>();

            if (MangaBakaId.HasValue)
            {
                parts.Add($"mangaBaka={MangaBakaId}");
            }

            if (MangaDexId.HasValue)
            {
                parts.Add($"mangaDex={MangaDexId}");
            }

            if (AniListId.HasValue)
            {
                parts.Add($"anilist={AniListId}");
            }

            if (MalId.HasValue)
            {
                parts.Add($"myAnimeList={MalId}");
            }

            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        // Case-insensitive key lookup; the value may arrive as a string or a JSON number.
        private static string Get(IDictionary<string, object> map, string key)
        {
            if (map == null)
            {
                return null;
            }

            var pair = map.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase));

            return pair.Value == null ? null : Convert.ToString(pair.Value, CultureInfo.InvariantCulture)?.Trim();
        }

        private static int? ParseInt(string value)
        {
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
                ? parsed
                : null;
        }

        private static Guid? ParseGuid(string value)
        {
            return Guid.TryParse(value, out var parsed) && parsed != Guid.Empty ? parsed : null;
        }
    }
}
