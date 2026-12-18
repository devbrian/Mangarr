using FluentValidation;
using FluentValidation.Results;
using NzbDrone.Core.Validation.Paths;

namespace NzbDrone.Core.Manga
{
    // Mirrors NzbDrone.Core.Tv.AddSeriesValidator (FluentValidation aggregator) per Phase 8
    // audit gap-single (no-sibling/AddSeriesValidator.md). Composes the path-level rules into
    // one validator the AddMangaService will invoke before persistence.
    //
    // Wired: RootFolderValidator, MangaPathValidator (a folder owned by another manga is
    // rejected) and MangaTitleSlugValidator (a URL slug owned by another manga is rejected).
    // AddMangaService already disambiguates the folder it computes and the slug it derives, so
    // these fire only for a path the caller supplied explicitly or a slug that still collides.
    // Not wired: MangaAncestorValidator, MangaExistsValidator.
    public interface IAddMangaValidator
    {
        ValidationResult Validate(Manga instance);
    }

    public class AddMangaValidator : AbstractValidator<Manga>, IAddMangaValidator
    {
        public AddMangaValidator(RootFolderValidator rootFolderValidator,
                                 MangaPathValidator mangaPathValidator,
                                 MangaTitleSlugValidator mangaTitleSlugValidator)
        {
            RuleFor(c => c.Path).Cascade(CascadeMode.Stop)
                .IsValidPath()
                .SetValidator(rootFolderValidator)
                .SetValidator(mangaPathValidator);

            RuleFor(c => c.TitleSlug).SetValidator(mangaTitleSlugValidator);
        }
    }
}
