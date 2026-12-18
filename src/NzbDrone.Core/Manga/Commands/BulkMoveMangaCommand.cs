using System;
using System.Collections.Generic;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Manga.Commands
{
    public class BulkMoveMangaCommand : Command
    {
        public List<BulkMoveManga> Manga { get; set; }
        public string DestinationRootFolder { get; set; }

        public override bool SendUpdatesToClient => true;
        public override bool RequiresDiskAccess => true;
    }

    public class BulkMoveManga : IEquatable<BulkMoveManga>
    {
        public int MangaId { get; set; }
        public string SourcePath { get; set; }

        // The folder MangaService.UpdateManga resolved for this manga (it may carry an id tag
        // when the plain folder was taken). Null on commands queued before this field existed;
        // MoveMangaService then falls back to <DestinationRootFolder>/<GetMangaFolder>.
        public string DestinationPath { get; set; }

        public bool Equals(BulkMoveManga other)
        {
            if (other == null)
            {
                return false;
            }

            // DestinationPath is part of the identity: CommandQueueManager.Push drops a command
            // that equals one already queued, and a later bulk move of the same manga to a
            // DIFFERENT folder must not be swallowed by an earlier one still waiting to run.
            return MangaId.Equals(other.MangaId) &&
                   string.Equals(DestinationPath, other.DestinationPath, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            if (obj == null)
            {
                return false;
            }

            if (obj.GetType() != GetType())
            {
                return false;
            }

            return Equals((BulkMoveManga)obj);
        }

        public override int GetHashCode()
        {
            return MangaId.GetHashCode();
        }
    }
}
