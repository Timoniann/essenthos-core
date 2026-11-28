namespace Essenthos.Core.Ai;

/// <summary>
/// US dollars per million tokens for one model. A model with a <see cref="Long"/> tier is priced at it
/// for the whole call once the prompt passes <see cref="LongOver"/> tokens, as Haiku is past 100k.
/// </summary>
public sealed record ModelPrice(decimal Input, decimal Output, decimal CacheRead, ModelPrice? Long = null, long LongOver = 0)
{
    /// <summary>A five-minute cache write costs a quarter more than reading the same tokens afresh.</summary>
    public const decimal CacheWriteMultiplier = 1.25m;
}

/// <summary>
/// What each model's calls cost, read from configuration (<c>Ai:Prices:&lt;model&gt;</c>) so a new
/// model or a new price is a settings change. The admin can choose only a model priced here: a call
/// that cannot be costed cannot be counted against the balance.
/// </summary>
public sealed class ModelPrices(IReadOnlyDictionary<string, ModelPrice> prices)
{
    public const string ConfigurationKey = "Ai:Prices";

    public IReadOnlyCollection<string> Models => prices.Keys.Order(StringComparer.Ordinal).ToList();

    public bool Knows(string model) => prices.ContainsKey(model);

    public decimal Cost(string model, ModelUsage usage)
    {
        if (!prices.TryGetValue(model, out var price))
        {
            throw new InvalidOperationException($"There is no price for {model}; add it under {ConfigurationKey}.");
        }

        if (price.Long is { } longer && usage.Prompt > price.LongOver)
        {
            price = longer;
        }

        var total = usage.Input * price.Input
            + usage.CacheWrite * price.Input * ModelPrice.CacheWriteMultiplier
            + usage.CacheRead * price.CacheRead
            + usage.Output * price.Output;
        return Math.Round(total / 1_000_000m, 6);
    }

    public static ModelPrices Read(IConfiguration configuration)
    {
        var models = new Dictionary<string, ModelPrice>(StringComparer.Ordinal);
        foreach (var model in configuration.GetSection(ConfigurationKey).GetChildren())
        {
            models[model.Key] = Price(model, $"{ConfigurationKey}:{model.Key}");
        }

        return new ModelPrices(models);
    }

    private static ModelPrice Price(IConfigurationSection section, string path)
    {
        decimal Required(string name) =>
            section.GetValue<decimal?>(name) is { } value and >= 0
                ? value
                : throw new InvalidOperationException($"{path}:{name} must be a price in dollars per million tokens.");

        var longer = section.GetSection("Long");
        return new ModelPrice(
            Required("Input"),
            Required("Output"),
            Required("CacheRead"),
            longer.Exists() ? Price(longer, path + ":Long") : null,
            longer.Exists() ? longer.GetValue<long>("Over") : 0);
    }
}
