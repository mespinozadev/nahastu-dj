using DjApp.Core.Library;

namespace DjApp.Library;

/// <summary>
/// Lee título, artista, álbum, género, año, comentario, BPM y tonalidad con TagLib# (ID3 de MP3, Vorbis de FLAC,
/// MP4 de M4A, RIFF de WAV…). Lee también los que escribe Serato, así que el BPM y la tonalidad que ya
/// tengas en tus archivos aparecen desde el primer escaneo.
/// </summary>
public sealed class TagLibTagReader : ITagReader
{
    public TrackTags Read(string path)
    {
        using var file = TagLib.File.Create(path, TagLib.ReadStyle.Average);
        var tag = file.Tag;
        var artist = tag.JoinedPerformers;
        if (string.IsNullOrWhiteSpace(artist)) artist = tag.JoinedAlbumArtists;
        return new TrackTags(
            Title: tag.Title,
            Artist: artist,
            Album: tag.Album,
            Genre: tag.JoinedGenres,
            Year: tag.Year > 0 ? (int)tag.Year : null,
            Comment: tag.Comment,
            Duration: file.Properties?.Duration ?? TimeSpan.Zero,
            Bpm: tag.BeatsPerMinute > 0 ? tag.BeatsPerMinute : null,
            Key: tag.InitialKey);
    }
}
