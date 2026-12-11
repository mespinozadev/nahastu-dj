using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace DjApp.Core.Library;

/// <summary>
/// Búsqueda de la biblioteca. Las palabras sueltas buscan en título, artista, álbum, género, comentario y
/// nombre de archivo (sin importar mayúsculas ni tildes: "maria" encuentra "María"). Filtros:
/// <c>bpm:95</c>, <c>bpm:90-100</c>, <c>genero:salsa</c>, <c>artista:"grupo niche"</c>, <c>tono:8A</c>,
/// <c>tono:8A+</c> (8A y las que casan con ella), <c>año:1998</c>. Todo tiene que cumplirse a la vez.
/// </summary>
public sealed class SearchQuery
{
    private static readonly ConditionalWeakTable<TrackInfo, string> SearchText = new();

    private readonly List<string> _words = [];
    private readonly List<string> _genres = [];
    private readonly List<string> _artists = [];

    private SearchQuery(string text) => Text = text;

    public static SearchQuery Empty { get; } = new("");

    public string Text { get; }

    public bool IsEmpty => _words.Count == 0 && _genres.Count == 0 && _artists.Count == 0 &&
                           MinBpm is null && Key is null && Year is null;

    public double? MinBpm { get; private set; }
    public double? MaxBpm { get; private set; }
    public MusicalKey? Key { get; private set; }
    public bool KeyCompatible { get; private set; }
    public int? Year { get; private set; }

    public static SearchQuery Parse(string? text)
    {
        var q = new SearchQuery(text?.Trim() ?? "");
        foreach (var token in Tokens(q.Text))
        {
            var colon = token.IndexOf(':');
            var field = colon > 0 ? Normalize(token[..colon]) : "";
            var value = colon > 0 ? token[(colon + 1)..].Trim() : token;
            if (value.Length == 0) continue;

            switch (field)
            {
                case "bpm" when q.ParseBpm(value):
                    break;
                case "genero" or "genre" or "g":
                    q._genres.Add(Normalize(value));
                    break;
                case "artista" or "artist" or "a":
                    q._artists.Add(Normalize(value));
                    break;
                case "tono" or "key" or "k" or "tonalidad":
                    var compatible = value.EndsWith('+');
                    if (MusicalKey.Parse(value.TrimEnd('+')) is { } key)
                    {
                        q.Key = key;
                        q.KeyCompatible = compatible;
                    }
                    break;
                case "ano" or "year" when int.TryParse(value, out var year):
                    q.Year = year;
                    break;
                default:
                    q._words.Add(Normalize(token));
                    break;
            }
        }
        return q;
    }

    private bool ParseBpm(string value)
    {
        var parts = value.Split('-', 2);
        static double? Num(string s) =>
            double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        if (parts.Length == 2 && Num(parts[0]) is { } lo && Num(parts[1]) is { } hi)
        {
            (MinBpm, MaxBpm) = lo <= hi ? (lo, hi) : (hi, lo);
            return true;
        }
        if (parts.Length == 1 && Num(parts[0]) is { } exact)
        {
            // bpm:95 = de 94,5 a 95,5
            (MinBpm, MaxBpm) = (exact - 0.5, exact + 0.5);
            return true;
        }
        return false;
    }

    public bool Matches(TrackInfo t)
    {
        if (IsEmpty) return true;

        if (MinBpm is { } lo && MaxBpm is { } hi)
        {
            // Una salsa a 180 se guarda a 90: el filtro también acepta el doble y la mitad.
            if (t.Bpm is not { } bpm || !(In(bpm, lo, hi) || In(bpm * 2, lo, hi) || In(bpm / 2, lo, hi))) return false;
        }

        if (Key is { } key)
        {
            if (t.Key is not { } k) return false;
            if (KeyCompatible ? !k.IsCompatibleWith(key) : k != key) return false;
        }

        if (Year is { } year && t.Year != year) return false;

        if (_genres.Count > 0)
        {
            var genre = Normalize(t.Genre ?? "");
            if (!_genres.All(genre.Contains)) return false;
        }

        if (_artists.Count > 0)
        {
            var artist = Normalize(t.Artist ?? "");
            if (!_artists.All(artist.Contains)) return false;
        }

        if (_words.Count > 0)
        {
            var text = SearchText.GetValue(t, BuildSearchText);
            if (!_words.All(text.Contains)) return false;
        }
        return true;
    }

    private static bool In(double v, double lo, double hi) => v >= lo && v <= hi;

    private static string BuildSearchText(TrackInfo t) =>
        Normalize(string.Join(' ', t.Title, t.Artist, t.Album, t.Genre, t.Comment, Path.GetFileNameWithoutExtension(t.Path)));

    /// <summary>Minúsculas y sin tildes: "Canción Ñ" → "cancion n".</summary>
    public static string Normalize(string s)
    {
        var decomposed = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Separa por espacios, respetando las comillas: <c>artista:"grupo niche" cali</c>.</summary>
    private static IEnumerable<string> Tokens(string text)
    {
        var sb = new StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (sb.Length > 0) yield return sb.ToString();
                sb.Clear();
                continue;
            }
            sb.Append(c);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }
}
