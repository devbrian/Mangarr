namespace NzbDrone.Core.MetadataSource
{
    /// <summary>
    /// Thrown by <see cref="IProvideMangaInfo.GetMangaInfo(string)"/> when the source still
    /// answers for <see cref="MangaNotFoundException.SourceId"/> but reports the record as
    /// merged into another one. The old id is dead for metadata purposes, so this derives from
    /// <see cref="MangaNotFoundException"/>: callers that only know "not found" keep working,
    /// while callers that can follow a merge read <see cref="MergedIntoId"/>.
    /// </summary>
    public class MangaMergedException : MangaNotFoundException
    {
        public string MergedIntoId { get; }

        public MangaMergedException(string sourceId, string mergedIntoId)
            : base(sourceId, $"Manga with source ID {sourceId} was merged into {mergedIntoId}")
        {
            MergedIntoId = mergedIntoId;
        }
    }
}
