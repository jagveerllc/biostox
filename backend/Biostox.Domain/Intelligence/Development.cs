namespace Biostox.Domain.Intelligence;

public enum DevelopmentKind
{
    ClinicalStudy,
    ResearchAward,
    News,
    Announcement,
    Approval,
    Preprint,
    Filing,

    /// <summary>A day in the FDA's calendar: when it is to decide on an application, or an advisory committee meets.</summary>
    FdaDate
}

/// <summary>Why a development is linked to a structure: a deterministic rule, an AI enrichment, or a reviewed source.</summary>
public static class AssociationBasis
{
    public const string Rule = "rule";
    public const string Ai = "ai";
    public const string Curated = "curated";

    public static bool IsKnown(string basis) => basis is Rule or Ai or Curated;
}

/// <summary>
/// How a development reached the Markets lens: a reviewed link, an exact match on an issuer alias, or (for an SEC
/// filing) the filer's CIK, which names the company without matching any name.
/// </summary>
public static class IssuerBasis
{
    public const string Curated = "curated";
    public const string Alias = "alias";
    public const string Cik = "cik";
}

/// <summary>What a development's own source says about it, as stored. Text is kept as received, never as HTML.</summary>
public sealed record DevelopmentContent(
    string Id,
    DevelopmentKind Kind,
    string Title,
    string Summary,
    string Url,
    string Publisher,
    string SourceKey,
    string NativeId,
    DateOnly EventDate,
    string Facts,
    string EvidenceText,
    string EvidenceKind,
    string EvidenceLocator,
    string License,
    string ContentHash);

/// <summary>
/// A public-source record (a study registration, an award, a news item or an announcement), common to every
/// workspace. Its structures, subjects, places and issuers are child rows. <see cref="StructureIds"/>,
/// <see cref="Companies"/>, <see cref="PlaceCount"/>, <see cref="CellKeys"/>, <see cref="FacetKeys"/> and
/// <see cref="SubjectText"/> repeat them on the row, so Explore's filters and counts read one index instead of
/// joining; the methods here keep the two in step.
/// </summary>
public sealed class Development
{
    public const int MaxIdLength = 160;
    public const int MaxTitleLength = 1000;
    public const int MaxSummaryLength = 4000;
    public const int MaxUrlLength = 2000;
    public const int MaxPublisherLength = 300;
    public const int MaxSourceKeyLength = 60;
    public const int MaxNativeIdLength = 200;
    public const int MaxEvidenceTextLength = 4000;
    public const int MaxEvidenceKindLength = 60;
    public const int MaxEvidenceLocatorLength = 1000;
    public const int MaxLicenseLength = 2000;
    public const int MaxSubjectTextLength = 20000;

    /// <summary><see cref="FacetKeys"/> entries: every row has <see cref="NetworkFacet"/>.</summary>
    public const string NetworkFacet = "network";
    public const string GlobeFacet = "globe";
    public const string MarketsFacet = "markets";
    public const string LensFacet = "l:";
    public const string StructureFacet = "s:";
    public const string CompanyFacet = "c:";
    public const string DomainFacet = "d:";
    public const string KindFacet = "k:";
    public const string StudyFacet = "y:";

    private readonly List<DevelopmentStructure> _structures = [];
    private readonly List<DevelopmentSubject> _subjects = [];
    private readonly List<DevelopmentPlace> _places = [];
    private readonly List<DevelopmentIssuer> _issuers = [];

    private Development()
    {
    }

    public string Id { get; private set; } = "";
    public DevelopmentKind Kind { get; private set; }
    public string Title { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public string Url { get; private set; } = "";
    public string Publisher { get; private set; } = "";

    /// <summary><c>ctgov</c>, <c>nih</c>, <c>nsf</c>, <c>feed:&lt;id&gt;</c> or <c>curated</c>.</summary>
    public string SourceKey { get; private set; } = "";

    public string NativeId { get; private set; } = "";

    /// <summary>Registration, award or publication date: what Explore's time window and order use.</summary>
    public DateOnly EventDate { get; private set; }

    /// <summary>First collected as historical coverage. Later tracked changes still count in New.</summary>
    public bool IsBackfill { get; private set; }

    public DateTimeOffset FirstSeenAt { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }

    /// <summary>SHA-256 (hex) of the normalized source content; an unchanged hash means nothing to write.</summary>
    public string ContentHash { get; private set; } = "";

    /// <summary>Kind-specific facts as a JSON object (phase, status, amount, institute, program, ...).</summary>
    public string Facts { get; private set; } = "{}";

    public string[] Domains { get; private set; } = [];
    public string EvidenceText { get; private set; } = "";
    public string EvidenceKind { get; private set; } = "";
    public string EvidenceLocator { get; private set; } = "";
    public string License { get; private set; } = "";
    public int ClassificationRevision { get; private set; }

    /// <summary>The optional AI enrichment's provenance as a JSON object, or null when none ran.</summary>
    public string? Enrichment { get; private set; }

    public string[] StructureIds { get; private set; } = [];
    public string[] Companies { get; private set; } = [];
    public int PlaceCount { get; private set; }

    /// <summary>The distinct <see cref="DevelopmentPlace.CellKey"/>s of the places: the globe's clusters.</summary>
    public string[] CellKeys { get; private set; } = [];

    /// <summary>
    /// What Explore counts and filters by: <c>network</c>, <c>globe</c> (has a place), <c>markets</c> (has an
    /// issuer), <c>l:&lt;lens&gt;</c>, <c>s:&lt;structure&gt;</c>, <c>c:&lt;symbol&gt;</c>, <c>d:&lt;domain&gt;</c>,
    /// <c>k:&lt;kind&gt;</c> and, for a clinical study, <c>y:&lt;study filter&gt;</c>.
    /// </summary>
    public string[] FacetKeys { get; private set; } = [NetworkFacet];

    /// <summary>Subject labels and issuer symbols and names, space-separated, for the search vector (weight C).</summary>
    public string SubjectText { get; private set; } = "";

    public IReadOnlyList<DevelopmentStructure> Structures => _structures;
    public IReadOnlyList<DevelopmentSubject> Subjects => _subjects;
    public IReadOnlyList<DevelopmentPlace> Places => _places;
    public IReadOnlyList<DevelopmentIssuer> Issuers => _issuers;

    public static Development Create(DevelopmentContent content, DateTimeOffset firstSeenAt, bool isBackfill = false)
    {
        var development = new Development { Id = content.Id, FirstSeenAt = firstSeenAt, IsBackfill = isBackfill };
        development.Apply(content, firstSeenAt);
        return development;
    }

    /// <summary>Replaces the source content and marks the development changed.</summary>
    public void Update(DevelopmentContent content, DateTimeOffset changedAt)
    {
        if (content.Id != Id)
            throw new RuleException(400, "A development's content can't move to another id.");
        Apply(content, changedAt);
    }

    /// <param name="study">A clinical study's filter values (phase, status, ...); empty for other kinds.</param>
    public void Classify(IEnumerable<string> domains, int revision, IEnumerable<string> study)
    {
        Domains = domains.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        ClassificationRevision = revision;
        RefreshFacets(null, study);
    }

    /// <summary>
    /// Replaces the associations with this <paramref name="basis"/>; the others stay. <paramref name="lensOf"/>
    /// names each structure's lens.
    /// </summary>
    public void ReplaceStructures(string basis, IEnumerable<DevelopmentStructure> structures, Func<string, string?> lensOf)
    {
        Merge(_structures, s => s.Basis == basis, structures.Where(s => s.Basis == basis).DistinctBy(s => s.StructureId),
            s => s.StructureId, (existing, next) => existing.CopyFrom(next));
        StructureIds = Sorted(_structures.Select(s => s.StructureId));
        RefreshFacets(StructureIds.Select(lensOf).OfType<string>());
    }

    public void ReplaceSubjects(IEnumerable<DevelopmentSubject> subjects) =>
        Merge(_subjects, _ => true, subjects.DistinctBy(s => (s.NameId, s.Relation)), s => (s.NameId, s.Relation), (existing, next) => existing.Mean(next.SubjectId));

    public void ReplacePlaces(IEnumerable<DevelopmentPlace> places)
    {
        Merge(_places, _ => true, places.Select((p, i) => p.WithOrdinal(i)), p => p.Ordinal, (existing, next) => existing.CopyFrom(next));
        PlaceCount = _places.Count;
        CellKeys = Sorted(_places.Select(p => p.CellKey));
        RefreshFacets(null);
    }

    /// <summary>
    /// Replaces the issuer links with this <paramref name="basis"/>. A symbol already linked with another basis
    /// keeps that link (a reviewed link wins over an alias match).
    /// </summary>
    public void ReplaceIssuers(string basis, IEnumerable<DevelopmentIssuer> issuers)
    {
        var others = _issuers.Where(i => i.Basis != basis).Select(i => i.Symbol).ToHashSet(StringComparer.Ordinal);
        Merge(_issuers, i => i.Basis == basis, issuers.Where(i => i.Basis == basis && !others.Contains(i.Symbol)).DistinctBy(i => i.Symbol),
            i => i.Symbol, (existing, next) => existing.CopyFrom(next));
        Companies = Sorted(_issuers.Select(i => i.Symbol));
        RefreshFacets(null);
    }

    /// <summary>Sets <see cref="SubjectText"/>: the words, besides the title and the summary, that a search finds the record by.</summary>
    public void IndexSubjects(IEnumerable<string> words)
    {
        var text = string.Join(' ', words.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()).Distinct(StringComparer.Ordinal));
        SubjectText = StoredText.Cut(text, MaxSubjectTextLength);
    }

    public void SetEnrichment(string? enrichment) => Enrichment = enrichment;

    /// <summary><paramref name="lenses"/> replaces the lens keys and <paramref name="study"/> the study keys; null keeps the current ones.</summary>
    private void RefreshFacets(IEnumerable<string>? lenses, IEnumerable<string>? study = null)
    {
        IEnumerable<string> Keys(string prefix, IEnumerable<string>? values) =>
            values?.Select(v => prefix + v) ?? FacetKeys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal));
        var keys = new List<string> { NetworkFacet };
        if (PlaceCount > 0) keys.Add(GlobeFacet);
        if (Companies.Length > 0) keys.Add(MarketsFacet);
        keys.AddRange(Keys(LensFacet, lenses));
        keys.AddRange(StructureIds.Select(s => StructureFacet + s));
        keys.AddRange(Companies.Select(c => CompanyFacet + c));
        keys.AddRange(Domains.Select(d => DomainFacet + d));
        keys.Add(KindFacet + Kind);
        keys.AddRange(Keys(StudyFacet, study));
        FacetKeys = keys.Distinct(StringComparer.Ordinal).ToArray();
    }

    private void Apply(DevelopmentContent content, DateTimeOffset changedAt)
    {
        Kind = content.Kind;
        Title = content.Title;
        Summary = content.Summary;
        Url = content.Url;
        Publisher = content.Publisher;
        SourceKey = content.SourceKey;
        NativeId = content.NativeId;
        EventDate = content.EventDate;
        Facts = content.Facts;
        EvidenceText = content.EvidenceText;
        EvidenceKind = content.EvidenceKind;
        EvidenceLocator = content.EvidenceLocator;
        License = content.License;
        ContentHash = content.ContentHash;
        ChangedAt = changedAt;
        RefreshFacets(null);
    }

    private static string[] Sorted(IEnumerable<string> values) =>
        values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Brings the rows of <paramref name="target"/> that <paramref name="replaced"/> selects to
    /// <paramref name="incoming"/>: a row with the same key is updated in place (so a replacement never collides
    /// with its own key), the others are removed or added.
    /// </summary>
    private static void Merge<T, TKey>(List<T> target, Func<T, bool> replaced, IEnumerable<T> incoming, Func<T, TKey> key,
        Action<T, T> update) where TKey : notnull
    {
        var next = incoming.ToDictionary(key);
        foreach (var existing in target.Where(replaced).ToList())
        {
            if (next.Remove(key(existing), out var replacement))
                update(existing, replacement);
            else
                target.Remove(existing);
        }
        target.AddRange(next.Values);
    }
}

public sealed class DevelopmentStructure
{
    public const int MaxStructureIdLength = 120;
    public const int MaxRoleLength = 200;
    public const int MaxContextLength = 1000;
    public const int MaxExplanationLength = 1000;
    public const int MaxLocatorLength = 300;
    public const int MaxMatchedTextLength = 300;

    private DevelopmentStructure()
    {
    }

    public DevelopmentStructure(string structureId, string basis, string role, string context, string explanation,
        string locator, string? matchedText)
    {
        if (!AssociationBasis.IsKnown(basis))
            throw new RuleException(400, $"Unknown association basis '{basis}'.");
        StructureId = structureId;
        Basis = basis;
        Role = role;
        Context = context;
        Explanation = explanation;
        Locator = locator;
        MatchedText = matchedText;
    }

    public string DevelopmentId { get; private set; } = "";
    public string StructureId { get; private set; } = "";
    public string Basis { get; private set; } = "";
    public string Role { get; private set; } = "";
    public string Context { get; private set; } = "";
    public string Explanation { get; private set; } = "";
    public string Locator { get; private set; } = "";
    public string? MatchedText { get; private set; }

    internal void CopyFrom(DevelopmentStructure other)
    {
        Role = other.Role;
        Context = other.Context;
        Explanation = other.Explanation;
        Locator = other.Locator;
        MatchedText = other.MatchedText;
    }
}

public sealed class DevelopmentSubject
{
    public const int MaxRelationLength = 120;

    private DevelopmentSubject()
    {
    }

    public DevelopmentSubject(string nameId, string subjectId, string relation)
    {
        NameId = nameId;
        SubjectId = subjectId;
        Relation = relation;
    }

    public string DevelopmentId { get; private set; } = "";

    /// <summary>The subject as the record names it ("Keytruda").</summary>
    public string NameId { get; private set; } = "";

    /// <summary>The subject that name means (pembrolizumab), which filters, follows and counts use.</summary>
    public string SubjectId { get; private set; } = "";

    public string Relation { get; private set; } = "";

    internal void Mean(string subjectId) => SubjectId = subjectId;
}

public sealed class DevelopmentPlace
{
    public const int MaxLabelLength = 300;
    public const int MaxRoleLength = 200;
    public const int MaxContextLength = 1000;
    public const int MaxLocatorLength = 1000;

    /// <summary>The <see cref="Role"/> of the places where a registered study runs.</summary>
    public const string StudyLocation = "Study location";

    private DevelopmentPlace()
    {
    }

    public DevelopmentPlace(string label, double latitude, double longitude, string role, string context, string locator,
        string precision, bool? recruiting = null)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90 || !double.IsFinite(longitude) || longitude is < -180 or > 180)
            throw new RuleException(400, "A place needs a latitude in [-90, 90] and a longitude in [-180, 180].");
        Label = label;
        Latitude = latitude;
        Longitude = longitude;
        Role = role;
        Context = context;
        Locator = locator;
        Precision = precision;
        Recruiting = recruiting;
        PlaceKey = KeyFor(latitude, longitude, 4);
        CellKey = KeyFor(latitude, longitude, 1);
    }

    public string DevelopmentId { get; private set; } = "";
    public int Ordinal { get; private set; }
    public string Label { get; private set; } = "";
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public string Role { get; private set; } = "";
    public string Context { get; private set; } = "";
    public string Locator { get; private set; } = "";

    /// <summary><c>exact</c> (the source's own coordinates) or <c>city</c> (a gazetteer point for a named city).</summary>
    public string Precision { get; private set; } = "";

    /// <summary>For a study's location, whether it takes participants now; null when the source doesn't say.</summary>
    public bool? Recruiting { get; private set; }

    /// <summary>Latitude and longitude rounded to 4 decimal places, <c>"37.8657,-122.2987"</c>: the place filter.</summary>
    public string PlaceKey { get; private set; } = "";

    /// <summary>Rounded to 1 decimal place: the globe's clusters.</summary>
    public string CellKey { get; private set; } = "";

    public static bool IsPrecision(string precision) => precision is "exact" or "city";

    /// <summary>
    /// <c>lat,lon</c> rounded half away from zero to <paramref name="decimals"/> places, invariant culture, with
    /// a negative zero written as zero.
    /// </summary>
    public static string KeyFor(double latitude, double longitude, int decimals)
    {
        var format = "F" + decimals;
        return Part(latitude) + "," + Part(longitude);

        string Part(double value)
        {
            var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
            if (rounded == 0)
                rounded = 0;
            return rounded.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    internal DevelopmentPlace WithOrdinal(int ordinal)
    {
        Ordinal = ordinal;
        return this;
    }

    internal void CopyFrom(DevelopmentPlace other)
    {
        Label = other.Label;
        Latitude = other.Latitude;
        Longitude = other.Longitude;
        Role = other.Role;
        Context = other.Context;
        Locator = other.Locator;
        Precision = other.Precision;
        Recruiting = other.Recruiting;
        PlaceKey = other.PlaceKey;
        CellKey = other.CellKey;
    }
}

/// <summary>
/// A globe cell (<see cref="DevelopmentPlace.CellKey"/>): its most common place label, the mean position of its
/// places and how many there are. The store refreshes it whenever places in the cell are written, so Explore's
/// clusters don't aggregate every place on each request.
/// </summary>
public sealed class PlaceCell
{
    private PlaceCell()
    {
    }

    public string CellKey { get; private set; } = "";
    public string Label { get; private set; } = "";
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public int Places { get; private set; }
}

public sealed class DevelopmentIssuer
{
    public const int MaxRoleLength = 200;
    public const int MaxSourceUrlLength = 2000;
    public const int MaxLocatorLength = 1000;

    private DevelopmentIssuer()
    {
    }

    public DevelopmentIssuer(string symbol, string role, string sourceUrl, string locator, string basis)
    {
        Symbol = symbol;
        Role = role;
        SourceUrl = sourceUrl;
        Locator = locator;
        Basis = basis;
    }

    public string DevelopmentId { get; private set; } = "";
    public string Symbol { get; private set; } = "";
    public string Role { get; private set; } = "";
    public string SourceUrl { get; private set; } = "";
    public string Locator { get; private set; } = "";
    public string Basis { get; private set; } = "";

    internal void CopyFrom(DevelopmentIssuer other)
    {
        Role = other.Role;
        SourceUrl = other.SourceUrl;
        Locator = other.Locator;
    }
}
