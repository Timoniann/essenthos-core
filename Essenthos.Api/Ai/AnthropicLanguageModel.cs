using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models;
using Anthropic.Models.Messages;

namespace Essenthos.Core.Ai;

/// <summary>
/// <see cref="ILanguageModel"/> on Anthropic's Messages API, through the official SDK. A stable prefix is
/// cached by closing each of its layers with a breakpoint: the last tool, the instructions, and the last
/// block of the conversation, so the next round of a tool loop reads the rounds before it from the cache.
/// </summary>
public sealed class AnthropicLanguageModel : ILanguageModel
{
    public const string ProviderName = "anthropic";

    private readonly AnthropicClient? _client;

    public AnthropicLanguageModel(string? key)
    {
        if (key is { Length: > 0 })
        {
            // Two retries of a 429, a 5xx or a dropped connection, inside a minute's wait for one call:
            // the reader is waiting for the answer.
            _client = new AnthropicClient { ApiKey = key, MaxRetries = 2, Timeout = TimeSpan.FromSeconds(60) };
        }
    }

    public string Provider => ProviderName;

    public bool Configured => _client is not null;

    public async Task<ModelReply> Complete(ModelRequest request, CancellationToken cancellationToken)
    {
        var client = _client ?? throw NoKey();
        try
        {
            return Reply(await client.Messages.Create(Parameters(request), cancellationToken));
        }
        catch (Exception e) when (Failure(e) is { } failure)
        {
            throw failure;
        }
    }

    public async IAsyncEnumerable<ModelStreamEvent> Stream(ModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = _client ?? throw NoKey();
        var events = new List<RawMessageStreamEvent>();
        var stream = client.Messages.CreateStreaming(Parameters(request), cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                RawMessageStreamEvent current;
                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }

                    current = stream.Current;
                }
                catch (Exception e) when (Failure(e) is { } failure)
                {
                    throw failure;
                }

                events.Add(current);
                if (current.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                {
                    yield return new ModelTextDelta(text.Text);
                }
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }

        yield return new ModelCompleted(Reply(await SseAggregatorExtensions.Aggregate(Replay(events))));
    }

    internal static MessageCreateParams Parameters(ModelRequest request)
    {
        var cache = request.CacheStablePrefix;
        var tools = new List<ToolUnion>(request.Tools.Count);
        for (var i = 0; i < request.Tools.Count; i++)
        {
            var tool = request.Tools[i];
            // A property set to null is sent as null, so a breakpoint is set only where there is one.
            tools.Add(cache && i == request.Tools.Count - 1
                ? new Tool { Name = tool.Name, Description = tool.Description, InputSchema = Schema(tool.InputSchema), CacheControl = new CacheControlEphemeral() }
                : new Tool { Name = tool.Name, Description = tool.Description, InputSchema = Schema(tool.InputSchema) });
        }

        var messages = new List<MessageParam>(request.Messages.Count);
        for (var i = 0; i < request.Messages.Count; i++)
        {
            var message = request.Messages[i];
            var blocks = Blocks(message.Parts, cache && i == request.Messages.Count - 1);
            messages.Add(message.Role == ModelRole.User
                ? new UserMessageParam { Content = blocks }
                : new AssistantMessageParam { Content = blocks });
        }

        var system = new List<TextBlockParam>
        {
            cache ? new TextBlockParam { Text = request.System, CacheControl = new CacheControlEphemeral() } : new TextBlockParam { Text = request.System },
        };
        return request.Effort is { } effort
            ? new MessageCreateParams
            {
                Model = request.Model,
                MaxTokens = request.MaxTokens,
                System = system,
                Tools = tools,
                Messages = messages,
                OutputConfig = new OutputConfig { Effort = Effort(effort) },
            }
            : new MessageCreateParams
            {
                Model = request.Model,
                MaxTokens = request.MaxTokens,
                System = system,
                Tools = tools,
                Messages = messages,
            };
    }

    private static List<ContentBlockParam> Blocks(IReadOnlyList<ModelPart> parts, bool cacheLast)
    {
        var blocks = new List<ContentBlockParam>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            var last = cacheLast && i == parts.Count - 1;
            blocks.Add(parts[i] switch
            {
                TextPart text when last => new TextBlockParam { Text = text.Text, CacheControl = new CacheControlEphemeral() },
                TextPart text => new TextBlockParam { Text = text.Text },
                ToolCallPart call when last => new ToolUseBlockParam { ID = call.Id, Name = call.Name, Input = Arguments(call.Input), CacheControl = new CacheControlEphemeral() },
                ToolCallPart call => new ToolUseBlockParam { ID = call.Id, Name = call.Name, Input = Arguments(call.Input) },
                ToolResultPart result => Result(result, last),
                ThinkingPart { Redacted: true } redacted => new RedactedThinkingBlockParam { Data = redacted.Replay },
                ThinkingPart thinking => new ThinkingBlockParam { Thinking = thinking.Text, Signature = thinking.Replay },
                _ => throw new ArgumentException($"A message cannot carry a {parts[i].GetType().Name}."),
            });
        }

        return blocks;
    }

    private static ToolResultBlockParam Result(ToolResultPart result, bool last) => (result.IsError, last) switch
    {
        (true, true) => new ToolResultBlockParam { ToolUseID = result.CallId, Content = result.Content, IsError = true, CacheControl = new CacheControlEphemeral() },
        (true, false) => new ToolResultBlockParam { ToolUseID = result.CallId, Content = result.Content, IsError = true },
        (false, true) => new ToolResultBlockParam { ToolUseID = result.CallId, Content = result.Content, CacheControl = new CacheControlEphemeral() },
        (false, false) => new ToolResultBlockParam { ToolUseID = result.CallId, Content = result.Content },
    };

    private static ModelReply Reply(Message message)
    {
        var parts = new List<ModelPart>(message.Content.Count);
        foreach (var block in message.Content)
        {
            if (block.TryPickText(out var text))
            {
                parts.Add(new TextPart(text.Text));
            }
            else if (block.TryPickToolUse(out var call))
            {
                parts.Add(new ToolCallPart(call.ID, call.Name, JsonSerializer.SerializeToElement(call.Input)));
            }
            else if (block.TryPickThinking(out var thinking))
            {
                parts.Add(new ThinkingPart(ProviderName, thinking.Thinking, thinking.Signature));
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                parts.Add(new ThinkingPart(ProviderName, "", redacted.Data, Redacted: true));
            }
        }

        var usage = message.Usage;
        return new ModelReply(
            parts,
            StopReason(message.StopReason?.Raw()),
            new ModelUsage(usage.InputTokens, usage.CacheReadInputTokens ?? 0, usage.CacheCreationInputTokens ?? 0, usage.OutputTokens),
            message.Model.Raw(),
            message.ID);
    }

    private static string StopReason(string? reason) => reason switch
    {
        "end_turn" or "stop_sequence" => ModelReply.End,
        "tool_use" => ModelReply.Tool,
        "max_tokens" => ModelReply.Length,
        "refusal" => ModelReply.Refusal,
        null => ModelReply.End,
        _ => reason,
    };

    private static InputSchema Schema(JsonElement schema)
    {
        var properties = new Dictionary<string, JsonElement>();
        if (schema.TryGetProperty("properties", out var declared))
        {
            foreach (var property in declared.EnumerateObject())
            {
                properties[property.Name] = property.Value.Clone();
            }
        }

        var required = schema.TryGetProperty("required", out var names)
            ? names.EnumerateArray().Select(n => n.GetString()!).ToList()
            : [];
        return new InputSchema { Properties = properties, Required = required };
    }

    private static Dictionary<string, JsonElement> Arguments(JsonElement input) =>
        input.ValueKind == JsonValueKind.Object
            ? input.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone())
            : [];

    private static Effort Effort(string effort) => effort switch
    {
        "low" => Anthropic.Models.Messages.Effort.Low,
        "medium" => Anthropic.Models.Messages.Effort.Medium,
        "high" => Anthropic.Models.Messages.Effort.High,
        "xhigh" => Anthropic.Models.Messages.Effort.Xhigh,
        "max" => Anthropic.Models.Messages.Effort.Max,
        _ => throw new ArgumentException($"\"{effort}\" is not an effort: low, medium, high, xhigh or max."),
    };

    private static LanguageModelException NoKey() =>
        new(ModelFailure.NotAuthorised, $"No Anthropic key: set {AnthropicKey.Name}.");

    /// <summary>
    /// What a failed call means for the caller. Out of credit is told apart from every other refusal,
    /// because it stops the service until the owner tops the account up: a 402, a spending limit the
    /// SDK names, or the 400 the API answers when the prepaid balance is too low. That last one has no
    /// code of its own, so its message is the only thing that says so.
    /// </summary>
    internal static LanguageModelException? Failure(Exception e) => e switch
    {
        LanguageModelException => null,
        AnthropicPaymentRequiredException => new(ModelFailure.InsufficientCredit, "The Anthropic account needs payment (402).", e),
        AnthropicEnforcedSpendLimitReachedException or AnthropicContractSpendLimitReachedException
            or AnthropicLinkedOrganizationSpendLimitReachedException or AnthropicOrganizationOnHoldException =>
            new(ModelFailure.InsufficientCredit, $"The Anthropic account has reached a spending limit ({e.GetType().Name}).", e),
        AnthropicApiException api when IsCredit(api) =>
            new(ModelFailure.InsufficientCredit, "The Anthropic account's credit balance is too low.", e),
        AnthropicRateLimitException => new(ModelFailure.RateLimited, "Anthropic is rate limiting this key (429).", e),
        AnthropicUnauthorizedException or AnthropicForbiddenException =>
            new(ModelFailure.NotAuthorised, "Anthropic does not accept this key.", e),
        Anthropic5xxException or AnthropicIOException or AnthropicRequestTimeoutException or TaskCanceledException { InnerException: TimeoutException } =>
            new(ModelFailure.Unavailable, $"Anthropic did not answer ({e.GetType().Name}).", e),
        AnthropicApiException api => new(ModelFailure.Invalid, $"Anthropic refused the request ({(int)api.StatusCode}: {api.ApiMessage}).", e),
        _ => null,
    };

    internal static bool IsCredit(AnthropicServiceException e) =>
        e.Type?.ToString() == "billing_error" ||
        (e.ErrorCode?.ToString() is { } code && (code.Contains("credit", StringComparison.OrdinalIgnoreCase) || code.Contains("balance", StringComparison.OrdinalIgnoreCase))) ||
        (e.ApiMessage?.Contains("credit balance", StringComparison.OrdinalIgnoreCase) ?? false);

    private static async IAsyncEnumerable<RawMessageStreamEvent> Replay(List<RawMessageStreamEvent> events)
    {
        foreach (var e in events)
        {
            yield return e;
        }

        await Task.CompletedTask;
    }
}
