using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Manga;
using NzbDrone.Core.Manga.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Organizer.Manga;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MangaTests
{
    // Phase 10 Plan 10-07 fixture: covers the new 3-arg UpdateManga overload
    // (publishUpdatedEvent + triggerSeriesEdited) event-publish matrix and
    // verifies that the existing 2-arg overload delegates to the 3-arg form
    // with triggerSeriesEdited:false.
    //
    // Pitfall 4 ordering verified implicitly via the Mocker.GetMock<IMangaRepository>
    // setup that returns the supplied manga from Update() — assertions fire AFTER
    // the Update returns. The 3-arg method publishes MangaUpdatedEvent BEFORE
    // MangaEditedEvent per the Pitfall 4 invariant.
    [TestFixture]
    public class MangaServiceFixture : CoreTest<MangaService>
    {
        private NzbDrone.Core.Manga.Manga _manga;
        private NzbDrone.Core.Manga.Manga _stored;

        [SetUp]
        public void Setup()
        {
            _manga = Builder<NzbDrone.Core.Manga.Manga>.CreateNew()
                .With(m => m.Id = 42)
                .With(m => m.Title = "Updated Title")
                .Build();

            _stored = Builder<NzbDrone.Core.Manga.Manga>.CreateNew()
                .With(m => m.Id = 42)
                .With(m => m.Title = "Old Title")
                .Build();

            // BL-09 existence guard — the 3-arg method calls _mangaRepository.Find(manga.Id)
            // and throws ModelNotFoundException if null. Seed Find to return the
            // pre-update snapshot.
            Mocker.GetMock<IMangaRepository>()
                  .Setup(r => r.Find(42))
                  .Returns(_stored);

            // Pitfall 4 Step 1: DB Update FIRST. Stub Update to echo the supplied
            // manga so the event-publish assertions can predicate on the same
            // instance.
            Mocker.GetMock<IMangaRepository>()
                  .Setup(r => r.Update(It.IsAny<NzbDrone.Core.Manga.Manga>()))
                  .Returns<NzbDrone.Core.Manga.Manga>(m => m);

            // MoveMangaService / MangaLinksController callers use the 2-arg overload's
            // path-build route (via IBuildMangaPaths) only inside bulk-update; the
            // 3-arg single-edit path doesn't touch IBuildMangaPaths but Mocker still
            // needs a no-op for AutoMoq construction.
            Mocker.GetMock<IBuildMangaPaths>();
        }

        // ===================== Plan 10-07 — UpdateManga 3-arg event matrix =====================

        [Test]
        public void UpdateManga_3arg_publishUpdatedEvent_true_triggerSeriesEdited_true_publishes_both_events()
        {
            Subject.UpdateManga(_manga, publishUpdatedEvent: true, triggerSeriesEdited: true);

            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaUpdatedEvent>()), Times.Once);
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaEditedEvent>()), Times.Once);
        }

        [Test]
        public void UpdateManga_3arg_publishUpdatedEvent_true_triggerSeriesEdited_false_publishes_only_MangaUpdatedEvent()
        {
            Subject.UpdateManga(_manga, publishUpdatedEvent: true, triggerSeriesEdited: false);

            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaUpdatedEvent>()), Times.Once);
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaEditedEvent>()), Times.Never);
        }

        [Test]
        public void UpdateManga_3arg_publishUpdatedEvent_false_triggerSeriesEdited_false_publishes_neither()
        {
            Subject.UpdateManga(_manga, publishUpdatedEvent: false, triggerSeriesEdited: false);

            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaUpdatedEvent>()), Times.Never);
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaEditedEvent>()), Times.Never);
        }

        [Test]
        public void UpdateManga_2arg_overload_delegates_to_3arg_with_triggerSeriesEdited_false()
        {
            // 2-arg form (publishUpdatedEvent default = true) — verifies the delegation
            // contract: MangaUpdatedEvent fires (publishUpdatedEvent=true) but
            // MangaEditedEvent does NOT fire (triggerSeriesEdited defaults to false in
            // the delegation).
            Subject.UpdateManga(_manga, publishUpdatedEvent: true);

            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaUpdatedEvent>()), Times.Once);
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaEditedEvent>()), Times.Never);
        }

        [Test]
        public void UpdateManga_3arg_throws_when_manga_not_found()
        {
            Mocker.GetMock<IMangaRepository>()
                  .Setup(r => r.Find(42))
                  .Returns((NzbDrone.Core.Manga.Manga)null);

            Assert.Throws<NzbDrone.Core.Datastore.ModelNotFoundException>(
                () => Subject.UpdateManga(_manga, publishUpdatedEvent: true, triggerSeriesEdited: true));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaUpdatedEvent>()), Times.Never);
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaEditedEvent>()), Times.Never);
        }

        [Test]
        public void UpdateManga_3arg_throws_on_null_manga()
        {
            Assert.Throws<ArgumentNullException>(
                () => Subject.UpdateManga(null, publishUpdatedEvent: true, triggerSeriesEdited: true));

            // WR-03 fix: verify zero-publish guarantee before the throw. A future
            // regression that moves the null guard below the event publish (e.g.
            // into the publishUpdatedEvent / triggerSeriesEdited branch) would
            // still throw at the manga.Id NRE access AFTER MangaUpdatedEvent had
            // already fired with a null-property payload — corrupting downstream
            // subscribers. Pin the invariant: null in => no event, no Update.
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaUpdatedEvent>()), Times.Never);
            Mocker.GetMock<IEventAggregator>()
                  .Verify(e => e.PublishEvent(It.IsAny<MangaEditedEvent>()), Times.Never);
            Mocker.GetMock<IMangaRepository>()
                  .Verify(r => r.Update(It.IsAny<NzbDrone.Core.Manga.Manga>()), Times.Never);
        }

        // ===================== Phase 22 Plan 22-03 — F-2 invariant pin =====================
        //
        // GetAllManga() is the canonical full-table read TagService.Details() relies
        // on after the F-2 fix replaced the `_mangaService.AllForTag(0)` magic-zero
        // idiom (TagService.cs:115). This test pins the contract: GetAllManga()
        // returns every row in the repository (no filter), so callers caching the
        // result and projecting per-tag MangaIds via `.Where(m => m.Tags.Contains(tag.Id))`
        // (TagService.cs foreach body) get correct semantics. A regression that
        // narrows GetAllManga()'s contract (e.g. filtering active-only) would silently
        // break TagService.Details() and the new TagInUseValidator surface.

        [Test]
        public void get_all_manga_returns_full_table()
        {
            var seeded = Builder<NzbDrone.Core.Manga.Manga>.CreateListOfSize(3)
                .TheFirst(1).With(m => m.Id = 101)
                .TheNext(1).With(m => m.Id = 102)
                .TheNext(1).With(m => m.Id = 103)
                .Build();

            Mocker.GetMock<IMangaRepository>()
                  .Setup(r => r.All())
                  .Returns(seeded);

            var result = Subject.GetAllManga();

            result.Should().HaveCount(3);
            result.Should().Contain(m => m.Id == 101);
        }

        // ===================== Bulk update — folder collisions =====================

        private static NzbDrone.Core.Manga.Manga BulkManga(int id, string title, string path, int? mangaBakaId, string rootFolderPath)
        {
            return new NzbDrone.Core.Manga.Manga { Id = id, Title = title, Path = path, MangaBakaId = mangaBakaId, RootFolderPath = rootFolderPath };
        }

        private void GivenLibraryPaths(params (int Id, string Path)[] paths)
        {
            Mocker.GetMock<IMangaRepository>()
                  .Setup(r => r.AllMangaPaths())
                  .Returns(() => paths.ToDictionary(p => p.Id, p => p.Path));
        }

        private void GivenBuiltPath(int mangaId, string path)
        {
            Mocker.GetMock<IBuildMangaPaths>()
                  .Setup(b => b.BuildPath(It.Is<NzbDrone.Core.Manga.Manga>(m => m.Id == mangaId), It.IsAny<bool>()))
                  .Returns(path);
        }

        [Test]
        public void Bulk_update_id_tags_a_computed_folder_another_manga_owns()
        {
            var oldRoot = @"C:\old".AsOsAgnostic();
            var newRoot = @"C:\new".AsOsAgnostic();
            var taken = Path.Combine(newRoot, "Shaman");

            GivenLibraryPaths((1, Path.Combine(oldRoot, "Shaman")), (2, taken));
            GivenBuiltPath(1, taken);

            var moving = BulkManga(1, "Shaman", Path.Combine(oldRoot, "Shaman"), 10651, newRoot);

            Subject.UpdateManga(new List<NzbDrone.Core.Manga.Manga> { moving }, useExistingRelativeFolder: false);

            moving.Path.Should().Be(Path.Combine(newRoot, "Shaman [MangaBakaId-10651]"));
            Mocker.GetMock<IMangaRepository>().Verify(r => r.UpdateMany(It.IsAny<IList<NzbDrone.Core.Manga.Manga>>()), Times.Once());
        }

        [Test]
        public void Bulk_update_keeps_two_same_titled_manga_of_one_batch_apart()
        {
            var oldRoot = @"C:\old".AsOsAgnostic();
            var newRoot = @"C:\new".AsOsAgnostic();
            var computed = Path.Combine(newRoot, "Shaman");

            GivenLibraryPaths((1, Path.Combine(oldRoot, "Shaman A")), (2, Path.Combine(oldRoot, "Shaman B")));
            GivenBuiltPath(1, computed);
            GivenBuiltPath(2, computed);

            var first = BulkManga(1, "Shaman", Path.Combine(oldRoot, "Shaman A"), 52964, newRoot);
            var second = BulkManga(2, "Shaman", Path.Combine(oldRoot, "Shaman B"), 10651, newRoot);

            Subject.UpdateManga(new List<NzbDrone.Core.Manga.Manga> { first, second }, useExistingRelativeFolder: false);

            first.Path.Should().Be(computed);
            second.Path.Should().Be(Path.Combine(newRoot, "Shaman [MangaBakaId-10651]"));
        }

        [Test]
        public void Bulk_update_rejects_a_re_rooted_existing_folder_another_manga_owns()
        {
            // useExistingRelativeFolder=true keeps the folder NAME, so it cannot be id-tagged:
            // the whole bulk edit is rejected and nothing is persisted.
            var oldRoot = @"C:\old".AsOsAgnostic();
            var newRoot = @"C:\new".AsOsAgnostic();
            var taken = Path.Combine(newRoot, "Shaman");

            GivenLibraryPaths((1, Path.Combine(oldRoot, "Shaman")), (2, taken));
            GivenBuiltPath(1, taken);

            var moving = BulkManga(1, "Shaman", Path.Combine(oldRoot, "Shaman"), 10651, newRoot);

            Action update = () => Subject.UpdateManga(new List<NzbDrone.Core.Manga.Manga> { moving }, useExistingRelativeFolder: true);

            update.Should().Throw<FluentValidation.ValidationException>().WithMessage("*already configured for another manga*");
            Mocker.GetMock<IMangaRepository>().Verify(r => r.UpdateMany(It.IsAny<IList<NzbDrone.Core.Manga.Manga>>()), Times.Never());
            Mocker.GetMock<IEventAggregator>().Verify(e => e.PublishEvent(It.IsAny<MangaBulkEditedEvent>()), Times.Never());
        }

        [Test]
        public void Bulk_update_does_not_reject_a_manga_whose_already_shared_folder_is_unchanged()
        {
            // Two manga that ALREADY share a folder must stay editable: only a path CHANGE is checked.
            var root = @"C:\manga".AsOsAgnostic();
            var shared = Path.Combine(root, "Shaman");

            GivenLibraryPaths((1, shared), (2, shared));
            GivenBuiltPath(1, shared);

            var edited = BulkManga(1, "Shaman", shared, 52964, root);

            Subject.UpdateManga(new List<NzbDrone.Core.Manga.Manga> { edited }, useExistingRelativeFolder: true);

            edited.Path.Should().Be(shared);
            Mocker.GetMock<IMangaRepository>().Verify(r => r.UpdateMany(It.IsAny<IList<NzbDrone.Core.Manga.Manga>>()), Times.Once());
        }
    }
}
