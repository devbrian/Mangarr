using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Discovery;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MetadataSource.MangaBaka.Resource;
using NzbDrone.Core.Parser.Manga;

namespace NzbDrone.Core.MetadataSource.MangaBaka
{
    /// <summary>
    /// MangaBaka metadata source — Phase 41 sibling of <see cref="MangaDex.MangaDexMetadataSource"/>.
    /// Implements <see cref="IProvideMangaInfo"/> + <see cref="ISearchForNewManga"/> against
    /// <c>api.mangabaka.org</c>.
    ///
    /// <para>
    /// v1.3 DEFAULT PRIMARY per D-01a — ships with <see cref="DefaultIsPrimary"/> = true.
    /// MangaDex's <c>DefaultIsPrimary</c> is simultaneously flipped to false so a fresh DB
    /// seeds exactly ONE primary (Pitfall 1). Both providers stay visible in the Settings
    /// Add picker — neither provider overrides the deprecation flag (D-02): MangaDex
    /// remains a first-class fallback because it has a real per-chapter feed.
    /// </para>
    ///
    /// <para>
    /// NO per-chapter feed: MangaBaka exposes only a <c>total_chapters</c> count, never a
    /// chapter listing. <see cref="GetMangaInfo"/> therefore SYNTHESIZES a whole-number
    /// catalog <c>1..total_chapters</c> (D-02/D-04) — clamped at <see cref="MaxWholeCap"/>
    /// (D-05 DoS guard) since <c>total_chapters</c> is untrusted upstream. Synthesized rows
    /// carry provenance ExternalIds of the form <c>mangabaka:[id]:c[n]</c> and Monitored=true (D-06 —
    /// the refresh path does NOT re-run ChapterMonitoredService, mirroring MapChapter).
    /// </para>
    ///
    /// <para>
    /// DIRECT cross-source ids (D-03/D-08-R): MangaBaka ships <c>source.anilist.id</c>,
    /// <c>source.my_anime_list.id</c>, <c>source.kitsu.id</c>,
    /// <c>source.anime_news_network.id</c> and <c>source.shikimori.id</c> as RAW INTEGERS,
    /// plus <c>source.anime_planet.id</c> / <c>source.manga_updates.id</c> as STRINGS, so
    /// <see cref="MapManga"/> reads all seven straight into the matching
    /// <see cref="NzbDrone.Core.Manga.Manga"/> id columns — short-circuiting the Jaro-Winkler
    /// CrossSourceIdResolver and the cross-title mis-attribution it risks (T-41-XID;
    /// load-bearing for Phase-40 gateway grab attribution). MangaDexId stays null (D-03a).
    /// </para>
    ///
    /// <para>
    /// Honest UA per Phase 1 D-13/D-14 — <see cref="MangaBakaMetadataSourceSettings"/> holds
    /// <c>UserAgentOverride</c> for the interface contract but does NOT expose it via
    /// <c>[FieldDefinition]</c> (T-CONFIG-DRIFT-01 mitigation by absence).
    /// </para>
    /// </summary>
    public class MangaBakaMetadataSource : HttpMetadataSourceBase<MangaBakaMetadataSourceSettings>
    {
        // DoS expansion guard mirroring ChapterSynthesisService.MaxWholeCap (Manga/ChapterSynthesisService.cs:29).
        // total_chapters is remote-controlled (untrusted upstream); an absurd value could otherwise
        // drive an unbounded 1..N allocation. Clamp + Warn before the loop (D-05 / T-41).
        private const int MaxWholeCap = 5000;

        // Merge hops followed by a by-id lookup before giving up.
        private const int MaxMergeHops = 5;

        private MangaBakaApi _api;

        public MangaBakaMetadataSource(IHttpClient httpClient, Logger logger)
            : base(httpClient, logger)
        {
        }

        public override string Name => "MangaBaka";

        public override string DefaultSourceKey => "mangabaka";

        // D-01a: v1.3 default primary. Paired with MangaDexMetadataSource.DefaultIsPrimary => false
        // so a fresh-DB seed yields exactly one primary (Pitfall 1). Users can promote MangaDex
        // (or any other source) via MetadataSourceFactory.SetPrimary.
        public override bool DefaultIsPrimary => true;

        // Lazily-constructed API wrapper. Ctor runs before Definition is assigned by
        // ProviderFactory (per ThingiProvider contract); we cannot read Settings in our
        // own ctor. Build the wrapper on first access — Settings is populated by then.
        private MangaBakaApi Api =>
            _api ??= new MangaBakaApi(_httpClient, Settings.BaseUrl, ResolveUserAgent, SourceKey);

        // ---- Discovery browse surface (Phase 42) ----
        // Public pass-throughs to the lazy Api wrapper. MangaBakaApi is NOT DI-registered — it can
        // ONLY be reached through this provider (it needs the provider's configured
        // Settings.BaseUrl/SourceKey/UA). DiscoveryService (42-02) resolves THIS provider via
        // IEnumerable<IMetadataSource>.OfType<MangaBakaMetadataSource>() and calls these seams.
        // virtual so DiscoveryService's eligibility loop + cache can be unit-tested against a
        // mocked provider (DiscoveryServiceFixture) — MangaBakaApi is non-DI and cannot be mocked
        // directly, so this provider seam is the mock point.
        public virtual MangaBakaSearchResource Browse(DiscoveryFilter filter, int page, int limit)
            => Api.Browse(filter, page, limit);

        public virtual List<MangaBakaGenre> GetGenres() => Api.GetGenres();

        public virtual List<MangaBakaTag> GetTags() => Api.GetTags();

        public override Tuple<NzbDrone.Core.Manga.Manga, IEnumerable<NzbDrone.Core.Manga.Chapter>>
            GetMangaInfo(string sourceId)
        {
            if (!int.TryParse(sourceId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                throw new MangaNotFoundException(sourceId, $"Not a valid MangaBaka id: {sourceId}");
            }

            var record = Api.GetById(id)
                ?? throw new MangaNotFoundException(sourceId);

            // A merged or soft-deleted record still answers with HTTP 200 and a normal-looking
            // body, so the lifecycle state is the only signal that the id is dead.
            if (string.Equals(record.State, "merged", StringComparison.OrdinalIgnoreCase) &&
                record.MergedWith.HasValue &&
                record.MergedWith.Value != id)
            {
                throw new MangaMergedException(sourceId, record.MergedWith.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (string.Equals(record.State, "deleted", StringComparison.OrdinalIgnoreCase))
            {
                throw new MangaNotFoundException(sourceId, $"MangaBaka record {sourceId} was deleted");
            }

            var manga = MapManga(record);

            // No per-chapter feed exists (D-02) — synthesize a whole-number 1..total_chapters
            // catalog with provenance ExternalIds instead of reading a feed.
            var chapters = SynthesizeChapters(id, record.TotalChapters);
            return Tuple.Create(manga, chapters);
        }

        public override List<NzbDrone.Core.Manga.Manga> SearchForNewManga(string title)
        {
            // Use NormalizeForSearch (NOT Normalize) — the same tokenizing-full-text rationale
            // as MangaDexMetadataSource.SearchForNewManga (intra-word punctuation must become a
            // space rather than merging adjacent words into a non-existent token).
            var normalized = MangaTitleNormalizer.NormalizeForSearch(title);

            // Mangarr is a manga/manhwa/manhua library manager — NOT a novel reader. MangaBaka's
            // catalog mixes prose `type: "novel"` records (light/web novels) in alongside comics,
            // and they pollute both the Add picker AND the rematch/relink candidate set
            // (RefreshMangaService.TryRelinkPrimaryId searches by title through this same path).
            // Drop them at the source boundary so a novel can never be added or auto-linked.
            return Api.Search(normalized)
                .Where(record => !IsNovelType(record.Type))
                .Select(MapManga)
                .ToList();
        }

        // True when a MangaBaka `type` denotes prose fiction (excluded — Mangarr is for comics).
        // MangaBaka ships lowercase types ("manga"/"manhwa"/"manhua"/"novel"/"other"); match
        // defensively on a "novel" substring so any "light novel" / "web novel" variant is also
        // excluded, while comic types and the "other" catch-all pass through unchanged.
        private static bool IsNovelType(string type) =>
            type != null && type.ToLowerInvariant().Contains("novel");

        /// <summary>
        /// Native int-by-id lookup. The <paramref name="mangaBakaId"/> parameter NAME is
        /// legacy (the <see cref="ISearchForNewManga"/> contract slot was minted for MangaDex's
        /// GUID-string id and is reused verbatim per RESEARCH Open Q1 — we do NOT widen the
        /// interface, which has a 4-provider blast radius). For MangaBaka the behavior is a
        /// provider-defined int-by-id fetch: parse the string as an int, GetById, return the
        /// single record (empty list on MangaNotFoundException).
        /// </summary>
        public override List<NzbDrone.Core.Manga.Manga> SearchForNewMangaByMangaDexId(string mangaBakaId)
        {
            // Looking up a merged id returns the record it was merged into. Chains are followed,
            // bounded and cycle-checked; a chain that never reaches a live record yields nothing.
            var visited = new HashSet<string>();

            try
            {
                while (visited.Count <= MaxMergeHops && visited.Add(mangaBakaId))
                {
                    try
                    {
                        return new List<NzbDrone.Core.Manga.Manga> { GetMangaInfo(mangaBakaId).Item1 };
                    }
                    catch (MangaMergedException e)
                    {
                        mangaBakaId = e.MergedIntoId;
                    }
                }

                return new List<NzbDrone.Core.Manga.Manga>();
            }
            catch (MangaNotFoundException)
            {
                return new List<NzbDrone.Core.Manga.Manga>();
            }
        }

        // MangaBaka exposes no AniList/MAL reverse-lookup endpoint. Returning empty is the
        // documented capability gap (D-07) — NOT a swallowed failure. CrossSourceIdResolver
        // is NOT consulted here: MangaBaka already carries the direct ids on the record
        // (see MapManga), so the fuzzy fallback is unnecessary for this provider.
        public override List<NzbDrone.Core.Manga.Manga> SearchForNewMangaByAniListId(int aniListId)
            => new List<NzbDrone.Core.Manga.Manga>();

        public override List<NzbDrone.Core.Manga.Manga> SearchForNewMangaByMalId(int malId)
            => new List<NzbDrone.Core.Manga.Manga>();

        public override ValidationResult Test()
        {
            // MangaBaka has no /ping endpoint; use a canned search (D-09). The honest UA + the
            // mangabaka rate budget apply. No secret is ever surfaced in a failure message —
            // the Settings POCO carries no credential field.
            try
            {
                Api.Search("test");
                return new ValidationResult();
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "MangaBaka Test failed");
                return new ValidationResult(new[]
                {
                    new ValidationFailure("BaseUrl", ex.Message),
                });
            }
        }

        // ---- Mapping helpers ----

        private static NzbDrone.Core.Manga.Manga MapManga(MangaBakaSeries record)
        {
            var manga = new NzbDrone.Core.Manga.Manga
            {
                MangaBakaId = record.Id,
                Title = SelectPreferredTitle(record),
                Overview = record.Description,
                Status = record.Status,
                ContentRating = record.ContentRating,
                PublicationYear = record.Year,
                Genres = record.Genres ?? new List<string>(),
                PrimaryAuthor = record.Authors?.FirstOrDefault(),
                Artist = record.Artists?.FirstOrDefault(),
                TotalChapterCount = ParseTotalChapters(record.TotalChapters),
                AlternativeTitles = CollectAlternativeTitles(record),
                Demographic = MapDemographic(record.Genres),
            };

            // Cover: MangaBaka pre-resolves the URL (cover.raw.url) — no CDN-path assembly
            // (simpler than MangaDexMetadataSource which builds the uploads.mangadex.org URL).
            if (record.Cover?.Raw?.Url is string coverUrl && !string.IsNullOrWhiteSpace(coverUrl))
            {
                manga.Images = new List<MediaCover.MediaCover>
                {
                    new MediaCover.MediaCover(MediaCoverTypes.Poster, coverUrl),
                };
            }

            // Direct cross-source ids (D-03/D-08-R): MangaBaka ships these as RAW INTEGERS
            // (anilist/mal/kitsu/anime_news_network/shikimori) or STRINGS
            // (anime_planet/manga_updates), so read them straight in — no int.TryParse on a
            // string (the MangaDex Pitfall 7 path), and short-circuiting CrossSourceIdResolver
            // entirely (T-41-XID). A null source block or sub-ref leaves the column null (no NRE).
            // MangaDexId stays null (D-03a): a MangaBaka-sourced manga is not a MangaDex record.
            // quick-260608-l2e added the five direct ids below alongside the original AniList/MAL.
            if (record.Source?.AniList?.Id is int aniListId)
            {
                manga.AniListId = aniListId;
            }

            if (record.Source?.MyAnimeList?.Id is int malId)
            {
                manga.MalId = malId;
            }

            if (record.Source?.Kitsu?.Id is int kitsuId)
            {
                manga.KitsuId = kitsuId;
            }

            if (record.Source?.AnimeNewsNetwork?.Id is int annId)
            {
                manga.AnimeNewsNetworkId = annId;
            }

            if (record.Source?.Shikimori?.Id is int shikimoriId)
            {
                manga.ShikimoriId = shikimoriId;
            }

            // String ids (slug / base36 token): assign only when non-null/whitespace.
            if (!string.IsNullOrWhiteSpace(record.Source?.AnimePlanet?.Id))
            {
                manga.AnimePlanetId = record.Source.AnimePlanet.Id;
            }

            if (!string.IsNullOrWhiteSpace(record.Source?.MangaUpdates?.Id))
            {
                manga.MangaUpdatesId = record.Source.MangaUpdates.Id;
            }

            return manga;
        }

        // MangaBaka ships the publication demographic INSIDE the flat `genres` array
        // (e.g. ["action","adventure","shounen"]) rather than as a dedicated field —
        // there is no `publicationDemographic` peer like MangaDex's. Scan the genres for
        // the first demographic term and map it to the MangaDemographic enum so the
        // DemographicSpecification auto-tagging path works for MangaBaka-sourced manga
        // (parity with MangaDexMetadataSource.MapDemographic). Both common romanizations
        // are accepted (shounen/shonen, shoujo/shojo). Returns null when no demographic
        // term is present (the "not categorized" sentinel — Manga.Demographic is nullable).
        private static NzbDrone.Core.Manga.MangaDemographic? MapDemographic(List<string> genres)
        {
            if (genres == null)
            {
                return null;
            }

            foreach (var genre in genres)
            {
                switch (genre?.Trim().ToLowerInvariant())
                {
                    case "shounen":
                    case "shonen":
                        return NzbDrone.Core.Manga.MangaDemographic.Shonen;
                    case "shoujo":
                    case "shojo":
                        return NzbDrone.Core.Manga.MangaDemographic.Shojo;
                    case "seinen":
                        return NzbDrone.Core.Manga.MangaDemographic.Seinen;
                    case "josei":
                        return NzbDrone.Core.Manga.MangaDemographic.Josei;
                }
            }

            return null;
        }

        // Clone of MangaDexMetadataSource.ParseLastChapterCount (D-04): total_chapters is a
        // JSON STRING (Pitfall 2) that Newtonsoft cannot coerce to int? (e.g. "1.2"
        // half-chapters, or empty). Parse defensively via decimal.TryParse(InvariantCulture)
        // + Math.Truncate; null on null/empty/non-integer.
        private static int? ParseTotalChapters(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
                ? (int?)Math.Truncate(v)
                : null;
        }

        // Synthesize a whole-number 1..total_chapters catalog (D-02 — MangaBaka has no
        // per-chapter feed). null/empty/"0"/non-integer → empty (D-04). Clamp at MaxWholeCap
        // with a Warn (D-05). Row field shape mirrors MangaDexMetadataSource.MapChapter
        // (D-06): provenance ExternalId, Monitored=true (refresh path does NOT re-run the
        // monitor policy layer), null Title/VolumeNumber/FirstReleaseDate, Regular type.
        private IEnumerable<NzbDrone.Core.Manga.Chapter> SynthesizeChapters(int mangaBakaId, string totalChaptersRaw)
        {
            var parsed = ParseTotalChapters(totalChaptersRaw);
            if (parsed is not int n || n <= 0)
            {
                return Enumerable.Empty<NzbDrone.Core.Manga.Chapter>();
            }

            if (n > MaxWholeCap)
            {
                _logger.Warn(
                    "MangaBaka chapter synthesis for id={0} capped {1} to {2} (DoS guard).",
                    mangaBakaId,
                    n,
                    MaxWholeCap);
                n = MaxWholeCap;
            }

            var chapters = new List<NzbDrone.Core.Manga.Chapter>(n);
            for (var i = 1; i <= n; i++)
            {
                chapters.Add(new NzbDrone.Core.Manga.Chapter
                {
                    ChapterNumber = i,
                    ExternalId = $"mangabaka:{mangaBakaId}:c{i}",
                    Title = null,
                    VolumeNumber = null,
                    FirstReleaseDate = null,
                    ChapterType = ChapterType.Regular,
                    Monitored = true,
                });
            }

            return chapters;
        }

        // Pick the best display title for an English-facing UI. MangaBaka's top-level `title`
        // is NOT reliably the English title — for non-Latin works it is a romanization (e.g.
        // "Ichyeojin Deulpan" for 잊혀진 들판), and the recognizable English title users search
        // for ("The Forgotten Field") lives in the `titles[]` array as the language=="en",
        // is_primary==true entry. So prefer that first; only then fall back to the canonical
        // `title` → romanized → native → first secondary chain. Without this, a relink/refresh
        // to such a record displays the romanization in the library (the bug this fixes).
        private static string SelectPreferredTitle(MangaBakaSeries record)
        {
            var englishPrimary = PreferredEnglishTitle(record.Titles);
            if (!string.IsNullOrWhiteSpace(englishPrimary))
            {
                return englishPrimary;
            }

            if (!string.IsNullOrWhiteSpace(record.Title))
            {
                return record.Title;
            }

            if (!string.IsNullOrWhiteSpace(record.RomanizedTitle))
            {
                return record.RomanizedTitle;
            }

            if (!string.IsNullOrWhiteSpace(record.NativeTitle))
            {
                return record.NativeTitle;
            }

            if (record.SecondaryTitles != null)
            {
                var firstNonEmpty = record.SecondaryTitles.Values
                    .Where(list => list != null)
                    .SelectMany(list => list)
                    .Select(entry => entry?.Title)
                    .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                if (firstNonEmpty != null)
                {
                    return firstNonEmpty;
                }
            }

            return null;
        }

        // The language=="en", is_primary==true title from the titles[] array — the recognizable
        // English title for a work whose canonical `title` is a romanization. Match `language`
        // by an "en" prefix (case-insensitive) so "en"/"en-US" qualify while the romanization
        // tag "ko-Latn" does NOT. Only an is_primary English entry is preferred; a non-primary
        // English alias (e.g. a poor alternate romanization) is intentionally skipped so we fall
        // through to the canonical title rather than display something worse. Returns null when
        // no primary English title exists.
        private static string PreferredEnglishTitle(List<MangaBakaTitleEntry> titles)
        {
            if (titles == null)
            {
                return null;
            }

            return titles
                .Where(t => t != null
                            && t.IsPrimary
                            && !string.IsNullOrWhiteSpace(t.Title)
                            && t.Language != null
                            && t.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Title)
                .FirstOrDefault();
        }

        // GH #118 analog (mirror of MangaDexMetadataSource.CollectAlternativeTitles): harvest
        // every title string MangaBaka carries (title / native_title / romanized_title /
        // titles[] entries / secondary_titles values), pre-normalized via
        // MangaTitleNormalizer.Normalize at write-time so MangaParsingService.GetManga Strategy 2
        // can do an exact canonical match against indexer-feed release titles.
        private static List<string> CollectAlternativeTitles(MangaBakaSeries record)
        {
            var collected = new List<string>();

            AddNormalized(collected, record.Title);
            AddNormalized(collected, record.NativeTitle);
            AddNormalized(collected, record.RomanizedTitle);

            // titles[] now carries real title strings (one per language/romanization) — harvest
            // them all so e.g. the English "The Forgotten Field" is a matchable alias even when
            // the canonical title is the romanization.
            if (record.Titles != null)
            {
                foreach (var entry in record.Titles)
                {
                    AddNormalized(collected, entry?.Title);
                }
            }

            if (record.SecondaryTitles != null)
            {
                foreach (var entry in record.SecondaryTitles.Values
                             .Where(list => list != null)
                             .SelectMany(list => list))
                {
                    AddNormalized(collected, entry?.Title);
                }
            }

            return collected.Distinct().ToList();
        }

        private static void AddNormalized(List<string> bucket, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var normalized = MangaTitleNormalizer.Normalize(raw);

            // Drop junk placeholders (debug alt-title-collision-guard, 2026-06-19) so they
            // never enter AlternativeTitles and become a cross-title resolution key;
            // IsJunkPlaceholder also covers the empty/whitespace case checked previously.
            if (!MangaTitleNormalizer.IsJunkPlaceholder(normalized))
            {
                bucket.Add(normalized);
            }
        }
    }
}
