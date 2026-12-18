using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.HealthCheck.Checks;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Manga;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.HealthCheck.Checks
{
    [TestFixture]
    public class MergedMangaCheckFixture : CoreTest<MergedMangaCheck>
    {
        private Dictionary<string, object> _tokens;

        [SetUp]
        public void SetUp()
        {
            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
                  .Callback<string, Dictionary<string, object>>((_, tokens) => _tokens = tokens)
                  .Returns("Some Warning Message");
        }

        private void GivenManga(params Manga.Manga[] manga)
        {
            Mocker.GetMock<IMangaService>().Setup(s => s.GetAllManga()).Returns(new List<Manga.Manga>(manga));
        }

        [Test]
        public void should_be_ok_when_no_manga_is_flagged()
        {
            GivenManga(new Manga.Manga { Id = 1, Title = "A", MangaBakaId = 1 });

            Subject.Check().ShouldBeOk();
        }

        [Test]
        public void should_warn_when_merge_target_is_held_by_another_manga()
        {
            GivenManga(
                new Manga.Manga { Id = 1, Title = "Method Actor", MangaBakaId = 591177, MergedIntoMangaBakaId = 927 },
                new Manga.Manga { Id = 2, Title = "Daetteum", MangaBakaId = 927 });

            var result = Subject.Check();

            result.ShouldBeWarning();
            result.Reason.Should().Be(HealthCheckReason.MergedMangaDuplicate);
            _tokens["series"].Should().Be("Method Actor (MangaBaka 591177) is now Daetteum (MangaBaka 927)");
        }

        [Test]
        public void should_be_ok_when_merge_target_is_no_longer_in_the_library()
        {
            GivenManga(new Manga.Manga { Id = 1, Title = "Method Actor", MangaBakaId = 591177, MergedIntoMangaBakaId = 927 });

            Subject.Check().ShouldBeOk();
        }
    }
}
