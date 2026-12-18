using System.Collections.Generic;
using System.Linq;
using Dapper;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    [Category("SqliteOnly")]
    public class Migration018Fixture : MigrationTest<v1_3_dedupe_manga_title_slugs>
    {
        private static string Insert(string title, string titleSlug, int? mangaBakaId)
        {
            var slug = titleSlug == null ? "NULL" : $"'{titleSlug}'";
            var mangaBaka = mangaBakaId.HasValue ? mangaBakaId.Value.ToString() : "NULL";

            return "INSERT INTO \"Manga\" (\"Title\", \"CleanTitle\", \"Path\", \"Monitored\", \"Added\", \"TitleSlug\", \"MangaBakaId\") " +
                   $"VALUES ('{title}', 'clean', '/manga/{title}', 1, '2026-01-01 00:00:00', {slug}, {mangaBaka})";
        }

        private Dictionary<string, string> SlugsByTitle(System.Data.IDbConnection db)
        {
            return db.Query<(string Title, string TitleSlug)>("SELECT \"Title\", \"TitleSlug\" FROM \"Manga\"")
                     .ToDictionary(r => r.Title, r => r.TitleSlug);
        }

        [Test]
        public void should_keep_the_first_holder_and_suffix_later_duplicates_with_mangabaka_id()
        {
            var db = WithDapperMigrationTestDb(beforeMigration: m =>
            {
                m.Execute.Sql(Insert("Shaman A", "shaman", 52964));
                m.Execute.Sql(Insert("Shaman B", "shaman", 10651));
                m.Execute.Sql(Insert("Shaman C", "shaman", 777));
            });

            var slugs = SlugsByTitle(db);

            slugs["Shaman A"].Should().Be("shaman", "the lowest-Id holder keeps its slug so existing URLs still resolve to it");
            slugs["Shaman B"].Should().Be("shaman-10651");
            slugs["Shaman C"].Should().Be("shaman-777");
        }

        [Test]
        public void should_fill_null_and_empty_slugs()
        {
            var db = WithDapperMigrationTestDb(beforeMigration: m =>
            {
                m.Execute.Sql(Insert("Null Slug", null, 4321));
                m.Execute.Sql(Insert("Empty Slug", string.Empty, 4322));
            });

            var slugs = SlugsByTitle(db);

            slugs["Null Slug"].Should().Be("manga-4321");
            slugs["Empty Slug"].Should().Be("manga-4322");
        }

        [Test]
        public void should_fall_back_to_row_id_without_a_mangabaka_id()
        {
            var db = WithDapperMigrationTestDb(beforeMigration: m =>
            {
                m.Execute.Sql(Insert("First", "same", null));
                m.Execute.Sql(Insert("Second", "same", null));
            });

            var slugs = SlugsByTitle(db);
            var secondId = db.Query<int>("SELECT \"Id\" FROM \"Manga\" WHERE \"Title\" = 'Second'").Single();

            slugs["First"].Should().Be("same");
            slugs["Second"].Should().Be($"same-{secondId}");
        }

        [Test]
        public void should_not_collide_with_a_slug_another_manga_already_holds()
        {
            var db = WithDapperMigrationTestDb(beforeMigration: m =>
            {
                m.Execute.Sql(Insert("Original", "shaman", 1));
                m.Execute.Sql(Insert("Lookalike", "shaman-10651", 2));
                m.Execute.Sql(Insert("Duplicate", "shaman", 10651));
            });

            var slugs = SlugsByTitle(db);

            slugs["Original"].Should().Be("shaman");
            slugs["Lookalike"].Should().Be("shaman-10651");
            slugs["Duplicate"].Should().Be("shaman-10651-2");
            slugs.Values.Should().OnlyHaveUniqueItems();
        }

        [Test]
        public void should_leave_unique_slugs_untouched()
        {
            var db = WithDapperMigrationTestDb(beforeMigration: m =>
            {
                m.Execute.Sql(Insert("Berserk", "berserk", 1));
                m.Execute.Sql(Insert("Vagabond", "vagabond", 2));
            });

            var slugs = SlugsByTitle(db);

            slugs["Berserk"].Should().Be("berserk");
            slugs["Vagabond"].Should().Be("vagabond");
        }
    }
}
