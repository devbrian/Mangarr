using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Manga;
using NzbDrone.Core.MediaFiles.MangaImport;
using NzbDrone.Core.MediaFiles.MangaImport.Specifications;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MangaImport.Specifications
{
    [TestFixture]
    public class MatchesFolderSpecificationFixture : CoreTest<MatchesFolderSpecification>
    {
        private NzbDrone.Core.Manga.Manga _first;
        private NzbDrone.Core.Manga.Manga _second;

        [SetUp]
        public void Setup()
        {
            _first = new NzbDrone.Core.Manga.Manga { Id = 864, Title = "Shaman" };
            _second = new NzbDrone.Core.Manga.Manga { Id = 2703, Title = "Shaman" };

            // Two manga share the folder's title: FindByTitle is ambiguous (null).
            Mocker.GetMock<IMangaService>()
                .Setup(s => s.FindAllByTitle("shaman"))
                .Returns(new List<NzbDrone.Core.Manga.Manga> { _first, _second });
        }

        private static LocalChapter FileFor(NzbDrone.Core.Manga.Manga manga)
        {
            return new LocalChapter
            {
                Path = @"C:\downloads\Shaman\Shaman - Chapter 1.cbz".AsOsAgnostic(),
                Manga = manga
            };
        }

        [Test]
        public void accepts_a_file_whose_manga_is_one_of_the_same_titled_candidates()
        {
            Subject.IsSatisfiedBy(FileFor(_second), null).Accepted.Should().BeTrue();
        }

        [Test]
        public void rejects_a_file_parsed_as_an_unrelated_manga_in_a_shared_title_folder()
        {
            var other = new NzbDrone.Core.Manga.Manga { Id = 1, Title = "Naruto" };

            Subject.IsSatisfiedBy(FileFor(other), null).Accepted.Should().BeFalse();
        }

        [Test]
        public void accepts_when_the_folder_matches_no_manga()
        {
            Mocker.GetMock<IMangaService>()
                .Setup(s => s.FindAllByTitle("shaman"))
                .Returns(new List<NzbDrone.Core.Manga.Manga>());

            Subject.IsSatisfiedBy(FileFor(new NzbDrone.Core.Manga.Manga { Id = 1, Title = "Naruto" }), null).Accepted.Should().BeTrue();
        }
    }
}
