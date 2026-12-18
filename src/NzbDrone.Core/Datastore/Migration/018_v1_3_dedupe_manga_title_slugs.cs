using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    // Repairs Manga.TitleSlug values that cannot work as the /manga/:titleSlug route key.
    //
    // WHY: until this change AddMangaService derived the slug from the title alone
    // (Title.ToUrlSlug()), so (a) two different manga with the same title got the same slug —
    // only one of them was reachable by URL — and (b) a title with no Latin letters or digits
    // got an empty slug. AddMangaService now appends the source id in both cases; this migration
    // applies the same rule to rows that were added before it.
    //
    // RULE (matches AddMangaService.AddReservations.MakeUniqueSlug): the lowest-Id row of each
    // duplicate group keeps its slug, so existing bookmarks keep resolving to the same manga.
    // Every other row, and every row with a NULL/empty slug, becomes "<slug>-<MangaBakaId>"
    // ("manga-<MangaBakaId>" when the slug was empty), falling back to the row Id when the manga
    // has no MangaBakaId, with a "-2", "-3", ... counter if that is somehow taken too.
    //
    // No UNIQUE index is added: uniqueness stays app-level (AddMangaService + AddMangaValidator's
    // MangaTitleSlugValidator), as it is for Path.
    //
    // Runs in C# (not a single UPDATE) so the result is guaranteed collision-free against every
    // other slug in the table. Sequential post-baseline migration; succeeds Migration 017.
    [Migration(18)]
    public class v1_3_dedupe_manga_title_slugs : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Execute.WithConnection((connection, transaction) =>
            {
                var rows = new List<(int Id, string TitleSlug, int? MangaBakaId)>();

                using (var selectCmd = connection.CreateCommand())
                {
                    selectCmd.Transaction = transaction;
                    selectCmd.CommandText = @"SELECT ""Id"", ""TitleSlug"", ""MangaBakaId"" FROM ""Manga"" ORDER BY ""Id""";

                    using var reader = selectCmd.ExecuteReader();
                    while (reader.Read())
                    {
                        rows.Add((
                            Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture),
                            reader.IsDBNull(1) ? null : reader.GetString(1),
                            reader.IsDBNull(2) ? null : Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture)));
                    }
                }

                // Pass 1: the first (lowest-Id) holder of each non-empty slug keeps it.
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var needsNewSlug = new List<(int Id, string TitleSlug, int? MangaBakaId)>();

                foreach (var row in rows)
                {
                    if (string.IsNullOrWhiteSpace(row.TitleSlug) || !taken.Add(row.TitleSlug))
                    {
                        needsNewSlug.Add(row);
                    }
                }

                // Pass 2: give every remaining row a slug nothing else holds.
                foreach (var row in needsNewSlug)
                {
                    var stem = string.IsNullOrWhiteSpace(row.TitleSlug) ? "manga" : row.TitleSlug;
                    var suffix = (row.MangaBakaId ?? row.Id).ToString(CultureInfo.InvariantCulture);
                    var candidate = $"{stem}-{suffix}";

                    for (var i = 2; !taken.Add(candidate); i++)
                    {
                        candidate = $"{stem}-{suffix}-{i.ToString(CultureInfo.InvariantCulture)}";
                    }

                    using var updateCmd = connection.CreateCommand();
                    updateCmd.Transaction = transaction;
                    updateCmd.CommandText = @"UPDATE ""Manga"" SET ""TitleSlug"" = @slug WHERE ""Id"" = @id";

                    var slugParam = updateCmd.CreateParameter();
                    slugParam.ParameterName = "@slug";
                    slugParam.DbType = DbType.String;
                    slugParam.Value = candidate;
                    updateCmd.Parameters.Add(slugParam);

                    var idParam = updateCmd.CreateParameter();
                    idParam.ParameterName = "@id";
                    idParam.DbType = DbType.Int32;
                    idParam.Value = row.Id;
                    updateCmd.Parameters.Add(idParam);

                    updateCmd.ExecuteNonQuery();
                }
            });
        }
    }
}
