namespace Essenthos.Core.Ai;

/// <summary>
/// Where the Anthropic key comes from, as <c>scripts/claude_api.py</c> finds it: the environment's
/// <c>ANTHROPIC_API_KEY</c> (through configuration, so a server's environment or secret store gives it),
/// or else the <c>ANTHROPIC_API_KEY=</c> line of the repository's <c>.env</c>, which the owner writes himself
/// and git ignores. On a development machine that is the key the corpus runs use.
///
/// The key is never logged, printed or put in an exception; what is logged is whether there is one.
/// </summary>
public static class AnthropicKey
{
    public const string Name = "ANTHROPIC_API_KEY";

    /// <summary>How many folders above the content root are searched for <c>.env</c>: a worktree's API is four below the checkout's root.</summary>
    private const int FoldersUp = 6;

    public static string? Find(IConfiguration configuration, string contentRoot)
    {
        if (configuration[Name]?.Trim() is { Length: > 0 } configured)
        {
            return configured;
        }

        for (var folder = new DirectoryInfo(contentRoot); folder is not null && folder.FullName.Length > 3; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, ".env");
            if (File.Exists(file) && FromEnvFile(File.ReadLines(file)) is { } key)
            {
                return key;
            }

            if (Path.GetRelativePath(contentRoot, folder.FullName).Split(Path.DirectorySeparatorChar).Length > FoldersUp)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>The value of the key's line, unquoted, or null when the file has none.</summary>
    internal static string? FromEnvFile(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var equals = line.IndexOf('=');
            if (equals <= 0 || line[..equals].Trim() != Name)
            {
                continue;
            }

            var value = line[(equals + 1)..].Trim().Trim('"', '\'');
            if (value.Length > 0)
            {
                return value;
            }
        }

        return null;
    }
}
