namespace Essenthos.Core.Ai;

/// <summary>
/// What <c>Ai</c> in configuration says about the AI search. The model, the limits and the cache's days
/// here are the defaults the settings row starts from; after that the admins change them, not this.
/// </summary>
/// <param name="Enabled">False switches the AI search off; every question is answered <c>off</c>.</param>
/// <param name="DefaultModel">The model both tiers start with.</param>
/// <param name="MaxRounds">The most calls of the model one question may make, the last of which must answer.</param>
/// <param name="MaxTokens">What one call may write, thinking included.</param>
/// <param name="Effort">How hard the model thinks: <c>low</c>, <c>medium</c> or <c>high</c>; null for its default.</param>
/// <param name="MostPerQuestionUsd">A question that has cost this much stops asking the model, whatever its round.</param>
/// <param name="ClientSalt">A server's secret for hashing addresses; without one, the salt kept in the settings row is used.</param>
/// <param name="ChatMostContextTokens">A conversation whose last call read a prompt this long takes no further questions: past 100k tokens every token costs five times as much.</param>
public sealed record AiOptions(
    bool Enabled,
    string DefaultModel,
    int MaxRounds,
    int MaxTokens,
    string? Effort,
    decimal MostPerQuestionUsd,
    decimal SignedInDailyUsd,
    decimal AnonymousDailyUsd,
    int CacheDays,
    string? ClientSalt,
    int ChatMostContextTokens = 100_000)
{
    public const string ConfigurationKey = "Ai";

    public static AiOptions Read(IConfiguration configuration)
    {
        var section = configuration.GetSection(ConfigurationKey);
        var options = new AiOptions(
            section.GetValue("Enabled", true),
            section["DefaultModel"] is { Length: > 0 } model ? model : throw new InvalidOperationException($"Set {ConfigurationKey}:DefaultModel."),
            section.GetValue("MaxRounds", 6),
            section.GetValue("MaxTokens", 4096),
            section["Effort"] is { Length: > 0 } effort ? effort : null,
            section.GetValue("MostPerQuestionUsd", 0.05m),
            section.GetValue("SignedInDailyUsd", 0.20m),
            section.GetValue("AnonymousDailyUsd", 0.05m),
            section.GetValue("CacheDays", 7),
            section["ClientSalt"] is { Length: > 0 } salt ? salt : null,
            section.GetValue("ChatMostContextTokens", 100_000));
        if (options.MaxRounds < 2 || options.MaxTokens < 256 || options.CacheDays < 0)
        {
            throw new InvalidOperationException(
                $"{ConfigurationKey}: MaxRounds must be at least 2, MaxTokens at least 256 and CacheDays not negative.");
        }

        return options;
    }
}
