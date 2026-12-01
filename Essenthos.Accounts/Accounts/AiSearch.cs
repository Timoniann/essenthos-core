namespace Essenthos.Core.Accounts;

/// <summary>
/// One question a reader put to the AI search, and what came back. Every question is kept, whether it
/// was answered by the model, from the answer cache, or refused because the money or the reader's day
/// ran out: it is how the spend is counted, what the cache answers from, and what the service is
/// improved by later. The subject is the Bible, so a question holds nothing private; the privacy page
/// says they are kept.
///
/// An anonymous reader is kept only as <see cref="ClientHash"/>, a salted hash of the address the rate
/// limits count by, never the address itself.
/// </summary>
public class AiQuestion
{
    public Guid Id { get; set; }

    public DateTimeOffset At { get; set; }

    /// <summary>One of <see cref="AiTiers.All"/>.</summary>
    public required string Tier { get; set; }

    /// <summary>The signed-in reader, or null for an anonymous one (or one whose account is gone).</summary>
    public Guid? AccountId { get; set; }

    /// <summary>The salted hash of an anonymous reader's address, as hex.</summary>
    public string? ClientHash { get; set; }

    public required string Query { get; set; }

    /// <summary>The query as the cache compares it.</summary>
    public required string Normalised { get; set; }

    /// <summary>The reader's language, as the corpus spells it (<c>ukr</c>).</summary>
    public required string Language { get; set; }

    /// <summary>The model that answered, or that would have; empty for a refusal that never chose one.</summary>
    public required string Model { get; set; }

    /// <summary>One of <see cref="AiStates"/>.</summary>
    public required string State { get; set; }

    public string? Answer { get; set; }

    /// <summary>The cards, as the JSON array the response carries.</summary>
    public required string Cards { get; set; }

    /// <summary>The tools called and what each returned, as the JSON array the response carries.</summary>
    public required string Trace { get; set; }

    public long InputTokens { get; set; }

    public long CacheReadTokens { get; set; }

    public long CacheWriteTokens { get; set; }

    public long OutputTokens { get; set; }

    public int Rounds { get; set; }

    /// <summary>What the model's calls cost, in US dollars, by the price table; zero for a cached answer.</summary>
    public decimal CostUsd { get; set; }

    /// <summary>Answered from the cache: the question this one repeated is <see cref="CachedFrom"/>.</summary>
    public bool Cached { get; set; }

    public Guid? CachedFrom { get; set; }

    public int DurationMs { get; set; }

    /// <summary>What went wrong, for the admins, when the provider failed; never shown to a reader.</summary>
    public string? Error { get; set; }

    /// <summary>
    /// The conversation this question belongs to: the id of its first question, which is its own for a
    /// first question. Null for questions kept before the chat, each of which stands alone.
    /// </summary>
    public Guid? ConversationId { get; set; }

    /// <summary>The question's place in its conversation, from 1; refused questions count too.</summary>
    public int Turn { get; set; } = 1;

    /// <summary>
    /// The prompt the model's last call read, in tokens: what the conversation weighs so far. A
    /// conversation past the configured most takes no further questions.
    /// </summary>
    public long ContextTokens { get; set; }
}

/// <summary>
/// The answer the cache gives to a query in a language: the question whose answer it repeats. A row is
/// good for as many days as the settings say, counted from <see cref="At"/>, and is replaced by the next
/// answer once it is older.
/// </summary>
public class AiAnswerCache
{
    /// <summary>A hash of the normalised query and the language.</summary>
    public required string Key { get; set; }

    public required string Normalised { get; set; }

    public required string Language { get; set; }

    public Guid QuestionId { get; set; }

    public DateTimeOffset At { get; set; }
}

/// <summary>
/// The money the AI search may spend, as a history: the owner sets an amount available from a moment
/// on, whatever was left before, and spend after that moment is taken from it; the provider saying the
/// credit has run out sets it to zero. The balance is the newest event's amount less what the questions
/// asked after it cost.
/// </summary>
public class AiBalanceEvent
{
    public long Id { get; set; }

    public DateTimeOffset At { get; set; }

    /// <summary><see cref="Set"/> by an admin, or <see cref="Exhausted"/> when the provider refused for want of credit.</summary>
    public required string Kind { get; set; }

    public decimal AmountUsd { get; set; }

    public string? Note { get; set; }

    public Guid? ActorId { get; set; }

    public string? ActorName { get; set; }

    public const string Set = "set";

    public const string Exhausted = "exhausted";
}

/// <summary>
/// The admins' settings for the AI search: a daily dollar limit and a model for each tier, and how
/// long a cached answer is good for. One row, made from the configured defaults the first time the
/// search needs it, then changed only by an admin.
/// </summary>
public class AiSettingsRow
{
    public int Id { get; set; }

    public decimal SignedInDailyUsd { get; set; }

    public required string SignedInModel { get; set; }

    public decimal AnonymousDailyUsd { get; set; }

    public required string AnonymousModel { get; set; }

    public int CacheDays { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }

    /// <summary>
    /// The secret an anonymous reader's address is hashed with, made at random with the row, so the
    /// hashes stay the same across restarts and say nothing to someone who has only the questions.
    /// </summary>
    public required string ClientSalt { get; set; }

    public const int Only = 1;
}

public static class AiTiers
{
    public const string SignedIn = "signed-in";

    public const string Anonymous = "anonymous";

    public static readonly IReadOnlyList<string> All = [SignedIn, Anonymous];
}

/// <summary>What became of a question.</summary>
public static class AiStates
{
    /// <summary>The model ran and gave an answer, cards or both.</summary>
    public const string Answered = "answered";

    /// <summary>The model ran to its last round without calling <c>answer</c>.</summary>
    public const string NoAnswer = "no-answer";

    /// <summary>The money set for the AI search is spent, or the provider says the credit is.</summary>
    public const string Exhausted = "exhausted";

    /// <summary>This reader's tier has spent its daily limit.</summary>
    public const string Limit = "limit";

    /// <summary>The provider failed for another reason (overloaded, down, a fault): try later.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The AI search is switched off, or no key is configured.</summary>
    public const string Off = "off";

    /// <summary>The conversation has grown past what one may hold: a new one has to be started.</summary>
    public const string Closed = "closed";
}
