using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FluentValidation.Results;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Validation.Paths;

namespace NzbDrone.Core.Manga
{
    // Shared rules for "two manga must not own the same folder". Different manga routinely
    // share a title, so a title-only folder format can resolve two of them to one folder, where
    // their chapter files would overwrite each other. Used by the add path (AddMangaService),
    // the bulk editor (MangaService.UpdateManga(List, bool)) and the single edit (MangaController).
    public static class MangaPathCollision
    {
        // "MangaBakaId-123" — the label inside the "[...]" group of the default MangaFolderFormat,
        // appended to a computed folder that is already taken. Null when the manga has no source id.
        public static string IdLabel(Manga manga)
        {
            if (manga.MangaBakaId.HasValue)
            {
                return $"MangaBakaId-{manga.MangaBakaId.Value.ToString(CultureInfo.InvariantCulture)}";
            }

            if (manga.MangaDexId.HasValue)
            {
                return $"MangaDexId-{manga.MangaDexId.Value}";
            }

            if (manga.AniListId.HasValue)
            {
                return $"AniListId-{manga.AniListId.Value.ToString(CultureInfo.InvariantCulture)}";
            }

            if (manga.MalId.HasValue)
            {
                return $"MalId-{manga.MalId.Value.ToString(CultureInfo.InvariantCulture)}";
            }

            return null;
        }

        // True when a manga other than `mangaId` already has `path`. Invalid paths never match.
        public static bool IsOwnedByAnother(string path, int mangaId, IEnumerable<KeyValuePair<int, string>> mangaPaths)
        {
            if (path.IsNullOrWhiteSpace() || !path.IsPathValid(PathValidationType.CurrentOs) || mangaPaths == null)
            {
                return false;
            }

            return mangaPaths.Any(p => p.Key != mangaId &&
                                       p.Value.IsNotNullOrWhiteSpace() &&
                                       p.Value.IsPathValid(PathValidationType.CurrentOs) &&
                                       p.Value.PathEquals(path));
        }

        public static bool IsSamePath(string left, string right)
        {
            if (left.IsNullOrWhiteSpace() || right.IsNullOrWhiteSpace())
            {
                return left.IsNullOrWhiteSpace() && right.IsNullOrWhiteSpace();
            }

            if (left.IsPathValid(PathValidationType.CurrentOs) && right.IsPathValid(PathValidationType.CurrentOs))
            {
                return left.PathEquals(right);
            }

            return left == right;
        }

        // Same message and error code as MangaPathValidator, so every entry point reports a
        // taken folder identically.
        public static ValidationFailure Failure(string path)
        {
            return new ValidationFailure(nameof(Manga.Path), $"Path '{path}' is already configured for another manga", path)
            {
                ErrorCode = nameof(MangaPathValidator)
            };
        }
    }
}
