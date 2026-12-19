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
            Bpm: ReadBpm(file),
            Key: tag.InitialKey);
    }

    /// <summary>
    /// El BPM se lee del texto de la etiqueta y no de <c>Tag.BeatsPerMinute</c>: TagLib# lo convierte con la
    /// configuración regional (en español "98.040000" daba 98040000) y además lo redondea a entero.
    /// </summary>
    private static double? ReadBpm(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3 &&
            TagLib.Id3v2.TextInformationFrame.Get(id3, "TBPM", false)?.Text is { Length: > 0 } text &&
            TagBpm.Parse(text[0]) is { } fromId3)
        {
            return fromId3;
        }
        if (file.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph &&
            TagBpm.Parse(xiph.GetFirstField("BPM")) is { } fromXiph)
        {
            return fromXiph;
        }
        var bpm = file.Tag.BeatsPerMinute;
        return bpm > 0 ? TagBpm.Normalize(bpm) : null;
    }
}
