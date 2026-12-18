using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Manga;
using NzbDrone.Core.Manga.Events;

namespace NzbDrone.Core.HealthCheck.Checks
{
    // Warns about library manga whose MangaBaka record was merged into a record that another
    // library manga already holds. RefreshMangaService flags them (Manga.MergedIntoMangaBakaId)
    // instead of repointing or deleting them, so the user has to pick which copy to keep.
    // A flag whose target is no longer in the library is ignored: the next refresh repoints
    // that manga and clears the flag.
    [CheckOn(typeof(MangaDeletedEvent))]
    [CheckOn(typeof(MangaRefreshCompleteEvent))]
    public class MergedMangaCheck : HealthCheckBase
    {
        private readonly IMangaService _mangaService;

        public MergedMangaCheck(IMangaService mangaService, ILocalizationService localizationService)
            : base(localizationService)
        {
            _mangaService = mangaService;
        }

        public override HealthCheck Check()
        {
            var allManga = _mangaService.GetAllManga();

            var byMangaBakaId = allManga
                .Where(m => m.MangaBakaId.HasValue)
                .GroupBy(m => m.MangaBakaId.Value)
                .ToDictionary(g => g.Key, g => g.First());

            var duplicates = allManga
                .Where(m => m.MergedIntoMangaBakaId.HasValue &&
                            byMangaBakaId.TryGetValue(m.MergedIntoMangaBakaId.Value, out var owner) &&
                            owner.Id != m.Id)
                .Select(m => $"{m.Title} (MangaBaka {m.MangaBakaId}) is now {byMangaBakaId[m.MergedIntoMangaBakaId.Value].Title} (MangaBaka {m.MergedIntoMangaBakaId})")
                .ToList();

            if (duplicates.Empty())
            {
                return new HealthCheck(GetType());
            }

            return new HealthCheck(GetType(),
                HealthCheckResult.Warning,
                HealthCheckReason.MergedMangaDuplicate,
                _localizationService.GetLocalizedString("MergedMangaDuplicateHealthCheckMessage", new Dictionary<string, object>
                {
                    { "series", duplicates.Join("; ") }
                }),
                "#manga-merged-at-source");
        }
    }
}
