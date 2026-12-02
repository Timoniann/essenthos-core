using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Essenthos.Core.Corpus;
using Essenthos.Core.Database;
using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Loading;
using Essenthos.Core.Loading.Encyclopedia;
using Essenthos.Core.Loading.Links;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Essenthos.Core.Verification;

/// <summary>
/// Measures the corpus against itself, on every load, and stores what it found.
///
/// A platform whose claim is citability should publish its own coverage rather than wait to be
/// asked. Everything here was measured by hand over a week of work, one query at a time, and every
/// one of those numbers takes seconds — so the work was not the measuring, it was remembering to
/// measure, which is what this removes.
///
/// The measures answer different questions and none of them substitutes for another. Coverage is
/// the forward view: of the words in a text, how many say anything. Reach is the same question from
/// the other side, and it is the one nobody asks — a corpus can link 90% of a translation's words
/// to 40% of the witness's, and the forward number hides that entirely. Contention counts words
/// claimed more than once, which is how a heuristic mapping announces itself. Absence is the only
/// one that counts what the corpus says is *not* there, and it is the reason a variant witness is
/// loaded at all. Pairing asks whether the two texts were laid against each other correctly at all,
/// which every other measure assumes. Integrity is the only measure with a right answer, and it is
/// zero.
///
/// Coverage is reported per section rather than per text, because a text is not one thing: the King
/// James renders 94% of the Hebrew and 77% of the Greek, and one number for it describes neither
/// half. And it covers every text with links rather than the translations alone, because the
/// worst-covered text in this corpus is a printed edition and a headline share computed without it
/// is a headline about a subset.
/// </summary>
/// <param name="served">
/// The database is a served release, restored or patched on a target: it holds no <c>link_claim</c> and not the build's
/// unique constraint over a link's words (<see cref="Publishing.Publisher.LeftOut"/>), so the checks that read them ask
/// the link's own columns instead (<see cref="OnServedCopy"/>) and the contention and agreement measures are left out.
/// </param>
internal sealed class CorpusCheck(AppDbContext db, ILogger<CorpusCheck> logger, int parallel = 1, bool served = false)
{
    /// <summary>
    /// Where the corpus already stands, less a margin. A floor is for catching a load that lost
    /// something, so it is set below today's number rather than above it — an aspiration in this
    /// position fails every build until somebody raises it, and then it is ignored.
    /// The owner set it to 60 % on 2026-10-30 for the alpha, when the corpus stood at 79.2 % against
    /// the old 80 % (PRB-1248); why it dropped below 80 is still to be found.
    /// </summary>
    public const double RenderedFloor = 0.60;

    /// <summary>What <see cref="Measure(Func{string, bool}, CancellationToken)"/> calls every integrity check at once.</summary>
    public const string IntegrityName = "integrity";

    /// <summary>The name each integrity check is measured and logged under.</summary>
    public static IReadOnlyList<string> IntegrityChecks => [.. Integrity.Select(check => check.Breaks)];

    /// <summary>The integrity check of the word renderings counted at build, against the links on a sample of spellings.</summary>
    public const string FamilyTiesBreak = "family ties the drawn families do not hold, hold twice or put in another family";

    public const string FamilyDocumentsBreak = "families without their document in a pair of languages, or whose document is not the family";

    public const string EventDatesStatingYearZero = "event dates stating a year of the common era as 0 with no year from creation";

    public const string PeriodsWithOneAnchor = "periods anchored to one event and nothing else";

    public const string PeriodsEndBeforeTheyBegin = "periods whose span ends before it begins";

    public const string EventsNoChronologyDates = "events no chronology dates";

    public const string EventLayerEmptied = "the event layer below its floor: event, event_date, chronology or period short of a floor";

    private static readonly string FamilyRelationTypes = string.Join(", ", ChapterFamily.Types.Select(t => $"'{t}'"));

    private static readonly string FamilyDeities = string.Join(", ", ChapterFamily.Deities.Select(t => $"'{t}'"));

    private static readonly string FamilyTiesSql =
        $"""
         WITH stated AS (
             SELECT DISTINCT r.from_entity_id, r.type, r.to_entity_id
             FROM entity_relationship r JOIN entity f ON f.id = r.from_entity_id JOIN entity t ON t.id = r.to_entity_id
             WHERE r.type IN ({FamilyRelationTypes}) AND r.from_entity_id <> r.to_entity_id
               AND f.slug NOT IN ({FamilyDeities}) AND t.slug NOT IN ({FamilyDeities}))
         SELECT (SELECT count(*) FROM stated s WHERE NOT EXISTS (
                     SELECT 1 FROM family_tie y WHERE y.from_entity_id = s.from_entity_id AND y.type = s.type AND y.to_entity_id = s.to_entity_id))
              + (SELECT count(*) FROM family_tie y WHERE NOT EXISTS (
                     SELECT 1 FROM stated s WHERE y.from_entity_id = s.from_entity_id AND y.type = s.type AND y.to_entity_id = s.to_entity_id))
              + (SELECT count(*) FROM family_tie y
                 JOIN family_member a ON a.entity_id = y.from_entity_id JOIN family_member b ON b.entity_id = y.to_entity_id
                 WHERE a.component <> y.component OR b.component <> y.component)
              + (SELECT count(*) FROM entity e WHERE e.kind = 'person' AND NOT EXISTS (SELECT 1 FROM family_member m WHERE m.entity_id = e.id))
         """;

    private static readonly string FamilyDocumentsSql =
        """
        WITH pairs AS (SELECT DISTINCT prose, names FROM family_component)
        SELECT (SELECT count(*) FROM (SELECT DISTINCT component FROM family_member) m CROSS JOIN pairs p
                WHERE NOT EXISTS (SELECT 1 FROM family_component c WHERE c.component = m.component AND c.prose = p.prose AND c.names = p.names))
             + (SELECT count(*) FROM family_component c
                WHERE json_array_length(c.body::json -> 'ties') <> (SELECT count(*) FROM family_tie t WHERE t.component = c.component)
                   OR json_array_length(c.body::json -> 'people') <> (SELECT count(*) FROM family_member m WHERE m.component = c.component))
             + (SELECT count(*) FROM family_component c WHERE NOT EXISTS (SELECT 1 FROM family_member m WHERE m.component = c.component))
        """;

    // A stated year of the common era has no zero: a date that states 0 names a year that exists in no
    // reckoning, and Placed cannot put it on an axis. The year from creation beside it saves the row.
    private static readonly string EventDatesStatingYearZeroSql =
        "SELECT count(*) FROM event_date WHERE stated_year = 0 AND year IS NULL";

    // A period is anchored to the two events that open and close it, or it carries its own years. One
    // anchor alone draws nothing — indistinguishable from a period nobody asks about; what to draw for
    // one is a drawing policy, which is the owner's decision, and this makes the data problem visible.
    private static readonly string PeriodsWithOneAnchorSql =
        "SELECT count(*) FROM period WHERE (start_event_id IS NULL) <> (end_event_id IS NULL)";

    // A band that ends before it begins is a duration nobody computed: the period's own years inverted,
    // or two anchored events whose years from creation run backwards.
    private static readonly string PeriodsEndBeforeTheyBeginSql =
        """
        SELECT count(*) FROM (
            SELECT 1 FROM period
            WHERE start_year IS NOT NULL AND end_year IS NOT NULL AND start_year > end_year
            UNION ALL
            SELECT 1 FROM period
                JOIN event s ON s.id = period.start_event_id AND s.year_from_creation IS NOT NULL
                JOIN event e ON e.id = period.end_event_id AND e.year_from_creation IS NOT NULL
            WHERE s.year_from_creation > e.year_from_creation
        ) inversions
        """;

    private static readonly string EventsNoChronologyDatesSql =
        "SELECT count(*) FROM event e WHERE NOT EXISTS (SELECT 1 FROM event_date d WHERE d.event_id = e.id)";

    // A floor, not a shape: zero rows in any of the four tables is a restore or a load that dropped
    // the layer whole. The floors demand only that each table exists — a constant above that would
    // fail a rehearsal corpus or a partial copy, and the shapes above catch what a thin layer hides.
    private static readonly string EventLayerEmptiedSql =
        """
        SELECT count(*) FROM (SELECT 1 WHERE (SELECT count(*) FROM event) = 0
                                   OR (SELECT count(*) FROM event_date) = 0
                                   OR (SELECT count(*) FROM chronology) = 0
                                   OR (SELECT count(*) FROM period) = 0) gone
        """;

    public const string RenderingsTheLinksDoNotGive = "word renderings counted at build that the links do not give";

    /// <summary>
    /// One spelling in about <see cref="RenderingSample"/> of every text whose words print it at most
    /// <see cref="RenderingSampleWords"/> times: a sample that reads in seconds, and that a count made wrong
    /// everywhere cannot miss.
    /// </summary>
    private const int RenderingSample = 997;

    private const int RenderingSampleWords = 100;

    private static readonly string RenderingsSql =
        $"""
         WITH sampled AS (
             SELECT f.text_id, f.form FROM text_form f
             WHERE f.occurrences <= {RenderingSampleWords} AND hashtext(f.text_id || ' ' || f.form) % {RenderingSample} = 0),
         joined AS (
             SELECT s.text_id, s.form, ow.text_id AS witness_id, h.id AS hit, l.id AS link,
                    coalesce(ow.strong_number, (SELECT min(ws.number) FROM word_strong ws WHERE ws.word_id = ow.id)) AS number,
                    ow.lemma
             FROM sampled s
             JOIN word h ON h.text_id = s.text_id AND h.normalised_text = s.form AND NOT h.elided
             JOIN link_word sw ON sw.word_id = h.id
             JOIN link l ON l.id = sw.link_id AND l.relation IN ('renders', 'equals')
             JOIN link_word o ON o.link_id = l.id AND o.side <> sw.side
             JOIN word ow ON ow.id = o.word_id
             JOIN text w ON w.id = ow.text_id AND w.kind <> 'translation'),
         reach AS (
             SELECT text_id, form, witness_id, count(DISTINCT hit) AS reached, count(DISTINCT link) AS links
             FROM joined GROUP BY 1, 2, 3),
         behind AS (
             SELECT text_id, form, witness_id, number, CASE WHEN number IS NULL THEN lemma END AS lemma,
                    count(DISTINCT hit) AS occurrences, count(DISTINCT link) AS links
             FROM joined GROUP BY 1, 2, 3, 4, 5),
         counted AS (
             SELECT r.text_id, r.form, r.witness_id, r.reached, r.links FROM word_rendering_witness r
             JOIN sampled s ON s.text_id = r.text_id AND s.form = r.form
             WHERE r.reached > 0),
         kept AS (
             SELECT r.text_id, r.form, r.witness_id, r.strong_number AS number, CASE WHEN r.strong_number IS NULL THEN r.lemma END AS lemma,
                    r.occurrences, r.links
             FROM word_rendering r
             JOIN sampled s ON s.text_id = r.text_id AND s.form = r.form)
         SELECT (SELECT count(*) FROM counted c FULL JOIN reach a USING (text_id, form, witness_id)
                 WHERE c.reached IS DISTINCT FROM a.reached OR c.links IS DISTINCT FROM a.links)
              + (SELECT count(*) FROM kept k FULL JOIN behind b
                     ON b.text_id = k.text_id AND b.form = k.form AND b.witness_id = k.witness_id
                    AND b.number IS NOT DISTINCT FROM k.number AND b.lemma IS NOT DISTINCT FROM k.lemma
                 WHERE k.occurrences IS DISTINCT FROM b.occurrences OR k.links IS DISTINCT FROM b.links)
         """;

    /// <summary>The integrity check of the words listed behind each phrase of a Strong number, against the links on a sample of numbers.</summary>
    public const string StrongPlacesTheLinksDoNotGive = "words listed at build behind a Strong number's phrases that the links do not give";

    /// <summary>
    /// One number in about <see cref="StrongPlaceSample"/> of every text, among those its counted edition carries at most
    /// <see cref="StrongPlaceSampleWords"/> times.
    /// </summary>
    private const int StrongPlaceSample = 997;

    private const int StrongPlaceSampleWords = 100;

    /// <summary>
    /// The words of <c>strong_rendering_place</c> held against the phrase the links give each of them, as the entry page's
    /// phrases are counted (<see cref="StrongRenderingCounts.Rendered"/>), and against the order the list of the number's
    /// places shows them in: a word listed that no link renders, one a link renders that is missing, one under another
    /// phrase, or one out of its place each count. One number in about <paramref name="sample"/> is held.
    /// </summary>
    internal static string StrongPlacesSql(int sample) =>
        $"""
         WITH sampled AS (
             SELECT r.text_id, r.strong_number, r.witness_id FROM strong_reach r
             WHERE r.reached > 0 AND r.occurrences <= {StrongPlaceSampleWords}
               AND hashtext(r.text_id || ' ' || r.strong_number) % {sample} = 0),
         kept AS (
             SELECT s.text_id, s.strong_number, s.witness_id, u.word_id, p.phrases[u.phrase + 1] AS phrase, u.at
             FROM sampled s
             JOIN strong_rendering_place p USING (text_id, strong_number, witness_id)
             CROSS JOIN LATERAL unnest(p.words, p.phrase_of) WITH ORDINALITY AS u(word_id, phrase, at)),
         pairs AS (
             SELECT DISTINCT s.text_id, s.strong_number, s.witness_id, lw.link_id, lw.side, ow.id AS original
             FROM sampled s
             JOIN word ow ON ow.text_id = s.witness_id AND ow.strong_number = s.strong_number
             JOIN link_word lw ON lw.word_id = ow.id
             JOIN link l ON l.id = lw.link_id AND l.relation IN ('renders', 'equals')
                        AND ((l.from_text_id = s.text_id AND l.to_text_id = s.witness_id)
                             OR (l.to_text_id = s.text_id AND l.from_text_id = s.witness_id))),
         given AS (
             SELECT text_id, strong_number, witness_id, original AS word_id,
                    string_agg(lower(text), ' ' ORDER BY verse_number, position, book, chapter, label COLLATE "C") AS phrase
             FROM (
                 SELECT DISTINCT p.text_id, p.strong_number, p.witness_id, p.original, w.id, w.text, v.number AS verse_number,
                        w.position, b.canonical_ordinal AS book, v.chapter_number AS chapter, v.label
                 FROM pairs p
                 JOIN link_word o ON o.link_id = p.link_id AND o.side <> p.side
                 JOIN word w ON w.id = o.word_id AND w.text_id = p.text_id
                 JOIN verse v ON v.id = w.verse_id
                 JOIN book b ON b.id = v.book_id
             ) rendering
             GROUP BY 1, 2, 3, 4),
         ordered AS (
             SELECT g.text_id, g.strong_number, g.witness_id, g.word_id, g.phrase,
                    row_number() OVER (PARTITION BY g.text_id, g.strong_number, g.witness_id
                                       ORDER BY r.canonical_book, r.canonical_chapter, r.canonical_verse, w.position, w.id) AS at
             FROM given g
             JOIN word w ON w.id = g.word_id
             JOIN verse_reference r ON r.verse_id = w.verse_id AND r.is_primary)
         SELECT count(*)
         FROM kept k
         FULL JOIN ordered o USING (text_id, strong_number, witness_id, word_id)
         WHERE k.phrase IS DISTINCT FROM o.phrase OR k.at IS DISTINCT FROM o.at
         """;

    /// <summary>The integrity check of the verse strength counted at build, against the links on a sample of chapters.</summary>
    public const string StrengthTheLinksDoNotGive = "verse strength counted at build that the links do not give";

    /// <summary>One chapter of a text in about this many, against every text linked to it.</summary>
    private const int StrengthSample = 997;

    /// <summary>
    /// <c>verse_strength</c> held against the links and verse links it was counted from (<see cref="VerseStrengths"/>), on one
    /// chapter of a text in about <paramref name="sample"/>: a verse whose links, stated links or mean confidence differ, one
    /// listed that no link gives or one missing, and a chapter whose joining by reading differs, listed or missing, each count.
    /// </summary>
    internal static string StrengthSql(int sample) =>
        $"""
         WITH sampled AS (
             SELECT DISTINCT v.text_id, r.canonical_book, r.canonical_chapter FROM verse v
             JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
             WHERE hashtext(v.text_id || ' ' || r.canonical_book || ' ' || r.canonical_chapter) % {sample} = 0),
         placed AS (
             SELECT s.text_id, s.canonical_book, s.canonical_chapter, r.canonical_verse, v.id AS verse_id
             FROM sampled s
             JOIN verse v ON v.text_id = s.text_id
             JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
                                   AND r.canonical_book = s.canonical_book AND r.canonical_chapter = s.canonical_chapter),
         linked AS (
             SELECT DISTINCT p.text_id, CASE WHEN lw.side = 'from' THEN l.to_text_id ELSE l.from_text_id END AS reference_id,
                    p.canonical_book, p.canonical_chapter, p.canonical_verse AS verse, l.id, l.confidence
             FROM placed p
             JOIN word w ON w.verse_id = p.verse_id
             JOIN link_word lw ON lw.word_id = w.id
             JOIN link l ON l.id = lw.link_id
                        AND ((lw.side = 'from' AND l.from_text_id = p.text_id AND l.to_text_id <> p.text_id)
                             OR (lw.side = 'to' AND l.to_text_id = p.text_id AND l.from_text_id <> p.text_id))),
         given AS (
             SELECT text_id, reference_id, canonical_book, canonical_chapter, verse, count(*) AS links,
                    count(*) FILTER (WHERE confidence IS NULL) AS stated, avg(confidence) AS confidence
             FROM linked GROUP BY 1, 2, 3, 4, 5),
         joined AS (
             SELECT p.text_id, CASE WHEN vl.from_text_id = p.text_id THEN vl.to_text_id ELSE vl.from_text_id END AS reference_id,
                    p.canonical_book, p.canonical_chapter, bool_and(vl.method = 'model-reading') AS by_reading
             FROM placed p
             JOIN verse_link_verse vs ON vs.verse_id = p.verse_id
             JOIN verse_link vl ON vl.id = vs.verse_link_id AND (vl.from_text_id = p.text_id) <> (vl.to_text_id = p.text_id)
             GROUP BY 1, 2, 3, 4),
         chapters AS (
             SELECT text_id, reference_id, canonical_book, canonical_chapter, bool_or(coalesce(by_reading, false)) AS by_reading
             FROM (SELECT DISTINCT text_id, reference_id, canonical_book, canonical_chapter, NULL::boolean AS by_reading FROM given
                   UNION ALL
                   SELECT text_id, reference_id, canonical_book, canonical_chapter, by_reading FROM joined WHERE by_reading) c
             GROUP BY 1, 2, 3, 4),
         stored AS (
             SELECT k.text_id, k.reference_id, k.canonical_book, k.canonical_chapter, k.by_reading, k.verses
             FROM verse_strength k
             JOIN sampled s USING (text_id, canonical_book, canonical_chapter)),
         kept AS (
             SELECT k.text_id, k.reference_id, k.canonical_book, k.canonical_chapter,
                    split_part(e, ':', 1)::int AS verse, split_part(e, ':', 2)::bigint AS links, split_part(e, ':', 3)::bigint AS stated,
                    nullif(split_part(e, ':', 4), '')::float8 AS confidence
             FROM stored k
             CROSS JOIN LATERAL unnest(string_to_array(nullif(k.verses, ''), ' ')) AS e)
         SELECT (SELECT count(*) FROM kept k
                 FULL JOIN given g USING (text_id, reference_id, canonical_book, canonical_chapter, verse)
                 WHERE k.links IS DISTINCT FROM g.links OR k.stated IS DISTINCT FROM g.stated
                    OR (k.confidence IS NULL) <> (g.confidence IS NULL) OR abs(k.confidence - g.confidence) > 1e-9)
              + (SELECT count(*) FROM stored k
                 FULL JOIN chapters c USING (text_id, reference_id, canonical_book, canonical_chapter)
                 WHERE k.by_reading IS DISTINCT FROM c.by_reading)
         """;

    /// <summary>The integrity check of cross references and topic verses that name an address the frame does not place.</summary>
    public const string ReferencesNoTextPlaces = "cross references and topic verses naming a verse no text places";

    /// <summary>
    /// Hebrew prefixes and the object marker. A translation renders these inside the word they
    /// attach to, so counting them as words a translation failed to reach would report a fact about
    /// Hebrew as though it were a defect in the corpus.
    /// </summary>
    private const string StructuralMorphemes = "(strong_number LIKE 'H9%' OR strong_number = 'H853')";

    /// <summary>The last book of each half of the canon, which is where a section ends.</summary>
    private const int LastOldTestamentBook = 39;

    private const int LastNewTestamentBook = 66;

    /// <summary>
    /// Walks the links rather than the words: a lateral lookup per word would be two million of
    /// them, and the answer is the same.
    ///
    /// Whether a word was ever promised anything is asked of its verse and not of its text. The
    /// Septuagint's deuterocanon has no Hebrew counterpart at all and its Daniel 3 has sixty-five
    /// verses BHSA does not hold, and counting those as words the corpus failed to reach would
    /// report the shape of the canon as a defect in the alignment. A lettered verse is Septuagint
    /// material the frame parks beside a numbered verse, so it is paired only with a witness numbered
    /// in the same tradition, as the aligner pairs it.
    ///
    /// Every text linked to a witness is counted, and every translation whether or not it is —
    /// unfinished alignment work is a fact worth reporting, and it is the <c>unpaired</c> column
    /// that reports it.
    /// </summary>
    private static readonly string CoverageSql =
        $"""
        WITH witness AS (
            SELECT DISTINCT l.from_text_id, l.to_text_id
            FROM link l
            JOIN text other ON other.id = l.to_text_id AND other.kind <> 'translation'
        ),
        placed AS (
            SELECT v.id AS verse_id, v.text_id, r.canonical_book AS book,
                   r.canonical_chapter AS chapter, r.canonical_verse AS verse,
                   v.label <> '' AS lettered, t.versification
            FROM verse v
            JOIN text t ON t.id = v.text_id
            JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
        ),
        paired AS (
            SELECT DISTINCT here.verse_id
            FROM placed here
            JOIN witness w ON w.from_text_id = here.text_id
            JOIN placed there ON there.text_id = w.to_text_id
                AND (there.book, there.chapter, there.verse) = (here.book, here.chapter, here.verse)
            WHERE NOT here.lettered OR here.versification = there.versification
        ),
        claimed AS (
            SELECT lw.word_id,
                   bool_or(l.relation IN ('renders', 'equals')) AS rendered,
                   bool_or(l.relation IN ('renders', 'equals') AND lw.role IS NULL) AS linked,
                   bool_or(l.relation IN ('renders', 'equals') AND lw.role = '{EnumSpelling.Of(LinkWordRole.Attached)}') AS attached,
                   bool_or(l.relation IN ('omits', 'expands', 'transposes')) AS absent
            FROM link_word lw
            JOIN link l ON l.id = lw.link_id
            JOIN text other ON other.id = l.to_text_id AND other.kind <> 'translation'
            WHERE lw.side = 'from'
            GROUP BY lw.word_id
        )
        SELECT t.slug,
               CASE
                   WHEN p.book <= {LastOldTestamentBook} THEN 'old testament'
                   WHEN p.book <= {LastNewTestamentBook} THEN 'new testament'
                   ELSE 'deuterocanon'
               END,
               count(*),
               count(*) FILTER (WHERE c.rendered),
               count(*) FILTER (WHERE c.rendered IS NOT TRUE AND c.absent),
               count(*) FILTER (WHERE c.word_id IS NULL AND pv.verse_id IS NOT NULL),
               count(*) FILTER (WHERE c.word_id IS NULL AND pv.verse_id IS NULL),
               count(*) FILTER (WHERE c.rendered AND NOT c.linked AND c.attached),
               count(*) FILTER (WHERE c.rendered AND NOT c.linked AND NOT c.attached)
        FROM word w
        JOIN text t ON t.id = w.text_id
        JOIN placed p ON p.verse_id = w.verse_id
        LEFT JOIN claimed c ON c.word_id = w.id
        LEFT JOIN paired pv ON pv.verse_id = w.verse_id
        WHERE t.kind = 'translation'
           OR EXISTS (SELECT 1 FROM witness x WHERE x.from_text_id = w.text_id)
        GROUP BY t.slug, 2
        ORDER BY t.slug, 2
        """;

    /// <summary>
    /// The books of each text <see cref="CoverageSql"/> counts where some words had a counterpart to
    /// reach and not one word reaches or is shown absent from a witness: a text loaded whose
    /// alignment has not reached that book yet. Counted over the same words as coverage's
    /// denominator, so subtracting them from it is exact.
    /// <para>
    /// A book whose only links are the names <see cref="NamesFirstPass"/> placed is still one alignment
    /// has not reached: the names are an anchor laid ahead of it, 291,563 words over 18 texts with no
    /// other link on 2026-10-15. Counted as aligned, those texts' every book entered the floor's
    /// denominator with a name in a verse in ten reached, and the share fell from 81% to 67% with
    /// nothing lost. So such a book is set aside like any other, and the names it does reach
    /// (<see cref="Unaligned.Reached"/>) leave the numerator with it.
    /// </para>
    /// </summary>
    private static readonly string UnalignedSql =
        """
        WITH witness AS (
            SELECT DISTINCT l.from_text_id, l.to_text_id
            FROM link l
            JOIN text other ON other.id = l.to_text_id AND other.kind <> 'translation'
        ),
        placed AS (
            SELECT v.id AS verse_id, v.text_id, v.book_id, r.canonical_book AS book,
                   r.canonical_chapter AS chapter, r.canonical_verse AS verse
            FROM verse v
            JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
        ),
        paired AS (
            SELECT DISTINCT here.verse_id
            FROM placed here
            JOIN witness w ON w.from_text_id = here.text_id
            JOIN placed there ON there.text_id = w.to_text_id
                AND (there.book, there.chapter, there.verse) = (here.book, here.chapter, here.verse)
        ),
        claimed AS (
            SELECT lw.word_id, bool_and(pr.source IS NOT DISTINCT FROM @names) AS named
            FROM link_word lw
            JOIN link l ON l.id = lw.link_id
            JOIN text other ON other.id = l.to_text_id AND other.kind <> 'translation'
            LEFT JOIN provenance pr ON pr.id = l.provenance_id
            WHERE lw.side = 'from'
            GROUP BY lw.word_id
        )
        SELECT t.slug, b.canonical_ordinal, b.name,
               count(*) FILTER (WHERE pv.verse_id IS NOT NULL),
               count(c.word_id) FILTER (WHERE pv.verse_id IS NOT NULL)
        FROM word w
        JOIN text t ON t.id = w.text_id
        JOIN placed p ON p.verse_id = w.verse_id
        JOIN book b ON b.id = p.book_id
        LEFT JOIN claimed c ON c.word_id = w.id
        LEFT JOIN paired pv ON pv.verse_id = w.verse_id
        WHERE t.kind = 'translation'
           OR EXISTS (SELECT 1 FROM witness x WHERE x.from_text_id = w.text_id)
        GROUP BY t.slug, b.canonical_ordinal, b.name
        HAVING count(c.word_id) FILTER (WHERE NOT c.named) = 0 AND count(*) FILTER (WHERE pv.verse_id IS NOT NULL) > 0
        ORDER BY t.slug, b.canonical_ordinal
        """.Replace("@names", "'" + NamesFirstPass.Source.Replace("'", "''") + "'", StringComparison.Ordinal);

    /// <summary>
    /// A verse pair whose links are all faint, which is what a wrong pairing looks like from
    /// underneath. The links themselves are individually unremarkable and the verse as a whole is
    /// not: Leviticus 11:15 in Brenton is Masoretic 11:16, so every link in it names the wrong
    /// Hebrew word, and its mean confidence is the only thing in the corpus that says so.
    /// </summary>
    private const double WeakVerse = 0.5;

    /// <summary>
    /// How many links a verse pair needs before its mean is worth reading. One faint link is a
    /// faint link; six of them and nothing else is a verse laid against the wrong verse.
    /// </summary>
    private const int EnoughLinks = 3;

    /// <summary>How many of the weakest are named. A reader checks a few and infers the rest.</summary>
    private const int WorstNamed = 12;

    /// <summary>The threshold as SQL reads it, which is not as a Ukrainian locale writes it.</summary>
    private static readonly string Weak = WeakVerse.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether the two texts were laid against each other correctly, which every other measure
    /// takes for granted. Verses are paired by canonical address alone, so a chapter the two divide
    /// differently produces links that are wrong in a way no word-level check can see.
    ///
    /// Two signals, and they catch different failures. A chapter where the two hold a different
    /// number of verses is visible without looking at a single link. Where the counts agree and the
    /// division does not, nothing is visibly wrong and the alignment quietly collapses, which the
    /// mean confidence of the verse reports.
    ///
    /// The mean is taken in <c>numeric</c>, whose sums are exact. Summed as floating point, links of
    /// 0.7, 0.6 and 0.2 averaged 0.49999999999999994 in that order and 0.5 in another, so the same
    /// links read as a weak verse or not depending on how the table happened to be laid out on disk;
    /// and the worst are named in a fixed order, so a tie at the twelfth does not pick a different
    /// verse each run.
    /// </summary>
    private static readonly string PairingSql =
        $"""
        WITH placed AS (
            SELECT v.id AS verse_id, v.text_id, r.canonical_book AS book,
                   r.canonical_chapter AS chapter, r.canonical_verse AS verse
            FROM verse v
            JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
        ),
        size AS (
            SELECT text_id, book, chapter, count(*) AS verses FROM placed GROUP BY 1, 2, 3
        ),
        pairs AS (SELECT DISTINCT from_text_id, to_text_id FROM link),
        chapters AS (
            SELECT p.from_text_id, p.to_text_id,
                   count(DISTINCT (here.book, here.chapter)) FILTER (WHERE there.text_id IS NOT NULL) AS shared,
                   count(DISTINCT (here.book, here.chapter)) FILTER (WHERE here.verses <> there.verses) AS differing
            FROM pairs p
            LEFT JOIN size here ON here.text_id = p.from_text_id
            LEFT JOIN size there ON there.text_id = p.to_text_id
                AND (there.book, there.chapter) = (here.book, here.chapter)
            GROUP BY p.from_text_id, p.to_text_id
        ),
        strength AS (
            SELECT l.from_text_id, l.to_text_id, w.verse_id, avg(l.confidence::numeric) AS mean, count(*) AS links
            FROM link l
            JOIN link_word lw ON lw.link_id = l.id AND lw.side = 'from'
            JOIN word w ON w.id = lw.word_id
            WHERE l.confidence IS NOT NULL
            GROUP BY 1, 2, 3
        ),
        -- One pass over the verses' strengths for every pair. Asked of each pair in turn, the
        -- strengths were materialised and read three times per pair, which was most of the measure.
        judged AS (
            SELECT from_text_id, to_text_id, count(*) AS verses,
                   count(*) FILTER (WHERE links >= {EnoughLinks} AND mean < {Weak}) AS weak,
                   (array_agg(verse_id ORDER BY mean, verse_id)
                       FILTER (WHERE links >= {EnoughLinks} AND mean < {Weak}))[1:{WorstNamed}] AS worst
            FROM strength
            GROUP BY 1, 2
        )
        SELECT f.slug,
               t.slug,
               c.shared,
               c.differing,
               coalesce(j.verses, 0),
               coalesce(j.weak, 0),
               coalesce((SELECT array_agg(b.name || ' ' || v.chapter_number || ':' || v.number ORDER BY x.n)
                         FROM unnest(j.worst) WITH ORDINALITY AS x(verse_id, n)
                         JOIN verse v ON v.id = x.verse_id
                         JOIN book b ON b.id = v.book_id), ARRAY[]::text[])
        FROM chapters c
        JOIN text f ON f.id = c.from_text_id
        JOIN text t ON t.id = c.to_text_id
        LEFT JOIN judged j ON j.from_text_id = c.from_text_id AND j.to_text_id = c.to_text_id
        ORDER BY f.slug, t.slug
        """;

    /// <summary>
    /// The direction nobody measures. A corpus can name 90% of a translation's words and still
    /// leave more than half the witness untouched, and the forward count hides that completely.
    ///
    /// <para>
    /// **Split by whether a source said it.** Read as one column this table ranks translations by
    /// quality, and what it actually ranks them by is how much testimony each has: the Berean's
    /// 88.9% into the Greek is its publisher's own word tables and the Ukrainian's 77.3% is a
    /// model. Scored against their own stated pairs, the same aligner is 91.4% on the Berean and
    /// 92.8% on the Ukrainian — a point better on the text the single column puts eleven points
    /// lower. One number invited that reading and it was taken.
    /// </para>
    /// </summary>
    private const string ReachSql =
        $"""
        SELECT witness.slug,
               source.slug,
               (SELECT count(*) FROM word lex
                WHERE lex.text_id = witness.id AND NOT {StructuralMorphemes}),
               count(DISTINCT lw.word_id),
               l.method
        FROM link l
        JOIN text source ON source.id = l.from_text_id AND source.kind = 'translation'
        JOIN text witness ON witness.id = l.to_text_id AND witness.kind <> 'translation'
        JOIN link_word lw ON lw.link_id = l.id AND lw.side = 'to'
        JOIN word w ON w.id = lw.word_id AND NOT {StructuralMorphemes}
        -- Grouping sets, so the pair's own row is counted rather than summed. A word two methods
        -- both reach belongs to both of them, so the per-method counts overlap and adding them up
        -- gives a total larger than the number of words -- which showed as a reach above 100%.
        -- The row where the method is null is the distinct count over every link of the pair.
        GROUP BY GROUPING SETS (
            (witness.slug, witness.id, source.slug, l.method),
            (witness.slug, witness.id, source.slug))
        ORDER BY witness.slug, source.slug, l.method
        """;

    /// <summary>
    /// A word given more than one counterpart **by one source**, and a word two sources answer
    /// differently. They were one number until a second source could disagree, and then it read
    /// 18,086 for a pair that had read 0 the morning before — not because anything broke, but
    /// because Clear Bible differs from the Berean's own tables about 8,310 Greek words and the
    /// corpus deliberately keeps both answers.
    ///
    /// The two are not the same fact. One source claiming a word twice is a defect in that source's
    /// load and should be zero. Two sources claiming it differently is a disagreement between people
    /// who both looked, and is the most interesting row in the corpus. Counted together, the second
    /// hides the first: a pair with real duplication and a pair with rich disagreement report the
    /// same number.
    ///
    /// <para>
    /// A source's answer is the set of words its one link names on the other side, and it is only
    /// read where every source names exactly one link — so it is only built where those links
    /// differ. Built for every link of the corpus up front, it was 21 million arrays computed once
    /// per worker, and with the source compared as text it spilled 18 GB of sorts to disk.
    /// </para>
    /// </summary>
    private const string ContentionSql =
        """
        WITH claimed AS (
            SELECT lw.word_id, l.from_text_id, l.to_text_id, s.id AS source,
                   count(DISTINCT lw.link_id) AS links,
                   min(lw.link_id) AS link_id
            FROM link_word lw
            JOIN link l ON l.id = lw.link_id
            JOIN link_claim c ON c.link_id = l.id
            JOIN provenance p ON p.id = c.provenance_id
            -- One number for each source, however many notes it was written with.
            JOIN (SELECT source, row_number() OVER () AS id FROM (SELECT DISTINCT source FROM provenance) d) s
              ON s.source = p.source
            WHERE lw.side = 'from'
            GROUP BY lw.word_id, l.from_text_id, l.to_text_id, s.id
        ),
        perWord AS (
            SELECT word_id, from_text_id, to_text_id,
                   max(links) AS most_by_one_source,
                   count(*) AS sources,
                   CASE WHEN min(link_id) <> max(link_id) THEN array_agg(DISTINCT link_id) END AS rivals
            FROM claimed
            GROUP BY word_id, from_text_id, to_text_id
        ),
        answered AS (
            SELECT p.from_text_id, p.to_text_id, p.most_by_one_source, p.sources,
                   -- The words each source names; a stated absence answers with the empty set.
                   CASE WHEN p.rivals IS NULL OR p.sources = 1 OR p.most_by_one_source > 1 THEN 1
                        ELSE (SELECT count(DISTINCT cp.words)
                              FROM unnest(p.rivals) AS r(link_id)
                              CROSS JOIN LATERAL (
                                  SELECT coalesce(array_agg(lw.word_id ORDER BY lw.word_id), '{}') AS words
                                  FROM link_word lw
                                  WHERE lw.link_id = r.link_id AND lw.side = 'to') cp)
                   END AS answers
            FROM perWord p
        ),
        counted AS (
            SELECT from_text_id, to_text_id,
                   count(*) FILTER (WHERE most_by_one_source > 1) AS contended,
                   coalesce(max(most_by_one_source), 0) AS worst,
                   count(*) FILTER (WHERE sources > 1 AND most_by_one_source = 1 AND answers > 1) AS disputed,
                   count(*) FILTER (WHERE sources > 1 AND most_by_one_source = 1 AND answers = 1) AS corroborated
            FROM answered
            GROUP BY from_text_id, to_text_id
        )
        SELECT t.slug, against.slug, contended, worst, disputed, corroborated
        FROM counted
        JOIN text t ON t.id = counted.from_text_id
        JOIN text against ON against.id = counted.to_text_id
        ORDER BY t.slug, against.slug
        """;

    /// <summary>
    /// The same question as contention asked from the other end, and the one a reader actually
    /// feels: not "how many words does this word claim" but "how many words claim this one". A
    /// witness word claimed by five words of a translation is five words that light together, and
    /// no forward count says so.
    /// </summary>
    private const string CrowdingSql =
        """
        SELECT t.slug, witness.slug, count(*) FILTER (WHERE claims.n > 2), coalesce(max(claims.n), 0)
        FROM (
            SELECT lw.word_id, l.from_text_id, l.to_text_id, count(*) AS n
            FROM link_word lw
            JOIN link l ON l.id = lw.link_id
            WHERE lw.side = 'to'
            GROUP BY lw.word_id, l.from_text_id, l.to_text_id
        ) claims
        JOIN text t ON t.id = claims.from_text_id
        JOIN text witness ON witness.id = claims.to_text_id AND witness.kind <> 'translation'
        GROUP BY t.slug, witness.slug
        ORDER BY t.slug, witness.slug
        """;

    /// <summary>
    /// What the corpus says is not there, which nothing else here counts. Every other measure asks
    /// how much of a text corresponds to something; a corpus that had silently stopped recording
    /// absences would still score perfectly on all of them, and the Samaritan Pentateuch is loaded
    /// almost entirely for the 6,445 words it and the Masoretic text do not share.
    ///
    /// <para>
    /// The words are taken from the side the relation names, and only that side: <c>omits</c> names
    /// the words the other text has and this one lacks, so they are on <c>to</c>, and <c>expands</c>
    /// names this text's own, on <c>from</c>. A link that names words on the side its relation says
    /// is empty has thrown its direction away, and reading both sides would fold those in as though
    /// the direction were still known. The integrity checks count them instead, which is where a
    /// defect belongs.
    /// </para>
    ///
    /// <para>
    /// Words rather than links, because a link is a statement and the number a reader wants is how
    /// many words are missing: 5,146 <c>expands</c> links between the Samaritan and BHSA name 5,146
    /// words, but 1,291 <c>omits</c> links name 1,299, and the eight are a real difference rather
    /// than a rounding.
    /// </para>
    /// </summary>
    /// <summary>
    /// Both sides of every pair some of whose words are settled as having no counterpart (<see cref="PairAccount"/>), each over
    /// the words of the books both texts hold. A word is linked if a link of the pair renders it, stated if not and an absence a
    /// source, a person or EVIDENTIA writes names it, settled if neither and a settled absence or one inherited from another
    /// edition names it, and silent otherwise. A pair with inherited rows is counted too.
    /// </summary>
    private static readonly string AccountedSql =
        """
        WITH settled AS (
            SELECT id FROM provenance WHERE starts_with(source, @settled) OR starts_with(source, @inherited)
        ),
        pairs AS (
            SELECT DISTINCT l.from_text_id, l.to_text_id
            FROM link l
            WHERE l.provenance_id IN (SELECT id FROM settled)
        ),
        claimed AS (
            SELECT lw.word_id, lw.side, l.from_text_id, l.to_text_id,
                   bool_or(l.relation IN ('renders', 'equals')) AS rendered,
                   bool_or(l.relation IN ('omits', 'expands', 'transposes') AND l.provenance_id NOT IN (SELECT id FROM settled)) AS stated,
                   bool_or(l.relation IN ('omits', 'expands') AND l.provenance_id IN (SELECT id FROM settled)) AS settled
            FROM pairs p
            JOIN link l ON l.from_text_id = p.from_text_id AND l.to_text_id = p.to_text_id
            JOIN link_word lw ON lw.link_id = l.id
            GROUP BY lw.word_id, lw.side, l.from_text_id, l.to_text_id
        ),
        sides AS (
            SELECT from_text_id, to_text_id, 'from' AS side, from_text_id AS text_id, to_text_id AS other_id FROM pairs
            UNION ALL
            SELECT from_text_id, to_text_id, 'to', to_text_id, from_text_id FROM pairs
        )
        SELECT t.slug, o.slug, s.side, count(*),
               count(*) FILTER (WHERE c.rendered),
               count(*) FILTER (WHERE c.rendered IS NOT TRUE AND c.stated),
               count(*) FILTER (WHERE c.rendered IS NOT TRUE AND c.stated IS NOT TRUE AND c.settled),
               count(*) FILTER (WHERE c.rendered IS NOT TRUE AND c.stated IS NOT TRUE AND c.settled IS NOT TRUE)
        FROM sides s
        JOIN text t ON t.id = s.text_id
        JOIN text o ON o.id = s.other_id
        JOIN book b ON b.text_id = s.text_id
        JOIN verse v ON v.book_id = b.id
        JOIN word w ON w.verse_id = v.id
        LEFT JOIN claimed c ON c.word_id = w.id AND c.side = s.side
            AND c.from_text_id = s.from_text_id AND c.to_text_id = s.to_text_id
        WHERE EXISTS (SELECT 1 FROM book ob WHERE ob.text_id = s.other_id AND ob.canonical_ordinal = b.canonical_ordinal)
        GROUP BY t.slug, o.slug, s.side
        ORDER BY t.slug, o.slug, s.side
        """;

    private const string AbsenceSql =
        """
        WITH stated AS (
            SELECT l.from_text_id, l.to_text_id, l.relation, lw.word_id
            FROM link l
            JOIN link_word lw ON lw.link_id = l.id
                AND lw.side = CASE l.relation WHEN 'omits' THEN 'to' ELSE 'from' END
            WHERE l.relation IN ('omits', 'expands')
        ),
        placed AS (
            SELECT s.from_text_id, s.to_text_id, s.relation, s.word_id,
                   b.canonical_ordinal AS ordinal, b.name AS book
            FROM stated s
            JOIN word w ON w.id = s.word_id
            JOIN verse v ON v.id = w.verse_id
            JOIN book b ON b.id = v.book_id
        )
        SELECT f.slug, t.slug, ordinal, book,
               count(DISTINCT word_id) FILTER (WHERE relation = 'omits'),
               count(DISTINCT word_id) FILTER (WHERE relation = 'expands')
        FROM placed
        JOIN text f ON f.id = from_text_id
        JOIN text t ON t.id = to_text_id
        GROUP BY f.slug, t.slug, ordinal, book
        ORDER BY f.slug, t.slug, ordinal
        """;

    /// <summary>
    /// How Nestle 1904 was voted, which is the one thing this corpus can say that no apparatus in
    /// it can.
    ///
    /// Nestle collated nothing. He took Tischendorf's eighth edition, Westcott and Hort, and Weiss,
    /// and printed whichever reading two of the three agreed on — so his text is a function of its
    /// ingredients, and the corpus now holds two of the three. For every word of Nestle this asks
    /// which of the two voters writes the same word there, and the four answers decompose his text:
    /// both, Tischendorf alone, Westcott and Hort alone, and neither.
    ///
    /// The fourth is the interesting one. Neither voter agreeing means Weiss cast the deciding vote,
    /// and no free machine-readable Weiss was found — so the corpus can show two thirds of the vote
    /// and should say so rather than presenting a complete apparatus that is not one.
    ///
    /// <c>equals</c> and not <c>renders</c>. The link loader writes <c>equals</c> where the two
    /// editions print the same word once accents are set aside and <c>renders</c> where a Strong
    /// number paired two different words, and only the first is agreement. That distinction is what
    /// makes this a measurement of the text rather than of the tagging.
    /// </summary>
    private static readonly string VoteSql =
        $"""
        WITH voted AS (
            SELECT w.id
            FROM word w
            JOIN text t ON t.id = w.text_id AND t.slug = @text
            JOIN verse v ON v.id = w.verse_id
            JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
            WHERE r.canonical_book BETWEEN {LastOldTestamentBook + 1} AND {LastNewTestamentBook}
        ),
        agreed AS (
            SELECT DISTINCT lw.word_id, f.slug AS voter
            FROM link_word lw
            JOIN link l ON l.id = lw.link_id AND l.relation = 'equals'
            JOIN text f ON f.id = l.from_text_id AND f.slug = ANY(@voters)
            JOIN text n ON n.id = l.to_text_id AND n.slug = @text
            WHERE lw.side = 'to'
        ),
        counted AS (
            SELECT voted.id,
                   bool_or(a.voter = @first) AS by_first,
                   bool_or(a.voter = @second) AS by_second
            FROM voted
            LEFT JOIN agreed a ON a.word_id = voted.id
            GROUP BY voted.id
        )
        SELECT count(*),
               count(*) FILTER (WHERE by_first AND by_second),
               count(*) FILTER (WHERE by_first AND by_second IS NOT TRUE),
               count(*) FILTER (WHERE by_second AND by_first IS NOT TRUE),
               count(*) FILTER (WHERE by_first IS NOT TRUE AND by_second IS NOT TRUE)
        FROM counted
        """;

    private static string Listed(IEnumerable<string> relations) =>
        string.Join(", ", relations.Order(StringComparer.Ordinal).Select(r => $"'{r}'"));

    private static readonly string People =
        $"'{EnumSpelling.Of(EntityKind.Person)}', '{EnumSpelling.Of(EntityKind.Title)}'";

    /// <summary>Every parent and child the relationships state, from either end.</summary>
    private static readonly string ParentSql =
        $"""
         parent AS (
             SELECT from_entity_id parent, to_entity_id child FROM entity_relationship
             WHERE type IN ({Listed(KinRelations.ParentOf)})
             UNION
             SELECT to_entity_id, from_entity_id FROM entity_relationship
             WHERE type IN ({Listed(KinRelations.ChildOf)}))
         """;

    /// <summary>
    /// <see cref="TwoParents"/>: everybody stated as the child of two fathers or two mothers. Most
    /// are the text's own variants — Joseph is Jacob's son in Matthew and Heli's in Luke — and the
    /// rest are one man held as two records, or two men held as one.
    /// </summary>
    private static readonly string TwoParentsSql =
        $"""
         WITH {ParentSql}
         SELECT c.slug, s.sex, array_agg(s.slug ORDER BY s.slug)
         FROM parent p JOIN entity c ON c.id = p.child JOIN entity s ON s.id = p.parent
         WHERE s.sex IS NOT NULL
         GROUP BY c.slug, s.sex
         HAVING count(*) > 1
         ORDER BY c.slug, s.sex
         """;

    /// <summary>The relations that make the target somebody's descendant beyond a child, and their inverses.</summary>
    private static readonly string[] Forebears =
        [DescriptorRelations.AncestorOf, DescriptorRelations.GrandfatherOf, DescriptorRelations.GrandmotherOf];

    /// <inheritdoc cref="Forebears"/>
    private static readonly string[] Offspring =
        [DescriptorRelations.DescendantOf, DescriptorRelations.GrandsonOf, DescriptorRelations.GranddaughterOf];

    /// <summary>
    /// Children of two fathers that are neither a generation one list skips — Luke's Cainan between
    /// Arphaxad and Shelah, where the second father is the first's descendant — nor two statements
    /// somebody decided both stand, as Matthew's Jacob and Luke's Heli do for Joseph. What is left is
    /// one man held as two records, two men held as one, or a misreading: Iri as Muppim's father,
    /// Assir as Elkanah's. A father counts whatever said he is a man, the relationships his sex was
    /// read from included: the skip of those (PRB-1413) stood only for Maachah, whom Kings calls the
    /// daughter of Abishalom and Chronicles of Uriel, until she was read as Absalom's granddaughter.
    /// </summary>
    private static readonly string TwoFathersSql =
        $"""
         WITH RECURSIVE stated AS (
             SELECT from_entity_id parent, to_entity_id child, method FROM entity_relationship
             WHERE type IN ({Listed(KinRelations.ParentOf)})
             UNION ALL
             SELECT to_entity_id, from_entity_id, method FROM entity_relationship
             WHERE type IN ({Listed(KinRelations.ChildOf)})),
         fathers AS (
             SELECT s.child, s.parent, bool_or(s.method = '{EnumSpelling.Of(LinkMethod.Manual)}') decided
             FROM stated s JOIN entity f ON f.id = s.parent AND f.sex = 'male'
             GROUP BY s.child, s.parent),
         pairs AS (
             SELECT a.child, a.parent one, b.parent other, a.decided AND b.decided decided
             FROM fathers a JOIN fathers b ON b.child = a.child AND b.parent > a.parent),
         forebear AS (
             SELECT parent up, child down FROM stated
             UNION
             SELECT from_entity_id, to_entity_id FROM entity_relationship
             WHERE type IN ({Listed(Forebears)})
             UNION
             SELECT to_entity_id, from_entity_id FROM entity_relationship
             WHERE type IN ({Listed(Offspring)})),
         walk AS (
             SELECT f.down start, f.up FROM forebear f
             WHERE f.down IN (SELECT one FROM pairs UNION SELECT other FROM pairs)
             UNION
             SELECT w.start, f.up FROM walk w JOIN forebear f ON f.down = w.up)
         SELECT count(DISTINCT p.child) FROM pairs p
         WHERE NOT p.decided
           AND NOT EXISTS (SELECT 1 FROM walk w WHERE w.start = p.one AND w.up = p.other)
           AND NOT EXISTS (SELECT 1 FROM walk w WHERE w.start = p.other AND w.up = p.one)
         """;

    public const string UnclaimedLinks = "links no claim stands on, so nothing says what asserted them";

    public const string SameWordsTwice = "links naming the same words as another link, instead of one link with two claims";

    public const string ClaimsKeptApart = "links or sources whose kept methods or claim count are not what their claims say";

    public const string LinkWordsInAnotherVerse = "link words that carry another verse than their word's";

    internal const string LinkWordsInAnotherVerseSql =
        "SELECT count(*) FROM link_word lw JOIN word w ON w.id = lw.word_id WHERE lw.verse_id <> w.verse_id";

    internal const string ClaimsKeptApartSql =
        """
        SELECT (SELECT count(*) FROM link l
                LEFT JOIN (SELECT link_id, bit_or(link_method_bit(method)) AS methods FROM link_claim GROUP BY link_id) c
                  ON c.link_id = l.id
                WHERE l.methods <> coalesce(c.methods, 0))
             + (SELECT count(*) FROM provenance p
                LEFT JOIN (SELECT provenance_id, count(*) AS claims FROM link_claim GROUP BY provenance_id) c
                  ON c.provenance_id = p.id
                WHERE p.claims <> coalesce(c.claims, 0))
        """;

    /// <summary>
    /// What a served copy is asked in place of the checks that read <c>link_claim</c> or the build's unique constraint,
    /// which a release leaves out; null where only the build can answer. The rows are the build's, which passed these
    /// checks before it was released, so what is left to catch is a copy that lost something on the way.
    /// </summary>
    private static readonly Dictionary<string, string?> OnServedCopy = new(StringComparer.Ordinal)
    {
        [UnclaimedLinks] = "SELECT count(*) FROM link WHERE methods = 0",
        [SameWordsTwice] = "SELECT count(*) FROM link WHERE fingerprint IS NULL",
        [ClaimsKeptApart] = null,
    };

    /// <summary>The integrity checks that read faster with merge joins off (the word table's id order is no order on disk): 35 s against 49 s.</summary>
    private static readonly HashSet<string> HashedChecks = new(StringComparer.Ordinal) { "word links crossing a verse pair no verse link joins" };

    /// <summary>
    /// The integrity checks hashed on a build's server but not on a served target (see unaligned). With core-db's settings
    /// (64 MB of work memory, a 12 GB cache) the planner merges link_word with word by walking both id indexes, reading the
    /// word table at random: 1,005 s where hashed takes 73 s, on a copy of a fresh build with those settings (2026-11-18).
    /// </summary>
    private static readonly HashSet<string> HashedOffServed = new(StringComparer.Ordinal) { "link words whose text disagrees with the link's own" };

    /// <summary>
    /// Each of these should return nothing. They are the shapes the schema cannot forbid but that
    /// no correct load produces, so a count above zero is a defect and not a measurement.
    /// </summary>
    private static readonly (string Breaks, string Sql)[] Integrity =
    [
        // The families a tree is drawn from are the family ties of entity_relationship, recounted here: every tie of the four
        // ranks between two people, no deity, once per pair and relation, in the family both its people are in, and every
        // person in exactly one family (TSK-1666).
        (FamilyTiesBreak, FamilyTiesSql),
        // Every family has its document in every pair of languages the build made, and a document's people and ties are its
        // family's.
        (FamilyDocumentsBreak, FamilyDocumentsSql),
        // The events layer: the shapes no correct load produces, and a floor far under what the corpus holds, which
        // catches a restore that dropped a whole layer where a count of zero would pass every other measure.
        (EventDatesStatingYearZero, EventDatesStatingYearZeroSql),
        (PeriodsWithOneAnchor, PeriodsWithOneAnchorSql),
        (PeriodsEndBeforeTheyBegin, PeriodsEndBeforeTheyBeginSql),
        (EventsNoChronologyDates, EventsNoChronologyDatesSql),
        (EventLayerEmptied, EventLayerEmptiedSql),
        // Every relationship is read from the text by this project. A row a dataset states is one a
        // loader brought in from somebody's edge list, which none is meant to.
        ("relationships a dataset states, where every one is read from the text by this project",
            $"""
             SELECT count(*) FROM entity_relationship
             WHERE method = '{EnumSpelling.Of(LinkMethod.StatedBySource)}' OR source LIKE 'BibleData%'
             """),
        // Two places of one name are told apart by what their lines say first, in each language a
        // reader has: the first clause of our own reading, the line this project wrote, or the line
        // and the site the gazetteer gives, each rendered where a rendering is held.
        ("places of one name a reader cannot tell apart",
            """
            WITH said AS (
                SELECT e.id, lower(e.name) AS name, language.code,
                       coalesce(
                           (SELECT d.relation || ' ' || d.target_entity_id FROM entity_descriptor d
                            WHERE d.entity_id = e.id ORDER BY d.ordinal LIMIT 1),
                           CASE WHEN language.code = 'eng' THEN coalesce(e.distinguisher, e.modern_equivalent) END,
                           (SELECT l.text FROM entity_distinguisher l
                            WHERE l.entity_id = e.id AND l.language = language.code AND l.english = e.distinguisher),
                           (SELECT t.text FROM text_translation t
                            WHERE t.language = language.code
                              AND t.english_sha256 = encode(sha256(convert_to(e.distinguisher, 'UTF8')), 'hex')),
                           (SELECT t.text FROM text_translation t
                            WHERE t.language = language.code
                              AND t.english_sha256 = encode(sha256(convert_to(e.modern_equivalent, 'UTF8')), 'hex'))) AS line
                FROM entity e
                CROSS JOIN (VALUES ('eng'), ('ukr'), ('deu'), ('spa'), ('por')) AS language (code)
                WHERE e.kind = 'place')
            SELECT count(*) FROM said a
            JOIN said b ON a.name = b.name AND a.code = b.code AND a.id < b.id
            WHERE a.line IS NOT DISTINCT FROM b.line
            """),
        ("verses with no canonical reference",
            """
            SELECT count(*) FROM verse v
            WHERE NOT EXISTS (SELECT 1 FROM verse_reference r WHERE r.verse_id = v.id AND r.is_primary)
            """),
        ("Strong numbers that are not a letter and digits",
            "SELECT count(*) FROM word WHERE strong_number IS NOT NULL AND strong_number !~ '^[GH][0-9]+$'"),
        // A lemma is an identifier, so two spellings of one lemma is the same defect as a text
        // answering to two slugs. GLAUx supplied the Septuagint's lemmas with their accents as
        // separate combining marks while every other Greek text carries them composed, and the
        // result was that `=` between a Brenton lemma and a Nestle lemma was false 100% of the
        // time — 0 matches out of 95,861, which nothing reported because finding nothing is what
        // having no data also looks like.
        //
        // Greek only. The Hebrew texts order their points and accents differently from canonical
        // order too, and that is not the same question: `word.text` there is the witness's own
        // text and rewriting it is a decision the owner has not made. Counting it here
        // would report an open question as a broken corpus.
        ("Greek lemmas not in canonical form, which nothing can join",
            """
            SELECT count(*) FROM word w
            JOIN text t ON t.id = w.text_id
            WHERE t.language = 'grc' AND w.lemma IS NOT NULL AND w.lemma <> normalize(w.lemma, NFC)
            """),
        // A number that resolves to nothing is a word the corpus cannot explain. The H9000 range is
        // excluded because ETCBC numbers prefix morphemes there and Strong never catalogued them —
        // 121,077 words carry one, and counting those as broken would misreport the corpus by 21%.
        ("Strong numbers no dictionary entry answers",
            """
            SELECT count(*) FROM word w
            WHERE w.strong_number IS NOT NULL
              AND w.strong_number !~ '^H9[0-9]{3}$'
              AND EXISTS (SELECT 1 FROM strong_entry)
              AND NOT EXISTS (SELECT 1 FROM strong_entry e WHERE e.strong_number = w.strong_number)
            """),
        ("link words whose text disagrees with the link's own",
            """
            SELECT count(*) FROM link_word lw
            JOIN link l ON l.id = lw.link_id
            JOIN word w ON w.id = lw.word_id
            WHERE w.text_id <> CASE lw.side WHEN 'from' THEN l.from_text_id ELSE l.to_text_id END
            """),
        // A word goes with a word of its own text, and only through a rendering: did goes with see in
        // the English, and an absence has nothing for it to render as part of.
        ("words going with a word of another text, or on a link that renders nothing",
            """
            SELECT count(*) FROM link_word lw
            JOIN link l ON l.id = lw.link_id
            JOIN word w ON w.id = lw.word_id
            JOIN word h ON h.id = lw.head_word_id
            WHERE lw.head_word_id IS NOT NULL
              AND (h.text_id <> w.text_id OR l.relation NOT IN ('renders', 'equals'))
            """),
        ("links naming no word on either side",
            "SELECT count(*) FROM link l WHERE NOT EXISTS (SELECT 1 FROM link_word lw WHERE lw.link_id = l.id)"),
        // An absence is one claim read from either end, and the relation is the only thing that
        // says which end. An `omits` link names words on the `to` side alone and an `expands` link
        // on the `from` side alone; a row with words on the side the relation says is empty has
        // thrown the direction away, and no query can recover it.
        ("absences whose relation contradicts the side the words are on",
            """
            SELECT count(*) FROM link l
            WHERE l.relation IN ('omits', 'expands')
              AND EXISTS (
                  SELECT 1 FROM link_word lw
                  WHERE lw.link_id = l.id
                    AND lw.side = CASE l.relation WHEN 'omits' THEN 'from' ELSE 'to' END)
            """),
        // A word the corpus says has no counterpart in the other text and that a link between the
        // same two texts gives one. The reader would show it supplied and rendered at once, and
        // whichever it drew first would be a confident answer contradicted a line further down.
        ("words shown as having no counterpart and as rendered at once",
            """
            SELECT count(DISTINCT aw.word_id) FROM link a
            JOIN link_word aw ON aw.link_id = a.id
            WHERE a.relation IN ('omits', 'expands')
              AND EXISTS (
                  SELECT 1 FROM link_word rw
                  JOIN link r ON r.id = rw.link_id
                  WHERE rw.word_id = aw.word_id
                    AND r.relation NOT IN ('omits', 'expands')
                    AND ((r.from_text_id = a.from_text_id AND r.to_text_id = a.to_text_id)
                      OR (r.from_text_id = a.to_text_id AND r.to_text_id = a.from_text_id)))
            """),
        // A link nothing claims. Every loader writes its claim in the same transaction as the link,
        // so this is zero — and it is here because for one day it was not: the migration
        // backfilled the links that existed and nothing kept it up, so 403,343 links written
        // afterwards had none and the agreement measure reported the migration instead of the
        // corpus. A number that looks like an answer is worse than a missing one.
        (UnclaimedLinks,
            """
            SELECT count(*) FROM link l
            WHERE NOT EXISTS (SELECT 1 FROM link_claim c WHERE c.link_id = l.id)
            """),

        // What the readers are served of the claims: a link's set of methods and a source's count, kept beside the
        // claims by a trigger and by the mapping load. A served release has only these, so they must say what the
        // claims say.
        (ClaimsKeptApart, ClaimsKeptApartSql),

        // A link word's verse is its word's, kept beside it by a trigger and by the mapping load, because the readers find a
        // chapter's links by verse: a wrong one would hide a link from every chapter read.
        (LinkWordsInAnotherVerse, LinkWordsInAnotherVerseSql),

        // The same question asked of the annotations, and here for the same reason: an annotation
        // with nothing saying what asserted it is one nobody can weigh, and a card that names a person
        // with no account of how it knows is exactly what this schema was built to make impossible.
        // An annotation states its own method and source; a database built from the names files holds
        // no claims beside them, so a missing claim counts only where claims are kept at all.
        ("word annotations that say nothing of what asserted them",
            """
            SELECT count(*) FROM word_entity a
            WHERE btrim(a.source) = ''
               OR (EXISTS (SELECT 1 FROM word_entity_claim)
                   AND NOT EXISTS (SELECT 1 FROM word_entity_claim c WHERE c.word_id = a.word_id AND c.entity_id = a.entity_id))
            """),

        // Twenty-three men are called Zechariah, and no method that works from the name alone can
        // say which of them a verse means. Leaving such a word unannotated is the right answer, so
        // an annotation resolved through a number several people or places share is not an
        // incomplete answer -- it is a confident wrong one, and a reader cannot tell it from
        // scholarship. `strong-number` is the method that says nothing had to be chosen; where the
        // number is several records' and something else did the choosing -- the word's own form,
        // a reading, a person -- that method is the one on the row, and the row is not this.
        //
        // The name is looked for under whichever number the word carries. Asking only the Hebrew
        // column made the check unable to fail on a Greek word by construction, since a word
        // carrying G#### can never equal an H#### however wrong the annotation on it is, and half
        // the corpus was outside a guard that reported itself as passing. The two columns never
        // hold each other's prefix, so one comparison against either is exact.
        //
        // It counts places, not rows. Zion the settlement and Mount Zion its hill bear one number
        // and are one place; so are Samaria the city and the country called after it, and Egypt and
        // the river named after Egypt. A name row that says whose name it bears is that answer
        // written twice and not a rival, and counting the rows would take 146 words off Zion's page
        // for the crime of the hill having a page of its own. Jericho at Tell es Sultan and Jericho
        // at Tell el Alayiq say nothing of the kind, and this still fires for them -- which is why
        // no resolution annotates a word of H3405, and why which of the two a verse means is
        // the site split's work, under a method that says something did the choosing.
        //
        // A name carried onto a translation's word was resolved on the word it was carried from (the
        // note says which), so that word's number is the one asked: the translation's own number says
        // nothing of how the record was chosen.
        //
        // The numbers several records bear are counted once, not once per annotated word: asked per word, the
        // count over entity_name ran 632,000 times and took three minutes of the verification.
        ("words a name-resolution annotated although the name is several people's",
            $"""
             WITH shared AS MATERIALIZED (
                 SELECT s.strong_number FROM (
                     SELECT n.hebrew_strong_number AS strong_number, {EntityCandidates.Resolves} AS resolves FROM entity_name n
                     WHERE n.hebrew_strong_number IS NOT NULL
                     UNION ALL
                     SELECT n.greek_strong_number, {EntityCandidates.Resolves} FROM entity_name n
                     WHERE n.greek_strong_number IS NOT NULL) s
                 GROUP BY s.strong_number
                 HAVING count(DISTINCT s.resolves) > 1)
             SELECT count(*) FROM word_entity a
             JOIN word w ON w.id = coalesce(substring(a.note FROM '^through [A-Za-z0-9]+ word ([0-9]+)$')::bigint, a.word_id)
             WHERE a.method = 'strong-number'
               AND w.strong_number IN (SELECT strong_number FROM shared)
             """),

        // Two links naming exactly the same words in the same pair of texts are not two facts.
        // They are two methods agreeing, and agreeing is what link_claim is for -- one link with two
        // claims. Before that table existed there were 4,664 of these, every one the Ukrainian
        // interlinear and the aligner independently reaching the same word pair, stored as rivals,
        // and a Clear Bible set loaded over the aligner's links wrote 388,190 more in one step.
        //
        // The database now refuses them: every link carries the fingerprint of its words, kept by a
        // trigger whoever writes them, and a unique constraint over the pair and the fingerprint. So
        // this reads the constraint rather than every word of every link: it breaks if the constraint
        // is gone, or if a link has no fingerprint for it to compare.
        (SameWordsTwice,
            """
            SELECT (SELECT count(*) FROM link WHERE fingerprint IS NULL)
                 + CASE WHEN EXISTS (SELECT 1 FROM pg_constraint
                                     WHERE conname = 'ix_link_from_text_id_to_text_id_fingerprint'
                                       AND contype = 'u' AND convalidated)
                        THEN 0 ELSE 1 END
            """),

        // A link may name words in two verses on purpose — that is how "the word ended up
        // elsewhere" is said. It is only wrong when no verse link joins the two verses, because
        // then the corpus is claiming a correspondence across a boundary it does not believe in.
        //
        // The verse pairs the links cross are gathered first and each is looked up once. Asked of
        // every pair of words a link joins, the lookup ran 25 million times for 5,924 pairs and was
        // half the verification; joined through verse_link_verse alone, because the verse_link row
        // adds nothing the two membership rows do not already say.
        ("word links crossing a verse pair no verse link joins",
            """
            WITH crossing AS MATERIALIZED (
                SELECT DISTINCT f.link_id, fw.verse_id AS from_verse, tw.verse_id AS to_verse
                FROM link_word f
                JOIN word fw ON fw.id = f.word_id
                JOIN link_word t ON t.link_id = f.link_id AND t.side = 'to'
                JOIN word tw ON tw.id = t.word_id
                JOIN verse_reference fr ON fr.verse_id = fw.verse_id AND fr.is_primary
                JOIN verse_reference tr ON tr.verse_id = tw.verse_id AND tr.is_primary
                WHERE f.side = 'from'
                  AND (fr.canonical_book, fr.canonical_chapter, fr.canonical_verse)
                   <> (tr.canonical_book, tr.canonical_chapter, tr.canonical_verse)
            ),
            unjoined AS (
                SELECT p.from_verse, p.to_verse
                FROM (SELECT DISTINCT from_verse, to_verse FROM crossing) p
                WHERE NOT EXISTS (
                    SELECT 1 FROM verse_link_verse a
                    JOIN verse_link_verse b ON b.verse_link_id = a.verse_link_id AND b.verse_id = p.to_verse
                    WHERE a.verse_id = p.from_verse)
            )
            SELECT count(DISTINCT c.link_id)
            FROM crossing c
            JOIN unjoined u ON u.from_verse = c.from_verse AND u.to_verse = c.to_verse
            """),

        // A verse link is one statement of which verses correspond, and the same statement written
        // twice is not two witnesses: the reader joins the verses twice and the verse-pair counts read
        // both. The verse links' own step removes them on every load, so a count here is a writer that
        // went round it.
        // A relationship read from Scripture is a descriptor clause put where the page draws it,
        // and is only as good as the clause still standing behind it: same two records, same
        // relation, same verse. The relationships' own step settles them against the clauses on
        // every load, so a row here is one a later writer moved, kept or wrote twice without its
        // clause.
        ("relationships read from Scripture that no clause states, or that say again what another says",
            $"""
             SELECT (SELECT count(*) FROM entity_relationship r
                     WHERE r.source LIKE '{Sources.DescriptorReadingPrefix}%'
                       AND NOT EXISTS (
                           SELECT 1 FROM entity_descriptor d
                           WHERE d.entity_id = r.from_entity_id AND d.target_entity_id = r.to_entity_id
                             AND d.relation = r.type AND d.canonical_book = r.canonical_book
                             AND d.canonical_chapter = r.canonical_chapter AND d.canonical_verse = r.canonical_verse))
                  + (SELECT count(*) - count(DISTINCT (from_entity_id, to_entity_id, type))
                     FROM entity_relationship WHERE source LIKE '{Sources.DescriptorReadingPrefix}%')
             """),

        ("relationships of a record with itself",
            "SELECT count(*) FROM entity_relationship WHERE from_entity_id = to_entity_id"),

        // A cross reference or a topic's verse is a link the reader follows; one the frame does not
        // place opens nothing (Philemon 2:10, Mark 18:42).
        (ReferencesNoTextPlaces,
            """
            SELECT (SELECT count(*) FROM cross_reference c
                    WHERE NOT EXISTS (SELECT 1 FROM verse_reference v WHERE v.canonical_book = c.book
                                        AND v.canonical_chapter = c.chapter AND v.canonical_verse = c.verse)
                       OR NOT EXISTS (SELECT 1 FROM verse_reference v WHERE v.canonical_book = c.to_book
                                        AND v.canonical_chapter = c.to_chapter AND v.canonical_verse = c.to_verse)
                       OR (c.to_end_book IS NOT NULL
                           AND NOT EXISTS (SELECT 1 FROM verse_reference v WHERE v.canonical_book = c.to_end_book
                                             AND v.canonical_chapter = c.to_end_chapter AND v.canonical_verse = c.to_end_verse)))
                 + (SELECT count(*) FROM topic_reference r
                    WHERE NOT EXISTS (SELECT 1 FROM verse_reference v WHERE v.canonical_book = r.canonical_book
                                        AND v.canonical_chapter = r.canonical_chapter
                                        AND v.canonical_verse = coalesce(r.first_verse, v.canonical_verse))
                       OR (r.last_verse IS NOT NULL
                           AND NOT EXISTS (SELECT 1 FROM verse_reference v WHERE v.canonical_book = r.canonical_book
                                             AND v.canonical_chapter = r.canonical_chapter AND v.canonical_verse = r.last_verse)))
            """),

        // A man as somebody's mother is a reading of "the wife of Hodiah" that lost the wife.
        ("family relationships saying of a man what only a woman is, or of a woman what only a man is",
            $"""
             SELECT count(*) FROM entity_relationship r JOIN entity f ON f.id = r.from_entity_id
             WHERE (r.type IN ({Listed(KinRelations.SaidOfAMan)}) AND f.sex = 'female')
                OR (r.type IN ({Listed(KinRelations.SaidOfAWoman)}) AND f.sex = 'male')
             """),

        // "Mizraim begat Lehabim" is a people's descent and "the father of Bethlehem" its founder;
        // neither is a son or a father. A decision stands as decided, as it does in the loader.
        ("family relationships with a place, a people or anything but a person at either end, that nobody decided",
            $"""
             SELECT count(*) FROM entity_relationship r
             JOIN entity f ON f.id = r.from_entity_id JOIN entity t ON t.id = r.to_entity_id
             WHERE r.type IN ({Listed(KinRelations.All)})
               AND r.method <> '{EnumSpelling.Of(LinkMethod.Manual)}'
               AND (f.kind NOT IN ({People}) OR t.kind NOT IN ({People}))
             """),

        ("people who are their own forebear, one or two generations up",
            $"""
             WITH {ParentSql}
             SELECT count(DISTINCT p1.parent) FROM parent p1
             JOIN parent p2 ON p2.parent = p1.child
             LEFT JOIN parent p3 ON p3.parent = p2.child
             WHERE p2.child = p1.parent OR p3.child = p1.parent
             """),

        ("two people stated as parent and child and as siblings at once",
            $"""
             WITH {ParentSql},
             sibling AS (SELECT from_entity_id a, to_entity_id b FROM entity_relationship
                         WHERE type IN ({Listed(KinRelations.SiblingOf)}))
             SELECT count(DISTINCT (LEAST(p.parent, p.child), GREATEST(p.parent, p.child)))
             FROM parent p JOIN sibling s
               ON (s.a = p.parent AND s.b = p.child) OR (s.a = p.child AND s.b = p.parent)
             """),

        // Maachah is Abijam's mother and Asa's grandmother (1KI 15:2, 15:8); "his mother" of 15:10 is
        // the queen mother. A woman who is the mother of a man and of his son is that reading.
        ("women stated as the mother of a man and of his son at once",
            $"""
             WITH {ParentSql}
             SELECT count(DISTINCT (m.parent, m.child, g.child))
             FROM parent m
             JOIN entity w ON w.id = m.parent AND w.sex = 'female'
             JOIN parent g ON g.parent = m.child
             JOIN parent n ON n.parent = m.parent AND n.child = g.child
             """),

        ("people with two fathers, neither the other's forebear, that nobody decided are both stated",
            TwoFathersSql),

        // The renderings counted at build per spelling, held against the links they were counted from, on a sample of the
        // spellings: every edition a spelling's words are linked to, how many words each reaches by how many links, and how
        // many words each original stands behind.
        (RenderingsTheLinksDoNotGive, RenderingsSql),

        // The words the build listed behind each phrase of a Strong number, held against the links on a sample of numbers.
        (StrongPlacesTheLinksDoNotGive, StrongPlacesSql(StrongPlaceSample)),

        // How strongly each text's verses are linked to every text linked to it, counted at build, held against the links on a
        // sample of chapters.
        (StrengthTheLinksDoNotGive, StrengthSql(StrengthSample)),

        ("verse links saying again what another link of the same pair says",
            $"""
             SELECT count(*) - count(DISTINCT (s.from_text_id, s.to_text_id, s.relation, s.method, s.confidence,
                                               s.source, s.note, s.verses))
             FROM ({VerseLinkRule.Shapes}) s
             """),
    ];

    /// <summary>
    /// Links by how many claims stand on them.
    ///
    /// Counting distinct *methods* was wrong and read as a flat zero for the case it was built for:
    /// the Berean's own tables and Clear Bible's team are both <c>stated-by-source</c>, so 98,989
    /// links with two independent human witnesses counted as one. Two sources agreeing is the
    /// corroboration; which method each used is a separate question. A claim is unique on
    /// (link, method, source), so counting rows counts distinct answers.
    /// </summary>
    private const string AgreementSql =
        """
        SELECT claims, count(*)
        FROM (SELECT link_id, count(*) AS claims FROM link_claim GROUP BY link_id) c
        GROUP BY claims
        ORDER BY claims
        """;

    private const string SharedSql =
        """
        SELECT t.slug, s.labelled, count(*), sum(s.verses)::bigint
        FROM (SELECT v.text_id, bool_or(v.label <> '') AS labelled, count(*) AS verses
              FROM verse_reference r
              JOIN verse v ON v.id = r.verse_id
              WHERE r.is_primary
              GROUP BY v.text_id, r.canonical_book, r.canonical_chapter, r.canonical_verse
              HAVING count(*) > 1) s
        JOIN text t ON t.id = s.text_id
        GROUP BY t.slug, s.labelled
        ORDER BY t.slug, s.labelled
        """;

    /// <summary>How many chapters a <see cref="Stranded"/> row names.</summary>
    private const int StrandedChaptersNamed = 5;

    /// <summary>
    /// <see cref="Stranded"/>: for every pair of linked texts that both carry Strong numbers, the
    /// silent words whose number the other text prints, silent too, in the adjacent verse of the same
    /// chapter and nowhere in their own. Measured on 2026-09-27 in about half a minute.
    /// </summary>
    private static readonly string StrandedSql =
        $"""
        WITH numbers AS (
            SELECT w.id, w.text_id, w.verse_id, w.strong_number AS number
            FROM word w WHERE w.strong_number IS NOT NULL
            UNION
            SELECT w.id, w.text_id, w.verse_id, ws.number
            FROM word_strong ws JOIN word w ON w.id = ws.word_id
        ),
        numbered AS (SELECT DISTINCT text_id FROM numbers),
        pairs AS (
            SELECT DISTINCT l.from_text_id AS text_id, l.to_text_id AS witness_id
            FROM link l
            WHERE l.from_text_id IN (SELECT text_id FROM numbered)
              AND l.to_text_id IN (SELECT text_id FROM numbered)
        ),
        placed AS (
            SELECT p.text_id, p.witness_id, n.id, n.text_id AS owner, n.number,
                   r.canonical_book AS book, r.canonical_chapter AS chapter, r.canonical_verse AS verse
            FROM pairs p
            JOIN numbers n ON n.text_id IN (p.text_id, p.witness_id)
            JOIN verse_reference r ON r.verse_id = n.verse_id AND r.is_primary
        ),
        silent AS (
            SELECT pl.* FROM placed pl
            WHERE NOT EXISTS (
                SELECT 1 FROM link_word lw JOIN link l ON l.id = lw.link_id
                WHERE lw.word_id = pl.id
                  AND ((l.from_text_id = pl.text_id AND l.to_text_id = pl.witness_id)
                    OR (l.from_text_id = pl.witness_id AND l.to_text_id = pl.text_id)))
        ),
        stranded AS (
            SELECT s.text_id, s.witness_id, s.book, s.chapter, count(DISTINCT s.id) AS words
            FROM silent s
            WHERE s.owner = s.text_id
              AND EXISTS (
                  SELECT 1 FROM silent o
                  WHERE o.text_id = s.text_id AND o.witness_id = s.witness_id AND o.owner = s.witness_id
                    AND o.number = s.number AND o.book = s.book AND o.chapter = s.chapter
                    AND abs(o.verse - s.verse) = 1)
              AND NOT EXISTS (
                  SELECT 1 FROM placed h
                  WHERE h.text_id = s.text_id AND h.witness_id = s.witness_id AND h.owner = s.witness_id
                    AND h.number = s.number AND (h.book, h.chapter, h.verse) = (s.book, s.chapter, s.verse))
            GROUP BY 1, 2, 3, 4
        )
        SELECT t.slug, w.slug, sum(s.words)::bigint,
               (array_agg(coalesce(b.name, s.book::text) || ' ' || s.chapter
                          ORDER BY s.words DESC, s.book, s.chapter))[1:{StrandedChaptersNamed}]
        FROM stranded s
        JOIN text t ON t.id = s.text_id
        JOIN text w ON w.id = s.witness_id
        LEFT JOIN book b ON b.text_id = s.text_id AND b.canonical_ordinal = s.book
        GROUP BY t.slug, w.slug
        ORDER BY sum(s.words) DESC, t.slug, w.slug
        """;

    public Task<CorpusMeasures> Measure(CancellationToken cancellationToken = default) => Measure(null, cancellationToken);

    /// <summary>
    /// The measures <paramref name="wanted"/> names (by the name each is logged under, or <c>integrity</c> for every integrity
    /// check), or all of them; a measure not asked for comes back empty and an integrity check not asked for is left out.
    /// <paramref name="analyzed"/> says the caller has just analyzed every table it wrote, so the statistics are not taken again
    /// (a build validating its foreign keys meanwhile holds the lock ANALYZE waits for).
    /// </summary>
    public async Task<CorpusMeasures> Measure(Func<string, bool>? wanted, CancellationToken cancellationToken = default, bool analyzed = false)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var took = Stopwatch.StartNew();

        // Planned against what the load just wrote, not against whatever autovacuum last sampled
        // before it. Statistics saying link words are nearly all on the 'from' side — true of an
        // earlier, smaller state of the table — make the contention sweep nest a loop over every
        // link; it then does not finish in fifteen minutes, where with fresh statistics it takes a
        // second.
        if (!analyzed)
        {
            await using var analyze = new NpgsqlCommand("ANALYZE", connection);
            await analyze.ExecuteNonQueryAsync(cancellationToken);
        }

        logger.LogInformation("Verify: statistics in {Seconds:F1} s", took.Elapsed.TotalSeconds);

        var votersLoaded = await db.Texts
            .Where(t => t.Slug == Voted || t.Slug == FirstVoter || t.Slug == SecondVoter)
            .CountAsync(cancellationToken) == 3;
        var profiled = await db.StrongProfiles.CountAsync(p => p.Occurrences != null, cancellationToken);

        // A test measures inside a transaction its rows were never committed from, and only the
        // connection holding it can see them.
        var sessions = new Sessions(connection, db.Database.CurrentTransaction is null ? parallel : 1, logger, cancellationToken)
        {
            Wanted = wanted ?? (_ => true),
        };

        var stranded = sessions.Read("stranded", StrandedSql, reader => new Stranded(
            reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2), reader.GetFieldValue<string[]>(3)), hashed: true);

        // Word ids are hashes of their keys, so the word table's id order is no order on disk: a merge join that walks it by id
        // reads its pages at random. Hashed instead, unaligned took 48 s where it took 108 s, contention 54 s where 76 s and
        // stranded 45 s where 52 s (2026-11-11, the same rows); reach gains nothing and stays as it is. Coverage is planned as
        // a merge over pk_word only with core-db's settings (a 12 GB cache), and took 184 s there against 108 s hashed
        // (2026-11-18, a copy of a fresh build).
        var coverage = sessions.Read("coverage", CoverageSql, reader => new Coverage(
            reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3),
            (int)reader.GetInt64(4), (int)reader.GetInt64(5), (int)reader.GetInt64(6),
            (int)reader.GetInt64(7), (int)reader.GetInt64(8)), hashed: !served);

        // Not on a served target (one core, 16 MB of work memory): there the planner thinks the claimed words are 3.4 million
        // where they are 19 million, hashes them anyway, and unaligned ran past the 30-minute timeout on the rehearsal of
        // 20261117a; merged instead it took 57 s.
        var unaligned = sessions.Read("unaligned", UnalignedSql, reader => new Unaligned(
            reader.GetString(0), reader.GetInt32(1), reader.GetString(2), (int)reader.GetInt64(3), (int)reader.GetInt64(4)),
            hashed: !served, merged: served);

        var pairing = sessions.Read("pairing", PairingSql, reader => new Pairing(
            reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3),
            (int)reader.GetInt64(4), (int)reader.GetInt64(5), reader.GetFieldValue<string[]>(6)));

        var contention = served
            ? Task.FromResult(new List<Contention>())
            : sessions.Read("contention", ContentionSql, reader => new Contention(
                reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3),
                (int)reader.GetInt64(4), (int)reader.GetInt64(5)), hashed: true);

        // Single-threaded, deliberately. These sweep every link in the corpus, and Postgres
        // parallelises them across workers that share their sort state through /dev/shm — which a
        // container gives 64 MB of by default. The duplicate-link check exhausted it and the whole
        // verification died with "No space left on device", which is a true sentence about a
        // segment nobody sized and a false one about the disk. Raising it belongs in the frozen
        // repository's compose file; not needing it belongs here.
        var integrity = Integrity
            .Select(check => served && OnServedCopy.TryGetValue(check.Breaks, out var asked) ? (check.Breaks, Sql: asked) : (check.Breaks, Sql: (string?)check.Sql))
            .Where(check => check.Sql is not null)
            .Select(check => sessions.Read(check.Breaks, check.Sql!,
                reader => new IntegrityCheck(check.Breaks, (int)reader.GetInt64(0)), singleThreaded: true, integrity: true,
                hashed: HashedChecks.Contains(check.Breaks) || (!served && HashedOffServed.Contains(check.Breaks))))
            .ToList();

        var reach = sessions.Read("reach", ReachSql,
            reader => (Witness: reader.GetString(0), From: reader.GetString(1),
                       Lexical: (int)reader.GetInt64(2), Reached: (int)reader.GetInt64(3),
                       Method: reader.IsDBNull(4) ? null : reader.GetString(4)));

        var crowding = sessions.Read("crowding", CrowdingSql, reader => new Crowding(
            reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3)));

        var absence = sessions.Read("absence", AbsenceSql,
            reader => (Text: reader.GetString(0), Against: reader.GetString(1),
                       Ordinal: reader.GetInt32(2), Book: reader.GetString(3),
                       Omits: (int)reader.GetInt64(4), Expands: (int)reader.GetInt64(5)));

        var agreement = served
            ? Task.FromResult(new List<Agreement>())
            : sessions.Read("agreement", AgreementSql, reader => new Agreement((int)reader.GetInt64(0), (int)reader.GetInt64(1)));

        // Empty until both voters are loaded, which is silence rather than a claim that Nestle agrees
        // with nobody: a corpus without them would report every word of his as decided by an edition
        // it does not hold.
        var vote = votersLoaded
            ? sessions.Read("vote", VoteSql, reader => new Vote(
                    Voted, FirstVoter, SecondVoter,
                    (int)reader.GetInt64(0), (int)reader.GetInt64(1), (int)reader.GetInt64(2),
                    (int)reader.GetInt64(3), (int)reader.GetInt64(4)),
                parameters: command =>
                {
                    command.Parameters.AddWithValue("text", Voted);
                    command.Parameters.AddWithValue("first", FirstVoter);
                    command.Parameters.AddWithValue("second", SecondVoter);
                    command.Parameters.AddWithValue("voters", new[] { FirstVoter, SecondVoter });
                })
            : Task.FromResult(new List<Vote>());

        var shared = sessions.Read("shared addresses", SharedSql, reader => new SharedAddresses(
            reader.GetString(0), reader.GetBoolean(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3)));

        var counted = sessions.Read("lexicon counts", LexiconCountSql, reader => new CountDisagreement(
            reader.GetString(0), reader.GetInt32(1), (int)reader.GetInt64(2)));

        var variation = sessions.Read("variation", VariationSql, reader => new Variation(
                reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3),
                (int)reader.GetInt64(4)),
            parameters: command =>
            {
                command.Parameters.AddWithValue("source", SeptuagintLinks.Source);
                command.Parameters.AddWithValue("texts", Varied);
            });

        var accounted = sessions.Read("accounted", AccountedSql, reader => new PairAccount(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), (int)reader.GetInt64(3), (int)reader.GetInt64(4),
                (int)reader.GetInt64(5), (int)reader.GetInt64(6), (int)reader.GetInt64(7)),
            parameters: command =>
            {
                command.Parameters.AddWithValue("settled", Sources.SettledCredit);
                command.Parameters.AddWithValue("inherited", Sources.InheritedCredit);
            });

        var twoParents = sessions.Read("two parents", TwoParentsSql, reader => new TwoParents(
            reader.GetString(0), reader.GetString(1), reader.GetFieldValue<string[]>(2)));

        await sessions.Run();
        var lexiconCounted = await counted;
        LexiconCounts? lexicon = profiled == 0
            ? null
            : new LexiconCounts(
                profiled,
                profiled - lexiconCounted.Count,
                lexiconCounted.Count(d => d.Counted == 0),
                [.. lexiconCounted.OrderByDescending(d => Math.Abs(d.Stated - d.Counted)).ThenBy(d => d.Number).Take(LargestDisagreements)]);

        var integrityFound = new List<IntegrityCheck>(Integrity.Length);
        foreach (var check in integrity)
        {
            if ((await check).SingleOrDefault() is { } found)
            {
                integrityFound.Add(found);
            }
        }

        logger.LogInformation("Verify: measured in {Seconds:F1} s over {Sessions} session(s)",
            took.Elapsed.TotalSeconds, sessions.Degree);

        var parents = await twoParents;
        if (parents.Count > 0)
        {
            logger.LogWarning(
                "{Count} people are stated as the child of two fathers or two mothers. Most are the text's own variants; "
                + "any other is one man held as two records or two men held as one: {Children}",
                parents.Count,
                string.Join("; ", parents.Select(p => $"{p.Child} ({string.Join(", ", p.Parents)})")));
        }

        return new CorpusMeasures(
            await coverage, Reach.Gather(await reach), await contention, await crowding, Absence.Gather(await absence),
            await pairing, await agreement, await vote, integrityFound, await shared, await unaligned,
            await stranded, await variation, lexicon, parents, await accounted);
    }

    /// <summary>
    /// The connections the measures run on. One is the context's own, and the measures take turns on
    /// it; more open beside it, each measure on one of its own, because every measure is a read of
    /// its own and the slowest of them alone is a fraction of the whole.
    /// </summary>
    private sealed class Sessions(
        NpgsqlConnection own,
        int degree,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        /// <summary>
        /// Seconds each measure took on the whole corpus with six sessions, beside a build's page documents (2026-11-18), so
        /// the longest start first and the last to start are short. Only the order they start in comes from here.
        /// </summary>
        private static readonly Dictionary<string, double> Expected = new(StringComparer.Ordinal)
        {
            ["reach"] = 258,
            ["unaligned"] = 252,
            ["contention"] = 231,
            ["word links crossing a verse pair no verse link joins"] = 215,
            ["coverage"] = 191,
            ["link words whose text disagrees with the link's own"] = 183,
            ["stranded"] = 119,
            ["words shown as having no counterpart and as rendered at once"] = 69,
            ["crowding"] = 55,
            ["pairing"] = 40,
            ["verse links saying again what another link of the same pair says"] = 38,
            ["variation"] = 33,
            ["links naming no word on either side"] = 27,
            ["absences whose relation contradicts the side the words are on"] = 26,
            ["words going with a word of another text, or on a link that renders nothing"] = 25,
            ["cross references and topic verses naming a verse no text places"] = 21,
            ["absence"] = 17,
            ["agreement"] = 8,
            ["links no claim stands on, so nothing says what asserted them"] = 8,
        };

        private readonly List<(double Expected, Func<Task> Start)> _waiting = [];

        public int Degree { get; } = Math.Max(1, degree);

        public Func<string, bool> Wanted { get; init; } = _ => true;

        public Task<List<T>> Read<T>(
            string what,
            string sql,
            Func<NpgsqlDataReader, T> row,
            Action<NpgsqlCommand>? parameters = null,
            bool singleThreaded = false,
            bool integrity = false,
            bool hashed = false,
            bool merged = false)
        {
            if (!Wanted(what) && !(integrity && Wanted(IntegrityName)))
            {
                return Task.FromResult(new List<T>());
            }

            var result = new TaskCompletionSource<List<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Add((Expected.GetValueOrDefault(what), async () =>
            {
                try
                {
                    result.SetResult(await Measure(what, sql, row, parameters, singleThreaded, hashed, merged));
                }
                catch (Exception exception)
                {
                    result.SetException(exception);
                    throw;
                }
            }));
            return result.Task;
        }

        /// <summary>Every measure asked for, at most <see cref="Degree"/> at once, the longest first.</summary>
        public async Task Run()
        {
            using var free = new SemaphoreSlim(Degree);
            async Task Next(Func<Task> start)
            {
                await free.WaitAsync(cancellationToken);
                try
                {
                    await start();
                }
                finally
                {
                    free.Release();
                }
            }

            await Task.WhenAll(_waiting.OrderByDescending(measure => measure.Expected).Select(measure => Next(measure.Start)).ToList());
        }

        private async Task<List<T>> Measure<T>(
            string what,
            string sql,
            Func<NpgsqlDataReader, T> row,
            Action<NpgsqlCommand>? parameters,
            bool singleThreaded,
            bool hashed,
            bool merged)
        {
            var took = Stopwatch.StartNew();
            await using var opened = Degree > 1 ? own.CloneWith(own.ConnectionString) : null;
            if (opened is not null)
            {
                await opened.OpenAsync(cancellationToken);
            }

            var connection = opened ?? own;
            if (singleThreaded)
            {
                await Execute(connection, "SET max_parallel_workers_per_gather = 0");
            }

            if (hashed)
            {
                await Execute(connection, "SET enable_mergejoin = off");
            }

            if (merged)
            {
                await Execute(connection, "SET enable_hashjoin = off");
            }

            List<T> rows;
            try
            {
                rows = await CorpusCheck.Read(connection, sql, cancellationToken, row, parameters);
            }
            finally
            {
                if (singleThreaded)
                {
                    await Execute(connection, "RESET max_parallel_workers_per_gather");
                }

                if (hashed)
                {
                    await Execute(connection, "RESET enable_mergejoin");
                }

                if (merged)
                {
                    await Execute(connection, "RESET enable_hashjoin");
                }
            }

            logger.LogInformation("Verify: {What} in {Seconds:F1} s", what, took.Elapsed.TotalSeconds);
            return rows;
        }

        private async Task Execute(NpgsqlConnection connection, string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>The editions whose places of variation are counted against each text they are joined to by their letters.</summary>
    private static readonly string[] Varied = [SblgntTextSource.Slug];

    /// <summary>
    /// <see cref="Variation"/>: the words of the edition walked in order within each verse of the
    /// frame, each with the position of the word it equals in the other edition. A unit opens on a
    /// word with no equal after one that has one, and on a word whose equal does not follow the
    /// previous word's — the other edition has words there this one has not — and at either end of a
    /// verse whose first or last word is equal to something other than the other's first or last.
    /// </summary>
    private const string VariationSql =
        """
        WITH pairs AS (
            SELECT DISTINCT l.from_text_id, l.to_text_id
            FROM link l
            JOIN provenance p ON p.id = l.provenance_id
            JOIN text f ON f.id = l.from_text_id
            WHERE p.source = @source AND f.slug = ANY(@texts)
        ),
        here AS (
            SELECT pr.from_text_id, pr.to_text_id, r.canonical_book AS book, r.canonical_chapter AS chapter,
                   r.canonical_verse AS verse, w.id,
                   row_number() OVER (PARTITION BY pr.to_text_id, r.canonical_book, r.canonical_chapter, r.canonical_verse
                                      ORDER BY v.chapter_number, v.number, w.position) AS at
            FROM pairs pr
            JOIN word w ON w.text_id = pr.from_text_id
            JOIN verse v ON v.id = w.verse_id
            JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
        ),
        there AS (
            SELECT pr.from_text_id, pr.to_text_id, r.canonical_book AS book, r.canonical_chapter AS chapter,
                   r.canonical_verse AS verse, w.id,
                   row_number() OVER (PARTITION BY pr.to_text_id, r.canonical_book, r.canonical_chapter, r.canonical_verse
                                      ORDER BY v.chapter_number, v.number, w.position) AS at
            FROM pairs pr
            JOIN word w ON w.text_id = pr.to_text_id
            JOIN verse v ON v.id = w.verse_id
            JOIN verse_reference r ON r.verse_id = v.id AND r.is_primary
        ),
        sizes AS (
            SELECT to_text_id, book, chapter, verse, max(at) AS words
            FROM there GROUP BY 1, 2, 3, 4
        ),
        same AS (
            SELECT pr.to_text_id, f.word_id AS here_id, t.word_id AS there_id
            FROM pairs pr
            JOIN link l ON l.from_text_id = pr.from_text_id AND l.to_text_id = pr.to_text_id AND l.relation = 'equals'
            JOIN link_word f ON f.link_id = l.id AND f.side = 'from'
            JOIN link_word t ON t.link_id = l.id AND t.side = 'to'
        ),
        walked AS (
            SELECT h.from_text_id, h.to_text_id, h.book, h.chapter, h.verse, sz.words, th.at AS partner,
                   lag(th.at) OVER w AS previous_partner,
                   lag(h.at) OVER w AS previous_at,
                   lag(th.at IS NOT NULL) OVER w AS previous_same,
                   lead(h.at) OVER w AS next_at
            FROM here h
            JOIN sizes sz ON sz.to_text_id = h.to_text_id AND sz.book = h.book AND sz.chapter = h.chapter AND sz.verse = h.verse
            LEFT JOIN same s ON s.to_text_id = h.to_text_id AND s.here_id = h.id
            LEFT JOIN there th ON th.to_text_id = h.to_text_id AND th.id = s.there_id
            WINDOW w AS (PARTITION BY h.to_text_id, h.book, h.chapter, h.verse ORDER BY h.at)
        ),
        units AS (
            SELECT from_text_id, to_text_id,
                   count(*) FILTER (WHERE partner IS NULL AND (previous_at IS NULL OR previous_same))
                 + count(*) FILTER (WHERE partner IS NOT NULL AND previous_same AND partner <> previous_partner + 1)
                 + count(*) FILTER (WHERE partner IS NOT NULL AND previous_at IS NULL AND partner > 1)
                 + count(*) FILTER (WHERE partner IS NOT NULL AND next_at IS NULL AND partner < words) AS units
            FROM walked
            GROUP BY from_text_id, to_text_id, book, chapter, verse
        )
        SELECT f.slug, t.slug, sum(u.units), count(*) FILTER (WHERE u.units > 0), count(*)
        FROM units u
        JOIN text f ON f.id = u.from_text_id
        JOIN text t ON t.id = u.to_text_id
        GROUP BY f.slug, t.slug
        ORDER BY f.slug, t.slug
        """;

    /// <summary>How many of the numbers the compiler's count parts from BHSA's on most are kept to name.</summary>
    private const int LargestDisagreements = 50;

    /// <summary>
    /// Every Hebrew number whose count in the compiler's profile is not the number of BHSA words
    /// carrying it as their own Strong number. One pass over BHSA's words, grouped.
    /// </summary>
    private static readonly string LexiconCountSql =
        $"""
         WITH counted AS (
             SELECT w.strong_number AS number, count(*) AS counted
             FROM word w
             WHERE w.text_id = (SELECT id FROM text WHERE slug = '{BhsaTextSource.Slug}')
               AND w.strong_number LIKE 'H%'
             GROUP BY w.strong_number
         )
         SELECT p.strong_number, p.occurrences, coalesce(c.counted, 0)
         FROM strong_profile p
         LEFT JOIN counted c ON c.number = p.strong_number
         WHERE p.occurrences <> coalesce(c.counted, 0)
         """;

    /// <summary>The edition Nestle voted, and the two of his three voters the corpus holds.</summary>
    private const string Voted = NestleTextSource.Slug;

    private const string FirstVoter = TischendorfTextSource.Slug;

    private const string SecondVoter = WestcottHortTextSource.Slug;

    /// <summary>
    /// Measures the corpus, stores the row, and says how it compares with the load before it. The
    /// comparison is the reason the row exists: a number nobody remembers is a number that can fall
    /// without anybody noticing.
    /// </summary>
    public async Task<VerificationRun> Record(CancellationToken cancellationToken = default) =>
        await Record(await Measure(cancellationToken), cancellationToken);

    /// <summary>Stores measures already taken, for a caller that had to judge them first.</summary>
    public async Task<VerificationRun> Record(CorpusMeasures measures, CancellationToken cancellationToken = default)
    {
        var previous = await db.VerificationRuns.OrderByDescending(v => v.RanAt).FirstOrDefaultAsync(cancellationToken);

        var verification = new VerificationRun
        {
            RanAt = DateTimeOffset.UtcNow,
            Broken = measures.Broken,
            Rendered = measures.Rendered,
            RenderedWords = measures.RenderedWords,
            Words = measures.Words,
            Measures = JsonSerializer.SerializeToDocument(measures, MeasureJson),
        };

        db.VerificationRuns.Add(verification);
        await db.SaveChangesAsync(cancellationToken);

        Report(verification, previous);
        return verification;
    }

    private void Report(VerificationRun current, VerificationRun? previous)
    {
        if (current.Broken > 0)
        {
            logger.LogError(
                "The corpus breaks {Broken} integrity checks; /v1/health names them and none of them is a " +
                "measurement — each is a shape no correct load produces",
                current.Broken);
        }

        var crowded = Crowded(SharedOf(previous), SharedOf(current) ?? []);
        if (crowded.Count > 0)
        {
            logger.LogWarning(
                "More verses of one text now share a canonical address without a letter to say why than last " +
                "time, which is the frame merging a division it used to keep: {Crowded}",
                string.Join("; ", crowded.Select(now => $"{now.Text} {now.Addresses} addresses, {now.Verses} verses")));
        }

        if (previous is null)
        {
            logger.LogInformation(
                "Verified: {Rendered:P1} of the words in a linked text reach a witness or are shown to have none", current.Rendered);
            return;
        }

        var fallen = Fallen(CoverageOf(previous), CoverageOf(current));
        if (fallen.Count > 0)
        {
            logger.LogWarning(
                "Verified: {Rendered:P1} of the words in a linked text reach a witness or are shown to have none, {Before:P1} last time. " +
                "A text that reaches fewer of its words than it did before has lost something: {Fallen}",
                current.Rendered, previous.Rendered,
                string.Join("; ", fallen.Select(pair =>
                    $"{pair.Now.Text} {pair.Now.Section} {pair.Now.Share:P1}, down from {pair.Before.Share:P1}")));
            return;
        }

        logger.LogInformation(
            "Verified: {Rendered:P1} of the words in a linked text reach a witness or are shown to have none, {Before:P1} last time",
            current.Rendered, previous.Rendered);
    }

    /// <summary>
    /// How far the share may fall before it is worth saying so. Loads differ by a link or two
    /// without anything being wrong; a tenth of a point is not that.
    /// </summary>
    private const double Tolerance = 0.001;

    /// <summary>
    /// The sections of a text that reach a smaller share of their words than they did last time.
    ///
    /// Compared text by text rather than across the corpus, because the corpus-wide share falls
    /// whenever a text below its mean is linked for the first time — Kulish joining at 82% took it
    /// from 92.0% to 90.8% with nothing anywhere lost. A section that is new has nothing to fall from.
    /// </summary>
    public static IReadOnlyList<(Coverage Before, Coverage Now)> Fallen(
        IReadOnlyList<Coverage> previous,
        IReadOnlyList<Coverage> current)
    {
        var before = previous.ToDictionary(c => (c.Text, c.Section));
        return current
            .Where(now => now.Promised > 0)
            .Select(now => (Found: before.TryGetValue((now.Text, now.Section), out var was), Before: was, Now: now))
            .Where(pair => pair.Found && pair.Before!.Promised > 0 && pair.Now.Share < pair.Before.Share - Tolerance)
            .Select(pair => (pair.Before!, pair.Now))
            .ToList();
    }

    /// <summary>
    /// The texts whose unlettered shared addresses grew since the previous run. A text new to the
    /// corpus is compared with nothing and reported by the count alone, which is what a first run
    /// of this measure also does.
    /// </summary>
    public static IReadOnlyList<SharedAddresses> Crowded(
        IReadOnlyList<SharedAddresses>? previous,
        IReadOnlyList<SharedAddresses> current)
    {
        if (previous is null)
        {
            return [];
        }

        var before = previous.Where(s => !s.Labelled).ToDictionary(s => s.Text, s => s.Addresses);
        return
        [
            .. current.Where(now => !now.Labelled
                                    && before.TryGetValue(now.Text, out var was)
                                    && now.Addresses > was),
        ];
    }

    /// <summary>Null for a run recorded before the measure existed, so it is compared with nothing.</summary>
    public static IReadOnlyList<SharedAddresses>? SharedOf(VerificationRun? run) =>
        run is not null
        && run.Measures.RootElement.TryGetProperty(nameof(CorpusMeasures.Shared).ToLowerInvariant(), out var shared)
            ? shared.Deserialize<List<SharedAddresses>>(MeasureJson) ?? []
            : null;

    public static IReadOnlyList<Coverage> CoverageOf(VerificationRun run) =>
        run.Measures.RootElement.TryGetProperty(nameof(CorpusMeasures.Coverage).ToLowerInvariant(), out var coverage)
            ? coverage.Deserialize<List<Coverage>>(MeasureJson) ?? []
            : [];

    private static readonly JsonSerializerOptions MeasureJson =
        new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private static async Task<List<T>> Read<T>(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        Func<NpgsqlDataReader, T> row,
        Action<NpgsqlCommand>? parameters = null)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        parameters?.Invoke(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(row(reader));
        }

        return rows;
    }
}
