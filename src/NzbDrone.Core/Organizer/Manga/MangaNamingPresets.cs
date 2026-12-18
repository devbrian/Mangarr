using System.Collections.Generic;

namespace NzbDrone.Core.Organizer.Manga
{
    // Sonarr divergence: NEW per Phase 5 D-16 — see DIVERGENCE.md.
    // Reader-compat preset templates web-verified per 05-RESEARCH.md Pattern 5 (Komga: Komga
    // docs + GitHub discussion #1295; Kavita: parser tests `c003`, `Ch. 0001`, `025.5`;
    // ComicRack: legacy `#NNN` issue marker convention).
    // Default = Komga per D-16 (most widely deployed *arr-stack-pairing reader).
    // Phase 8 cleanup: collapse Organizer/Manga into canonical Organizer/ namespace when Tv/ deletes.
    public sealed record MangaNamingPreset(
        string Name,
        string StandardChapterFormat,
        string MangaFolderFormat,
        string Description);

    public static class MangaNamingPresets
    {
        // Title alone is not unique — different manga routinely share a title — so the default
        // folder carries the MangaBaka id. The id group is dropped for a manga that has no
        // MangaBaka id (see MangaFileNameBuilder.EmptyIdGroupRegex).
        public const string DefaultMangaFolderFormat = "{Manga.Title} [MangaBakaId-{MangaBakaId}]";

        // Chapter templates locked per 05-RESEARCH.md Pattern 5 — DO NOT change them without revisiting Phase 5 discuss-phase signoff.
        // The folder template is shared by every preset (DefaultMangaFolderFormat).
        public static readonly IReadOnlyList<MangaNamingPreset> All = new[]
        {
            new MangaNamingPreset(
                Name: "Komga",
                StandardChapterFormat: "{Manga.Title} - Chapter {Chapter.Number:000}",
                MangaFolderFormat: DefaultMangaFolderFormat,
                Description: "Komga default — flat manga folders; series-folder + chapter-file naming. Reader scans 1 level deep into manga folders. 3-digit padding handles up to 999 chapters cleanly."),

            new MangaNamingPreset(
                Name: "Kavita",
                StandardChapterFormat: "{Manga.Title} Ch.{Chapter.Number:0000}",
                MangaFolderFormat: DefaultMangaFolderFormat,
                Description: "Kavita default — uses 'Ch.NNNN' marker (4-digit padding); flat manga folders. Kavita parser explicitly tested against this shape."),

            new MangaNamingPreset(
                Name: "ComicRack",
                StandardChapterFormat: "{Manga.Title} #{Chapter.Number:000}",
                MangaFolderFormat: DefaultMangaFolderFormat,
                Description: "ComicRack legacy convention — '#NNN' issue marker; flat manga folders. 3-digit padding aligns with Komga template for consistency."),

            new MangaNamingPreset(
                Name: "Custom",
                StandardChapterFormat: "{Manga.Title} - Chapter {Chapter.Number:000}",
                MangaFolderFormat: DefaultMangaFolderFormat,
                Description: "Starting point for custom templates. Edit fields freely.")
        };

        public static MangaNamingPreset Default => All[0];   // Komga per Phase 5 D-16
    }
}
