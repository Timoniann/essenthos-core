namespace Essenthos.Core.Ai;

internal static class AiSearchSetup
{
    /// <summary>
    /// Everything the AI search needs, read before the application is built. Returns whether a key was
    /// found, which is all the log may say about it.
    /// </summary>
    public static bool AddAiSearch(this IServiceCollection services, IConfiguration configuration, string contentRoot)
    {
        var options = AiOptions.Read(configuration);
        var prices = ModelPrices.Read(configuration);
        if (!prices.Knows(options.DefaultModel))
        {
            throw new InvalidOperationException(
                $"{AiOptions.ConfigurationKey}:DefaultModel is {options.DefaultModel}, which has no price under {ModelPrices.ConfigurationKey}.");
        }

        var key = AnthropicKey.Find(configuration, contentRoot);
        services.AddSingleton(options);
        services.AddSingleton(prices);
        services.AddSingleton<ILanguageModel>(new AnthropicLanguageModel(key));
        services.AddSingleton<ILocalApi, LocalApi>();
        services.AddSingleton<ISearchTools, SearchTools>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AiSearch>();
        return key is not null;
    }
}
