using System.Text.Json;

namespace Essenthos.Core.Ai;

/// <summary>
/// A language model behind one provider's API, as the rest of the API sees it: messages in, a reply
/// out, with the tools it may call, what it cost and how much of the prompt was read from the
/// provider's cache. Nothing outside the implementation names a provider's SDK type, so a second
/// provider is a second implementation and nothing else.
/// </summary>
public interface ILanguageModel
{
    /// <summary>The provider, as the price table and the stored questions name it: <c>anthropic</c>.</summary>
    string Provider { get; }

    /// <summary>Whether a key is configured; a model without one refuses every call.</summary>
    bool Configured { get; }

    Task<ModelReply> Complete(ModelRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The same call, read as it is written: text as it arrives, then the whole reply. A provider
    /// without streaming may answer with the reply alone.
    /// </summary>
    IAsyncEnumerable<ModelStreamEvent> Stream(ModelRequest request, CancellationToken cancellationToken);
}

/// <param name="Model">The provider's model id, from the settings; never written at a call site.</param>
/// <param name="System">The instructions, the same for every request of one purpose.</param>
/// <param name="Tools">What the model may call, in an order that never changes between requests.</param>
/// <param name="CacheStablePrefix">
/// The tools, the instructions and the conversation so far are the same next time, so the provider
/// should keep them. A provider that caches on its own (OpenAI) has nothing to do with it; one that is
/// told where a cached prefix ends (Anthropic) marks the end of each of the three.
/// </param>
/// <param name="Effort">How hard the model may think: <c>low</c>, <c>medium</c>, <c>high</c>, or null for its default.</param>
public sealed record ModelRequest(
    string Model,
    string System,
    IReadOnlyList<ModelTool> Tools,
    IReadOnlyList<ModelMessage> Messages,
    int MaxTokens,
    bool CacheStablePrefix = true,
    string? Effort = null);

/// <param name="InputSchema">A JSON Schema object describing the arguments.</param>
public sealed record ModelTool(string Name, string Description, JsonElement InputSchema);

public enum ModelRole
{
    User,
    Assistant,
}

public sealed record ModelMessage(ModelRole Role, IReadOnlyList<ModelPart> Parts)
{
    public static ModelMessage User(string text) => new(ModelRole.User, [new TextPart(text)]);
}

/// <summary>One piece of a message: text, a call of a tool, the result of one, or the model's thinking.</summary>
public abstract record ModelPart;

public sealed record TextPart(string Text) : ModelPart;

/// <param name="Id">The provider's id of the call, which its result names.</param>
/// <param name="Input">The arguments, a JSON object.</param>
public sealed record ToolCallPart(string Id, string Name, JsonElement Input) : ModelPart;

public sealed record ToolResultPart(string CallId, string Content, bool IsError = false) : ModelPart;

/// <summary>
/// The model's thinking, which a provider may require sent back unchanged in the next turn of a tool
/// loop. Opaque here: <paramref name="Replay"/> is whatever the provider needs to accept it again.
/// </summary>
public sealed record ThinkingPart(string Provider, string Text, string Replay, bool Redacted = false) : ModelPart;

/// <param name="StopReason">
/// <c>end</c> when the model finished, <c>tool</c> when it waits for tool results, <c>length</c> when
/// <see cref="ModelRequest.MaxTokens"/> cut it off, <c>refusal</c>, or the provider's own word for anything else.
/// </param>
/// <param name="Model">The model that answered, which a provider's fallback can make another than the one asked.</param>
public sealed record ModelReply(IReadOnlyList<ModelPart> Parts, string StopReason, ModelUsage Usage, string Model, string? Id = null)
{
    public const string End = "end";

    public const string Tool = "tool";

    public const string Length = "length";

    public const string Refusal = "refusal";

    public string Text => string.Concat(Parts.OfType<TextPart>().Select(p => p.Text));

    public IEnumerable<ToolCallPart> Calls => Parts.OfType<ToolCallPart>();
}

/// <summary>
/// The tokens one call was billed for. <see cref="Input"/> is the prompt the provider read afresh;
/// <see cref="CacheRead"/> and <see cref="CacheWrite"/> the parts it read from and wrote to its cache.
/// </summary>
public sealed record ModelUsage(long Input, long CacheRead, long CacheWrite, long Output)
{
    public static readonly ModelUsage None = new(0, 0, 0, 0);

    public long Prompt => Input + CacheRead + CacheWrite;

    public static ModelUsage operator +(ModelUsage a, ModelUsage b) =>
        new(a.Input + b.Input, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite, a.Output + b.Output);
}

public abstract record ModelStreamEvent;

public sealed record ModelTextDelta(string Text) : ModelStreamEvent;

public sealed record ModelCompleted(ModelReply Reply) : ModelStreamEvent;

/// <summary>Why a provider refused a call, in words the callers act on.</summary>
public enum ModelFailure
{
    /// <summary>The account has no credit left, or has reached a spending limit: nothing more will be answered until it is topped up.</summary>
    InsufficientCredit,

    /// <summary>Too many requests: wait and ask again.</summary>
    RateLimited,

    /// <summary>The provider is overloaded, down or failed: ask again later.</summary>
    Unavailable,

    /// <summary>No key, or a key the provider does not accept.</summary>
    NotAuthorised,

    /// <summary>The request was wrong: a fault on this side.</summary>
    Invalid,
}

public sealed class LanguageModelException(ModelFailure failure, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ModelFailure Failure { get; } = failure;
}
