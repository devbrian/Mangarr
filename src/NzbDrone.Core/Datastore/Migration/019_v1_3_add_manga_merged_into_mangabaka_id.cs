using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Adds Manga.MergedIntoMangaBakaId: set by RefreshMangaService when MangaBaka reports this
    // manga's record as merged into another one that a DIFFERENT library manga already holds
    // (the unique IX_Manga_MangaBakaId index makes an automatic repoint impossible). NULL for
    // every other manga. MergedMangaCheck reads it to surface the duplicate in Health.
    //
    // Pure additive nullable column, no seed, no index. Succeeds Migration 018.
    [Migration(19)]
    public class v1_3_add_manga_merged_into_mangabaka_id : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Manga").AddColumn("MergedIntoMangaBakaId").AsInt32().Nullable();
        }
    }
}
