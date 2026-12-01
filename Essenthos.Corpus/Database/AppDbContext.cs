using Essenthos.Core.Database.Entities;
using Essenthos.Core.Database.Entities.Enums;
using Essenthos.Core.Strong;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Essenthos.Core.Database;

/// <summary>
/// The witness model: texts, the relations between them, each text's own books, chapters, verses
/// and words, the canonical frame that places every verse in one address space, and the links that
/// state which words of one text correspond to which words of another.
/// </summary>
public class AppDbContext : DbContext
{
    /// <summary>
    /// The collation of the folded forms a search matches (<see cref="Word.NormalisedText"/>, <see cref="Word.GraphicalText"/>,
    /// <see cref="TextForm.Form"/>, <see cref="WordRendering.Form"/>, <see cref="WordRenderingWitness.Form"/>): they are only
    /// compared for equality, LIKE and grouping, and every order shown to a reader is made in code by code point. Under the
    /// database's en_US.utf8 an index on them sorts every script through strcoll; in C it compares bytes, and the word index
    /// builds in a seventh to a twelfth of the time. The columns compared with each other share it, so a join between them
    /// keeps its index: a column of the default collation compared with one of these is compared in C, and its own index
    /// cannot serve that comparison.
    /// </summary>
    public const string FormCollation = "C";

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    /// <summary>
    /// A <see cref="Provenance"/> created in code is a lookup, not a new row: before anything is
    /// written, every one added is resolved to the row holding the same source and note, written if
    /// there is none, and the links and claims that named a copy are pointed at the one kept.
    /// </summary>
    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        await ResolveProvenances(cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ResolveProvenances(CancellationToken.None).GetAwaiter().GetResult();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private async Task ResolveProvenances(CancellationToken cancellationToken)
    {
        ChangeTracker.DetectChanges();
        var added = ChangeTracker.Entries<Provenance>().Where(e => e.State == EntityState.Added).ToList();
        if (added.Count == 0)
        {
            return;
        }

        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            Dictionary<(string Source, string? Note), int> ids;
            try
            {
                ids = await ProvenanceIds.Of(
                    (NpgsqlConnection)Database.GetDbConnection(),
                    (NpgsqlTransaction?)Database.CurrentTransaction?.GetDbTransaction(),
                    added.Select(e => (e.Entity.Source, e.Entity.Note)),
                    cancellationToken);
            }
            catch (PostgresException refused)
            {
                // The database's own rules on a source -- never empty -- refuse it here, before the
                // rows that point at it, and the caller sees the refusal a save reports.
                throw new DbUpdateException(
                    $"A source was refused: {refused.MessageText}. Every link and claim names the file, " +
                    "the algorithm or the person it rests on.", refused);
            }

            var kept = ChangeTracker.Entries<Provenance>()
                .Where(e => e.State != EntityState.Added)
                .Select(e => e.Entity)
                .ToDictionary(p => p.Id);

            foreach (var entry in added)
            {
                var id = ids[(entry.Entity.Source, entry.Entity.Note)];
                if (kept.TryGetValue(id, out var keeper))
                {
                    foreach (var link in ChangeTracker.Entries<Link>().Where(l => l.Entity.Provenance == entry.Entity))
                    {
                        link.Reference(l => l.Provenance).CurrentValue = keeper;
                    }

                    foreach (var claim in ChangeTracker.Entries<LinkClaim>().Where(c => c.Entity.Provenance == entry.Entity))
                    {
                        claim.Reference(c => c.Provenance).CurrentValue = keeper;
                    }

                    entry.State = EntityState.Detached;
                    continue;
                }

                var key = entry.Property(p => p.Id);
                key.CurrentValue = id;
                key.IsTemporary = false;
                entry.State = EntityState.Unchanged;
                kept[id] = entry.Entity;
            }
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }

        ChangeTracker.DetectChanges();
    }

    public DbSet<Text> Texts { get; set; } = null!;

    public DbSet<TextRelation> TextRelations { get; set; } = null!;

    public DbSet<Book> Books { get; set; } = null!;

    public DbSet<Chapter> Chapters { get; set; } = null!;

    public DbSet<Verse> Verses { get; set; } = null!;

    public DbSet<VerseNote> VerseNotes { get; set; } = null!;

    public DbSet<BookNote> BookNotes { get; set; } = null!;

    public DbSet<ChapterNote> ChapterNotes { get; set; } = null!;

    public DbSet<Word> Words { get; set; } = null!;

    public DbSet<VerseReference> VerseReferences { get; set; } = null!;

    public DbSet<StatedVerseNumber> StatedVerseNumbers { get; set; } = null!;

    public DbSet<Link> Links { get; set; } = null!;

    public DbSet<LinkWord> LinkWords { get; set; } = null!;

    /// <summary>
    /// Every method that says a link is true. The link keeps the strongest as its own answer; this
    /// is where the others live, and where agreement between them becomes countable.
    /// </summary>
    public DbSet<LinkClaim> LinkClaims { get; set; } = null!;

    /// <summary>The distinct sources and notes the links and their claims point at.</summary>
    public DbSet<Provenance> Provenances { get; set; } = null!;

    /// <summary>
    /// EVIDENTIA's passes, what each decided about each word, and what a person said about it. None
    /// of it is corpus: a decision reaches <see cref="Links"/> only through an approved review.
    /// </summary>
    public DbSet<EvidentiaRun> EvidentiaRuns { get; set; } = null!;

    public DbSet<EvidentiaDecision> EvidentiaDecisions { get; set; } = null!;

    public DbSet<EvidentiaReview> EvidentiaReviews { get; set; } = null!;

    /// <summary>Words an applied absence took out of an aligner's link, with all the link said, so it can be undone.</summary>
    public DbSet<EvidentiaWithdrawal> EvidentiaWithdrawals { get; set; } = null!;

    public DbSet<VerseLink> VerseLinks { get; set; } = null!;

    public DbSet<VerseLinkVerse> VerseLinkVerses { get; set; } = null!;

    /// <summary>The spans a text's own analysis names — clauses, phrases, sentences.</summary>
    public DbSet<WordGroup> WordGroups { get; set; } = null!;

    public DbSet<WordGroupWord> WordGroupWords { get; set; } = null!;

    /// <summary>Strong's concordance, which a word reaches by number rather than by key.</summary>
    public DbSet<StrongEntry> StrongEntries { get; set; } = null!;

    /// <summary>
    /// Strong's four prose fields in a reader's language, beside the English rather than over it.
    /// </summary>
    public DbSet<StrongEntryTranslation> StrongEntryTranslations { get; set; } = null!;

    /// <summary>
    /// A lexicon's short glosses, keyed by the dictionary form and the number it files each under.
    /// </summary>
    public DbSet<LexiconGloss> LexiconGlosses { get; set; } = null!;
    public DbSet<GeezLexiconEntry> GeezLexiconEntries { get; set; } = null!;

    /// <summary>Dillmann's senses rendered from his Latin into the reader's languages by a language model.</summary>
    public DbSet<GeezLexiconRendering> GeezLexiconRenderings { get; set; } = null!;

    /// <summary>What a Ge'ez word means where it stands, as a language model read it beside the Greek.</summary>
    public DbSet<GeezWordGloss> GeezWordGlosses { get; set; } = null!;

    /// <summary>What each written form of the originals means in the reader's language, as a language model rendered it.</summary>
    public DbSet<FormMeaning> FormMeanings { get; set; } = null!;

    /// <summary>The form of <see cref="FormMeanings"/> each word of BHSA and Nestle 1904 is.</summary>
    public DbSet<FormOccurrence> FormOccurrences { get; set; } = null!;

    /// <summary>What a commentary wrote, each comment over the span of the text it was written on.</summary>
    public DbSet<CommentaryEntry> CommentaryEntries { get; set; } = null!;

    public DbSet<LexiconArticle> LexiconArticles { get; set; } = null!;

    /// <summary>
    /// Strong numbers proposed for a word, with what proposed them. Separate from
    /// <c>word.strong_number</c>, which means a source stated it.
    /// </summary>
    public DbSet<WordStrong> WordStrongs { get; set; } = null!;

    /// <summary>Which word a pronoun refers back to, and who says so. Not a name: the record is whatever that word names.</summary>
    public DbSet<WordReferent> WordReferents { get; set; } = null!;

    /// <summary>
    /// Second analyses of a word, from a source other than the text it belongs to. Separate from
    /// <c>word.morphology</c>, which is what that word's own edition says, and never merged into
    /// it: two morphologies that disagree are a finding, not a field to overwrite.
    /// </summary>
    public DbSet<WordParsing> WordParsings { get; set; } = null!;

    /// <summary>
    /// Which peoples the dictionary says are named after whom, read out of its own prose. Keyed on
    /// the lexeme rather than on two entities, because the claim is about two words; both ends
    /// reach a page where the encyclopedia holds one.
    /// </summary>
    public DbSet<StrongGentilic> StrongGentilics { get; set; } = null!;

    /// <summary>What each load measured about the corpus it wrote, one row per load.</summary>
    public DbSet<VerificationRun> VerificationRuns { get; set; } = null!;

    /// <summary>The label a released corpus carries inside its dump. Empty in a working copy.</summary>
    public DbSet<CorpusRelease> CorpusReleases { get; set; } = null!;

    /// <summary>The people, places and peoples the text names, and where it names them.</summary>
    public DbSet<Entity> Entities { get; set; } = null!;

    public DbSet<EntityName> EntityNames { get; set; } = null!;

    public DbSet<EntityRelationship> EntityRelationships { get; set; } = null!;

    public DbSet<EntityVerse> EntityVerses { get; set; } = null!;

    /// <summary>
    /// What established a record this corpus wrote itself. Empty for every record a dataset
    /// supplied, whose <c>source</c> is the whole answer.
    /// </summary>
    public DbSet<EntityClaim> EntityClaims { get; set; } = null!;

    /// <summary>Who else a record might be, where the evidence does not decide.</summary>
    public DbSet<EntityAlternative> EntityAlternatives { get; set; } = null!;

    /// <summary>Who the text gives a title to, and the verse where it does.</summary>
    public DbSet<TitleBearer> TitleBearers { get; set; } = null!;

    /// <summary>The records a dataset wrote twice for one person, and the one each was folded into.</summary>
    public DbSet<MergedRecord> MergedRecords { get; set; } = null!;

    /// <summary>Where a place is, as one point, and whose coordinates they are.</summary>
    public DbSet<PlaceLocation> PlaceLocations { get; set; } = null!;

    /// <summary>Every site its gazetteer proposes for a place, ranked by its score.</summary>
    public DbSet<PlaceCandidate> PlaceCandidates { get; set; } = null!;

    public DbSet<PlaceOutline> PlaceOutlines { get; set; } = null!;

    /// <summary>The pictures of people and places, each credited, and whether it is ours.</summary>
    public DbSet<EntityImage> EntityImages { get; set; } = null!;

    public DbSet<EntityImageCaption> EntityImageCaptions { get; set; } = null!;

    public DbSet<EntityDistinguisher> EntityDistinguishers { get; set; } = null!;

    public DbSet<EntityNameTranslation> EntityNameTranslations { get; set; } = null!;

    /// <summary>Which canons attest each record: the canon mode hides a record none of its canons receives.</summary>
    public DbSet<EntityCanon> EntityCanons { get; set; } = null!;

    /// <summary>The ids the datasets give our records.</summary>
    public DbSet<RecordExternalId> RecordExternalIds { get; set; } = null!;

    /// <summary>The article each language's Wikipedia has on a record, and what tied the record to it.</summary>
    public DbSet<EntityWikipedia> EntityWikipedia { get; set; } = null!;

    /// <summary>The notes of our own records in a reader's language, keyed by the English they render.</summary>
    public DbSet<EntityNoteTranslation> EntityNoteTranslations { get; set; } = null!;

    /// <summary>Machine translations of the English records carry from their sources, keyed by that English.</summary>
    public DbSet<TextTranslation> TextTranslations { get; set; } = null!;

    /// <summary>The passages an object's or an observance's page sends a reader to.</summary>
    public DbSet<EntityPassage> EntityPassages { get; set; } = null!;

    /// <summary>What a person is known for, clause by clause, each with the verses that say it.</summary>
    public DbSet<PersonPresence> PersonPresences { get; set; } = null!;
    public DbSet<Occupation> Occupations { get; set; } = null!;
    public DbSet<OccupationLabel> OccupationLabels { get; set; } = null!;
    public DbSet<PersonOccupation> PersonOccupations { get; set; } = null!;
    public DbSet<OccupationWitness> OccupationWitnesses { get; set; } = null!;
    public DbSet<OccupationWord> OccupationWords { get; set; } = null!;

    public DbSet<EntityKnownFor> EntityKnownFor { get; set; } = null!;

    public DbSet<EntityKnownForText> EntityKnownForTexts { get; set; } = null!;

    public DbSet<EntityKnownForReference> EntityKnownForReferences { get; set; } = null!;

    /// <summary>Where an observance falls in the year, as its verses state it.</summary>
    public DbSet<ObservanceTime> ObservanceTimes { get; set; } = null!;

    /// <summary>The kings and the rulers of the nations, each with the periods the timeline draws him by.</summary>
    public DbSet<RulerReign> RulerReigns { get; set; } = null!;

    /// <summary>The verses that set a prophet, a foreign ruler or a king in a ruler's days.</summary>
    public DbSet<ReignStatement> ReignStatements { get; set; } = null!;

    /// <summary>How long the text says each king reigned, with the verse.</summary>
    public DbSet<ReignLength> ReignLengths { get; set; } = null!;

    /// <summary>Where each prophet spoke, came from and was sent, with the verse.</summary>
    public DbSet<ProphetField> ProphetFields { get; set; } = null!;

    /// <summary>The prophets the books are named for, each with the verse that opens his book.</summary>
    public DbSet<ProphetBook> ProphetBooks { get; set; } = null!;

    /// <summary>The names kings reigned under where their records are headed by another.</summary>
    public DbSet<ThroneName> ThroneNames { get; set; } = null!;

    /// <summary>The mark each king is drawn with: right, evil or mixed.</summary>
    public DbSet<RulerVerdict> RulerVerdicts { get; set; } = null!;

    /// <summary>What Samuel, Kings and Chronicles each say of a king.</summary>
    public DbSet<RulerVerdictWitness> RulerVerdictWitnesses { get; set; } = null!;

    /// <summary>The verses each of them says it in.</summary>
    public DbSet<RulerVerdictPassage> RulerVerdictPassages { get; set; } = null!;

    /// <summary>The ages the text gives, with the verse.</summary>
    public DbSet<StatedAge> StatedAges { get; set; } = null!;

    /// <summary>The carryings away and the return, each verse dating one by a ruler's year.</summary>
    public DbSet<ReignEvent> ReignEvents { get; set; } = null!;

    public DbSet<VerseDate> VerseDates { get; set; } = null!;

    /// <summary>
    /// The ordered clauses this corpus says an entity is, out of which its description is rendered
    /// in whatever language a reader asks for.
    /// </summary>
    public DbSet<EntityDescriptor> EntityDescriptors { get; set; } = null!;

    /// <summary>Every method that says a clause is true, the way link claims do for links.</summary>
    public DbSet<EntityDescriptorClaim> EntityDescriptorClaims { get; set; } = null!;

    /// <summary>What a verse says of a person's children beyond naming them: a count, more, a place among them.</summary>
    public DbSet<EntityKinStatement> EntityKinStatements { get; set; } = null!;

    /// <summary>An entity's name in a reader's language, in the case a phrase puts it in.</summary>
    public DbSet<EntityNameForm> EntityNameForms { get; set; } = null!;

    /// <summary>Each text's spellings of an entity's name, counted from the words that name it.</summary>
    public DbSet<EntityRendering> EntityRenderings { get; set; } = null!;

    public DbSet<EntitySearchSpelling> EntitySearchSpellings { get; set; } = null!;

    /// <summary>A translation's commonest phrases for each Strong number, counted from the links once per load.</summary>
    public DbSet<StrongRendering> StrongRenderings { get; set; } = null!;

    /// <summary>How much of each Strong number each text reaches, counted from the links once per load.</summary>
    public DbSet<StrongReach> StrongReaches { get; set; } = null!;

    /// <summary>The words behind each phrase of <see cref="StrongRenderings"/>, in the order their list shows them, counted once per load.</summary>
    public DbSet<StrongRenderingPlace> StrongRenderingPlaces { get; set; } = null!;

    public DbSet<StrongReachMethod> StrongReachMethods { get; set; } = null!;

    /// <summary>The Strong numbers each word carries or renders through the edition its text is counted over, by verse, written once per load.</summary>
    public DbSet<WordRenderedStrong> WordRenderedStrongs { get; set; } = null!;

    /// <summary>How often each Strong number stands in each book of an edition, counted once per load.</summary>
    public DbSet<StrongBook> StrongBooks { get; set; } = null!;

    /// <summary>How many of those each text renders, book by book, counted once per load.</summary>
    public DbSet<StrongBookReach> StrongBookReaches { get; set; } = null!;

    /// <summary>The numbered words of each book of an edition, the map's denominator, written by the build.</summary>
    public DbSet<StrongBookWords> StrongBookWords { get; set; } = null!;

    /// <summary>The books in which each text renders some numbered word, written by the build.</summary>
    public DbSet<TextBookLinked> TextBooksLinked { get; set; } = null!;

    /// <summary>How many links join each text to each edition of the original, written by the build.</summary>
    public DbSet<TextPairLinks> TextPairLinks { get; set; } = null!;

    /// <summary>Every numbered word in the order a list of the number's places runs, written by the build.</summary>
    public DbSet<StrongOccurrence> StrongOccurrences { get; set; } = null!;

    /// <summary>What each text's Strong counts were last counted from, so a load counts only what moved.</summary>
    public DbSet<StrongCountMark> StrongCountMarks { get; set; } = null!;

    public DbSet<TextForm> TextForms { get; set; } = null!;

    public DbSet<WordRendering> WordRenderings { get; set; } = null!;

    public DbSet<WordRenderingPlaces> WordRenderingPlaces { get; set; } = null!;

    public DbSet<WordRenderingWitness> WordRenderingWitnesses { get; set; } = null!;

    public DbSet<WordRenderingSource> WordRenderingSources { get; set; } = null!;

    /// <summary>Each text's side of the parallel view for one canonical chapter, written ahead of time.</summary>
    public DbSet<Pane> Panes { get; set; } = null!;

    /// <summary>Every family tie a tree draws, with the connected family it is in.</summary>
    public DbSet<FamilyTie> FamilyTies { get; set; } = null!;

    /// <summary>Every person and the connected family they are in.</summary>
    public DbSet<FamilyMember> FamilyMembers { get; set; } = null!;

    /// <summary>What each record is called in each language of names, made at build.</summary>
    public DbSet<RecordName> RecordNames { get; set; } = null!;

    /// <summary>The line under each record's name in each pair of languages, chosen at build.</summary>
    public DbSet<RecordLine> RecordLines { get; set; } = null!;

    /// <summary>Each connected family as one document per pair of languages, made at build.</summary>
    public DbSet<FamilyComponent> FamilyComponents { get; set; } = null!;

    /// <summary>What each chapter's context is made of whatever the reader's languages, made at build.</summary>
    public DbSet<ContextChapter> ContextChapters { get; set; } = null!;

    /// <summary>Each record as a chapter's context shows it in each pair of languages, made at build.</summary>
    public DbSet<ContextLine> ContextLines { get; set; } = null!;

    /// <summary>What the corpus says each record is in each pair of languages, whole, made at build.</summary>
    public DbSet<RecordDescriptor> RecordDescriptors { get; set; } = null!;

    /// <summary>What each record's and Strong number's page is written from, per site language, made at build.</summary>
    public DbSet<PageDocument> PageDocuments { get; set; } = null!;

    public DbSet<ReleaseFact> ReleaseFacts { get; set; } = null!;

    /// <summary>How often each text prints each form for each record under each Strong number, counted ahead of time.</summary>
    public DbSet<RecordSpelling> RecordSpellings { get; set; } = null!;

    /// <summary>Where each record's name first stands in each verse of the text a record page orders by, counted ahead of time.</summary>
    public DbSet<RecordPosition> RecordPositions { get; set; } = null!;

    /// <summary>How strongly each text's verses of a chapter are linked to another text's, counted ahead of time.</summary>
    public DbSet<VerseStrength> VerseStrengths { get; set; } = null!;

    /// <summary>The transactions that wrote each table, so a kept sum is known to be stale.</summary>
    public DbSet<TableWrite> TableWrites { get; set; } = null!;

    /// <summary>What one Strong entry's etymology says about another, read from the source's own words.</summary>
    public DbSet<StrongRelation> StrongRelations { get; set; } = null!;

    /// <summary>A compiler's part of speech, gender, count and first verse for each Hebrew entry, credited to him.</summary>
    public DbSet<StrongProfile> StrongProfiles { get; set; } = null!;

    /// <summary>The Greek numbers that stand for each Hebrew number and back, from the Septuagint's links and Strong's derivations.</summary>
    public DbSet<StrongCounterpart> StrongCounterparts { get; set; } = null!;

    /// <summary>
    /// Which word names which person, place or people. The encyclopedia says a verse names
    /// somebody; this says which word of it does, which is what a reader hovering a word is asking.
    /// </summary>
    public DbSet<WordEntity> WordEntities { get; set; } = null!;

    /// <summary>Every method that says a word names an entity, the way link claims do for links.</summary>
    public DbSet<WordEntityClaim> WordEntityClaims { get; set; } = null!;

    public DbSet<Event> Events { get; set; } = null!;

    /// <summary>Whose reckoning a date belongs to, and the dates themselves.</summary>
    public DbSet<Chronology> Chronologies { get; set; } = null!;

    public DbSet<Period> Periods => Set<Period>();

    public DbSet<EventDate> EventDates { get; set; } = null!;

    /// <summary>The Wikipedia articles of the world events, from each event's own Wikidata item.</summary>
    public DbSet<EventWikipedia> EventWikipedia { get; set; } = null!;

    /// <summary>
    /// The periods of the lands around the Bible as scholars define them, from PeriodO, each under
    /// the work that defines it.
    /// </summary>
    public DbSet<PeriodAuthority> PeriodAuthorities { get; set; } = null!;

    public DbSet<PeriodDefinition> PeriodDefinitions { get; set; } = null!;

    /// <summary>The 613 commandments as Maimonides counted them, and the verses each rests on.</summary>
    public DbSet<Commandment> Commandments { get; set; } = null!;

    public DbSet<CommandmentReference> CommandmentReferences { get; set; } = null!;

    /// <summary>The subjects of Nave's topical index, and the verses it files under each.</summary>
    public DbSet<Topic> Topics { get; set; } = null!;

    public DbSet<TopicReference> TopicReferences { get; set; } = null!;

    /// <summary>The sets of cross references, and the parallel passages this project detects.</summary>
    public DbSet<CrossReference> CrossReferences { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        NameTablesInTheSingular(modelBuilder);

        // A people's origin going away must not take the people with it: the Moabites do not stop
        // existing because the record for the man Moab was merged into another, and the claim on
        // the record still says in Strong's words whom they are named after.
        modelBuilder.Entity<Entity>(entity =>
        {
            entity.Property(e => e.Kind).HasConversion(EnumStorage.EntityKind);
            entity.Property(e => e.Byname).HasColumnType("jsonb");

            entity.HasOne(e => e.Origin)
                .WithMany()
                .HasForeignKey(e => e.OriginEntityId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.AnotherNameFor)
                .WithMany()
                .HasForeignKey(e => e.AnotherNameForEntityId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // A name deferring to another record must not take the name with it when that record goes:
        // the row is still Mount Zion's name and still carries its number, and all that is lost is
        // the statement of whose name it is.
        modelBuilder.Entity<EntityName>(entity =>
        {
            entity.HasOne(n => n.AspectOf)
                .WithMany()
                .HasForeignKey(n => n.AspectOfEntityId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<EntityRelationship>(entity =>
        {
            entity.Property(r => r.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(r => r.From).WithMany().HasForeignKey(r => r.FromEntityId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.To).WithMany().HasForeignKey(r => r.ToEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            // A relationship this corpus concludes for itself names the verse it read.
            entity.ToTable(
                "entity_relationship",
                t =>
                {
                    AddProvenanceConstraints(t, "entity_relationship").HasCheckConstraint(
                        "ck_entity_relationship_read_names_a_verse",
                        $"\"method\" = '{EnumSpelling.Of(LinkMethod.StatedBySource)}' "
                        + "OR (\"canonical_book\" IS NOT NULL AND \"canonical_chapter\" IS NOT NULL "
                        + "AND \"canonical_verse\" IS NOT NULL)");

                    t.HasComment(
                        "One entity standing in one relation to another, as this project holds it: "
                        + "read from the verse the row names by the model or the person its source "
                        + "names, in this project's own relation words. No dataset's row is here.");
                });
        });

        // The folded record's address and testimony belong to the record it became part of, and go
        // with it.
        modelBuilder.Entity<MergedRecord>(entity =>
        {
            entity.Property(m => m.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(m => m.Entity)
                .WithMany()
                .HasForeignKey(m => m.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("merged_record", t => AddProvenanceConstraints(t, "merged_record"));
        });

        modelBuilder.Entity<EntityClaim>(entity =>
        {
            entity.Property(c => c.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(c => c.Entity)
                .WithMany(e => e.Claims)
                .HasForeignKey(c => c.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_claim", t => AddProvenanceConstraints(t, "entity_claim"));
        });

        // An alternative going away must not take the record with it: the doubt is the record's,
        // and a reader is better served by "may be somebody this corpus no longer holds" than by
        // the whole person disappearing because a duplicate was merged away.
        modelBuilder.Entity<PlaceLocation>(entity =>
        {
            entity.HasOne(l => l.Entity)
                .WithOne(e => e.Location)
                .HasForeignKey<PlaceLocation>(l => l.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("place_location", t =>
            {
                t.HasCheckConstraint("ck_place_location_longitude", "longitude BETWEEN -180 AND 180");
                t.HasCheckConstraint("ck_place_location_latitude", "latitude BETWEEN -90 AND 90");
                t.HasCheckConstraint(
                    "ck_place_location_kind",
                    "kind IN ('point', 'representative-point', 'center', 'settlement')");
            });
        });

        modelBuilder.Entity<PlaceCandidate>(entity =>
        {
            entity.HasKey(c => new { c.EntityId, c.Rank });

            entity.HasOne(c => c.Entity)
                .WithMany(e => e.Candidates)
                .HasForeignKey(c => c.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("place_candidate", t =>
            {
                t.HasCheckConstraint("ck_place_candidate_longitude", "longitude BETWEEN -180 AND 180");
                t.HasCheckConstraint("ck_place_candidate_latitude", "latitude BETWEEN -90 AND 90");
                t.HasCheckConstraint("ck_place_candidate_point", "(longitude IS NULL) = (latitude IS NULL)");
                t.HasCheckConstraint(
                    "ck_place_candidate_kind",
                    "kind IN ('point', 'representative-point', 'center', 'settlement')");
                t.HasCheckConstraint(
                    "ck_place_candidate_relation",
                    "relation IN ('near', 'along', 'on', 'in', 'around')");
                t.HasCheckConstraint(
                    "ck_place_candidate_special",
                    "special IN ('not-a-place', 'not-a-proper-name', 'unknown-place', 'nonspecific-place', 'multiple-locations')");
                t.HasCheckConstraint(
                    "ck_place_candidate_withheld",
                    "withheld IN ('openstreetmap', 'commercial')");
                t.HasCheckConstraint(
                    "ck_place_candidate_site_or_special",
                    "(modern_id IS NULL) <> (special IS NULL)");
            });

            entity.HasOne(c => c.Outline)
                .WithMany()
                .HasForeignKey(c => c.OutlineId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PlaceOutline>(entity =>
        {
            entity.ToTable("place_outline", t =>
            {
                t.HasCheckConstraint(
                    "ck_place_outline_kind",
                    "kind IN ('rough-boundary', 'confidence-bands', 'probable-area', 'precise')");
                t.HasCheckConstraint("ck_place_outline_dataset", "dataset IN ('openbible', 'openstreetmap')");
                t.HasCheckConstraint(
                    "ck_place_outline_box",
                    "west BETWEEN -180 AND 180 AND east BETWEEN -180 AND 180 AND south BETWEEN -90 AND 90 AND north BETWEEN -90 AND 90 AND west <= east AND south <= north");
            });
        });

        modelBuilder.Entity<EntityImage>(entity =>
        {
            entity.HasOne(i => i.Entity)
                .WithMany(e => e.Images)
                .HasForeignKey(i => i.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            // One picture a page leads with, of each kind: the public one and our own.
            entity.HasIndex(i => new { i.EntityId, i.Kind })
                .IsUnique()
                .HasFilter("role = 'primary'")
                .HasDatabaseName("ix_entity_image_one_primary_per_kind");

            entity.ToTable("entity_image", t =>
            {
                t.HasCheckConstraint("ck_entity_image_kind", "kind IN ('public', 'generated', 'rendered')");
                t.HasCheckConstraint("ck_entity_image_role", "role IN ('primary', 'gallery')");
                t.HasCheckConstraint("ck_entity_image_credit", "length(credit) > 0 AND length(licence) > 0");
                t.HasCheckConstraint("ck_entity_image_size", "width > 0 AND height > 0");
                t.HasCheckConstraint(
                    "ck_entity_image_focus",
                    "(focus_x IS NULL OR focus_x BETWEEN 0 AND 1) AND (focus_y IS NULL OR focus_y BETWEEN 0 AND 1)");
            });
        });

        modelBuilder.Entity<EntityImageCaption>(entity =>
        {
            entity.HasOne(c => c.EntityImage)
                .WithMany(i => i.Captions)
                .HasForeignKey(c => c.EntityImageId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_image_caption", t =>
                t.HasCheckConstraint("ck_entity_image_caption_text", "length(caption) > 0"));
        });

        modelBuilder.Entity<EntityCanon>(entity =>
        {
            entity.HasOne(c => c.Entity)
                .WithMany(e => e.Canons)
                .HasForeignKey(c => c.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_canon", t => t.HasCheckConstraint("ck_entity_canon_canon",
                $"canon IN ({string.Join(", ", RecordCanonGroups.All.Select(c => $"'{c}'"))})"));
        });

        modelBuilder.Entity<RecordExternalId>(entity =>
        {
            entity.HasOne(x => x.Entity)
                .WithMany(e => e.ExternalIds)
                .HasForeignKey(x => x.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("record_external_id");
        });

        modelBuilder.Entity<EntityWikipedia>(entity =>
        {
            entity.HasOne(w => w.Entity)
                .WithMany(e => e.Wikipedia)
                .HasForeignKey(w => w.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_wikipedia", t =>
            {
                t.HasCheckConstraint("ck_entity_wikipedia_language", "language IN ('en', 'uk', 'de', 'es', 'pt')");
                t.HasCheckConstraint(
                    "ck_entity_wikipedia_matched_by",
                    "matched_by IN ('owner', 'verse', 'kin', 'chapter', 'name', 'identification')");
                t.HasCheckConstraint("ck_entity_wikipedia_confidence", "confidence BETWEEN 0 AND 1");
                t.HasCheckConstraint("ck_entity_wikipedia_title", "length(title) > 0");
                t.HasCheckConstraint("ck_entity_wikipedia_qid", "qid ~ '^Q[0-9]+$'");
            });
        });

        modelBuilder.Entity<EntityDistinguisher>(entity =>
        {
            entity.HasOne(d => d.Entity)
                .WithMany()
                .HasForeignKey(d => d.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_distinguisher", t =>
                t.HasCheckConstraint("ck_entity_distinguisher_text", "length(text) > 0 AND length(source) > 0"));
        });

        modelBuilder.Entity<EntityPassage>(entity =>
        {
            entity.HasOne(p => p.Entity)
                .WithMany(e => e.Passages)
                .HasForeignKey(p => p.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_passage", t =>
            {
                t.HasCheckConstraint(
                    "ck_entity_passage_role",
                    $"role IN ({string.Join(", ", PassageRoles.All.Select(role => $"'{role}'"))})");
                t.HasCheckConstraint(
                    "ck_entity_passage_runs_forward",
                    "end_chapter > canonical_chapter OR (end_chapter = canonical_chapter "
                    + "AND (canonical_verse IS NULL OR end_verse IS NULL OR end_verse >= canonical_verse))");
                t.HasCheckConstraint("ck_entity_passage_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<PersonPresence>(entity =>
        {
            entity.HasOne(p => p.Person).WithMany().HasForeignKey(p => p.PersonId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(p => p.Place).WithMany().HasForeignKey(p => p.PlaceId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("person_presence", t =>
            {
                t.HasCheckConstraint("ck_person_presence_category", "category IN ('present', 'buried')");
                t.HasCheckConstraint("ck_person_presence_evidence", "cardinality(addresses) > 0 AND jsonb_typeof(evidence) = 'array' AND jsonb_array_length(evidence) > 0");
                t.HasCheckConstraint("ck_person_presence_source", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<Occupation>(entity => entity.ToTable("occupation", t =>
            t.HasCheckConstraint("ck_occupation_category",
                "category IN ('trade', 'office', 'military_role', 'religious_role', 'heavenly_role', 'designation')")));
        modelBuilder.Entity<OccupationLabel>(entity =>
        {
            entity.HasOne(l => l.Occupation).WithMany(o => o.Labels).HasForeignKey(l => l.OccupationId);
            entity.ToTable("occupation_label", t => t.HasCheckConstraint("ck_occupation_label_language", "language IN ('eng', 'ukr', 'deu', 'spa', 'por')"));
        });
        modelBuilder.Entity<PersonOccupation>(entity =>
        {
            entity.HasOne(p => p.Person).WithMany().HasForeignKey(p => p.PersonId);
            entity.HasOne(p => p.Occupation).WithMany(o => o.People).HasForeignKey(p => p.OccupationId);
            entity.ToTable("person_occupation", t => t.HasCheckConstraint("ck_person_occupation_source", "length(btrim(source)) > 0"));
        });
        modelBuilder.Entity<OccupationWord>(entity =>
        {
            entity.HasOne(w => w.PersonOccupation).WithMany(p => p.Words).HasForeignKey(w => w.PersonOccupationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(w => w.Word).WithMany().HasForeignKey(w => w.WordId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OccupationWitness>(entity =>
        {
            entity.HasOne(w => w.PersonOccupation).WithMany(p => p.Witnesses).HasForeignKey(w => w.PersonOccupationId);
            entity.ToTable("occupation_witness", t =>
            {
                t.HasCheckConstraint("ck_occupation_witness_kind", "kind IN ('profession', 'identity', 'own-book')");
                t.HasCheckConstraint("ck_occupation_witness_address", "canonical_book BETWEEN 1 AND 93 AND canonical_chapter > 0 AND canonical_verse >= 0");
            });
        });

        modelBuilder.Entity<EntityKnownFor>(entity =>
        {
            entity.HasOne(k => k.Entity)
                .WithMany(e => e.KnownFor)
                .HasForeignKey(k => k.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_known_for", t =>
            {
                t.HasCheckConstraint("ck_entity_known_for_text", "length(btrim(english)) > 0 AND length(btrim(source)) > 0");
                t.HasCheckConstraint("ck_entity_known_for_ordinal", "ordinal >= 0");
            });
        });

        modelBuilder.Entity<EntityKnownForText>(entity =>
        {
            entity.HasOne(t => t.KnownFor)
                .WithMany(k => k.Texts)
                .HasForeignKey(t => t.KnownForId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_known_for_text", t =>
                t.HasCheckConstraint("ck_entity_known_for_text_text", "length(btrim(text)) > 0"));
        });

        modelBuilder.Entity<EntityKnownForReference>(entity =>
        {
            entity.HasOne(r => r.KnownFor)
                .WithMany(k => k.References)
                .HasForeignKey(r => r.KnownForId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("entity_known_for_reference", t =>
                t.HasCheckConstraint(
                    "ck_entity_known_for_reference_runs_forward",
                    "end_chapter > canonical_chapter OR (end_chapter = canonical_chapter AND end_verse >= canonical_verse)"));
        });

        modelBuilder.Entity<ObservanceTime>(entity =>
        {
            entity.HasOne(o => o.Entity)
                .WithMany(e => e.Times)
                .HasForeignKey(o => o.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("observance_time", t =>
            {
                t.HasCheckConstraint(
                    "ck_observance_time_cycle",
                    $"cycle IN ({string.Join(", ", ObservanceCycles.All.Select(cycle => $"'{cycle}'"))})");
                t.HasCheckConstraint("ck_observance_time_month", "month IS NULL OR month BETWEEN 1 AND 12");
                t.HasCheckConstraint("ck_observance_time_day", "day IS NULL OR day BETWEEN 1 AND 30");
                t.HasCheckConstraint(
                    "ck_observance_time_last_day",
                    "last_day IS NULL OR (day IS NOT NULL AND last_day > day AND last_day <= 30)");
                t.HasCheckConstraint("ck_observance_time_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<EventDate>().Property(d => d.CalculationParts).HasColumnType("jsonb");

        modelBuilder.Entity<EventWikipedia>(entity =>
        {
            entity.HasOne(w => w.Event)
                .WithMany()
                .HasForeignKey(w => w.EventId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("event_wikipedia", t =>
            {
                t.HasCheckConstraint("ck_event_wikipedia_language", "language IN ('en', 'uk', 'de', 'es', 'pt')");
                t.HasCheckConstraint("ck_event_wikipedia_title", "length(title) > 0");
                t.HasCheckConstraint("ck_event_wikipedia_qid", "qid ~ '^Q[0-9]+$'");
            });
        });

        modelBuilder.Entity<EntityAlternative>(entity =>
        {
            entity.HasOne(a => a.Entity)
                .WithMany(e => e.Alternatives)
                .HasForeignKey(a => a.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(a => a.Alternative)
                .WithMany()
                .HasForeignKey(a => a.AlternativeEntityId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<RulerReign>(entity =>
        {
            entity.HasOne(r => r.Entity)
                .WithMany()
                .HasForeignKey(r => r.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Period)
                .WithMany()
                .HasForeignKey(r => r.PeriodId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("ruler_reign", t =>
            {
                var realms = string.Join(", ", RulerRealms.All.Select(realm => $"'{realm}'"));
                t.HasCheckConstraint("ck_ruler_reign_realm", $"realm IN ({realms})");
                t.HasCheckConstraint(
                    "ck_ruler_reign_drawn_under", $"drawn_under IS NULL OR drawn_under IN ({realms})");
                t.HasCheckConstraint("ck_ruler_reign_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        // A statement is about both people, and about the son it came through where it came through one.
        modelBuilder.Entity<ReignStatement>(entity =>
        {
            entity.HasOne(s => s.Entity)
                .WithMany()
                .HasForeignKey(s => s.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.Ruler)
                .WithMany()
                .HasForeignKey(s => s.RulerEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.Through)
                .WithMany()
                .HasForeignKey(s => s.ThroughEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("reign_statement", t =>
            {
                t.HasCheckConstraint(
                    "ck_reign_statement_role",
                    $"role IN ({string.Join(", ", ReignRoles.All.Select(role => $"'{role}'"))})");
                t.HasCheckConstraint(
                    "ck_reign_statement_kind",
                    $"kind IN ({string.Join(", ", ReignStatementKinds.All.Select(kind => $"'{kind}'"))})");
                t.HasCheckConstraint(
                    "ck_reign_statement_counted_from",
                    $"counted_from IS NULL OR counted_from IN ({string.Join(", ", ReignCounts.All.Select(count => $"'{count}'"))})");
                t.HasCheckConstraint("ck_reign_statement_year", "year IS NULL OR year >= 1");
                t.HasCheckConstraint(
                    "ck_reign_statement_end_verse", "end_verse IS NULL OR end_verse > canonical_verse");
                t.HasCheckConstraint("ck_reign_statement_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<ReignLength>(entity =>
        {
            entity.HasOne(l => l.Entity)
                .WithMany()
                .HasForeignKey(l => l.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("reign_length", t =>
            {
                t.HasCheckConstraint(
                    "ck_reign_length_stated", "years IS NOT NULL OR months IS NOT NULL OR days IS NOT NULL");
                t.HasCheckConstraint("ck_reign_length_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<ThroneName>(entity =>
        {
            entity.HasOne(n => n.Entity)
                .WithMany()
                .HasForeignKey(n => n.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("throne_name", t =>
            {
                t.HasCheckConstraint("ck_throne_name_not_empty", "length(btrim(name)) > 0");
                t.HasCheckConstraint("ck_throne_name_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<ProphetField>(entity =>
        {
            entity.HasOne(f => f.Entity)
                .WithMany()
                .HasForeignKey(f => f.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(f => f.Place)
                .WithMany()
                .HasForeignKey(f => f.PlaceEntityId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.ToTable("prophet_field", t =>
            {
                t.HasCheckConstraint(
                    "ck_prophet_field_realm",
                    $"realm IN ({string.Join(", ", ProphetRealms.All.Select(realm => $"'{realm}'"))})");
                t.HasCheckConstraint(
                    "ck_prophet_field_kind",
                    $"kind IN ({string.Join(", ", ProphetFieldKinds.All.Select(kind => $"'{kind}'"))})");
                t.HasCheckConstraint(
                    "ck_prophet_field_end_verse", "end_verse IS NULL OR end_verse > canonical_verse");
                t.HasCheckConstraint("ck_prophet_field_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<ProphetBook>(entity =>
        {
            entity.HasOne(b => b.Entity)
                .WithMany()
                .HasForeignKey(b => b.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("prophet_book", t =>
                t.HasCheckConstraint("ck_prophet_book_source_not_empty", "length(btrim(source)) > 0"));
        });

        modelBuilder.Entity<RulerVerdict>(entity =>
        {
            entity.HasOne(v => v.Entity)
                .WithMany()
                .HasForeignKey(v => v.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("ruler_verdict", t =>
            {
                t.HasCheckConstraint(
                    "ck_ruler_verdict_mark",
                    $"mark IN ({string.Join(", ", RulerMarks.All.Select(mark => $"'{mark}'"))})");
                t.HasCheckConstraint("ck_ruler_verdict_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        modelBuilder.Entity<RulerVerdictWitness>(entity =>
        {
            entity.HasOne(w => w.Verdict)
                .WithMany(v => v.Witnesses)
                .HasForeignKey(w => w.VerdictId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("ruler_verdict_witness", t =>
            {
                t.HasCheckConstraint(
                    "ck_ruler_verdict_witness_witness",
                    $"witness IN ({string.Join(", ", VerdictWitnesses.All.Select(witness => $"'{witness}'"))})");
                t.HasCheckConstraint(
                    "ck_ruler_verdict_witness_mark",
                    $"mark IN ({string.Join(", ", RulerMarks.All.Select(mark => $"'{mark}'"))})");
                t.HasCheckConstraint(
                    "ck_ruler_verdict_witness_basis",
                    $"basis IN ({string.Join(", ", VerdictBases.All.Select(basis => $"'{basis}'"))})");
            });
        });

        modelBuilder.Entity<RulerVerdictPassage>(entity =>
        {
            entity.HasOne(p => p.Witness)
                .WithMany(w => w.Passages)
                .HasForeignKey(p => p.WitnessId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("ruler_verdict_passage", t =>
                t.HasCheckConstraint(
                    "ck_ruler_verdict_passage_end_verse", "end_verse IS NULL OR end_verse > canonical_verse"));
        });

        modelBuilder.Entity<StatedAge>(entity =>
        {
            entity.HasOne(a => a.Entity)
                .WithMany()
                .HasForeignKey(a => a.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("stated_age", t =>
            {
                t.HasCheckConstraint(
                    "ck_stated_age_kind",
                    $"kind IN ({string.Join(", ", StatedAgeKinds.All.Select(kind => $"'{kind}'"))})");
                t.HasCheckConstraint("ck_stated_age_years", "years >= 1");
                t.HasCheckConstraint("ck_stated_age_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        // The ruler or the event going away takes the statement with it: it is about them.
        modelBuilder.Entity<VerseDate>(entity =>
        {
            entity.HasOne(d => d.Ruler)
                .WithMany()
                .HasForeignKey(d => d.RulerEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Event)
                .WithMany()
                .HasForeignKey(d => d.EventId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("verse_date", t =>
            {
                t.HasCheckConstraint(
                    "ck_verse_date_counted_from",
                    $"counted_from IN ({string.Join(", ", VerseDateCounts.All.Select(count => $"'{count}'"))})");
                t.HasCheckConstraint(
                    "ck_verse_date_stands",
                    $"stands IN ({string.Join(", ", VerseDateStands.All.Select(stands => $"'{stands}'"))})");
                t.HasCheckConstraint("ck_verse_date_year", "year IS NULL OR year >= 1");
                t.HasCheckConstraint("ck_verse_date_whose", "ruler_entity_id IS NOT NULL OR event_id IS NOT NULL");
                t.HasCheckConstraint("ck_verse_date_end_verse", "end_verse IS NULL OR end_verse > canonical_verse");
                t.HasCheckConstraint("ck_verse_date_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        // The timeline's event can be reloaded from under the row, and the verse still dates it.
        modelBuilder.Entity<ReignEvent>(entity =>
        {
            entity.HasOne(e => e.Ruler)
                .WithMany()
                .HasForeignKey(e => e.RulerEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.TimelineEvent)
                .WithMany()
                .HasForeignKey(e => e.TimelineEventId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.ToTable("reign_event", t =>
            {
                t.HasCheckConstraint(
                    "ck_reign_event_kind",
                    $"kind IN ({string.Join(", ", ReignEventKinds.All.Select(kind => $"'{kind}'"))})");
                t.HasCheckConstraint(
                    "ck_reign_event_realm", $"realm IN ('{RulerRealms.Israel}', '{RulerRealms.Judah}')");
                t.HasCheckConstraint("ck_reign_event_year", "year IS NULL OR year >= 1");
                t.HasCheckConstraint("ck_reign_event_end_verse", "end_verse IS NULL OR end_verse > canonical_verse");
                t.HasCheckConstraint("ck_reign_event_slug_not_empty", "length(btrim(slug)) > 0");
                t.HasCheckConstraint("ck_reign_event_source_not_empty", "length(btrim(source)) > 0");
            });
        });

        // Either end going away takes the row with it: a bearer is a statement about both records.
        modelBuilder.Entity<TitleBearer>(entity =>
        {
            entity.Property(b => b.Called).HasColumnType("jsonb");

            entity.HasOne(b => b.Title)
                .WithMany()
                .HasForeignKey(b => b.TitleEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(b => b.Bearer)
                .WithMany()
                .HasForeignKey(b => b.BearerEntityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // The claim is the dictionary's and the entity is only where it lands, so an entity going
        // away takes the link with it and leaves the sentence standing.
        modelBuilder.Entity<StrongGentilic>(entity =>
        {
            entity.HasOne(g => g.Origin)
                .WithMany()
                .HasForeignKey(g => g.OriginEntityId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(g => g.People)
                .WithMany()
                .HasForeignKey(g => g.PeopleEntityId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // The lexicon search reads the glosses for any part of a word. The lemma and the
        // transliteration it reads folded, through expression indexes the model cannot state: the
        // migration LexiconSearchFindsSpellingsThroughTrigrams makes them.
        modelBuilder.Entity<StrongEntry>(entity =>
        {
            entity.HasIndex(e => e.Definition)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
            entity.HasIndex(e => e.KjvDefinition)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
        });

        // The dictionary in a reader's language. Three of the four provenance constraints hold
        // here; the fourth, which requires an inference to carry a confidence, does not, and the
        // table comment says why rather than leaving a reader of the schema to wonder which of the
        // two rules was forgotten.
        modelBuilder.Entity<StrongEntryTranslation>(entity =>
        {
            entity.Property(t => t.Method).HasConversion(EnumStorage.LinkMethod);

            entity.ToTable("strong_entry_translation", table =>
            {
                table.HasCheckConstraint(
                    "ck_strong_entry_translation_confidence_range",
                    "\"confidence\" IS NULL OR (\"confidence\" >= 0 AND \"confidence\" <= 1)");

                table.HasCheckConstraint(
                    "ck_strong_entry_translation_source_not_empty",
                    "length(btrim(\"source\")) > 0");

                table.HasCheckConstraint(
                    "ck_strong_entry_translation_says_something",
                    "\"definition\" IS NOT NULL OR \"derivation\" IS NOT NULL "
                    + "OR \"kjv_definition\" IS NOT NULL OR \"detailed_definition\" IS NOT NULL");

                table.HasComment(
                    "Strong's four prose fields in one other language, next to the English and "
                    + "never over it. Only these four are language; the lemma, the transliteration, "
                    + "the morphology code and the see-also numbers are identifiers and are not "
                    + "here, because a translated identifier breaks a lookup silently. A row is a "
                    + "machine's reading of Strong rather than Strong in another language, and "
                    + "source says which machine, under which prompt, on which day. It carries no "
                    + "confidence where every other inference in this corpus must: there is no "
                    + "candidate set to be sure between, and what a reader checks it against is the "
                    + "English on strong_entry, not a number nobody measured.");
            });
        });

        modelBuilder.Entity<CommentaryEntry>(entity =>
        {
            entity.ToTable("commentary_entry", table =>
            {
                table.HasCheckConstraint(
                    "ck_commentary_entry_source_not_empty",
                    "length(btrim(\"source\")) > 0");
                table.HasCheckConstraint(
                    "ck_commentary_entry_span",
                    "(first_chapter IS NULL) = (last_chapter IS NULL) AND (first_verse IS NULL) = (last_verse IS NULL) "
                    + "AND (first_verse IS NULL OR first_chapter IS NOT NULL)");

                table.HasComment(
                    "What a commentary wrote, one row per comment over the span it was written on, in the shared "
                    + "frame: a comment on verses has all four ends, a chapter's introduction its chapter and no "
                    + "verse, a book's introduction neither. The body is the comment as JSON blocks of marked text.");
            });
        });

        modelBuilder.Entity<LexiconArticle>(entity =>
        {
            entity.ToTable("lexicon_article", table =>
            {
                table.HasCheckConstraint(
                    "ck_lexicon_article_source_not_empty",
                    "length(btrim(\"source\")) > 0");
                table.HasCheckConstraint(
                    "ck_lexicon_article_ordinal",
                    "ordinal >= 1");

                table.HasComment(
                    "The articles of the scholarly lexicons (BDB, Abbott-Smith, LSJ) under the Strong number each "
                    + "lexicon files them at, in its order: one row per article and number. The body is the article as "
                    + "JSON blocks of marked text, its Hebrew and Greek marked, its cited verses and named numbers linked.");
            });
        });

        modelBuilder.Entity<GeezLexiconEntry>(entity =>
        {
            entity.ToTable("geez_lexicon_entry", table =>
            {
                table.HasCheckConstraint(
                    "ck_geez_lexicon_entry_source_not_empty",
                    "length(btrim(\"source\")) > 0");

                table.HasComment(
                    "Dillmann's Lexicon Linguae Aethiopicae as Beta maṣāḥǝft digitised it: each entry's "
                    + "headword, the spellings filed under it, its Latin and its Greek. Which Ge'ez word "
                    + "is a form of which entry is not stored: a reading concludes it and says how.");
            });

            // A chapter's words are looked up by every set of consonants they could be read as at
            // once, which is an overlap against the array and nothing a b-tree answers.
            entity.HasIndex(e => e.Consonants).HasMethod("gin");
        });

        modelBuilder.Entity<GeezLexiconRendering>(entity =>
        {
            entity.ToTable("geez_lexicon_rendering", table =>
            {
                table.HasCheckConstraint("ck_geez_lexicon_rendering_source_not_empty", "length(btrim(\"source\")) > 0");
                table.HasCheckConstraint("ck_geez_lexicon_rendering_says_something", "coalesce(en, uk, de, es) IS NOT NULL");
                table.HasComment(
                    "Dillmann's Latin, sense by sense in his order and numbering, rendered into English, Ukrainian, German "
                    + "and Spanish by a language model: a machine rendering shown under his Latin, never in its place. "
                    + "CC BY-NC-SA 4.0, as the digital edition it is made from.");
            });
        });

        modelBuilder.Entity<GeezWordGloss>(entity =>
        {
            entity.HasOne(g => g.Word)
                .WithMany()
                .HasForeignKey(g => g.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("geez_word_gloss", table =>
            {
                table.HasCheckConstraint("ck_geez_word_gloss_source_not_empty", "length(btrim(\"source\")) > 0");
                table.HasCheckConstraint("ck_geez_word_gloss_confidence", "confidence IN ('high', 'medium', 'low')");
                table.HasComment(
                    "What a Ge'ez word means where it stands, as a language model read it with the verse's Greek and an "
                    + "English translation beside it: lemma, sense, the line under the word, the Greek words it renders. "
                    + "Nobody checked a row; the reader is told it is a model's reading.");
            });
        });

        modelBuilder.Entity<FormMeaning>(entity =>
        {
            entity.ToTable("form_meaning", table =>
            {
                table.HasCheckConstraint("ck_form_meaning_source_not_empty", "length(btrim(\"source\")) > 0");
                table.HasCheckConstraint("ck_form_meaning_says_something", "coalesce(uk, en, ru, de, es, el) IS NOT NULL");
                table.HasComment(
                    "What a written form of BHSA or Nestle 1904 (its spelling, MACULA's parsing and gloss) means in Ukrainian, "
                    + "English, Russian, German, Spanish and, for a Hebrew form, Koine Greek, as a language model rendered it "
                    + "once for every place the form stands. A machine rendering of the form, not of the word in its verse.");
            });
        });

        modelBuilder.Entity<FormOccurrence>(entity =>
        {
            entity.HasOne(w => w.Word)
                .WithMany()
                .HasForeignKey(w => w.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("form_occurrence", table => table.HasComment("Which form of form_meaning each word of BHSA and Nestle 1904 is: a word is an occurrence of its form."));
        });

        modelBuilder.Entity<LexiconGloss>(entity =>
        {
            entity.ToTable("lexicon_gloss", table =>
            {
                table.HasCheckConstraint(
                    "ck_lexicon_gloss_source_not_empty",
                    "length(btrim(\"source\")) > 0");

                table.HasComment(
                    "A lexicon's short gloss for each dictionary form of each entry, filed under the "
                    + "number the lexicon gives it. Which word a gloss belongs to is not stored: a "
                    + "reading reaches it by the word's lemma or number and says which way.");
            });
        });

        modelBuilder.Entity<Text>(entity =>
        {
            entity.Property(t => t.Kind).HasConversion(EnumStorage.TextKind);
            entity.Property(t => t.Direction).HasConversion(EnumStorage.TextDirection);
            entity.Property(t => t.Versification).HasConversion(EnumStorage.Versification);
            entity.Property(t => t.Redistribution).HasConversion(EnumStorage.Redistribution);
            entity.Property(t => t.PartSources).HasColumnType("jsonb");
        });

        modelBuilder.Entity<TextRelation>(entity =>
        {
            entity.Property(r => r.Relation).HasConversion(EnumStorage.TextRelationKind);

            entity.HasOne(r => r.FromText)
                .WithMany()
                .HasForeignKey(r => r.FromTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.ToText)
                .WithMany()
                .HasForeignKey(r => r.ToTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("text_relation", t => t.HasCheckConstraint(
                "ck_text_relation_distinct_texts", "\"from_text_id\" <> \"to_text_id\""));
        });

        modelBuilder.Entity<Chapter>(entity =>
        {
            entity.HasOne(c => c.Book)
                .WithMany(b => b.Chapters)
                .HasForeignKey(c => c.BookId)
                .OnDelete(DeleteBehavior.Cascade);

            // The text is denormalised onto every level below it so that scoping a query to one
            // text needs no join, and every one of those keys cascades: Postgres does not promise
            // that the chain through book and chapter has run by the time it checks this key, so a
            // no-action key here refuses to let a text be removed at all.
            entity.HasOne(c => c.Text)
                .WithMany()
                .HasForeignKey(c => c.TextId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Verse>(entity =>
        {
            entity.HasOne(v => v.Chapter)
                .WithMany(c => c.Verses)
                .HasForeignKey(v => v.ChapterId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(v => v.Book)
                .WithMany()
                .HasForeignKey(v => v.BookId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(v => v.Text)
                .WithMany()
                .HasForeignKey(v => v.TextId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VerseNote>(entity =>
        {
            entity.Property(note => note.Kind).HasConversion(EnumStorage.VerseNoteKind);

            entity.HasOne(note => note.Verse)
                .WithMany(verse => verse.Notes)
                .HasForeignKey(note => note.VerseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(note => note.AnchorWord)
                .WithMany()
                .HasForeignKey(note => note.AnchorWordId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.ToTable("verse_note", table => table.HasCheckConstraint(
                "ck_verse_note_content_not_empty", "length(btrim(\"content\")) > 0"));
        });

        modelBuilder.Entity<BookNote>(entity =>
        {
            entity.Property(note => note.Kind).HasConversion(EnumStorage.VerseNoteKind);

            entity.HasOne(note => note.Book)
                .WithMany()
                .HasForeignKey(note => note.BookId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("book_note", table => table.HasCheckConstraint(
                "ck_book_note_content_not_empty", "length(btrim(\"content\")) > 0"));
        });

        modelBuilder.Entity<ChapterNote>(entity =>
        {
            entity.Property(note => note.Kind).HasConversion(EnumStorage.VerseNoteKind);

            entity.HasOne(note => note.Chapter)
                .WithMany()
                .HasForeignKey(note => note.ChapterId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("chapter_note", table => table.HasCheckConstraint(
                "ck_chapter_note_content_not_empty", "length(btrim(\"content\")) > 0"));
        });

        modelBuilder.Entity<Word>(entity =>
        {
            entity.HasOne(w => w.Verse)
                .WithMany(v => v.Words)
                .HasForeignKey(w => w.VerseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(w => w.Text)
                .WithMany()
                .HasForeignKey(w => w.TextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(w => w.Break).HasConversion(EnumStorage.TextBreak);
            entity.Property(w => w.NormalisedText).UseCollation(FormCollation);
            entity.Property(w => w.GraphicalText).UseCollation(FormCollation);

            // Every dictionary form a spelling is given anywhere in the corpus, read without touching
            // the table: a word no edition lemmatises is glossed by how the words spelt like it are.
            entity.HasIndex(w => w.NormalisedText)
                .HasDatabaseName("ix_word_normalised_text_lemmatised")
                .HasFilter("lemma IS NOT NULL")
                .IncludeProperties(w => new { w.Surface, w.Lemma, w.TextId });

            // Only a word printed as several rows has a graphical text, about one in thirty, and a
            // lookup by it always names one; the others would be dead weight in the index.
            entity.HasIndex(w => new { w.TextId, w.GraphicalText })
                .HasDatabaseName("ix_word_text_id_graphical_text")
                .HasFilter("graphical_text IS NOT NULL");
        });

        modelBuilder.Entity<VerseReference>(entity =>
        {
            entity.HasOne(r => r.Verse)
                .WithMany(v => v.References)
                .HasForeignKey(r => r.VerseId)
                .OnDelete(DeleteBehavior.Cascade);

            // Exactly one primary placement per verse. The other invariant — that no two verses of
            // one text claim the same primary placement — spans a join and belongs to the
            // verification pass.
            entity.HasIndex(r => r.VerseId, "ix_verse_reference_one_primary_per_verse")
                .IsUnique()
                .HasFilter("\"is_primary\"")
                .HasDatabaseName("ix_verse_reference_one_primary_per_verse");

            // Every placement of a verse, primary or not. Deleting a verse cascades through it; the
            // partial index above cannot answer that, and without this each deleted verse reads the
            // whole table.
            entity.HasIndex(r => r.VerseId, "ix_verse_reference_verse_id")
                .HasDatabaseName("ix_verse_reference_verse_id");
        });

        modelBuilder.Entity<StatedVerseNumber>(entity =>
        {
            entity.HasOne(n => n.Verse)
                .WithMany(v => v.StatedNumbers)
                .HasForeignKey(n => n.VerseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WordGroup>(entity =>
        {
            entity.Property(g => g.Kind).HasConversion(EnumStorage.WordGroupKind);

            entity.HasOne(g => g.Text).WithMany().HasForeignKey(g => g.TextId).OnDelete(DeleteBehavior.Cascade);

            // A group whose parent goes takes its children with it, which is what nesting means.
            entity.HasOne(g => g.Parent)
                .WithMany()
                .HasForeignKey(g => g.ParentId)
                .OnDelete(DeleteBehavior.Cascade);

            // A mother is a reference and not a container, so losing it loses the edge and not the
            // group that pointed along it.
            entity.HasOne(g => g.MotherGroup)
                .WithMany()
                .HasForeignKey(g => g.MotherGroupId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(g => g.MotherWord)
                .WithMany()
                .HasForeignKey(g => g.MotherWordId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        ConfigureLink(modelBuilder);
        ConfigureVerseLink(modelBuilder);
        ConfigureWordStrong(modelBuilder);
        ConfigureWordReferent(modelBuilder);
        ConfigureWordParsing(modelBuilder);
        ConfigureWordEntity(modelBuilder);
        ConfigureEntityDescriptor(modelBuilder);
        ConfigureEvidentia(modelBuilder);
    }

    private static void ConfigureEvidentia(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EvidentiaRun>(entity =>
        {
            entity.HasOne(r => r.FromText)
                .WithMany()
                .HasForeignKey(r => r.FromTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.ToText)
                .WithMany()
                .HasForeignKey(r => r.ToTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.ParentRun)
                .WithMany()
                .HasForeignKey(r => r.ParentRunId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.Property(r => r.Configuration).HasColumnType("jsonb");
            entity.Property(r => r.Scope).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PeriodDefinition>(entity =>
        {
            entity.Property(p => p.Labels).HasColumnType("jsonb");
            entity.Property(p => p.Coverage).HasColumnType("jsonb");

            entity.HasOne(p => p.Authority)
                .WithMany(a => a.Periods)
                .HasForeignKey(p => p.AuthorityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EvidentiaDecision>(entity =>
        {
            entity.Property(d => d.Abstention).HasConversion(EnumStorage.EvidentiaAbstention);
            entity.Property(d => d.Absence).HasConversion(EnumStorage.LinkRelation);

            entity.HasOne(d => d.Run)
                .WithMany(r => r.Decisions)
                .HasForeignKey(d => d.RunId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.SourceWord)
                .WithMany()
                .HasForeignKey(d => d.SourceWordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.TargetWord)
                .WithMany()
                .HasForeignKey(d => d.TargetWordId)
                .OnDelete(DeleteBehavior.Cascade);

            var expands = EnumSpelling.Of(LinkRelation.Expands);
            var omits = EnumSpelling.Of(LinkRelation.Omits);

            // A proposal says what it is and how sure; an abstention says why. Neither may be stored
            // as the other, because the problem-verse ranking counts them apart.
            entity.ToTable("evidentia_decision", table =>
            {
                table.HasCheckConstraint(
                    "ck_evidentia_decision_proposal_is_described",
                    "\"target_word_id\" IS NULL OR (\"kind\" IS NOT NULL AND \"confidence\" IS NOT NULL AND \"abstention\" IS NULL)");
                table.HasCheckConstraint(
                    "ck_evidentia_decision_abstention_has_reason",
                    $"\"target_word_id\" IS NOT NULL OR \"absence\" = '{expands}' OR (\"abstention\" IS NOT NULL AND \"kind\" IS NULL)");

                // An absence names the one word that has no counterpart, on the side the relation
                // says, and is described like a proposal: the rule that made it and how sure it is.
                table.HasCheckConstraint(
                    "ck_evidentia_decision_absence_names_its_side",
                    $"\"absence\" IS NULL OR (\"kind\" IS NOT NULL AND \"confidence\" IS NOT NULL AND \"abstention\" IS NULL AND " +
                    $"CASE \"absence\" WHEN '{expands}' THEN \"source_word_id\" IS NOT NULL AND \"target_word_id\" IS NULL " +
                    $"WHEN '{omits}' THEN \"source_word_id\" IS NULL AND \"target_word_id\" IS NOT NULL ELSE FALSE END)");
                table.HasCheckConstraint(
                    "ck_evidentia_decision_only_an_omission_lacks_its_source",
                    $"\"source_word_id\" IS NOT NULL OR \"absence\" = '{omits}'");
                table.HasCheckConstraint(
                    "ck_evidentia_decision_confidence_range",
                    "\"confidence\" IS NULL OR (\"confidence\" >= 0 AND \"confidence\" <= 1)");
            });
        });

        modelBuilder.Entity<EvidentiaReview>(entity =>
        {
            entity.Property(r => r.Verdict).HasConversion(EnumStorage.EvidentiaVerdict);

            entity.HasOne(r => r.Decision)
                .WithOne(d => d.Review)
                .HasForeignKey<EvidentiaReview>(r => r.DecisionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.CorrectedTargetWord)
                .WithMany()
                .HasForeignKey(r => r.CorrectedTargetWordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Link)
                .WithMany()
                .HasForeignKey(r => r.LinkId)
                .OnDelete(DeleteBehavior.SetNull);

            var corrected = EnumSpelling.Of(EvidentiaVerdict.Corrected);
            var approved = EnumSpelling.Of(EvidentiaVerdict.Approved);
            var rejected = EnumSpelling.Of(EvidentiaVerdict.Rejected);
            entity.ToTable("evidentia_review", table =>
            {
                table.HasCheckConstraint(
                    "ck_evidentia_review_correction_names_its_word",
                    $"(\"verdict\" = '{corrected}') = (\"corrected_target_word_id\" IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_evidentia_review_only_an_approval_may_be_unexamined",
                    $"\"examined\" OR \"verdict\" = '{approved}'");
                table.HasCheckConstraint(
                    "ck_evidentia_review_a_rejection_is_never_applied",
                    $"\"verdict\" <> '{rejected}' OR (\"applied_at\" IS NULL AND \"link_id\" IS NULL)");
                table.HasCheckConstraint(
                    "ck_evidentia_review_reviewer_not_empty",
                    "length(btrim(\"reviewer\")) > 0");
            });
        });

        modelBuilder.Entity<EvidentiaWithdrawal>(entity =>
        {
            entity.Property(w => w.Relation).HasConversion(EnumStorage.LinkRelation);
            entity.Property(w => w.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(w => w.Review)
                .WithMany()
                .HasForeignKey(w => w.ReviewId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(w => w.Word)
                .WithMany()
                .HasForeignKey(w => w.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(w => w.Link)
                .WithMany()
                .HasForeignKey(w => w.LinkId)
                .OnDelete(DeleteBehavior.SetNull);

            // The claims are one list kept as three columns; a claim that lost its confidence or
            // its note to a misaligned array would read back as a different claim.
            entity.ToTable("evidentia_withdrawal", table => table.HasCheckConstraint(
                "ck_evidentia_withdrawal_claims_aligned",
                "cardinality(\"claim_sources\") = cardinality(\"claim_confidences\") " +
                "AND cardinality(\"claim_sources\") = cardinality(\"claim_notes\")"));
        });
    }

    /// <summary>
    /// The description this corpus writes for itself, and the name forms a language needs to render
    /// it. Both cascade from the entity, and a clause cascades from its target too: a clause whose
    /// target is gone names nothing, and prose is exactly what it must not fall back to.
    /// </summary>
    private static void ConfigureEntityDescriptor(ModelBuilder modelBuilder)
    {
        // Said on the table rather than only in the source, because the reader of a schema is
        // usually somebody who has just found an unused-looking column and is deciding about it.
        modelBuilder.Entity<Entity>()
            .Property(e => e.Distinguisher)
            .HasComment(
                "The imported one-line description, in English, in the words of whichever dataset "
                + "supplied it. It is no longer what a reader is shown — entity_descriptor is — and "
                + "it is not dead: it is the record as imported, it is what the generated clauses "
                + "are measured against, and it is the only description an entity nothing has been "
                + "generated for has. Nothing writes it but the dataset loaders.");

        modelBuilder.Entity<EntityDescriptor>(entity =>
        {
            entity.Property(d => d.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(d => d.Entity)
                .WithMany()
                .HasForeignKey(d => d.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Target)
                .WithMany()
                .HasForeignKey(d => d.TargetEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable(
                "entity_descriptor",
                t => AddProvenanceConstraints(t, "entity_descriptor").HasComment(
                    "One clause of what this corpus says an entity is, in its own voice: a "
                    + "relation, an entity it holds, and the verse it was read from. The line a "
                    + "reader sees is rendered from these per language, so every name in it is a "
                    + "link. It replaces what entity.distinguisher was shown for; that column "
                    + "stays, unchanged and unread by this layer."));
        });

        modelBuilder.Entity<EntityDescriptorClaim>(entity =>
        {
            entity.Property(c => c.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(c => c.EntityDescriptor)
                .WithMany(d => d.Claims)
                .HasForeignKey(c => c.EntityDescriptorId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable(
                "entity_descriptor_claim",
                t => AddProvenanceConstraints(t, "entity_descriptor_claim"));
        });

        modelBuilder.Entity<EntityKinStatement>(entity =>
        {
            entity.Property(s => s.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(s => s.Entity)
                .WithMany()
                .HasForeignKey(s => s.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.Parent)
                .WithMany()
                .HasForeignKey(s => s.ParentEntityId)
                .OnDelete(DeleteBehavior.Cascade);

            var kinds = string.Join(", ", KinStatementKinds.All.Select(kind => $"'{kind}'"));
            entity.ToTable(
                "entity_kin_statement",
                t =>
                {
                    AddProvenanceConstraints(t, "entity_kin_statement").HasComment(
                        "What a verse says of a person's children beyond naming them: how many, that "
                        + "there were more than it names, or a child's place among them, each with "
                        + "the verse and the words of the original it rests on.");
                    t.HasCheckConstraint("ck_entity_kin_statement_kind", $"\"kind\" IN ({kinds})");
                    t.HasCheckConstraint(
                        "ck_entity_kin_statement_order_names_a_parent",
                        $"\"kind\" <> '{KinStatementKinds.Order}' OR (\"ordinal\" >= 1 AND \"parent_entity_id\" IS NOT NULL)");
                });
        });

        modelBuilder.Entity<EntityNameForm>(entity =>
        {
            entity.Property(f => f.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(f => f.Entity)
                .WithMany()
                .HasForeignKey(f => f.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            // The encyclopedia's search reads every form for part of a name, in any language.
            entity.HasIndex(f => f.Form)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");

            entity.ToTable(
                "entity_name_form",
                t => AddProvenanceConstraints(t, "entity_name_form").HasComment(
                    "An entity's name in a reader's language, in the grammatical case a phrase "
                    + "puts it in. Produced with the name and never computed from it: a stemmer "
                    + "guessing the genitive of a Hebrew proper name is wrong often and silently."));
        });

        modelBuilder.Entity<EntityRendering>(entity =>
        {
            entity.HasOne(r => r.Entity)
                .WithMany()
                .HasForeignKey(r => r.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Text)
                .WithMany()
                .HasForeignKey(r => r.TextId)
                .OnDelete(DeleteBehavior.Cascade);

            // A search types part of a name, so the lookup is a substring and only a trigram index
            // can answer that without reading every row.
            entity.HasIndex(r => r.Folded)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");

            entity.ToTable("entity_rendering", t =>
            {
                t.HasCheckConstraint("ck_entity_rendering_occurrences", "occurrences > 0");
                t.HasComment(
                    "How one text spells an entity's name, counted from the words word_entity says "
                    + "name it there. Derived and rebuilt with those annotations; it asserts nothing "
                    + "they do not.");
            });
        });

        modelBuilder.Entity<EntitySearchSpelling>(entity =>
        {
            entity.HasOne(s => s.Entity)
                .WithMany()
                .HasForeignKey(s => s.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(s => s.Folded)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");

            entity.ToTable("entity_search_spelling", t => t.HasComment(
                "A spelling a text prints for an entity that entity_rendering does not keep and a search "
                + "finds the entity by. Derived and rebuilt with entity_rendering; nothing else reads it."));
        });

        modelBuilder.Entity<StrongRendering>(entity =>
        {
            entity.HasOne(r => r.Text)
                .WithMany()
                .HasForeignKey(r => r.TextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("strong_rendering", t =>
            {
                t.HasCheckConstraint("ck_strong_rendering_uses", "uses > 0");
                t.HasCheckConstraint("ck_strong_rendering_rank", "rank > 0");
                t.HasComment(
                    "A translation's commonest phrases for one Strong number, counted from the links by "
                    + "the statement the entry page counts with. Derived and rebuilt on every load; it "
                    + "asserts nothing the links do not.");
            });
        });

        modelBuilder.Entity<StrongReach>(entity =>
        {
            entity.HasOne(r => r.Text)
                .WithMany()
                .HasForeignKey(r => r.TextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Witness)
                .WithMany()
                .HasForeignKey(r => r.WitnessId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(r => r.Methods)
                .WithOne(m => m.Reach)
                .HasForeignKey(m => new { m.TextId, m.StrongNumber })
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("strong_reach", t =>
            {
                t.HasCheckConstraint("ck_strong_reach_occurrences", "occurrences > 0");
                t.HasCheckConstraint("ck_strong_reach_reached", "reached >= 0 AND reached <= occurrences");
                t.HasCheckConstraint(
                    "ck_strong_reach_renderings",
                    "phrases >= 0 AND rendering_links >= 0 AND (renderings IS NULL OR renderings <= phrases)");
                t.HasComment(
                    "How often a Strong number stands in the edition a text is counted over and how many of "
                    + "those places the text's links render, counted by the statements the entry page counts "
                    + "with. Derived and rebuilt on every load; it asserts nothing the links do not.");
            });
        });

        modelBuilder.Entity<StrongReachMethod>(entity =>
        {
            entity.Property(m => m.Method).HasConversion(EnumStorage.LinkMethod);

            entity.ToTable("strong_reach_method", t =>
            {
                t.HasCheckConstraint("ck_strong_reach_method_links", "links > 0");
                t.HasComment("The links a strong_reach row counts, by the method that made them.");
            });
        });

        modelBuilder.Entity<WordRendering>(entity =>
        {
            entity.HasOne(r => r.Text).WithMany().HasForeignKey(r => r.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.Witness).WithMany().HasForeignKey(r => r.WitnessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.AllPlaces).WithOne(p => p.Rendering).HasForeignKey<WordRenderingPlaces>(p => p.RenderingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Property(r => r.Id).ValueGeneratedNever();
            entity.Property(r => r.Form).UseCollation(FormCollation);
            entity.HasIndex(r => new { r.TextId, r.Form, r.WitnessId });
            entity.ToTable("word_rendering", t =>
            {
                t.HasCheckConstraint("ck_word_rendering_counts", "occurrences > 0 AND links > 0 AND places > 0 AND places <= occurrences");
                t.HasComment(
                    "One original standing behind one spelling of a text in one edition: the words it stands behind, the links, "
                    + "their methods and the first places. Counted at build from the links (texts/<SLUG>/index/renderings); "
                    + "it asserts nothing the links do not.");
            });
        });

        modelBuilder.Entity<StrongRenderingPlace>(entity =>
        {
            entity.HasOne(r => r.Text).WithMany().HasForeignKey(r => r.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.Witness).WithMany().HasForeignKey(r => r.WitnessId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("strong_rendering_place", t =>
            {
                t.HasCheckConstraint("ck_strong_rendering_place_lengths",
                    "cardinality(words) > 0 AND cardinality(phrase_of) = cardinality(words) AND cardinality(book_of) = cardinality(words)");
                t.HasComment(
                    "Every word of one edition carrying a Strong number that a text renders, with the phrase it is rendered by, "
                    + "in the order the number's places are listed: the places behind strong_rendering. Counted at build "
                    + "(texts/<SLUG>/index/strong); it asserts nothing the links do not.");
            });
        });

        modelBuilder.Entity<WordRenderedStrong>(entity => entity.ToTable("word_rendered_strong", t => t.HasComment(
            "A Strong number a list of verses marks on a word: its own, and the number of each word of an edition of an "
            + "original that a renders or equals link joins it to, on every word of a translation and on a word of an "
            + "original that carries none. Written at build from the words and the links; it asserts nothing they do not.")));

        modelBuilder.Entity<WordRenderingPlaces>(entity =>
        {
            entity.HasKey(p => p.RenderingId);
            entity.ToTable("word_rendering_place", t => t.HasComment(
                "Every place of a word_rendering row that has more than its samples, read when a reader asks for more."));
        });

        modelBuilder.Entity<WordRenderingWitness>(entity =>
        {
            entity.HasOne(r => r.Text).WithMany().HasForeignKey(r => r.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(r => r.Witness).WithMany().HasForeignKey(r => r.WitnessId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(r => r.Form).UseCollation(FormCollation);
            entity.ToTable("word_rendering_witness", t =>
            {
                t.HasCheckConstraint("ck_word_rendering_witness_counts", "occurrences >= 0 AND reached >= 0 AND links >= 0");
                t.HasComment(
                    "One spelling of a text as one edition is counted against it: its words in the books the edition holds, "
                    + "how many some link reaches, the links, their methods and sources. Counted at build beside word_rendering "
                    + "(texts/<SLUG>/index/rendered).");
            });
        });

        modelBuilder.Entity<WordRenderingSource>(entity =>
        {
            entity.HasOne(r => r.Text).WithMany().HasForeignKey(r => r.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("word_rendering_source", t => t.HasComment(
                "The sources a text's word_rendering_witness rows name by number."));
        });

        modelBuilder.Entity<StrongBook>(entity =>
        {
            entity.HasOne(b => b.Witness).WithMany().HasForeignKey(b => b.WitnessId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("strong_book", t =>
            {
                t.HasCheckConstraint("ck_strong_book_occurrences", "occurrences > 0");
                t.HasComment(
                    "How often a Strong number stands in one book of an edition of the original, by canonical "
                    + "ordinal. Derived from the words and rebuilt by the load's count of the lexicon's phrases.");
            });
        });

        modelBuilder.Entity<StrongBookReach>(entity =>
        {
            entity.HasOne(b => b.Text).WithMany().HasForeignKey(b => b.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("strong_book_reach", t =>
            {
                t.HasCheckConstraint("ck_strong_book_reach_reached", "reached > 0");
                t.HasComment(
                    "How many of a Strong number's words in one book of the edition a text is counted over the "
                    + "text's links render. Only books where it renders some; derived and rebuilt with strong_reach.");
            });
        });

        modelBuilder.Entity<StrongBookWords>(entity =>
        {
            entity.HasOne(b => b.Witness).WithMany().HasForeignKey(b => b.WitnessId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("strong_book_words", t => t.HasComment(
                "The words of one book of an edition carrying any Strong number, the ETCBC prefix morphemes (H9...) left out: "
                + "the Strong map's denominator. Summed from strong_book by the build beside it."));
        });

        modelBuilder.Entity<TextBookLinked>(entity =>
        {
            entity.HasOne(b => b.Text).WithMany().HasForeignKey(b => b.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("text_book_linked", t => t.HasComment(
                "The books in which some link of a text renders some numbered word of the edition it is counted over: the "
                + "books of strong_book_reach for any number, written by the build beside it."));
        });

        modelBuilder.Entity<TextPairLinks>(entity =>
        {
            entity.HasOne(p => p.Text).WithMany().HasForeignKey(p => p.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(p => p.Edition).WithMany().HasForeignKey(p => p.EditionId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("text_pair_links", t =>
            {
                t.HasCheckConstraint("ck_text_pair_links_links", "links > 0");
                t.HasComment(
                    "How many links join a text to an edition that is not a translation, both ways, and whether any word of "
                    + "the edition carries a Strong number: what a count of the text's renderings is counted over is chosen by. "
                    + "Written by the build from link.");
            });
        });

        modelBuilder.Entity<StrongOccurrence>(entity =>
        {
            entity.ToTable("strong_occurrence", t => t.HasComment(
                "Every word carrying a Strong number, keyed in list order: the text's slug, the frame address of its verse's "
                + "primary reference, its position, its id. Written by the build from word and verse_reference."));
        });

        modelBuilder.Entity<TableWrite>(entity =>
        {
            entity.HasIndex(w => w.TableName);
            entity.ToTable("table_write", t => t.HasComment(
                "One row per table per transaction that wrote it, added by the statement trigger note_table_write "
                + "in the same transaction; folded per table by the load, the weights summed."));
        });

        modelBuilder.Entity<StrongCountMark>(entity =>
        {
            entity.HasOne(m => m.Text).WithMany().HasForeignKey(m => m.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("strong_count_mark", t => t.HasComment(
                "A digest of what a text's Strong counts were last counted from and of the rows they left, so the "
                + "load counts again only the texts where either moved. Derived; deleting a row only costs a recount."));
        });

        modelBuilder.Entity<Pane>(entity =>
        {
            entity.HasOne(p => p.Text).WithMany().HasForeignKey(p => p.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("pane", t => t.HasComment(
                "Each text's side of the parallel view for one canonical chapter: the words with what the reader shows on "
                + "them, the verses and notes, the records named, as gzip-compressed JSON the API sends as it is. Derived "
                + "from the served tables by the build's pane producer (build/products, panes/{text})."));
        });

        modelBuilder.Entity<FamilyTie>(entity =>
        {
            entity.HasOne(t => t.From).WithMany().HasForeignKey(t => t.FromEntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(t => t.To).WithMany().HasForeignKey(t => t.ToEntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(t => t.ToEntityId);
            entity.HasIndex(t => t.Component);
            entity.ToTable("family_tie", t => t.HasComment(
                "Every family tie a tree draws (parent, spouse, brother or sister, as entity_relationship holds it, no deity), "
                + "with the connected family it is in. Loaded from records/derived/family-ties."));
        });

        modelBuilder.Entity<FamilyMember>(entity =>
        {
            entity.HasOne(m => m.Entity).WithMany().HasForeignKey(m => m.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(m => m.Slug).IsUnique();
            entity.HasIndex(m => m.Component);
            entity.ToTable("family_member", t => t.HasComment(
                "Every person and the connected family of family_tie they are in; somebody with no tie is a family of one. "
                + "Loaded from records/derived/family-ties."));
        });

        modelBuilder.Entity<RecordName>(entity =>
        {
            entity.ToTable("record_name", t => t.HasComment(
                "What each record is called in one language of names, as a card shows it: the heading, the local name, the "
                + "source's line, the sex, the name it is also called. Records by slug. Made by the serving build (record-cards/{prose})."));
        });

        modelBuilder.Entity<RecordLine>(entity =>
        {
            entity.ToTable("record_line", t => t.HasComment(
                "The one plain line under a record's name for a language of words and a language of names, as the reader "
                + "chooses it, with the two it was chosen from. Records by slug. Made by the serving build (record-cards/{prose})."));
        });

        modelBuilder.Entity<FamilyComponent>(entity =>
        {
            entity.Property(c => c.Body).UseCompressionMethod("lz4");
            entity.ToTable("family_component", t => t.HasComment(
                "Each connected family of family_member as the JSON document a tree is drawn from, per pair of languages, "
                + "sent as it is. Made by the serving build (family-components/{prose})."));
        });

        modelBuilder.Entity<ContextChapter>(entity =>
        {
            entity.Property(c => c.Body).UseCompressionMethod("lz4");
            entity.ToTable("context_chapter", t => t.HasComment(
                "What a canonical chapter's context is made of whatever the reader's languages: the records it names and how "
                + "they reach it, its events, periods, measures, commandments, topics and family trees, as one JSON document. "
                + "Made by the serving build (context/chapters)."));
        });

        modelBuilder.Entity<ContextLine>(entity =>
        {
            entity.Property(l => l.Body).UseCompressionMethod("lz4");
            entity.ToTable("context_line", t => t.HasComment(
                "One record as a chapter's context shows it in a language of words and a language of names: its local name, "
                + "our own line, and the line's claims with the names they point at, as one JSON document. Records by slug. "
                + "Made by the serving build (context/lines/{prose})."));
        });

        modelBuilder.Entity<RecordDescriptor>(entity =>
        {
            entity.Property(d => d.Body).UseCompressionMethod("lz4");
            entity.ToTable("record_descriptor", t => t.HasComment(
                "What the corpus says each record is in a language of words and a language of names, as the whole descriptor "
                + "JSON a record page, a list of practitioners or a place's distinguisher reads; no body where nothing is said. "
                + "Records by slug. Made by the serving build (record-descriptors/{prose})."));
        });

        modelBuilder.Entity<PageDocument>(entity =>
        {
            entity.ToTable("page_document", t => t.HasComment(
                "What the server writes a record's or a Strong number's page from, per site language: the page's own facts and the "
                + "API answers it carries, as gzip-compressed JSON. Pages by address. Made by the serving build (page-documents/{kind}/{language})."));
        });

        modelBuilder.Entity<ReleaseFact>(entity =>
        {
            entity.ToTable("release_fact", t => t.HasComment(
                "Constants of the release the API would otherwise count at every start (each text's counts and links, each "
                + "dataset's rows, the Chapter Context's weights), as JSON by key, with the stamp of the code that counted them. "
                + "Made by the serving build (release-facts)."));
        });

        modelBuilder.Entity<RecordSpelling>(entity =>
        {
            entity.HasOne(s => s.Entity).WithMany().HasForeignKey(s => s.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(s => s.Text).WithMany().HasForeignKey(s => s.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => s.TextId);
            entity.ToTable("record_spelling", t =>
            {
                t.HasCheckConstraint("ck_record_spelling_occurrences", "occurrences > 0");
                t.HasComment(
                    "How often a text prints a form for a record under a Strong number (the word's own, the original word's it "
                    + "was carried from, or its note's), from the words word_entity names the record by. Derived from the served "
                    + "tables by the build's spellings producer (build/products, record-spellings/{text}).");
            });
        });

        modelBuilder.Entity<RecordPosition>(entity =>
        {
            entity.HasOne(p => p.Entity).WithMany().HasForeignKey(p => p.EntityId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(p => p.Text).WithMany().HasForeignKey(p => p.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(p => p.TextId);
            entity.ToTable("record_position", t => t.HasComment(
                "Where a record's name first stands in a verse of a text (the least position of the words word_entity names it "
                + "by there), for the text a record page orders a verse's names by. Derived from the served tables by the "
                + "build's positions producer (build/products, record-positions/{text})."));
        });

        modelBuilder.Entity<VerseStrength>(entity =>
        {
            entity.HasOne(s => s.Text).WithMany().HasForeignKey(s => s.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(s => s.Reference).WithMany().HasForeignKey(s => s.ReferenceId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable("verse_strength", t =>
            {
                t.HasCheckConstraint("ck_verse_strength_listed", "verses <> '' OR by_reading");
                t.HasComment(
                    "How strongly a text's verses of a canonical chapter are linked to a reference text's: per verse the links of "
                    + "the pair naming its words, the stated ones and the mean confidence; and whether only verse links a reading "
                    + "drew join them there. Derived from the served tables by the build's strength producer (build/products, "
                    + "strength/{text}).");
            });
        });

        modelBuilder.Entity<TextForm>(entity =>
        {
            entity.HasOne(f => f.Text).WithMany().HasForeignKey(f => f.TextId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(f => f.Form).UseCollation(FormCollation);

            // A near spelling is looked for among the forms of one text, as a trigram neighbour.
            entity.HasIndex(f => f.Form)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops")
                .HasDatabaseName("ix_text_form_form_trigrams");

            entity.ToTable("text_form", t =>
            {
                t.HasCheckConstraint("ck_text_form_occurrences", "occurrences > 0");
                t.HasComment(
                    "Every word form a text prints, as a search compares it, with its stem and how often the text "
                    + "prints it: a typed word is matched through its stem's forms, and a missing one is answered "
                    + "with a near spelling. Derived from word; rebuilt by the load's search-forms step.");
            });
        });

        modelBuilder.Entity<StrongRelation>(entity =>
        {
            entity.ToTable("strong_relation", t =>
            {
                t.HasCheckConstraint(
                    "ck_strong_relation_kind",
                    $"kind IN ({string.Join(", ", StrongRelationKinds.All.Select(kind => $"'{kind}'"))})");
                t.HasCheckConstraint(
                    "ck_strong_relation_to_number",
                    $"(to_number IS NULL) = (kind = '{StrongRelationKinds.Primitive}')");
                t.HasCheckConstraint("ck_strong_relation_source", "length(statement) > 0 AND length(source) > 0");
                t.HasComment(
                    "What one Strong entry's etymology says about another, with the clause it was read from "
                    + "and whose reading it is. Keyed on numbers: a claim about two words of the language.");
            });
        });

        modelBuilder.Entity<StrongCounterpart>(entity =>
        {
            entity.ToTable("strong_counterpart", t =>
            {
                t.HasCheckConstraint("ck_strong_counterpart_numbers", "hebrew LIKE 'H%' AND greek LIKE 'G%'");
                t.HasCheckConstraint(
                    "ck_strong_counterpart_counts",
                    "septuagint >= 0 AND greek_words >= 0 AND stated BETWEEN 0 AND septuagint "
                    + "AND septuagint <= hebrew_linked AND greek_words <= greek_linked");
                t.HasCheckConstraint("ck_strong_counterpart_said", "(dictionary IS NULL) = (statement IS NULL)");
                t.HasComment(
                    "A Hebrew Strong number and a Greek one that stand for the same word: how often the Septuagint renders "
                    + "the one by the other in its settled links to BHSA (Greek words numbered through GLAUx's lemma), and "
                    + "Strong's own derivation where his Greek dictionary says the word comes from the Hebrew. Made at build.");
            });
        });

        modelBuilder.Entity<StrongProfile>(entity =>
        {
            entity.ToTable("strong_profile", t =>
            {
                t.HasCheckConstraint("ck_strong_profile_language", "language IN ('hbo', 'arc', 'grc')");
                t.HasCheckConstraint("ck_strong_profile_occurrences", "occurrences >= 0");
                t.HasCheckConstraint("ck_strong_profile_counted", "(occurrences IS NULL) = (language = 'grc')");
                t.HasCheckConstraint(
                    "ck_strong_profile_first",
                    "(first_book IS NULL) = (first_chapter IS NULL) AND (first_book IS NULL) = (first_verse IS NULL)");
                t.HasCheckConstraint("ck_strong_profile_source", "length(source) > 0");
                t.HasComment(
                    "A compiler's part of speech, gender, occurrence count and first verse for a Hebrew Strong "
                    + "entry. His analysis, not Strong's and not this corpus's: verify compares the count with BHSA's. "
                    + "A Greek entry's part of speech and gender are a lexicon's, which counts nothing.");
            });
        });
    }

    /// <summary>
    /// A table is named for what one of its rows is, and the design document, every measurement
    /// taken against this corpus and every query in it are written that way: <c>from link</c>,
    /// <c>from verse_reference</c>. Left to the DbSet names, EF would pluralise them all.
    ///
    /// Derived from the entity type rather than listed. The list was written by hand, so a new
    /// entity opted out of the convention by nobody remembering it — two tables were created
    /// plural before anyone noticed. A convention cannot be forgotten.
    /// </summary>
    private static void NameTablesInTheSingular(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.ClrType is { } type && !entity.IsOwned())
            {
                entity.SetTableName(SnakeCase(type.Name));
            }
        }
    }

    /// <summary>
    /// <c>VerseReference</c> becomes <c>verse_reference</c>, which is what
    /// <c>EFCore.NamingConventions</c> does to every column already; this applies the same rule to
    /// the table, singular because the type is singular.
    /// </summary>
    private static string SnakeCase(string name)
    {
        var snake = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]))
            {
                snake.Append('_');
            }

            snake.Append(char.ToLowerInvariant(name[i]));
        }

        return snake.ToString();
    }

    private static void ConfigureLink(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Link>(entity =>
        {
            entity.Property(l => l.Relation).HasConversion(EnumStorage.LinkRelation);
            entity.Property(l => l.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(l => l.FromText)
                .WithMany()
                .HasForeignKey(l => l.FromTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(l => l.ToText)
                .WithMany()
                .HasForeignKey(l => l.ToTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(l => l.Provenance)
                .WithMany()
                .HasForeignKey(l => l.ProvenanceId)
                .OnDelete(DeleteBehavior.Restrict);

            // One link per set of words in a pair of texts. In the database this is a unique
            // constraint deferred to commit, written by the migration, because EF cannot declare a
            // deferrable one and a link's words arrive in the statement after the link. Its leading
            // columns serve every read by pair, so no index on the pair alone is kept beside it.
            entity.HasIndex(l => new { l.FromTextId, l.ToTextId, l.Fingerprint }).IsUnique();

            // Whether a link a word is in joins two given texts, answered from the index alone: an
            // original's word is in links to every translation, and reading each link's row to learn
            // its texts is a random read of the table per link. It also serves the foreign key.
            entity.HasIndex(l => new { l.ToTextId, l.FromTextId, l.Id });

            entity.ToTable("link", t => AddProvenanceConstraints(t, "link", sourceOnTheRow: false));
        });

        modelBuilder.Entity<Provenance>(entity =>
        {
            entity.HasIndex(p => new { p.Source, p.Note }).IsUnique().AreNullsDistinct(false);
            entity.ToTable("provenance", t => t.HasCheckConstraint(
                "ck_provenance_source_not_empty", "length(btrim(\"source\")) > 0"));
        });

        modelBuilder.Entity<LinkWord>(entity =>
        {
            entity.Property(w => w.Side).HasConversion(EnumStorage.LinkSide);

            entity.HasOne(w => w.Link)
                .WithMany(l => l.Words)
                .HasForeignKey(w => w.LinkId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(w => w.Word)
                .WithMany()
                .HasForeignKey(w => w.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(w => w.Role).HasConversion(EnumStorage.LinkWordRole);

            // A head taken out of its text leaves the word's own rendering standing: it still renders
            // what it rendered, and only the word it went with is gone.
            entity.HasOne(w => w.HeadWord)
                .WithMany()
                .HasForeignKey(w => w.HeadWordId)
                .OnDelete(DeleteBehavior.SetNull);

            // Only the few words that go with another are indexed, and the index is what lets a word
            // be deleted without reading every membership in the corpus to find who named it a head.
            entity.HasIndex(w => w.HeadWordId).HasFilter("head_word_id IS NOT NULL");

            // The words of a chapter lie in one range of verse ids (RowIds.Verse), so their memberships are a few adjacent
            // pages of this index, where the word id index scatters them over the whole of it. A writer that leaves the verse
            // out has it filled from the word by the trigger the migration writes; the mapping load writes it itself.
            entity.Property(w => w.VerseId).ValueGeneratedOnAdd()
                .HasAnnotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.None);
            entity.HasIndex(w => new { w.VerseId, w.WordId }).IncludeProperties(w => new { w.LinkId, w.Side });

            entity.ToTable("link_word", t =>
            {
                t.HasCheckConstraint("ck_link_word_role",
                    $"role IS NULL OR role IN ('{EnumSpelling.Of(LinkWordRole.Attached)}', '{EnumSpelling.Of(LinkWordRole.PhraseMember)}')");
                t.HasCheckConstraint("ck_link_word_head",
                    "head_word_id IS NULL OR (role IS NOT NULL AND head_word_id <> word_id)");
            });
        });

        modelBuilder.Entity<LinkClaim>(entity =>
        {
            entity.Property(c => c.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(c => c.Link)
                .WithMany(l => l.Claims)
                .HasForeignKey(c => c.LinkId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(c => c.Provenance)
                .WithMany()
                .HasForeignKey(c => c.ProvenanceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.ToTable("link_claim", t => AddProvenanceConstraints(t, "link_claim", sourceOnTheRow: false));
        });
    }

    private static void ConfigureWordStrong(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WordStrong>(entity =>
        {
            entity.Property(w => w.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(w => w.Word)
                .WithMany()
                .HasForeignKey(w => w.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            // The same rules the links live under, and for the same reason: a proposal that carried
            // no confidence while claiming to be inferred would read as testimony.
            entity.ToTable("word_strong", t => AddProvenanceConstraints(t, "word_strong"));
        });
    }

    private static void ConfigureWordReferent(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WordReferent>(entity =>
        {
            entity.Property(r => r.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(r => r.Word)
                .WithMany()
                .HasForeignKey(r => r.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.ReferentWord)
                .WithMany()
                .HasForeignKey(r => r.ReferentWordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("word_referent", t => AddProvenanceConstraints(t, "word_referent"));
        });
    }

    private static void ConfigureWordParsing(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WordParsing>(entity =>
        {
            entity.Property(p => p.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(p => p.Word)
                .WithMany()
                .HasForeignKey(p => p.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            // The same rules again, and here they carry the weight: a second morphology is exactly
            // the kind of claim that reads as scholarship, and most of the reasoning that put one
            // on a word is the reasoning about which word it belongs to.
            entity.ToTable("word_parsing", t => AddProvenanceConstraints(t, "word_parsing"));
        });
    }

    /// <summary>
    /// The annotation and its claims live under the same rules the links do, and for the same
    /// reason: an annotation that came from resolving a lexicon entry and carried no confidence
    /// would be stored looking exactly like one a source stated about the word, and no reader could
    /// tell them apart afterwards.
    /// </summary>
    private static void ConfigureWordEntity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WordEntity>(entity =>
        {
            entity.Property(a => a.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(a => a.Word)
                .WithMany()
                .HasForeignKey(a => a.WordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(a => a.Entity)
                .WithMany()
                .HasForeignKey(a => a.EntityId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(a => a.Role).HasComment(
                "How the word stands for the record: name, people, title or thing. Null where the corpus load wrote the row.");
            entity.Property(a => a.Origin).HasComment(
                "Where the name comes from: settled, projected, added, differs, or base-reading (the base text's record beside a " +
                "differs row on the same word, never the word's own name). Null where the corpus load wrote the row.");

            // A base reading is the second card of a differs word, so the readers that ask for a word's names do not see it
            // unless they ask for it (IgnoreQueryFilters).
            entity.HasQueryFilter(a => a.Origin != WordEntityOrigins.BaseReading);

            // The names a translation carries against its base are a few hundred among 1.6 million rows: the chapter context
            // reads them from here rather than probing every word of the open texts.
            entity.HasIndex(a => a.WordId, "ix_word_entity_word_id_exception")
                .HasDatabaseName("ix_word_entity_word_id_exception")
                .HasFilter($"origin IN ('{WordEntityOrigins.Added}', '{WordEntityOrigins.Differs}')")
                .IncludeProperties(a => new { a.EntityId, a.Origin });

            entity.ToTable("word_entity", t =>
            {
                AddProvenanceConstraints(t, "word_entity");
                t.HasCheckConstraint("ck_word_entity_role",
                    $"role IS NULL OR role IN ({string.Join(", ", WordEntityRoles.All.Select(r => $"'{r}'"))})");
                t.HasCheckConstraint("ck_word_entity_origin",
                    $"origin IS NULL OR origin IN ({string.Join(", ", WordEntityOrigins.All.Select(o => $"'{o}'"))})");
            });
        });

        modelBuilder.Entity<WordEntityClaim>(entity =>
        {
            entity.Property(c => c.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(c => c.WordEntity)
                .WithMany(a => a.Claims)
                .HasForeignKey(c => new { c.WordId, c.EntityId })
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("word_entity_claim", t => AddProvenanceConstraints(t, "word_entity_claim"));
        });
    }

    private static void ConfigureVerseLink(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VerseLink>(entity =>
        {
            entity.Property(l => l.Relation).HasConversion(EnumStorage.LinkRelation);
            entity.Property(l => l.Method).HasConversion(EnumStorage.LinkMethod);

            entity.HasOne(l => l.FromText)
                .WithMany()
                .HasForeignKey(l => l.FromTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(l => l.ToText)
                .WithMany()
                .HasForeignKey(l => l.ToTextId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.ToTable("verse_link", t => AddProvenanceConstraints(t, "verse_link"));
        });

        modelBuilder.Entity<VerseLinkVerse>(entity =>
        {
            entity.Property(v => v.Side).HasConversion(EnumStorage.LinkSide);

            entity.HasOne(v => v.VerseLink)
                .WithMany(l => l.Verses)
                .HasForeignKey(v => v.VerseLinkId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(v => v.Verse)
                .WithMany()
                .HasForeignKey(v => v.VerseId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// The rule that a guess is never stored looking like a sourced claim, written as constraints
    /// rather than as a convention a loader is trusted to keep: a correspondence a source states
    /// carries no confidence, one a process inferred carries one, and every correspondence names
    /// what produced it.
    /// </summary>
    /// <param name="sourceOnTheRow">
    /// False for a table whose source is a <see cref="Provenance"/> it points at, which holds the
    /// non-empty rule for it.
    /// </param>
    private static Microsoft.EntityFrameworkCore.Metadata.Builders.TableBuilder AddProvenanceConstraints(
        Microsoft.EntityFrameworkCore.Metadata.Builders.TableBuilder table, string tableName,
        bool sourceOnTheRow = true)
    {
        var stated = EnumSpelling.Of(LinkMethod.StatedBySource);
        var manual = EnumSpelling.Of(LinkMethod.Manual);

        table.HasCheckConstraint(
            $"ck_{tableName}_confidence_range",
            "\"confidence\" IS NULL OR (\"confidence\" >= 0 AND \"confidence\" <= 1)");

        table.HasCheckConstraint(
            $"ck_{tableName}_stated_carries_no_confidence",
            $"\"method\" <> '{stated}' OR \"confidence\" IS NULL");

        table.HasCheckConstraint(
            $"ck_{tableName}_inferred_carries_confidence",
            $"\"method\" IN ('{stated}', '{manual}') OR \"confidence\" IS NOT NULL");

        if (sourceOnTheRow)
        {
            table.HasCheckConstraint(
                $"ck_{tableName}_source_not_empty",
                "length(btrim(\"source\")) > 0");
        }

        return table;
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Conventions.Replace<ForeignKeyIndexConvention>(services =>
            new UnindexedProvenanceConvention(services.GetRequiredService<ProviderConventionSetBuilderDependencies>()));
    }

    /// <summary>
    /// EF indexes every foreign key, and removing one by hand only makes it put the index back.
    /// Nothing reads links or claims by their provenance alone, and an index for each of those two
    /// keys would be half a gigabyte kept for the delete of a provenance row, which never happens.
    /// </summary>
    private sealed class UnindexedProvenanceConvention(ProviderConventionSetBuilderDependencies dependencies)
        : ForeignKeyIndexConvention(dependencies)
    {
        protected override IConventionIndex? CreateIndex(
            IReadOnlyList<IConventionProperty> properties,
            bool unique,
            IConventionEntityTypeBuilder entityTypeBuilder) =>
            properties is [{ Name: nameof(Link.ProvenanceId) }]
            && (entityTypeBuilder.Metadata.ClrType == typeof(Link) || entityTypeBuilder.Metadata.ClrType == typeof(LinkClaim))
                ? null
                : base.CreateIndex(properties, unique, entityTypeBuilder);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSnakeCaseNamingConvention();
    }
}
