using Essenthos.Core.Accounts;
using Essenthos.Core.Endpoints;

namespace Essenthos.Core.Pages;

/// <summary>The page server's way to a public draft: the same read the public drafts endpoint answers with.</summary>
internal sealed class SharedDrafts(AccountsDbContext db) : ISharedDrafts
{
    public async Task<SharedDraftPreview?> Find(string slug, CancellationToken cancellationToken) =>
        await DraftEndpoints.Shared(db, slug, cancellationToken) is { } shared
            ? new SharedDraftPreview(shared.Title, shared.Body, shared.Author)
            : null;
}
