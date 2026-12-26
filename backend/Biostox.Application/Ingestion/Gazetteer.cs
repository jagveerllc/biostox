using System.Globalization;
using System.Text;

namespace Biostox.Application.Ingestion;

/// <summary>A U.S. Census place and its representative point.</summary>
public sealed record GazetteerPlace(string State, string GeoId, string Name, double Latitude, double Longitude);

/// <summary>U.S. cities by state, for placing awardees. Exact matches only; nothing is guessed.</summary>
public interface IGazetteer
{
    /// <summary>
    /// The one Census place a U.S. <paramref name="city"/> in <paramref name="state"/> (a USPS code) names, or null
    /// for another country, a missing field, an unknown city or a name that fits several places.
    /// </summary>
    GazetteerPlace? Find(string? city, string? state, string? country);
}

/// <summary>
/// The bundled index (<c>catalog/gazetteer/us-places.csv</c>, built by <c>scripts/discovery/build-gazetteer.py</c> from
/// the Census 2025 Gazetteer, public domain). It holds only city keys that name exactly one place.
/// </summary>
public sealed class CensusGazetteer : IGazetteer
{
    private static readonly HashSet<string> UnitedStates = new(StringComparer.OrdinalIgnoreCase) { "US", "USA", "UNITED STATES" };

    private readonly Lazy<Dictionary<(string State, string Key), GazetteerPlace>> _places = new(Load);

    public GazetteerPlace? Find(string? city, string? state, string? country)
    {
        if (string.IsNullOrWhiteSpace(city) || string.IsNullOrWhiteSpace(state) || country is null || !UnitedStates.Contains(country.Trim()))
            return null;
        return _places.Value.GetValueOrDefault((state.Trim().ToUpperInvariant(), Key(city)));
    }

    /// <summary>The city key: lowercase, accents dropped (NFKD, ASCII only), letters and digits only.</summary>
    public static string Key(string name)
    {
        var decomposed = name.ToLowerInvariant().Normalize(NormalizationForm.FormKD);
        var key = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
                key.Append(c);
        }
        return key.ToString();
    }

    private static Dictionary<(string, string), GazetteerPlace> Load()
    {
        using var stream = typeof(CensusGazetteer).Assembly.GetManifestResourceStream("Biostox.Ingestion.us-places.csv")
            ?? throw new InvalidOperationException("The bundled gazetteer is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        if (reader.ReadLine() != "state,key,geoid,name,latitude,longitude")
            throw new InvalidOperationException("The bundled gazetteer has an unexpected header.");
        var places = new Dictionary<(string, string), GazetteerPlace>();
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            var fields = Split(line);
            places[(fields[0], fields[1])] = new GazetteerPlace(fields[0], fields[2], fields[3],
                double.Parse(fields[4], CultureInfo.InvariantCulture), double.Parse(fields[5], CultureInfo.InvariantCulture));
        }
        return places;
    }

    /// <summary>Splits one CSV line; only the name field is ever quoted (it can hold a comma).</summary>
    private static List<string> Split(string line)
    {
        var fields = new List<string>(6);
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                    quoted = false;
                else
                    field.Append(c);
            }
            else if (c == '"')
                quoted = true;
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
                field.Append(c);
        }
        fields.Add(field.ToString());
        if (fields.Count != 6)
            throw new InvalidOperationException($"The bundled gazetteer has a malformed line: {line}");
        return fields;
    }
}
